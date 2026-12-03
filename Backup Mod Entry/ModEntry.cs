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
        // =====================================================================
        // INNER TYPES
        // =====================================================================

        private class PendingEvent
        {
            public string ActionString = "";
            public int TicksToWait = 1;
        }

        // =====================================================================
        // CONSTANTS
        // =====================================================================

        /// <summary>
        /// Semua portrait dan sprite asset Maisarah yang di-preload saat save loaded.
        /// Mencegah DDFC/game gagal resolve asset di first dialogue karena belum pernah di-load.
        /// </summary>
        private static readonly string[] AppearanceAssetsToPreload = new[]
        {
            "Portraits/Maisarah",
            "Characters/Maisarah",
            "Portraits/Maisarah_Spring",
            "Characters/Maisarah_Spring",
            "Portraits/Maisarah_Fall",
            "Characters/Maisarah_Fall",
            "Portraits/Maisarah_Winter",
            "Characters/Maisarah_Winter",
            "Portraits/Maisarah_Beach",
            "Characters/Maisarah_Beach",
            "Portraits/Maisarah_Work_Saloon",
            "Characters/Maisarah_Work_Saloon",
            "Portraits/Maisarah_Work_Manor",
            "Characters/Maisarah_Work_Manor",
            "Characters/MaiDoggy",
        };

        // =====================================================================
        // STATE
        // =====================================================================

        // --- Service shop & event flow ---
        private readonly List<PendingEvent> pendingEvents = new();
        private int shopOpenDelay = -1;
        private bool waitingForPreEventDialogueClose = false;
        private string pendingPreEventActionString = "";
        private bool waitingForEventToStart = false;
        private bool waitingForEventToFinish = false;
        private int postEventEmoteDelay = -1;

        // --- Portrait / Appearance tracking ---
        /// <summary>Lokasi Mai terakhir yang diketahui. Dipakai buat deteksi perpindahan lokasi via schedule.</summary>
        private string? lastKnownMaisarahLocation = null;

        /// <summary>
        /// Countdown second-chance reloadSprite setelah location change.
        /// -1 = tidak aktif. Set ke N = akan fire reloadSprite setelah N ticks.
        /// </summary>
        private int pendingAppearanceRecheckTicks = -1;

        /// <summary>State event running tick sebelumnya. Dipakai buat deteksi "event baru selesai".</summary>
        private bool wasAnyEventRunningLastTick = false;

        // =====================================================================
        // ENTRY POINT
        // =====================================================================

        public override void Entry(IModHelper helper)
        {
            this.Monitor.Log("Maisarah Service Menu mod loaded!", LogLevel.Info);

            // Register custom trigger actions untuk shop & event system
            TriggerActionManager.RegisterAction("yudhasocii.MaisarahServiceMenu_OpenShop", this.OpenMaisarahShop);
            TriggerActionManager.RegisterAction("yudhasocii.MaisarahServiceMenu_TriggerBasicEvent", this.TriggerBasicEvent);
            TriggerActionManager.RegisterAction("yudhasocii.MaisarahServiceMenu_TriggerPremiumEvent", this.TriggerPremiumEvent);

            // Hook SMAPI events
            helper.Events.GameLoop.UpdateTicked += this.OnUpdateTicked;
            helper.Events.GameLoop.SaveLoaded += this.OnSaveLoaded;
            helper.Events.Player.Warped += this.OnPlayerWarped;
            helper.Events.GameLoop.DayStarted += this.OnDayStarted;
            helper.Events.Display.MenuChanged += this.OnMenuChanged;

            // Hook DDFC RenderingPortrait event via public API
            // Root cause bug portrait blank di daily dialogue:
            // DDFC resolve TexturePath sendiri dari internal cache, ignore speaker.Portrait field.
            // Fix: intercept event RenderingPortrait dan override TexturePath ke asset yang benar
            // sebelum DDFC sempat render — berdasarkan LastAppearanceId NPC saat itu.
            var ddfc = helper.ModRegistry
                .GetApi<IDialogueDisplayApi>("Mangupix.DialogueDisplayFrameworkContinued");

            if (ddfc != null)
            {
                ddfc.RenderingPortrait += this.OnDDFCRenderingPortrait;
                this.Monitor.Log("Hooked into DDFC RenderingPortrait event successfully.", LogLevel.Info);
            }
            else
            {
                this.Monitor.Log(
                    "DDFC API not found — portrait override via RenderingPortrait is inactive. " +
                    "Portrait may appear blank on daily dialogue until DDFC is installed.",
                    LogLevel.Warn);
            }
        }

        // =====================================================================
        // DDFC PORTRAIT OVERRIDE
        // =====================================================================

        /// <summary>
        /// Dipanggil DDFC sebelum portrait dirender ke layar.
        /// Kita intercept di sini untuk memastikan TexturePath yang dipakai DDFC
        /// selalu sesuai dengan Appearance aktif Mai (Spring/Fall/Winter/Beach/Work_Saloon/dll),
        /// bukan dari cache internal DDFC yang bisa stale setelah location change.
        /// </summary>
        private void OnDDFCRenderingPortrait(object? sender, IRenderEventArgs<IPortraitData> e)
        {
            // Hanya handle Maisarah
            NPC? speaker = e.DialogueBox?.characterDialogue?.speaker;
            if (speaker == null || speaker.Name != "Maisarah") return;

            // Resolve asset yang benar berdasarkan Appearance aktif
            string appearanceId = speaker.LastAppearanceId ?? "";
            string correctAsset = appearanceId switch
            {
                "Spring"            => "Portraits/Maisarah_Spring",
                "Fall"              => "Portraits/Maisarah_Fall",
                "Winter"            => "Portraits/Maisarah_Winter",
                "Summer" or "Beach" => "Portraits/Maisarah_Beach",
                "Work_Saloon"       => "Portraits/Maisarah_Work_Saloon",
                "Work_Manor"        => "Portraits/Maisarah_Work_Manor",
                _                   => "Portraits/Maisarah"
            };

            // Override TexturePath jika DDFC mau pakai asset yang salah/stale
            if (e.Data.TexturePath != correctAsset)
            {
                this.Monitor.Log(
                    $"[DDFC] Portrait path corrected: '{e.Data.TexturePath ?? "null"}' -> '{correctAsset}' | " +
                    $"AppearanceId={appearanceId} | Location={speaker.currentLocation?.Name ?? "null"}",
                    LogLevel.Debug);

                e.Data.TexturePath = correctAsset;
            }
        }

        // =====================================================================
        // APPEARANCE / PORTRAIT RELOAD HANDLERS
        // =====================================================================

        /// <summary>
        /// Reload portrait Mai saat farmer warp ke lokasi yang sama dengan Mai.
        /// Mencegah portrait stale saat farmer baru tiba di lokasi yang sudah ditempati Mai.
        /// </summary>
        private void OnPlayerWarped(object? sender, WarpedEventArgs e)
        {
            NPC? maisarah = Game1.getCharacterFromName("Maisarah");
            if (maisarah != null && e.NewLocation?.Name == maisarah.currentLocation?.Name)
            {
                maisarah.reloadSprite(true);
            }
        }

        /// <summary>
        /// Reload portrait Mai di awal setiap hari.
        /// Mencegah stale portrait dari hari sebelumnya.
        /// </summary>
        private void OnDayStarted(object? sender, DayStartedEventArgs e)
        {
            Game1.getCharacterFromName("Maisarah")?.reloadSprite(true);
        }

        /// <summary>
        /// Safety net: setiap kali dialogue box Mai kebuka, force reload sprite
        /// dan invalidate CP cache portrait yang aktif.
        /// Ini backup layer di atas DDFC hook — kalau DDFC hook berhasil,
        /// fungsi ini tetap jalan tapi tidak akan mengubah hasil render.
        /// </summary>
        private void OnMenuChanged(object? sender, MenuChangedEventArgs e)
        {
            if (e.NewMenu is DialogueBox dialogueBox)
            {
                NPC? speaker = dialogueBox.characterDialogue?.speaker;
                if (speaker == null || speaker.Name != "Maisarah") return;

                // Force reload sprite
                speaker.reloadSprite(true);

                // Resolve asset berdasarkan Appearance aktif
                string appearanceId = speaker.LastAppearanceId ?? "";
                string portraitAsset = appearanceId switch
                {
                    "Spring"            => "Portraits/Maisarah_Spring",
                    "Fall"              => "Portraits/Maisarah_Fall",
                    "Winter"            => "Portraits/Maisarah_Winter",
                    "Summer" or "Beach" => "Portraits/Maisarah_Beach",
                    "Work_Saloon"       => "Portraits/Maisarah_Work_Saloon",
                    "Work_Manor"        => "Portraits/Maisarah_Work_Manor",
                    _                   => "Portraits/Maisarah"
                };

                // Invalidate CP cache supaya asset fresh di-reload
                this.Helper.GameContent.InvalidateCache(portraitAsset);
                this.Monitor.Log($"Requested cache invalidation for '{portraitAsset}'.", LogLevel.Trace);

                // Log kondisi portrait saat dialogue terbuka untuk diagnostik
                string portraitInfo = speaker.Portrait == null
                    ? "NULL"
                    : $"{speaker.Portrait.Width}x{speaker.Portrait.Height} (hash {speaker.Portrait.GetHashCode()})";

                this.Monitor.Log(
                    $"[DIAG] Dialogue box opened. Portrait={portraitInfo}, " +
                    $"LastAppearanceId={appearanceId}, " +
                    $"InvalidatedAsset={portraitAsset}, " +
                    $"Location={speaker.currentLocation?.Name ?? "null"}",
                    LogLevel.Debug);
            }
        }

        // =====================================================================
        // SAVE LOADED — PRELOAD ASSETS
        // =====================================================================

        /// <summary>
        /// Preload semua portrait dan sprite Maisarah saat save di-load.
        /// Mencegah first-dialogue blank karena asset belum pernah di-load ke memory.
        /// </summary>
        private void OnSaveLoaded(object? sender, SaveLoadedEventArgs e)
        {
            foreach (string assetName in AppearanceAssetsToPreload)
            {
                try
                {
                    this.Helper.GameContent.Load<Texture2D>(assetName);
                }
                catch (System.Exception ex)
                {
                    this.Monitor.Log(
                        $"Skipped preloading '{assetName}' (probably not generated/enabled): {ex.Message}",
                        LogLevel.Trace);
                }
            }

            this.Monitor.Log("Preloaded Maisarah appearance portraits/sprites.", LogLevel.Debug);
        }

        // =====================================================================
        // SERVICE SHOP TRIGGER ACTIONS
        // =====================================================================

        /// <summary>Buka service shop Maisarah. Delay 90 ticks agar dialogue box sempat tutup dulu.</summary>
        private bool OpenMaisarahShop(string[] args, TriggerActionContext context, out string error)
        {
            error = "";
            this.shopOpenDelay = 90;
            return true;
        }

        /// <summary>Trigger basic service event (Quickie). Apply buff Loosened dan play event 112244.</summary>
        private bool TriggerBasicEvent(string[] args, TriggerActionContext context, out string error)
        {
            error = "";
            this.Monitor.Log("Basic service purchased!", LogLevel.Debug);
            this.ClearHeldItem();
            Game1.player.applyBuff("maisarah_Loosened");
            this.StartPreEventReaction("PreServiceBasic", "spacechase0.SpaceCore_PlayEvent 112244");
            return true;
        }

        /// <summary>Trigger premium service event (Intimate). Apply buff Wrecked dan play event 112244.</summary>
        private bool TriggerPremiumEvent(string[] args, TriggerActionContext context, out string error)
        {
            error = "";
            this.Monitor.Log("Premium service purchased!", LogLevel.Debug);
            this.ClearHeldItem();
            Game1.player.applyBuff("maisarah_Wrecked");
            this.StartPreEventReaction("PreServicePremium", "spacechase0.SpaceCore_PlayEvent 112244");
            return true;
        }

        /// <summary>
        /// Hapus item yang baru dibeli dari cursor player via reflection.
        /// Root cause: ShopMenu simpan item di field private "heldItem" (ISalable),
        /// item baru pindah ke inventory setelah player klik — bukan otomatis.
        /// Fix: null-kan heldItem langsung supaya item tidak muncul di inventory.
        /// </summary>
        private void ClearHeldItem()
        {
            if (Game1.activeClickableMenu is ShopMenu shopMenu)
            {
                var heldItemField = this.Helper.Reflection.GetField<ISalable>(shopMenu, "heldItem");
                heldItemField.SetValue(null);
                this.Monitor.Log("Cleared held item from shop menu.", LogLevel.Debug);
            }
        }

        /// <summary>
        /// Tutup shop menu, push pre-event dialogue ke NPC, lalu tunggu dialogue ditutup
        /// sebelum trigger event sesungguhnya. Ini agar ada "reaksi" Mai sebelum fade-to-black.
        /// </summary>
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
        // UPDATE TICKED — MAIN LOOP
        // =====================================================================

        private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
        {
            // -----------------------------------------------------------------
            // 0) Deteksi Mai pindah lokasi via schedule
            // Dipakai untuk trigger reloadSprite saat Mai transit antar lokasi
            // (misal: Custom_SaloonAttic -> Saloon -> Town di Minggu pagi)
            // -----------------------------------------------------------------
            NPC? maisarahForLocationCheck = Game1.getCharacterFromName("Maisarah");
            string? currentMaisarahLocation = maisarahForLocationCheck?.currentLocation?.Name;

            if (currentMaisarahLocation != this.lastKnownMaisarahLocation)
            {
                this.Monitor.Log(
                    $"[DIAG] Mai location changed: '{this.lastKnownMaisarahLocation ?? "null"}' -> " +
                    $"'{currentMaisarahLocation ?? "null"}' | " +
                    $"Game1.ticks={Game1.ticks} | " +
                    $"LastAppearanceId={maisarahForLocationCheck?.LastAppearanceId ?? "null"}",
                    LogLevel.Debug);

                this.lastKnownMaisarahLocation = currentMaisarahLocation;
                maisarahForLocationCheck?.reloadSprite(true);

                // Reset counter lama dulu biar second-chance lama tidak overlap
                this.pendingAppearanceRecheckTicks = -1;
                this.pendingAppearanceRecheckTicks = 30;
            }

            // -----------------------------------------------------------------
            // 0a) Second-chance reload setelah location change
            // Diberikan jeda 30 ticks agar Appearance system DDFC sempat
            // re-evaluate kondisi sebelum reloadSprite kedua dipanggil.
            // -----------------------------------------------------------------
            if (this.pendingAppearanceRecheckTicks > 0)
            {
                this.pendingAppearanceRecheckTicks--;
                if (this.pendingAppearanceRecheckTicks == 0)
                {
                    NPC? maiRecheck = Game1.getCharacterFromName("Maisarah");
                    maiRecheck?.reloadSprite(true);

                    this.Monitor.Log(
                        $"[DIAG] Second-chance reloadSprite fired | " +
                        $"LastAppearanceId={maiRecheck?.LastAppearanceId ?? "null"} | " +
                        $"Location={maiRecheck?.currentLocation?.Name ?? "null"}",
                        LogLevel.Debug);
                }
            }

            // -----------------------------------------------------------------
            // 0b) Deteksi event yang baru selesai
            // Filter ketat: hanya reload Mai jika event yang selesai terjadi
            // di lokasi yang sama dengan farmer. Ini mencegah random Town events
            // (toko buku, dll) dari memicu reload Mai yang tidak perlu dan
            // menyebabkan race condition dengan Appearance system.
            // -----------------------------------------------------------------
            bool isAnyEventRunningNow = Game1.CurrentEvent != null || Game1.eventUp;
            if (this.wasAnyEventRunningLastTick && !isAnyEventRunningNow)
            {
                NPC? mai = Game1.getCharacterFromName("Maisarah");
                bool maiWasInSameLocation = mai?.currentLocation?.Name == Game1.currentLocation?.Name;

                if (maiWasInSameLocation)
                {
                    mai?.reloadSprite(true);
                    this.pendingAppearanceRecheckTicks = 30;

                    this.Monitor.Log(
                        $"[DIAG] Event ended, Mai in same location — reloadSprite triggered | " +
                        $"Location={mai?.currentLocation?.Name ?? "null"}",
                        LogLevel.Debug);
                }
                else
                {
                    this.Monitor.Log(
                        $"[DIAG] Event ended but Mai NOT in same location as farmer — skipping reload | " +
                        $"Mai={mai?.currentLocation?.Name ?? "null"}, " +
                        $"Farmer={Game1.currentLocation?.Name ?? "null"}",
                        LogLevel.Debug);
                }
            }
            this.wasAnyEventRunningLastTick = isAnyEventRunningNow;

            // -----------------------------------------------------------------
            // 1) Delay buka shop (90 ticks setelah trigger action)
            // -----------------------------------------------------------------
            if (this.shopOpenDelay > 0)
            {
                this.shopOpenDelay--;
                if (this.shopOpenDelay == 0)
                {
                    Utility.TryOpenShopMenu("yudhasocii.MaisarahNPC_ServiceShop", "Maisarah");
                    this.shopOpenDelay = -1;
                }
            }

            // -----------------------------------------------------------------
            // 2) Tunggu pre-event dialogue ditutup player
            // Setelah player tutup dialogue, baru trigger actual event.
            // -----------------------------------------------------------------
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

            // -----------------------------------------------------------------
            // 2b) Deteksi event mulai (setelah di-queue)
            // -----------------------------------------------------------------
            if (this.waitingForEventToStart && (Game1.CurrentEvent != null || Game1.eventUp))
            {
                this.waitingForEventToStart = false;
                this.waitingForEventToFinish = true;
            }

            // -----------------------------------------------------------------
            // 3) Deteksi event selesai → trigger post-event emote delay
            // -----------------------------------------------------------------
            if (this.waitingForEventToFinish && Game1.CurrentEvent == null && !Game1.eventUp)
            {
                this.waitingForEventToFinish = false;
                this.postEventEmoteDelay = 40;
            }

            // Post-event: reload portrait dan doEmote heart setelah 40 ticks
            if (this.postEventEmoteDelay > 0)
            {
                this.postEventEmoteDelay--;
                if (this.postEventEmoteDelay == 0)
                {
                    NPC? maisarah = Game1.getCharacterFromName("Maisarah");
                    maisarah?.reloadSprite(true);

                    if (maisarah != null)
                    {
                        string portraitInfo = maisarah.Portrait == null
                            ? "NULL"
                            : $"{maisarah.Portrait.Width}x{maisarah.Portrait.Height} " +
                              $"(hash {maisarah.Portrait.GetHashCode()})";

                        this.Monitor.Log(
                            $"[DIAG] Post-event reloadSprite: Portrait={portraitInfo}, " +
                            $"LastAppearanceId={maisarah.LastAppearanceId ?? "null"}, " +
                            $"Location={maisarah.currentLocation?.Name ?? "null"}",
                            LogLevel.Debug);
                    }

                    // Heart emote sebagai lightweight post-service feedback
                    maisarah?.doEmote(20);
                }
            }

            // -----------------------------------------------------------------
            // 4) Proses pending events (delayed trigger actions)
            // -----------------------------------------------------------------
            for (int i = this.pendingEvents.Count - 1; i >= 0; i--)
            {
                var pending = this.pendingEvents[i];
                pending.TicksToWait--;

                if (pending.TicksToWait <= 0)
                {
                    if (!TriggerActionManager.TryRunAction(
                        pending.ActionString, out string error, out System.Exception? ex))
                    {
                        this.Monitor.Log(
                            $"Failed running delayed action '{pending.ActionString}': {error}",
                            LogLevel.Error);
                    }

                    this.pendingEvents.RemoveAt(i);
                }
            }
        }
    }
}
