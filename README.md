# Animation Overrides

A Unity Mod Manager mod for **Warhammer 40,000 Rogue Trader**. Version 2.6.1 was built for game version 1.7.0.2260.

Choose animations separately for each character and campaign. Open **Ctrl+F10**, select **Animation Overrides**, then choose a character.

| Category | Available choices |
| --- | --- |
| Walk | Aeldari, Argenta, Cassia, Corrupted Human, Human, Pasqal, Space Marine |
| Run | Walk choices plus Mutant Human |
| Standing idle | Aeldari, Argenta, Cassia, Corrupted Human, Human (female), Human (male), Mutant Human (female), Mutant Human (male), Pasqal, Space Marine |
| Run speed | Fixed |
| Timed Idles | Aeldari, Argenta, Blade Dancer (female), Cassia, Human, Mutant Human (female), Mutant Human (male), Space Marine, Stella |
| Combat | Aeldari, Blade Dancer (female), Blade Dancer (male), Harlequin, Human (female), Human (male), Pasqal (reload), Space Marine |

Aeldari, Harlequin and Space Marine combat automatically switch to Human while either hand uses a
one-handed or two-handed hammer animation style. Switching away restores
Aeldari combat. Your selected style stays saved.

Harlequin attacks fall back to Aeldari, then Human when the requested
attack is missing. Hammer loadouts still use the full Human combat set.

Blade Dancer, Aeldari, Harlequin and Space Marine combat use standard human attack animations for
Zealous Throw and Shattering, including their dual-wield variants.

Run speed is saved per character. With no speed override, it follows the selected run, including
the native run when no run override is selected. Fixed sets steady noncombat
running to 7 m/s. Walking, sprinting, combat, starts and stops are unchanged.
The animation plays at its original rate, so foot sliding is possible.

Choose Add on a category to see its available overrides. Choose Remove to restore the game default. Human explicitly selects standard human animations. Aeldari uses the shared Yrliet and Marazhai set. No source companion needs to be recruited. Poses can vary with character proportions.

## Install

Install the built ZIP with ModFinder RT. The internal ID remains `CassiaWalkDirect` so this updates earlier versions in place. See [the player guide](Readme.txt) for manual installation and compatibility details.

## Build from source

On Windows, install the .NET SDK and have a local copy of Rogue Trader with Unity Mod Manager available. The build was checked with SDK 9.0.321. From the repository directory, run the following in PowerShell.

```powershell
.\build.ps1 -GameDir 'D:\SteamLibrary\steamapps\common\Warhammer 40,000 Rogue Trader' -Test
```

Replace the example path with the folder containing WH40KRT.exe. Use `-ModManagerDir` if UnityModManager.dll is outside the standard Rogue Trader user data folder.

The script compiles [Main.cs](Main.cs) against local game assemblies and writes a ModFinder ZIP under `build/`. Only the mod DLL, Info.json and player guide go into the ZIP. GitHub's automatic source archive contains the source project.

The optional `-Test` flag checks settings migration, profile isolation, option encoding and Harmony patch installation in a separate process. Check animation playback and transitions in game after game updates.

The repository excludes game assemblies, animation assets and player settings.
