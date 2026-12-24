# Proof-of-concept findings

## Task 0: test profile (2026-12-24)
- r2modman profile: `C:\Users\david\AppData\Roaming\r2modmanPlus-local\SlipSkid\profiles\mapeditor-dev`
- Loader: **BepInEx 6.0.0-be.697 (Unity Mono)**. `BepInEx/core` contains `BepInEx.Unity.Mono.dll` and `BepInEx.Core.dll`.
  - Plugin base class: `BepInEx.Unity.Mono.BaseUnityPlugin`; `[BepInPlugin]` comes from `BepInEx.Core.dll` (namespace `BepInEx`).
- Unity runtime reported by preloader: 2022.3.62f2.
- r2modman installs doorstop `winhttp.dll` + `doorstop_config.ini` into the game folder and launches with the profile's preloader.
- Baseline log (vanilla, BepInEx only): 3 `NullReferenceException`s on quit from Steamworks shutdown (`SteamFriends.SetRichPresence`, `SteamTimeline.EndGamePhase`, `SteamRichPresenceManager`). These are the game's own and are NOT caused by our plugin. Baseline copy: `docs/notes/baseline-LogOutput.log`.
