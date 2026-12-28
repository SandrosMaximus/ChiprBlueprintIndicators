# CHIPR Blueprint Indicators

This mod is for the H3VR2 PC port [RETUBED](https://github.com/TimBuckrue/RETUBED).

CHIPR Blueprint Indicators shows which SpawnR blueprint recipes you already own on CHIPs in Hub and Facility VendOs.

**Playtested on RETUBED 0.2.14 with H3VR2 v200596 (20261210B).** The plugin uses BepInEx 5.4.23.6 and HarmonyX 2.9.0. Starting with **1.0.1**, it checks the CHIPR methods, fields and item-row code it uses at startup. A game update can work if those checks still pass. If they fail, CHIPR keeps its stock labels and the plugin logs the reason in `LogOutput.log`. In-game verification of the updated row binding on RETUBED 0.3.4 with H3VR2 v200609 is pending.

## Download and install

1. Download `ChiprBlueprintIndicators.dll` from [GitHub Releases](https://github.com/SandrosMaximus/ChiprBlueprintIndicators/releases).
2. With the game closed, enable **Mods on** in RETUBED and install the DLL through the **Mods** tab. For manual installation, place the DLL in `recompdata\mods\BepInEx\plugins\ChiprBlueprintIndicators\` inside your RETUBED folder.
3. Launch the game and open CHIPR with a CHIP installed. When upgrading, replace the previous DLL so there is only one copy.

To disable the mod, clear its checkbox on the **Mods** tab and restart the game. To uninstall, use the **Mods** tab or remove the plugin's folder while the game is closed.

## Recipe markers

![A blueprint recipe changes from NEW to OWNED after a Hub upload](media/new-to-owned.gif)

| Marker | Meaning |
|---|---|
| Green `[OWNED]` | The active profile has uploaded the recipe or earned it as a level reward. |
| Yellow `[NEW]` | Your profile has neither uploaded the recipe nor earned it as a level reward. |
| Neutral `[?]` | The plugin could not verify ownership for this row. |

In the Hub, a level-unlocked recipe can show `[OWNED]` and still be offered for upload. The game's upload queue only checks prior uploads.

## Build from source

From the repository folder in PowerShell, pass the path to your RETUBED installation.

```powershell
.\Build.ps1 -RetubedDir 'C:\Games\RETUBED'
```

The script uses RETUBED's bundled compiler and writes `dist\ChiprBlueprintIndicators.dll`.

For local iterations, pass `-Revision 2` to write the DLL under `dist\local-r2\`. The plugin logs its full build label, such as `1.0.1-r2`. Build without `-Revision` to create the release DLL.

## Credits

This plugin was created with the help of GPT 6.3 Astra and GPT 6.2 sol.
