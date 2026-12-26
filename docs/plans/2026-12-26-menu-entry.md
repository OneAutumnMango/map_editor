# Main Menu Entry Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers-optimized:subagent-driven-development (recommended) or superpowers-optimized:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The editor opens only from a new MAP EDITOR button on the main menu, and maps are played as their own entries in the Time Trial and Classic level select.

**Architecture:**
- Pure list helpers (unique names, paging) go in `MapEditor.Format/Editing` and are unit-tested.
- Unity code goes in a new `MapEditor/Menu` folder:
  - `CustomLevels` appends runtime `Level` entries to `LevelManager.levels`.
  - `LevelSelectPatches` turns a picked map entry into its stock host level plus `PendingMap`.
  - `EditorLauncher` drives the flow main menu → solo Time Trial → race → editor.
  - `MainMenuEntry` copies the game's Play button and game-mode panel.
- The ActiveMap config, the Set active button and the F7 toggle are removed.

**Tech Stack:** C#, netstandard2.1, BepInEx 6, HarmonyX, uGUI and TextMeshPro, Unity.Localization (the game's copy), xUnit.

**Spec:** `docs/specs/2026-12-26-menu-entry-design.md`

**Assumptions:**
- Assumes that `GameManager.SelectLevel(Level)` followed by `GameManager.StartGame()` from the lobby, in state `InMenu` with at least one player, starts a Time Trial race. This will NOT work if the lobby needs extra steps, such as a ready check; the launcher then times out with a toast.
- Assumes `MainMenu.HostLocalGame` (private static, no arguments) still exists. If it is renamed, `Launch` refuses with a reason.
- Assumes `gameModesPanel` holds `classicModeButton`, `timeTrialModeButton`, `tutorialModeButton`, `gameModeBackButton` and `gameModeDescriptionLabel` as descendants, so they can be found in the copy by relative path. If one is missing, the menu entry logs an error and is not added; the game is otherwise unaffected.

## Global Constraints

- Plugin version becomes `0.3.0`: Plugin.cs (`BepInPlugin` and log line), both csprojs, `thunderstore/manifest.json`, CHANGELOG, README.
- Never launch the game from an agent. The user tests in game.
- Game DLLs are referenced with `Private=false`.
- Every use of a game field, method or prefab is wrapped in try/catch and logs. A failure in the menu entry never breaks the stock main menu.
- Map format is unchanged.
- Labels are plain strings: `MAP EDITOR`, `NEW MAP`, `MORE…`, `BACK` (Back keeps the game's own label). There is no localization.
- Rows per page: 5 (not counting the More… row).
- Launcher timeouts: lobby 30 s, race 60 s, editor 15 s. The join hint shows after 4 s.
- Build: `dotnet build -c Release` from `map_editor/`, which deploys to the r2modman profile. Tests: `dotnet test tests/MapEditor.Format.Tests`.

## Review Focus

1. **Two maps with the same name, or a map named like a stock level** (for example `Snake`). Each must get a unique level select name, never a duplicate key in the game's best-time list. Tested in Task 1 (`UniqueName_*`).
2. **Exactly 5, 6, 0 or 1 rows.** Paging must show no More… row at 5 or fewer, and must wrap from the last page to the first. Tested in Task 1 (`Paging_*`).
3. **A map whose host level no longer exists.** It is skipped in the level select and the Map Editor screen with a warning, never a crash. Covered in Tasks 2 and 5 (manual checklist item).
4. **The user presses Back or Escape, or the launch fails, while the launcher is busy.** No half-started state: the launcher resets and a toast says why. Covered in Task 4 (manual checklist item).
5. **A save in the editor while a map entry is the PendingMap.** After the rescan, PendingMap must point at the fresh document with the same id, and the level select must show the new name. Covered in Task 3 (manual checklist item).

---

## File Structure

| File | Responsibility |
|---|---|
| `src/MapEditor.Format/Editing/MenuLists.cs` (new) | `UniqueName` and `Paging`: pure, tested |
| `tests/MapEditor.Format.Tests/Editing/MenuListsTests.cs` (new) | Tests for the above |
| `src/MapEditor/Menu/CustomLevels.cs` (draft exists) | Runtime map `Level`s, the stock list, host lookup |
| `src/MapEditor/Menu/LevelSelectPatches.cs` (draft exists) | LevelManager.Awake / LevelSelect.FocusUi sync, SelectLevel swap, MainMenu clear |
| `src/MapEditor/Menu/EditorLauncher.cs` (draft exists) | Launch stages and the InitLevel override prefix |
| `src/MapEditor/Menu/MainMenuEntry.cs` (new) | Main menu button, copied panel, rows, paging, Back/Escape, hierarchy log |
| `src/MapEditor/Plugin.cs` | Remove ActiveMap and EditorToggleKey; rescan re-points PendingMap and syncs levels; ticks the launcher |
| `src/MapEditor/Editor/EditorController.cs` | Remove the F7 toggle and the ActiveMap hooks; add `ExitToMainMenu()` |
| `src/MapEditor/Editor/MapFiles.cs` | Remove SetActive and IsActiveMap; new toasts; stock host check |
| `src/MapEditor/Editor/UI/MapPanel.cs` | Set active button → Exit button |
| `src/MapEditor/Editor/TestDrive.cs`, `Editor/UI/HintsRow.cs` | F7 text → F5 / Exit |
| `src/MapEditor/Discovery/MapRepository.cs`, `Network/MapSync.cs`, `Catalog/LevelHarvester.cs`, `Patches/InitLevelPatch.cs` | Use `CustomLevels.Stock()` |
| `src/MapEditor/MapEditor.csproj` | Unity.Localization reference (already added) |
| `thunderstore/README.md`, CHANGELOG, manifest, `docs/notes/menu-entry-checklist.md` (new) | Docs, version, checklist |

---

### Task 1: Unique names and paging helpers

**Files:**
- Create: `src/MapEditor.Format/Editing/MenuLists.cs`
- Test: `tests/MapEditor.Format.Tests/Editing/MenuListsTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces:
  - `public static class MenuLists` in `MapEditor.Format.Editing`.
  - `public static string UniqueName(string name, string fallback, ISet<string> taken)`: uses `name` trimmed (or `fallback` when `name` is null or whitespace). If that is taken (the set's own comparer decides), appends ` (2)`, ` (3)` and so on until it is free. Adds the result to `taken` and returns it.
  - `public static PageSlice Page(int count, int pageSize, int page)`, returning `public readonly struct PageSlice { public int Start { get; } public int Length { get; } public int Page { get; } public int PageCount { get; } public bool HasMore => PageCount > 1; }`.
    - `PageCount = max(1, ceil(count / pageSize))`.
    - `Page` is `page` wrapped into `[0, PageCount)`, with negative values wrapping from the end.
    - `Start = Page * pageSize` and `Length = min(pageSize, count - Start)`. When `count == 0`, `Length` is 0.

**Security flag:** none

**Does NOT cover:** sorting (callers sort first); a pageSize ≤ 0 throws `ArgumentOutOfRangeException`.

- [ ] **Step 1: Write failing tests** in `MenuListsTests` (xUnit):
  - `UniqueName_FreeName_ReturnsTrimmedAndAdds`: taken = {} (OrdinalIgnoreCase) → `UniqueName("  Loop  ", "id", taken)` is `"Loop"`, and taken contains "loop".
  - `UniqueName_ClashesWithStock_AppendsSuffix`: taken = {"Snake"} → `UniqueName("snake", "x", taken)` is `"snake (2)"`.
  - `UniqueName_RepeatedClash_CountsUp`: taken = {"A", "A (2)"} → `"A (3)"`.
  - `UniqueName_Blank_UsesFallback`: `UniqueName("   ", "my-id", new HashSet<string>())` is `"my-id"`, and `UniqueName(null, "my-id", …)` is the same.
  - `Paging_FiveRows_NoMore`: `Page(5, 5, 0)` → Start 0, Length 5, PageCount 1, HasMore false.
  - `Paging_SixRows_TwoPages`: `Page(6, 5, 1)` → Start 5, Length 1, PageCount 2, HasMore true.
  - `Paging_WrapsForwardAndBack`: `Page(6, 5, 2).Page` is 0 and `Page(6, 5, -1).Page` is 1.
  - `Paging_Empty`: `Page(0, 5, 3)` → Page 0, Length 0, PageCount 1.
  - `Paging_BadSize_Throws`: `Page(3, 0, 0)` throws `ArgumentOutOfRangeException`.
- [ ] **Step 2:** Run `dotnet test tests/MapEditor.Format.Tests --filter MenuListsTests`. Expected: build FAIL (`MenuLists` does not exist).
- [ ] **Step 3:** Implement `MenuLists` and `PageSlice` in `src/MapEditor.Format/Editing/MenuLists.cs` as specified in Interfaces.
- [ ] **Step 4:** Run the same command. Expected: PASS (9 tests). Then run `dotnet test tests/MapEditor.Format.Tests`. Expected: all pass.
- [ ] **Step 5:** Commit: `git add src/MapEditor.Format/Editing/MenuLists.cs tests/MapEditor.Format.Tests/Editing/MenuListsTests.cs && git commit -m "Menu: unique level names and paging helpers"`

### Task 2: Maps as level select entries

**Files:**
- Modify (draft exists, bring it in line with this task): `src/MapEditor/Menu/CustomLevels.cs`, `src/MapEditor/Menu/LevelSelectPatches.cs`
- Modify: `src/MapEditor/Discovery/MapRepository.cs`, `src/MapEditor/Network/MapSync.cs` (`HostExists`), `src/MapEditor/Catalog/LevelHarvester.cs` (the harvest loop over `lm.levels`), `src/MapEditor/Patches/InitLevelPatch.cs` (`LevelNameForScene`), `src/MapEditor/Editor/MapFiles.cs` (`HostExists`)
- Modify: `src/MapEditor/MapEditor.csproj` (keep the `Unity.Localization` reference already added)

**Interfaces:**
- Consumes: `MenuLists.UniqueName(string name, string fallback, ISet<string> taken)` (Task 1).
- Produces:
  - In `MapEditor.Menu.CustomLevels` (static):
    - `Level[] Stock()`: null when there is no LevelManager.
    - `bool IsCustom(Level)`.
    - `bool TryGetMap(Level, out MapEntry)`.
    - `Level StockHost(string host)`: matches the `Level.name` or the scene file name.
    - `void Sync(string why)`.
  - Harmony patches:
    - `LevelManagerAwakePatch`: postfix on `LevelManager.Awake`.
    - `LevelSelectFocusPatch`: prefix on `LevelSelect.FocusUi`.
    - `SelectLevelPatch`: prefix `(ref Level level)` on `GameManager.SelectLevel(Level)`.
    - `MainMenuClearMapPatch`: postfix on `MainMenu.Awake`.

**Security flag:** none

**Does NOT cover:**
- `received/` maps: they are not in `MapRepository`, so they are never entries.
- Changes to the list while the level select is shown.
- Clients in someone else's session: they get the stock list only.
- `SelectLevelPatch` sets or clears PendingMap only on the server. It does not clear it while `EditorLauncher.Busy` (Task 4 produces `Busy`; until then, compile against a `public static bool Busy` property in the draft `EditorLauncher.cs`, which already exists).

- [ ] **Step 1:** In `CustomLevels`, replace the private `UniqueName` with `MenuLists.UniqueName(entry.Doc.Name, entry.Doc.Id, names)`. The `names` set is seeded with the stock names (OrdinalIgnoreCase). Keep the rest of the draft: copy the host's fields, set the Level's own `name` field to the shown name and `Object.name` to `MapEditor_<id>`, destroy the previous entries on every Sync, and skip a missing host with a warning.
- [ ] **Step 2:** Replace every read of `LevelManager.instance.levels` in the files listed above with `CustomLevels.Stock()`, keeping their null and empty behaviour. Run `grep -rn "\.levels\b" src/MapEditor --include=*.cs`. Expected: only `CustomLevels.cs` touches `lm.levels`, plus LevelHarvester's null check on `lm.levels`.
- [ ] **Step 3:** Run `dotnet build -c Release`. Expected: 0 errors; it deploys to the profile.
- [ ] **Step 4:** Commit: `git add -A src/MapEditor && git commit -m "Menu: maps as level select entries"`

### Task 3: Remove ActiveMap, F7 and Set active; add Exit

**Files:**
- Modify: `src/MapEditor/Plugin.cs`, `src/MapEditor/Editor/EditorController.cs`, `src/MapEditor/Editor/MapFiles.cs`, `src/MapEditor/Editor/UI/MapPanel.cs`, `src/MapEditor/Editor/TestDrive.cs`, `src/MapEditor/Editor/UI/HintsRow.cs`

**Interfaces:**
- Consumes: `CustomLevels.Sync(string)` (Task 2); `EditorLauncher.Tick()` (Task 4, already present in the draft).
- Produces:
  - `EditorController.ExitToMainMenu()`: public void.
  - `EditorUiActions.Exit`: a `public static Action` field in `MapPanel.cs`, replacing `SetActive`.

**Security flag:** none

**Does NOT cover:** migrating old cfg files. A leftover `ActiveMap` or `ToggleKey` entry is ignored, because BepInEx keeps orphaned entries harmlessly.

- [ ] **Step 1: Plugin.**
  - Delete the `ActiveMap` and `EditorToggleKey` config entries, `OnActiveMapChanged` and `NormalizedActiveMap`. Keep `ListMapsKey`, `EditorTestDriveKey` and `DebugSnapLog`.
  - Change the `ListMapsKey` description to: `"Reloads this config file, rescans the map folders and logs every map found as: id | name | host | file."`
  - Replace `ApplyActiveMap` with `RefreshAfterRescan()`:
    - If `InitLevelPatch.PendingMap` is set and the repository still has its id, it becomes that entry's `Doc`; otherwise it becomes null.
    - Then call `MapSync.OnLocalMapChanged()`.
    - Then, if `LevelSelect.instance == null || !LevelSelect.instance.isActiveAndEnabled`, call `CustomLevels.Sync("rescan: " + why)`.
  - `LogMapList` drops the ActiveMap line.
  - `Update` calls `Menu.EditorLauncher.Tick()` after `MapSync.Update()`.
- [ ] **Step 2: EditorController.**
  - Remove the toggle-key branch from `Update`. Keep the F5 branch: in Editing it starts a test drive from the cursor; in TestDrive it calls `Drive.Stop()`.
  - Remove `OnActiveMapSetting` and its subscriptions.
  - In comments and log text, "the ActiveMap decides" becomes "the level select decides".
  - Add `public void ExitToMainMenu()`: if `Files.ConfirmLeave()` returns false, return. Otherwise call `Exit()`, then `GameManager.ReturnToMainMenuFromPauseMenu()` inside try/catch (toast and log on failure).
- [ ] **Step 3: MapFiles.**
  - Delete `SetActive` and `IsActiveMap`.
  - The constructor assigns `EditorUiActions.Exit = () => _ctrl.Defer("Exit", _ctrl.ExitToMainMenu)`.
  - `ConfirmLeave`'s toast becomes `"Unsaved changes: press Exit again within 4 s to discard them"`.
  - Save's success toast becomes `$"Saved '{doc.Name}' to {file}. Play it from the Time Trial or Classic level select"`.
- [ ] **Step 4: MapPanel.** The `Set active` button becomes `UiKit.Button(r2, "Exit", () => EditorUiActions.Run(EditorUiActions.Exit, "Exit"), 70)`. Remove `_setActive` and its `SetOn` refresh. `EditorUiActions` declares `New, Save, SaveAs, TestDrive, ClearTrail, Exit`.
- [ ] **Step 5: Messages.**
  - TestDrive's start toast says `press {EditorTestDriveKey} to return to the editor`.
  - The finished-run reason says `close the results (Close), then test drive again`.
  - HintsRow's exit hint becomes the fixed text `Exit button` instead of the toggle key.
- [ ] **Step 6:** Run `dotnet build -c Release`. Expected: 0 errors. Run `grep -rn "ActiveMap\|EditorToggleKey" src/MapEditor --include=*.cs`. Expected: no hits.
- [ ] **Step 7:** Commit: `git add -A src/MapEditor && git commit -m "Editor: Exit button; remove ActiveMap, F7 and Set active"`

### Task 4: Editor launcher

**Files:**
- Modify (draft exists, bring it in line with this task): `src/MapEditor/Menu/EditorLauncher.cs`

**Interfaces:**
- Consumes: `InitLevelPatch.SetEditorMap(MapDocument)`, `InitLevelPatch.IsHostLevel(string, LevelDefinition)`, `EditorController.TryEnter(out string)`, `MapFileRules.Snapshot(MapDocument)` (all existing).
- Produces:
  - In `MapEditor.Menu.EditorLauncher` (static):
    - `string Launch(MapEntry entry, Level host)`: null on success, otherwise the reason.
    - `bool Busy`.
    - `void Tick()`.
    - `internal MapDocument Doc` and `internal Level Host`.
  - The `LaunchInitLevelPatch` prefix on `LevelManager.InitLevel` with `[HarmonyPriority(Priority.First)]`.

**Security flag:** none

**Does NOT cover:**
- Online launch: it refuses when `NetworkManager.IsListening`.
- A lobby that needs more than one joined player.
- Cancelling from the lobby. Backing out to the main menu resets the launcher through the `MainMenu.instance` check in every stage after WaitLobby.

- [ ] **Step 1:** Check the draft against spec §2.
  - Stages WaitLobby, WaitRace and WaitEditor use the timeouts 30, 60 and 15 s, and the join hint shows after 4 s.
  - `Fail` logs `[Launcher]`, shows `"Couldn't open the map editor: {why}"` and resets.
  - `Launch` refuses when the catalog is not ready, a session is running, `HostLocalGame` is missing or a launch is busy.
  - `Launch` sets TimeTrial and clears PendingMap before invoking `HostLocalGame`.
- [ ] **Step 2:** Run `dotnet build -c Release`. Expected: 0 errors.
- [ ] **Step 3:** Commit: `git add src/MapEditor/Menu/EditorLauncher.cs && git commit -m "Menu: editor launcher (main menu to solo time trial to editor)"`

### Task 5: Main menu button and Map Editor panel

**Files:**
- Create: `src/MapEditor/Menu/MainMenuEntry.cs`

**Interfaces:**
- Consumes:
  - `EditorLauncher.Launch(MapEntry, Level)` (Task 4).
  - `CustomLevels.Stock()` and `CustomLevels.StockHost(string)` (Task 2).
  - `MenuLists.Page(int, int, int)` → `PageSlice` (Task 1).
  - `MapRepository.Instance.Maps` and `Toast.Show(string, float)` (existing).
- Produces:
  - `internal static class MainMenuEntry` with Harmony postfix `MainMenuAwakePatch` (on `MainMenu.Awake`).
  - Prefix `MainMenuCancelPatch` on the private `MainMenu.CancelInput(InputAction.CallbackContext)`. It returns false when it handled the input.

**Security flag:** none

**Does NOT cover:**
- Map deletion and renaming.
- Localization.
- A layout fix beyond the two strategies below; that is decided after the user's test, using the hierarchy log.

- [ ] **Step 1: Button.**
  - In the postfix (skip if `MainMenu.instance != __instance`), instantiate `playButton.gameObject` under the same parent and set its sibling index to Play's + 1. Name it `MapEditorButton`.
  - Before activating the copy:
    - Destroy every `LocalizeStringEvent` in its children.
    - Set `useLocalizationString = false` and `labelContent = null`.
    - Set `onSubmit = new UnityEvent()`.
    - Set the label `TMP_Text` (the `label` field, else the first child `TMP_Text`) to `MAP EDITOR`.
  - If Play's `navigation.mode` is Explicit, relink the chain: Play.down → ours, ours.up → Play, ours.down → Play's old down target, and that target's up → ours.
  - onSubmit calls `ShowPanel(Maps)`, and plays `PlayValidatePhase1Sfx` (private) through AccessTools.
- [ ] **Step 2: Panel.**
  - Instantiate `gameModesPanel` under its parent, inactive, named `MapEditorPanel`.
  - Find the copies of `classicModeButton`, `timeTrialModeButton`, `tutorialModeButton`, `tutorialModeHighlight`, `gameModeBackButton` and `gameModeDescriptionLabel` by their transform path relative to `gameModesPanel`. If the template or Back is missing, log an error, destroy the panel and do not add the button.
  - Destroy the time trial and tutorial copies and the highlight copy.
  - Strip localization from Back and the template, as in Step 1, keeping Back's text.
  - Keep the template inactive as the row prototype.
  - Record `rowOffset = timeTrial.anchoredPosition - classic.anchoredPosition`, read from the originals.
- [ ] **Step 3: Rows.**
  - `ShowPanel(View view, int page = 0)` hides `mainOptionPanel` and shows ours, then destroys the old rows.
  - It builds the rows:
    - Maps view: `NEW MAP`, then the maps ordered by name whose `StockHost` exists.
    - Hosts view: the stock levels by name.
  - It pages them with `MenuLists.Page(count, 5, page)`. For the Maps view, NEW MAP is pinned at the top of every page and is not counted.
  - If the slice `HasMore`, it adds `MORE…`, which calls `ShowPanel(view, page + 1)`.
  - Each row is a copy of the template:
    - If the template's parent has a `LayoutGroup`, it is the next sibling after the template.
    - Otherwise its `anchoredPosition` is the template's + `i * rowOffset`.
  - Each row gets a fresh `onSubmit`, and its `onEnter` sets the description text:
    - Map row: `"{doc.Name} — level {doc.Host}, {doc.Pieces.Count} pieces"`.
    - Host row: `"Build a new map on {level.name}"`.
    - NEW MAP: `"Start an empty map on a level of your choice"`.
  - Rows and Back are chained with explicit up/down navigation, and the first row is selected.
- [ ] **Step 4: Actions.**
  - A map row calls `EditorLauncher.Launch(entry, CustomLevels.StockHost(entry.Doc.Host))`.
  - NEW MAP calls `ShowPanel(Hosts)`.
  - A host row calls `EditorLauncher.Launch(null, level)`.
  - A non-null reason → `Toast.Show($"Can't open the map editor: {reason}", 5)`.
  - Back, and the cancel prefix when our panel is active:
    - Hosts → `ShowPanel(Maps)`.
    - Maps → hide ours, show `mainOptionPanel` and select our button.
    - Play `PlayCancelSfx` in both cases.
- [ ] **Step 5: Diagnostics.** On the first build per game run, log `[Menu]` lines for `playButton`'s parent and for `gameModesPanel`, recursively to depth 4. Each line has the path, active flag, component type names, `anchoredPosition`, `sizeDelta`, the `LayoutGroup` type if any, and for a `Selectable` its `navigation.mode`.
- [ ] **Step 6:** Wrap the postfix, `ShowPanel` and every handler in try/catch with `[Menu]` error logs. Run `dotnet build -c Release`. Expected: 0 errors.
- [ ] **Step 7:** Commit: `git add src/MapEditor/Menu/MainMenuEntry.cs && git commit -m "Menu: MAP EDITOR button and panel copied from the game's menus"`

### Task 6: Docs, version, checklist

**Files:**
- Modify: `thunderstore/README.md`, `thunderstore/manifest.json`, `thunderstore/CHANGELOG.md` (or wherever the CHANGELOG lives; find it with `git ls-files | grep -i changelog`), `src/MapEditor/Plugin.cs`, `src/MapEditor/MapEditor.csproj`, `src/MapEditor.Format/MapEditor.Format.csproj`
- Create: `docs/notes/menu-entry-checklist.md`

**Interfaces:**
- Consumes: everything above.
- Produces: nothing.

**Security flag:** none

- [ ] **Step 1:** Bump `0.2.0` to `0.3.0` everywhere listed under Global Constraints. CHANGELOG entry: `0.3.0: MAP EDITOR button on the main menu (the only way into the editor; F7 removed). Maps appear in the Time Trial and Classic level select (ActiveMap and Set active removed). Exit button in the editor.`
- [ ] **Step 2:** README:
  - Rewrite "Getting started" as: main menu → MAP EDITOR → NEW MAP → pick a level, or pick a map → the editor opens in a solo time trial.
  - Remove F7 from the controls tables and text, and Set active from Saving and loading.
  - Replace "Choosing a map" with: maps appear in the level select after the stock levels; pick one to race it.
  - "Playing online": the host picks the map in the level select.
  - Add the client highlight note to Limitations.
- [ ] **Step 3:** Write `docs/notes/menu-entry-checklist.md`. It contains the spec's in-game checklist as checkboxes, plus Review Focus items 3–5, and asks the user to send the `[Menu]` lines from `LogOutput.log` if the panel looks wrong.
- [ ] **Step 4:** Run `dotnet build -c Release && dotnet test tests/MapEditor.Format.Tests`. Expected: 0 errors, all tests pass. Then run `grep -rn "F7\|ActiveMap\|Set active" thunderstore/README.md`. Expected: no hits.
- [ ] **Step 5:** Commit: `git add -A && git commit -m "0.3.0: docs, version and in-game checklist for the menu entry"`
