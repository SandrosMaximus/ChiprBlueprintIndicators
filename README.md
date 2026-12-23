# CHIPR Blueprint Indicators

Version **1.0.0** displays permanent SpawnR recipe ownership in the Hub and normal Facility CHIPR apps. Each recipe on an inserted CHIP has its own marker.

| Marker | Meaning |
|---|---|
| Green `[OWNED]` | The active profile has uploaded the recipe or earned it as a level reward. |
| Yellow `[NEW]` | Both sources of permanent unlocks were available and neither contained the recipe. |
| Neutral `[?]` | The plugin could not verify ownership for this row. |

In the Hub, a level-unlocked recipe can display `[OWNED]` and still be offered for upload. The vanilla upload queue checks prior uploads only. During a normal upload, the indicator can update on the next visible refresh, which checks every half second. Reopen CHIPR if the upload panel covers the rows.

## Supported build

- RETUBED **0.2.14**, H3VR2 **v200596 / 20261210B**, Unity **6000.3.3f1** on Mono.
- BepInEx **5.4.23.6** and HarmonyX **2.9.0**.
- The plugin checks the installed module identities for `Footlong.dll`, `Footlong.Content.System.dll`, `Footlong.Content.Definitions.dll` and `Footlong.Save.dll`. It also checks the CHIPR coroutine's method and field signatures before activating.
- This installation reports a historical APK hash discrepancy despite the matching version number. The plugin targets the assembled DLLs on this installation. The setup was left as found. See the [Phase 1 feasibility report](../CHIPR-feasibility.md).

## Build, install and remove

Run `Build.ps1` from PowerShell. It defaults to `E:\Games\RETUBED` and accepts `-RetubedDir` for another local path. It uses RETUBED's bundled Roslyn compiler and runtime, reads dependencies in place, and writes `dist\ChiprBlueprintIndicators.dll`.

With the game closed, install the DLL through RETUBED's Mods tab. For manual installation place it at `recompdata\mods\BepInEx\plugins\ChiprBlueprintIndicators\ChiprBlueprintIndicators.dll`. Replace the existing file when upgrading so there is only one copy. Use the same GUID when upgrading to retain the plugin's settings. Distribute only the plugin DLL and any intended documentation.

To disable it, clear its checkbox on the Mods tab and restart the game. To uninstall, use the Mods tab or delete only the plugin's own folder while the game is closed. RETUBED can retain the plugin's settings for a later reinstall.

## Diagnostics and manual tests

Plugin settings are in `recompdata\mods\BepInEx\config\chipr.blueprint-indicators.cfg`. `LogRecipeRows` logs the mode, port, item index, recipe ID and both ownership signals. It defaults to on for the prototype. `CompactMarkers` switches from `[OWNED]` and `[NEW]` to `[+]` and `[!]`.

1. In the Hub, open CHIPR with a recipe that shows `[NEW]`. Upload it using the game controls and check that it becomes `[OWNED]` after the upload, reopening CHIPR if needed. The logs should change from `upload=no` to `upload=yes`.
2. Check a recipe earned by leveling that has never been uploaded. Expect `[OWNED]` with `upload=no` and `levelReward=yes`.
3. Use two CHIPs, check the markers against both lists, then switch CHIPs and reopen the app. Repeat in the Facility when convenient.
4. With CHIPR still selected, step away from the screen for several seconds and return. Check that the existing rows still show their markers. Switch apps and reopen CHIPR to check the normal rebuild path.
5. Confirm ordinary menus and the Hub upload panel work as usual. Disable the plugin and restart to verify that the stock labels return.

The 0.1.1 playtest confirmed level-only rewards, new recipes across multiple sockets, and Hub uploads of the PPC and Pipe Wrench changing to `[OWNED]` with `upload=yes`. The 0.1.2 playtest confirmed that CHIPR retained and rechecked its rows across five screen revisits. It also recorded MapR changing from `[NEW]` to `[OWNED]` on the same row after upload.

BepInEx writes to `recompdata\mods\BepInEx\LogOutput.log`. Unity logs are in `recompdata\logs\game\player_*.log`. The 0.1.0 Facility smoke test on this install confirmed `M3TrenchKnife` as `New` across three refreshes. The older logs already contained a RecyclR cancellation and a SpawnR `ItemItemSpawnerPage.UpdateItems` null reference. F45-Redux 4.3.1 also loads here and patches the adjacent SpawnR listing and item-detail methods. Its installed patch points include `ItemSpawnerItem.SetItem` and `ItemItemSpawnerPage.SetItemInternal`.

## How it works

- The patch observes the game's `ChipR.LoadContents` iterator in `Footlong.dll`. It uses the iterator's CHIP port, CHIP instance and item index to bind the latest `ChipRLabel` to the exact `ItemDef` just rendered. It inserts an inline TextMeshPro tag and validates the original row before editing it. The game still owns the coroutine and its upload controls.
- The plugin compares `ItemDef.RefId` to `VendOS.SaveData.UploadedItems` for the active profile. It reads the already loaded XP component and matches cumulative level rewards from the same VendO's SpawnR app. It verifies profile scope and uses the installed direct reward definitions when the game cache lags. It calls no save, loot generation or upload methods.
- Only the standard Hub and Facility resource modes are supported. Missing recipe identity or conflicting evidence can result in `[?]`. If a row cannot be safely matched, the plugin leaves it alone. The fallback that scans completed layouts is reserved for a future build whose iterator needs it.

## Updating to a new game build

Recheck the managed module IDs, iterator state and fields, newly appended row validation, Hub and Facility scene modes, profile scope and level reward schema. Update the compatibility guards only after that review. Build against the new local dependencies and repeat the upload, level reward, swap and uninstall checks. Use the bundled build instructions if the compiler path changes. [RETUBED modding guide](https://github.com/TimBuckrue/RETUBED/blob/main/docs/MODDING.md)
