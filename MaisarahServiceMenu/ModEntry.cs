using System.Collections.Generic;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Delegates;
using StardewValley.Menus;
using StardewValley.Triggers;
using DialogueDisplayFramework;

namespace MaisarahServiceMenu
{
    public class ModEntry : Mod
    {
        private class PendingEvent
        {
            public string ActionString = "";
            public int TicksToWait = 1;
        }

        private static readonly string[] AppearanceAssetsToPreload = new[]
        {
            "Portraits/Maisarah", "Characters/Maisarah",
            "Portraits/Maisarah_Spring", "Characters/Maisarah_Spring",
            "Portraits/Maisarah_Summer", "Characters/Maisarah_Summer",
            "Portraits/Maisarah_Fall", "Characters/Maisarah_Fall",
            "Portraits/Maisarah_Winter", "Characters/Maisarah_Winter",
            "Portraits/Maisarah_Beach", "Characters/Maisarah_Beach",
            "Portraits/Maisarah_Work_Saloon", "Characters/Maisarah_Work_Saloon",
            "Portraits/Maisarah_Work_Manor", "Characters/Maisarah_Work_Manor",
            "Portraits/Maisarah_Farm", "Characters/Maisarah_Farm",
            "Characters/MaiDoggy",
        };

        // State: service shop & event flow
        private readonly List<PendingEvent> pendingEvents = new();
        private int shopOpenDelay = -1;
        private bool waitingForPreEventDialogueClose = false;
        private string pendingPreEventActionString = "";
        private bool waitingForEventToStart = false;
        private bool waitingForEventToFinish = false;
        private int postEventEmoteDelay = -1;

        // NPC cache
        private NPC? cachedMaisarah = null;

        // Appearance tracking
        private string? lastReloadedAppearance = null;
        private string? lastKnownMaisarahLocation = null;
        private int pendingAppearanceRecheckTicks = -1;
        private bool wasAnyEventRunningLastTick = false;

        // DDFC hook state
        private IDialogueDisplayApi? ddfcApi = null;
        private string? lastLoggedMismatch = null;

        // =====================================================================
        // STATS SYSTEM
        // =====================================================================

        private const string StatsSaveKey = "yudhasocii.MaisarahStats";
        private Dictionary<string, int> sessionStats = new();
        private string lastServiceType = "";

        // =====================================================================
        // ENTRY
        // =====================================================================

        public override void Entry(IModHelper helper)
        {
            this.Monitor.Log("Maisarah Service Menu mod loaded!", LogLevel.Info);

            TriggerActionManager.RegisterAction("yudhasocii.MaisarahServiceMenu_OpenShop", this.OpenMaisarahShop);
            TriggerActionManager.RegisterAction("yudhasocii.MaisarahServiceMenu_TriggerBasicEvent", this.TriggerBasicEvent);
            TriggerActionManager.RegisterAction("yudhasocii.MaisarahServiceMenu_TriggerPremiumEvent", this.TriggerPremiumEvent);

            helper.Events.GameLoop.UpdateTicked += this.OnUpdateTicked;
            helper.Events.GameLoop.SaveLoaded += this.OnSaveLoaded;
            helper.Events.Player.Warped += this.OnPlayerWarped;
            helper.Events.GameLoop.DayStarted += this.OnDayStarted;
        }

        // =====================================================================
        // SAVE LOADED — PRELOAD + DDFC HOOK + STATS LOAD
        // =====================================================================

        private void OnSaveLoaded(object? sender, SaveLoadedEventArgs e)
        {
            // Preload assets
            foreach (string assetName in AppearanceAssetsToPreload)
            {
                try { this.Helper.GameContent.Load<Texture2D>(assetName); }
                catch (System.Exception ex)
                {
                    this.Monitor.Log($"Skipped preloading '{assetName}': {ex.Message}", LogLevel.Trace);
                }
            }

            this.cachedMaisarah = Game1.getCharacterFromName("Maisarah");
            this.lastReloadedAppearance = this.cachedMaisarah?.LastAppearanceId;

            // Load stats dari save file
            this.sessionStats = this.Helper.Data.ReadSaveData<Dictionary<string, int>>(StatsSaveKey)
                ?? new Dictionary<string, int>();
            this.Monitor.Log(
                $"[Stats] Loaded — Total: {this.sessionStats.GetValueOrDefault("total", 0)}, " +
                $"Quickie: {this.sessionStats.GetValueOrDefault("quickie", 0)}, " +
                $"Intimate: {this.sessionStats.GetValueOrDefault("intimate", 0)}",
                LogLevel.Debug);

            // Hook DDFC SETELAH semua mod selesai init
            if (this.ddfcApi == null)
            {
                this.ddfcApi = this.Helper.ModRegistry
                    .GetApi<IDialogueDisplayApi>("Mangupix.DialogueDisplayFrameworkContinued");

                if (this.ddfcApi != null)
                {
                    this.ddfcApi.RenderingPortrait += this.OnDDFCRenderingPortrait;
                    this.Monitor.Log("DDFC RenderingPortrait hook attached (post-init).", LogLevel.Info);
                }
                else
                {
                    this.Monitor.Log(
                        "DDFC API still not found after SaveLoaded — portrait override inactive.",
                        LogLevel.Error);
                }
            }

            this.Monitor.Log("Preloaded Maisarah appearance assets.", LogLevel.Debug);
        }

        // =====================================================================
        // DDFC PORTRAIT OVERRIDE (jalur render — no logging spam)
        // =====================================================================

        private void OnDDFCRenderingPortrait(object? sender, IRenderEventArgs<IPortraitData> e)
        {
            NPC? speaker = e.DialogueBox?.characterDialogue?.speaker;
            if (speaker == null || speaker.Name != "Maisarah") return;

            string appearanceId = speaker.LastAppearanceId ?? "";
            string correctAsset = appearanceId switch
            {
                "Spring"             => "Portraits/Maisarah_Spring",
                "Summer"             => "Portraits/Maisarah_Summer",
                "Fall"               => "Portraits/Maisarah_Fall",
                "Winter"             => "Portraits/Maisarah_Winter",
                "Beach" or "Island"  => "Portraits/Maisarah_Beach",
                "Work_Saloon"        => "Portraits/Maisarah_Work_Saloon",
                "Work_Manor"         => "Portraits/Maisarah_Work_Manor",
                "MarriedFarm"        => "Portraits/Maisarah_Farm",
                _                    => "Portraits/Maisarah"
            };

            if (e.Data.TexturePath != correctAsset)
            {
                e.Data.TexturePath = correctAsset;

                if (this.lastLoggedMismatch != appearanceId)
                {
                    this.lastLoggedMismatch = appearanceId;
                    this.Monitor.Log(
                        $"[DDFC] Portrait path corrected -> '{correctAsset}' (Appearance={appearanceId})",
                        LogLevel.Debug);
                }
            }
        }

        // =====================================================================
        // WARP / DAY START — reload hanya kalau Appearance berubah
        // =====================================================================

        private void OnPlayerWarped(object? sender, WarpedEventArgs e)
        {
            this.cachedMaisarah = Game1.getCharacterFromName("Maisarah");
            this.TryReloadIfAppearanceChanged();
        }

        private void OnDayStarted(object? sender, DayStartedEventArgs e)
        {
            this.cachedMaisarah = Game1.getCharacterFromName("Maisarah");
            this.TryReloadIfAppearanceChanged();
        }

        private void TryReloadIfAppearanceChanged()
        {
            if (this.cachedMaisarah == null) return;

            string? currentAppearance = this.cachedMaisarah.LastAppearanceId;
            if (currentAppearance == this.lastReloadedAppearance) return;

            this.cachedMaisarah.reloadSprite(true);
            this.lastReloadedAppearance = currentAppearance;
        }

        // =====================================================================
        // UPDATE TICKED — event flow + location awareness
        // =====================================================================

        private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
        {
            // 0) Deteksi pindah lokasi tiap 30 ticks
            if (e.IsMultipleOf(30))
            {
                string? currentLoc = this.cachedMaisarah?.currentLocation?.Name;
                if (currentLoc != this.lastKnownMaisarahLocation)
                {
                    this.lastKnownMaisarahLocation = currentLoc;
                    this.pendingAppearanceRecheckTicks = 30;
                }
            }

            // 0a) Second-chance recheck
            if (this.pendingAppearanceRecheckTicks > 0)
            {
                this.pendingAppearanceRecheckTicks--;
                if (this.pendingAppearanceRecheckTicks == 0)
                {
                    this.TryReloadIfAppearanceChanged();
                }
            }

            // 0b) Deteksi event selesai
            bool isAnyEventRunningNow = Game1.CurrentEvent != null || Game1.eventUp;
            if (this.wasAnyEventRunningLastTick && !isAnyEventRunningNow)
            {
                if (this.cachedMaisarah?.currentLocation?.Name == Game1.currentLocation?.Name)
                {
                    this.pendingAppearanceRecheckTicks = 30;
                }
            }
            this.wasAnyEventRunningLastTick = isAnyEventRunningNow;

            // 1) Shop open delay
            if (this.shopOpenDelay > 0)
            {
                this.shopOpenDelay--;
                if (this.shopOpenDelay == 0)
                {
                    Utility.TryOpenShopMenu("yudhasocii.MaisarahNPC_ServiceShop", "Maisarah");
                    this.shopOpenDelay = -1;
                }
            }

            // 2) Tunggu pre-event dialogue ditutup
            if (this.waitingForPreEventDialogueClose)
            {
                bool dialogueStillUp = Game1.activeClickableMenu is DialogueBox || Game1.dialogueUp;
                if (!dialogueStillUp)
                {
                    this.waitingForPreEventDialogueClose = false;
                    this.waitingForEventToStart = true;
                    this.QueueEvent(this.pendingPreEventActionString);
                }
            }

            // 2b) Deteksi event mulai
            if (this.waitingForEventToStart && (Game1.CurrentEvent != null || Game1.eventUp))
            {
                this.waitingForEventToStart = false;
                this.waitingForEventToFinish = true;
            }

            // 3) Event selesai → post-event emote + update stats
            if (this.waitingForEventToFinish && Game1.CurrentEvent == null && !Game1.eventUp)
            {
                this.waitingForEventToFinish = false;
                this.postEventEmoteDelay = 40;

                // Update stats saat event selesai
                this.IncrementStat("total");
                if (this.lastServiceType == "basic")
                    this.IncrementStat("quickie");
                else if (this.lastServiceType == "premium")
                    this.IncrementStat("intimate");

                this.Monitor.Log(
                    $"[Stats] Session recorded — Type: {this.lastServiceType}, " +
                    $"Total: {this.sessionStats.GetValueOrDefault("total", 0)}",
                    LogLevel.Debug);
            }

            if (this.postEventEmoteDelay > 0)
            {
                this.postEventEmoteDelay--;
                if (this.postEventEmoteDelay == 0)
                {
                    this.TryReloadIfAppearanceChanged();
                    this.cachedMaisarah?.doEmote(20);

                    // HUD notification — ditunda sampai game state ready
                    Game1.addHUDMessage(new HUDMessage(
                        $"Session complete!  " +
                        $"Total: {this.GetStat("total")}  " +
                        $"Quickie: {this.GetStat("quickie")}  " +
                        $"Intimate: {this.GetStat("intimate")}",
                        HUDMessage.newQuest_type));
                }
            }

            // 4) Pending events
            for (int i = this.pendingEvents.Count - 1; i >= 0; i--)
            {
                var pending = this.pendingEvents[i];
                pending.TicksToWait--;
                if (pending.TicksToWait <= 0)
                {
                    if (!TriggerActionManager.TryRunAction(pending.ActionString, out string error, out _))
                        this.Monitor.Log($"Failed delayed action '{pending.ActionString}': {error}", LogLevel.Error);
                    this.pendingEvents.RemoveAt(i);
                }
            }
        }

        // =====================================================================
        // SHOP TRIGGER ACTIONS
        // =====================================================================

        private bool OpenMaisarahShop(string[] args, TriggerActionContext context, out string error)
        {
            error = "";
            this.shopOpenDelay = 90;
            return true;
        }

        private bool TriggerBasicEvent(string[] args, TriggerActionContext context, out string error)
        {
            error = "";
            this.lastServiceType = "basic";
            this.ClearHeldItem();
            Game1.player.applyBuff("maisarah_Loosened");
            this.StartPreEventReaction("PreServiceBasic", "spacechase0.SpaceCore_PlayEvent 112244");
            return true;
        }

        private bool TriggerPremiumEvent(string[] args, TriggerActionContext context, out string error)
        {
            error = "";
            this.lastServiceType = "premium";
            this.ClearHeldItem();
            Game1.player.applyBuff("maisarah_Wrecked");
            this.StartPreEventReaction("PreServicePremium", "spacechase0.SpaceCore_PlayEvent 112244");
            return true;
        }

        private void ClearHeldItem()
        {
            if (Game1.activeClickableMenu is ShopMenu shopMenu)
            {
                var heldItemField = this.Helper.Reflection.GetField<ISalable>(shopMenu, "heldItem");
                heldItemField.SetValue(null!);
            }
        }

        private void StartPreEventReaction(string dialogueKey, string eventActionString)
        {
            Game1.activeClickableMenu?.exitThisMenu();

            NPC? maisarah = Game1.getCharacterFromName("Maisarah");
            if (maisarah != null)
            {
                Dialogue dialogue = new Dialogue(maisarah, $"Characters/Dialogue/Maisarah:{dialogueKey}");
                maisarah.CurrentDialogue.Push(dialogue);
                Game1.drawDialogue(maisarah);
            }

            this.waitingForPreEventDialogueClose = true;
            this.pendingPreEventActionString = eventActionString;
        }

        private void QueueEvent(string actionString)
        {
            this.pendingEvents.Add(new PendingEvent { ActionString = actionString, TicksToWait = 1 });
        }

        // =====================================================================
        // STATS HELPERS
        // =====================================================================

        private void IncrementStat(string key)
        {
            if (!this.sessionStats.ContainsKey(key))
                this.sessionStats[key] = 0;
            this.sessionStats[key]++;
            this.Helper.Data.WriteSaveData(StatsSaveKey, this.sessionStats);
        }

        /// <summary>
        /// Expose stats untuk display di shop atau UI lain.
        /// </summary>
        public int GetStat(string key) =>
            this.sessionStats.GetValueOrDefault(key, 0);
    }
}
