# Animation Overrides

A Unity Mod Manager mod for **Warhammer 40,000 Rogue Trader**. Version 2.0.0 was built for game version 1.7.0.2260.

Choose animations separately for each character and campaign. Open **Ctrl+F10**, select **Animation Overrides**, then choose a character.

| Category | Available choices |
| --- | --- |
| Walk, run and standing idle | Default, Basic, Cassia |
| Occasional idles | Default, Basic, Cassia, Blade Dancer |
| Combat | Default, Basic, Blade Dancer |

Default leaves that category under game control. Basic explicitly selects standard human animations. Cassia does not need to be recruited.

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
