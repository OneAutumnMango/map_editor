# Main menu entry and level select maps — design

Date: 2026-12-26. Status: approved.

## Scope

- A **MAP EDITOR** button on the main menu is the only way into the editor. The F7 toggle key is removed.
- Maps are played from the Time Trial or Classic level select, where each map is its own entry. The `ActiveMap`
  config entry and the editor's **Set active** button are removed. Test drive inside the editor stays.
- Non-goals: deleting or renaming maps from the menu; localized labels for the new UI; editing online; highlighting
  the host's map entry in an online client's level select.

## 1. Maps in the level select

`Menu/CustomLevels.cs`, `Menu/LevelSelectPatches.cs`.

- `CustomLevels.Sync(why)` sets `LevelManager.levels` to the stock levels followed by one runtime `Level` per map in
  `MapRepository` (user folder and plugin packages, not `received/`), ordered by name. Each runtime `Level` copies
  its host level's `sceneName`, preview and thumbnail images, `biomeSurface`, `previewMeshes` and
  `surfaceTileCount`; its `name` is the map name, made unique against stock names and other maps with a ` (2)`
  suffix; `difficulty` and `isReversible` come from the map. Maps whose host level does not exist are skipped with a
  warning.
- `Sync` runs after `LevelManager.Awake` and before `LevelSelect.FocusUi` (that is, before the list is built), never
  while the level select is shown. A client in someone else's session gets the stock list only.
- `CustomLevels.Stock()` returns the stock list. `MapRepository`, `MapFiles`, `MapSync`, `LevelHarvester` and
  `InitLevelPatch.LevelNameForScene` use it in place of `LevelManager.levels`.
- Prefix on `GameManager.SelectLevel(Level)`: a map entry is replaced by its stock host level, and on the server the
  map becomes `InitLevelPatch.PendingMap` followed by `MapSync.OnLocalMapChanged()`. A stock level clears
  `PendingMap` on the server, except while `EditorLauncher.Busy`. Clients only ever receive stock level names, so
  the existing map sync is unchanged.
- `MainMenu.Awake` clears `PendingMap`.
- After a rescan (F8 or an editor save), `Plugin` points `PendingMap` at the fresh document with the same id, or
  clears it if the id is gone. It calls `CustomLevels.Sync` unless the level select is shown.

## 2. Opening the editor

`Menu/EditorLauncher.cs`.

`Launch(entry or null, hostLevel)` returns null, or a reason it cannot start (catalog not ready, a session already
running, `MainMenu.HostLocalGame` missing). It then works through these stages, ticked every frame from
`Plugin.Update`:

1. Sets the game mode to Time Trial, clears `PendingMap` and invokes `MainMenu.HostLocalGame` through reflection.
2. **WaitLobby** (30 s): waits until `LobbyMenu.instance` exists, the state is `InMenu`, there is no transition and at
   least one player has joined. After 4 s with no player, a toast asks the user to press a button to join. It then
   calls `GameManager.SelectLevel(host)` and `GameManager.StartGame()`.
3. A Harmony prefix on `LevelManager.InitLevel`, with `Priority.First` so it runs before `InitLevelPatch`, calls
   `InitLevelPatch.SetEditorMap(doc)` while the launch is busy and the level being initialised is its host. For a
   new map `doc` is null, which builds the stock level.
4. **WaitRace** (60 s): waits for the `Racing` state.
5. **WaitEditor** (15 s): retries `EditorController.TryEnter` until it succeeds. `OpenSession` adopts the built map
   and finds its file by id, so Save overwrites that file.
6. A failure (timeout, session stopped, back at the main menu) logs a `[Launcher]` warning, shows a toast and
   resets the launcher.

## 3. Main menu UI (copies of the game's panels)

`Menu/MainMenuEntry.cs`, built in a `MainMenu.Awake` postfix.

- **Button:** a copy of `playButton` placed as its next sibling, labelled `MAP EDITOR`. It drops its
  `LocalizeStringEvent`s, sets `useLocalizationString = false` and `labelContent = null`, and gets a fresh
  `onSubmit`. If the main buttons use explicit navigation, the up/down links through Play are relinked to include
  it.
- **Panel:** a copy of `gameModesPanel`. Its `classicModeButton` copy is the row template and its
  `gameModeBackButton` copy is Back; the time trial and tutorial copies and the tutorial highlight are destroyed.
  The `gameModeDescriptionLabel` copy shows the hovered row's host level and piece count.
- **Rows:**
  - Maps view: **New map**, then each map.
  - Hosts view: each stock level.
  - Each view shows at most 5 rows per page, plus a **More…** row that cycles the pages when needed.
  - If the template's parent has a `LayoutGroup`, rows are laid out by it. Otherwise each row is placed at the
    template's position plus the offset between the original Classic and Time Trial buttons.
  - Rows and Back are chained with explicit up/down navigation.
- **Actions:**
  - A map row calls `Launch(entry, StockHost(entry.Doc.Host))`.
  - New map switches to the Hosts view, and a host row calls `Launch(null, host)`.
  - Back, or Escape (a prefix on `MainMenu.CancelInput`), goes from Hosts to Maps, and from Maps to the main menu.
  - A launch that is refused shows a toast.
- **Diagnostics:** the first time, the hierarchy of the copied panels is logged (names, components, anchored
  positions, layout groups, navigation mode), so a layout fix can be grounded in data.

## 4. Editor changes

- An **Exit** button in the top bar runs `MapFiles.ConfirmLeave` (with unsaved changes, press twice within 4 s),
  then `Exit()` and `GameManager.ReturnToMainMenuFromPauseMenu()`.
- The `EditorToggleKey` config entry and its F7 handling are removed. The test drive is left and re-entered with
  F5, and the toasts and hints row say F5 or Exit.
- `Set active`, `MapFiles.SetActive`, `IsActiveMap` and the `ActiveMap` config entry are removed. `ListMapsKey`
  (F8) stays: it reloads the config, rescans the map folders and logs the map list.
- README and version: 0.3.0.

## Failure modes

1. The game's menu layout is unknown, so the copied panel may come out misaligned. Mitigation: the hierarchy log
   and spacing taken from the original buttons. One round of testing and fixing in game is expected.
2. If the lobby needs a button press to join, the launch waits, and a toast says so.
3. An online client's level select does not highlight the host's map entry. This is accepted as a non-goal; the map
   is still synced and built.
4. A scene unload clears the editor's build override after the build. The editor adopts the built map anyway.

## Testing

- `dotnet build` and `dotnet test`: the Format tests are unchanged.
- In-game checklist for the user (docs/notes/menu-entry-checklist.md):
  - the button appears;
  - New map opens the editor on the chosen level;
  - an existing map opens with its pieces;
  - Save, then Exit, returns to the main menu;
  - the map appears in the Time Trial and Classic level select and builds when picked;
  - a stock level plays stock;
  - Escape and Back navigate the panel;
  - a controller can navigate it.
