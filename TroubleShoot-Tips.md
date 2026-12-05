# Stardew Valley Modding: NPC Schedule Warp to Desert Festival (`DesertFestival`)

A concise guide to routing a custom NPC from the Valley onto the passive **Desert Festival** map (`DesertFestival`) and back home cleanly—verified in-game with Stardew Valley 1.6+ and **Stardew Valley Expanded (SVE)**.

---

## 1. The Core 3-Step Setup

1. **Add ONLY the Bus Warps to `Maps/BusStop` (`NPCWarp`):**
   * Use `EditMap` on `Maps/BusStop` to add `22 8 DesertFestival 18 27` alongside `22 8 Desert 18 27`.
   * **Important (SVE & 1.6+ Compatibility):** Do **NOT** put `Town` or `Farm` exits inside `NPCWarp`. In 1.6+, town/farm transitions live in the map's `Warp` property—putting `Town` warps inside `NPCWarp` creates an early shortcut tile that traps other villagers (e.g., Harvey, Haley, Gunther) in an infinite bounce loop at the Town gate.
   * **No `Maps/DesertFestival` Edit Needed:** Vanilla `DesertFestival` already includes `18 26 BusStop 22 10` in its `NPCWarp` property, so the return trip works automatically.

2. **Use the Passive Festival Schedule Key (`DesertFestival_1`):**
   * Target `Characters/schedules/<NPCName>` using `DesertFestival_1` (Spring 15), `DesertFestival_2` (Spring 16), and/or `DesertFestival_3` (Spring 17).
   * Gate the schedule with `"When": { "HasFlag": "ccVault" }` so the NPC only boards the bus after the player unlocks the Desert bus (covers both Community Center Vault and Joja Vault).
   * Double-check that the midnight return coordinate matches the exact bed tile from the 6:10 AM wake-up entry.

3. **Override the Desert Festival Outfit (`Data/Characters` -> `Appearance`):**
   * `DesertFestival` uses the `Island` location context in 1.6+. If your NPC has a beach/island outfit (`Precedence: 0`), they will wear swimwear to the festival unless overridden.
   * Add a `DesertFestival` appearance entry with `"Precedence": -5` and `"Condition": "LOCATION_NAME Target DesertFestival"` pointing to their default portrait and sprite (always use `Target` instead of `Here` so the game checks the **NPC's** location rather than the player's).

---

## 2. Working Example (`Maisarah Night Butterfly`)

### A. `Schedule.json` (`Maps/BusStop` Warp + `DesertFestival_1` Schedule)

```json
{
  "Changes": [
    {
      "LogName": "Maisarah - Add BusStop to DesertFestival NPC Warp",
      "Action": "EditMap",
      "Target": "Maps/BusStop",
      "MapProperties": {
        "NPCWarp": "22 8 Desert 18 27 22 8 DesertFestival 18 27"
      }
    },
    {
      "LogName": "Maisarah Schedule - Desert Festival (Bus Repaired)",
      "Action": "EditData",
      "Target": "Characters/schedules/Maisarah",
      "When": {
        "HasFlag": "ccVault"
      },
      "Entries": {
        "DesertFestival_1": "610 Custom_SaloonAttic 2 23 2 maisarah_bedtime \"Strings\\schedules\\Maisarah:still_sleeping.000\"/700 BusStop 22 9 0/800 DesertFestival 44 17 2/2400 Custom_SaloonAttic 2 23 2 maisarah_bedtime"
      }
    }
  ]
}
```

### B. `Appearance.json` (Force Default Outfit at `DesertFestival`)

```json
{
  "Changes": [
    {
      "LogName": "Maisarah - Core & Festival Appearances",
      "Action": "EditData",
      "Target": "Data/Characters",
      "TargetField": [ "Maisarah", "Appearance" ],
      "Entries": {
        "Default": {
          "Id": "Default",
          "Portrait": "Portraits/Maisarah",
          "Sprite": "Characters/Maisarah",
          "Precedence": 20
        },
        "DesertFestival": {
          "Id": "DesertFestival",
          "Condition": "LOCATION_NAME Target DesertFestival",
          "Portrait": "Portraits/Maisarah",
          "Sprite": "Characters/Maisarah",
          "Precedence": -5
        }
      }
    }
  ]
}
```

---

## 3. Useful SMAPI Testing & Debug Tips

* **Don't skip past schedule trigger times:** Jumping straight to `debug time 840` skips the `700` and `800` ticks, leaving the NPC asleep in bed. Always jump **10 minutes before** the target entry (`debug time 650` -> `700`, `debug time 750` -> `800`, `debug time 2350` -> `2400`) and wait ~7 seconds for the clock to tick across it.
* **Fast-forward active walks:** Once a schedule tick fires and the NPC starts moving, run `hurry_all` (or `debug hurry <NPCName>`) to snap them along their path, and check coordinates with `debug where <NPCName>` or follow them with `debug wt <NPCName>`.
* **Resetting a daily schedule cleanly:** There is no single "reset schedule" command. Either reload the save, or run `debug world_setday 14` followed by `debug dayUpdate 1` to advance cleanly into Spring 15 morning.
* **Hot-reloading JSON edits:** After editing your `.json` files mid-session, run `patch reload <YourModUniqueID>` and `asset_invalidate Characters/schedules/<NPCName>` before reloading/advancing the day.
