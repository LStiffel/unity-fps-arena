# Audio credits

Every clip used by the game, with its source and license. Only free sources whose license allows
publishing the WebGL build (CC0, Asset Store EULA, or our own sounds). Add a line for every new clip.

## Folders

`Assets/Audio/<Category>/`: `Weapons`, `Enemies`, `Player`, `UI`, `Music`, `Ambience`.
The mixer is `Assets/Audio/Main.mixer`.

## Import settings

| Kind | Load Type | Notes |
| --- | --- | --- |
| Short SFX | Decompress On Load | decoded once, no CPU cost when played |
| Music / ambience loops | Streaming, Vorbis | Force To Mono for ambience; WebGL decodes every clip in the browser anyway, so keep loops short and mono |

## Clips

| Clip | Used for | Source | License |
| --- | --- | --- | --- |
| `Ambience/DesertWind.wav` | Arena wind loop | Original, synthesized by `Tools/Audio/generate_desert_wind.py` | CC0 (project original) |
| `UI/Hit.wav`, `UI/Headshot.wav`, `UI/Kill.wav` | Hitmarker sounds | Original, synthesized by `Assets/Editor/HitSoundGenerator.cs` | CC0 (project original) |
| `Weapons/RifleEmptyClick.wav` | Player rifle dry-fire click | Original, synthesized by `Tools/Audio/generate_weapon_sounds.py` | CC0 (project original) |
| `Weapons/RifleReload.wav` | Player rifle reload (2.0 s, timed to the AK74 `reloadTime`) | Original, synthesized by `Tools/Audio/generate_weapon_sounds.py` | CC0 (project original) |
| `SFX_Assault Single Shot` (not in the repo) | Player fire sound | Stylized Weapon Pack, Unity Asset Store | Standard Unity Asset Store EULA (use in builds allowed, the files can't be redistributed, so they are git-ignored) |
