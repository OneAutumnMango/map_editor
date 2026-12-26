# Map Editor Screen, Track Previews and Scenery Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers-optimized:subagent-driven-development (recommended) or superpowers-optimized:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace the per-map main menu rows with New Map / Edit Map (a scrollable level-select-style screen with 3D track previews), give custom maps their own previews in the game's level select, open new maps on empty scenery, and let the editor change scenery.

**Architecture:**
- Format helpers (`MapFileRules`) cover the document changes: a new empty document, and a scenery swap.
- The editor's build override gains an "incomplete" build: the host is hidden and a missing finish is allowed, so a new map shows only scenery.
- The launcher takes a document, file and dirty flag instead of a `MapEntry`, and gains `Relaunch` for scenery changes.
- `MapPreview` merges piece meshes into `Level.LevelPreviewMesh[]`, used by both `CustomLevels` and the new `EditMapScreen`.

**Tech Stack:** C# netstandard2.1, BepInEx 6 / HarmonyX, Unity (URP, UGUI, TextMeshPro, Unity.InputSystem), xUnit for `MapEditor.Format`.

**Spec:** `docs/specs/2026-12-26-map-editor-screen-design.md`

**Assumptions:**
- `Graphics.RenderMesh` with `RenderParams.camera` limits drawing to that camera (URP 2022+), as the game's `LevelSelect.Update` uses. This will NOT isolate the preview if the game's Unity version ignores `RenderParams.camera`. The camera's culling layer is the fallback.
- Piece prototypes (`PieceTemplate.Prototype`) stay loaded after the harvest, at the main menu. Previews will NOT build if the catalog has unloaded them; `MapPreview` then returns null and the host preview stays.
- `MainMenu.HostLocalGame` works again after a return to the main menu in the same game run. 0.3.0 testing confirmed repeated launches.

## Global Constraints

- Labels are title case: `Map Editor`, `New Map`, `Edit Map`. Back uses the game's localized Back label.
- The default scenery for New Map is `Snake`, else the first stock level.
- The preview vertex cap is 200,000 per map: over the cap, `MapPreview` returns null and the host preview stays.
- The preview turns at 15°/s and is fitted so the turning footprint (ground-plane diagonal) sits inside the view with a 10% margin.
- Never launch the game from an agent. The user tests in game with `docs/notes/menu-entry-checklist.md`.
- Every Harmony patch body and Unity callback is wrapped in try/catch with a `Plugin.Log` error, matching the existing `Menu/` files.
- Build: `dotnet build -c Release` (0 errors, 0 warnings) from `map_editor/`. Tests: `dotnet test tests/MapEditor.Format.Tests` (all pass).
- Commit trailer: `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

1. **Relaunch at the wrong moment.** If Scenery is changed during test drive, or while the launcher is busy, it must be refused with a toast and nothing must change.
2. **An incomplete build leaking into races.** A map without a finish picked in the level select must still be refused by validation and play stock. Only the editor override may build incomplete documents.
3. **A preview mesh with missing pieces.** Pieces whose id the catalog lacks are skipped. A map whose pieces are all missing gets a null preview, and the host preview is used.
4. **Leaving the Edit Map screen.** Every exit (Back, Escape, launching a map, scene unload) destroys the preview camera and RenderTexture. Reopening shows the list again, not a stale one.
5. **Scrolling with many maps (20+).** Keyboard and gamepad navigation keep the selected row inside the viewport. The mouse wheel scrolls, and the last row is reachable.

---

## File Structure

| File | Responsibility |
|---|---|
| `src/MapEditor.Format/Editing/MapFileRules.cs` (modify) | `NewEmpty`, `WithHost` document helpers |
| `src/MapEditor.Format/Editing/EditSession.cs` (modify) | `MarkDirty()` |
| `src/MapEditor/Building/HostLevelAdapter.cs`, `Building/MapBuilder.cs`, `Patches/InitLevelPatch.cs` (modify) | Incomplete builds for the editor override |
| `src/MapEditor/Menu/EditorLauncher.cs` (modify) | Document-based `Launch`, `Relaunch`, carry file and dirty flag |
| `src/MapEditor/Editor/EditorController.cs`, `Editor/MapFiles.cs`, `Editor/UI/MapPanel.cs` (modify) | Start marker for an empty build, the in-editor New button builds empty, Scenery dropdown |
| `src/MapEditor/Menu/MapPreview.cs` (create) | Merged preview meshes plus cache |
| `src/MapEditor/Menu/CustomLevels.cs` (modify) | Custom `Level.previewMeshes` from `MapPreview` |
| `src/MapEditor/Menu/MainMenuEntry.cs` (modify) | Title case, two rows, route Back and Escape to `EditMapScreen` |
| `src/MapEditor/Menu/EditMapScreen.cs` (create) | Scrollable map list plus preview camera |
| `docs/notes/menu-entry-checklist.md`, `thunderstore/CHANGELOG.md`, `thunderstore/README.md` (modify) | Docs |

---

### Task 1: Document helpers (`NewEmpty`, `WithHost`, `MarkDirty`)

**Files:**
- Modify: `src/MapEditor.Format/Editing/MapFileRules.cs`, `src/MapEditor.Format/Editing/EditSession.cs`
- Test: `tests/MapEditor.Format.Tests/Editing/MapFileRulesSceneryTests.cs` (create), and add to the existing EditSession tests file in `tests/MapEditor.Format.Tests/Editing/`

**Interfaces:**
- Consumes: nothing
- Produces:
  - `public static MapDocument MapFileRules.NewEmpty(string host, string gameBuild)`: Id `"untitled"`, Name `"Untitled"`, Author `""`, Version `"1.0.0"`, Difficulty 1, Host = host, GameBuild = gameBuild, `Markers = new Markers()` (Start and Finish null), empty Pieces.
  - `public static MapDocument MapFileRules.WithHost(MapDocument doc, string host)`: a deep copy (`Snapshot`) with only `Host` replaced. It throws `ArgumentNullException` for a null doc and `ArgumentException` for a blank host.
  - `public void EditSession.MarkDirty()`: sets `Dirty = true` and fires no `Changed` event.

**Security flag:** `none`

- [x] **Step 1: Write failing tests**

```csharp
[Fact] public void NewEmpty_HasHostNoMarkersNoPieces() {
    var d = MapFileRules.NewEmpty("Snake", "b1");
    Assert.Equal("untitled", d.Id); Assert.Equal("Untitled", d.Name); Assert.Equal("Snake", d.Host);
    Assert.Equal("b1", d.GameBuild); Assert.NotNull(d.Markers); Assert.Null(d.Markers.Start); Assert.Null(d.Markers.Finish);
    Assert.Empty(d.Pieces); Assert.Equal(1, d.Difficulty); Assert.Equal("1.0.0", d.Version); }
[Fact] public void WithHost_ChangesOnlyHost_AndCopies() {
    // doc with Id "m", Host "Snake", one piece, Start marker pos {1,2,3}
    var c = MapFileRules.WithHost(doc, "Taiga");
    Assert.Equal("Taiga", c.Host); Assert.Equal("Snake", doc.Host); Assert.Equal("m", c.Id);
    Assert.Single(c.Pieces); Assert.NotSame(doc.Pieces[0], c.Pieces[0]);
    Assert.Equal(new[]{1f,2f,3f}, c.Markers.Start.Pos); }
[Fact] public void WithHost_RejectsNullDocAndBlankHost() {
    Assert.Throws<ArgumentNullException>(() => MapFileRules.WithHost(null, "Snake"));
    Assert.Throws<ArgumentException>(() => MapFileRules.WithHost(doc, " ")); }
[Fact] public void MarkDirty_SetsDirty_NoChangedEvent() {
    var s = new EditSession(doc); int fired = 0; s.Changed += _ => fired++;
    s.MarkDirty(); Assert.True(s.Dirty); Assert.Equal(0, fired); }
```

- [x] **Step 2: Run the tests to verify they fail**
Run: `dotnet test tests/MapEditor.Format.Tests --filter "MapFileRulesScenery|MarkDirty"`. Expected: FAIL (build error: `NewEmpty`, `WithHost`, `MarkDirty` are not defined).

- [x] **Step 3: Implement the three members.** `WithHost` uses `Snapshot(doc)`, then sets `Host`.

- [x] **Step 4: Run all Format tests.** Run: `dotnet test tests/MapEditor.Format.Tests`. Expected: PASS (324 + 4).

- [x] **Step 5: Commit**: `git commit -m "Format: NewEmpty, WithHost, EditSession.MarkDirty"`

---

### Task 2: Incomplete builds for the editor override

**Files:**
- Modify: `src/MapEditor/Building/HostLevelAdapter.cs` (`ApplyMarkers`), `src/MapEditor/Building/MapBuilder.cs` (`Build`), `src/MapEditor/Patches/InitLevelPatch.cs` (`BuildForLevel`)

**Interfaces:**
- Consumes: nothing
- Produces:
  - `HostLevelAdapter.ApplyMarkers(Markers m, float deathDepth, bool allowIncomplete = false)`. With `allowIncomplete`:
    - a null `m.Start` leaves the host's start, spawns and time-trial spawn where they are;
    - a null `m.Finish` leaves the host finish where it is, but inactive;
    - checkpoints and podium apply when present.
    Without the flag the behaviour is unchanged (it throws as today).
  - `MapBuilder.Build(MapDocument doc, LevelDefinition def, IPieceCatalog catalog, bool beforeInit, bool allowIncomplete = false)` passes the flag to `ApplyMarkers`. A document with 0 pieces still hides the host tiles and collision.
  - In `InitLevelPatch.BuildForLevel`, `allowIncomplete` is true only when `doc` came from `EditorMap` (the editor override branch with no remote clients). Builds from `PendingMap` and client builds pass false.

**Security flag:** `none`

**Does NOT cover:** level select picks of maps without a finish. Those are already refused by `MapValidator` during the scan (they never become `CustomLevels`). This task must not change that.

- [x] **Step 1: Read** `HostLevelAdapter.ApplyMarkers` in full, and the host-finish capture fields it uses, to find the finish object to deactivate when the finish is null. Note the field name in the commit message.
- [x] **Step 2: Implement the flag** across the three files as specified. Log `Markers applied (incomplete: start <kept|set>, finish <hidden|set>)` when the flag is in use.
- [x] **Step 3: Build.** Run `dotnet build -c Release` from `map_editor/`. Expected: 0 errors, 0 warnings.
- [x] **Step 4: Run the tests.** Run `dotnet test tests/MapEditor.Format.Tests`. Expected: PASS.
- [x] **Step 5: Commit**: `git commit -m "Build: incomplete editor builds (host hidden, missing start/finish allowed)"`

---

### Task 3: The editor opens and creates empty maps on hidden scenery

**Files:**
- Modify: `src/MapEditor/Editor/EditorController.cs` (`OpenSession`, `NewDoc`, `ReplaceSession`), `src/MapEditor/Editor/MapFiles.cs` (`New`)

**Interfaces:**
- Consumes:
  - `MapFileRules.NewEmpty(string host, string gameBuild)` (Task 1);
  - `InitLevelPatch.SetEditorMap(MapDocument)` with incomplete documents (Task 2).
- Produces:
  - `EditorController.OpenSession`: when the adopted built document has `Markers.Start == null`, the editor's copy gets a Start at the car's pose, as `NewDoc` computes it. The session is not marked dirty for this.
  - `MapFiles.New()` builds the new document with `ReplaceSession(doc, null, build: true)`, so the host track disappears. The toast becomes `"New map: empty scenery, the start marker is at the car"`.

**Security flag:** `none`

**Does NOT cover:** changing scenery (Task 4).

- [x] **Step 1: Implement.** `NewDoc(player)` builds on `MapFileRules.NewEmpty(InitLevelPatch.HostNameFor(LiveScene.LevelDef()), Application.buildGUID)` and then sets Start from the car. Add a private `EnsureStart(MapDocument doc, PlayerData player)` used by `NewDoc` and `OpenSession`.
- [x] **Step 2: Build.** Expected: 0 errors, 0 warnings.
- [x] **Step 3: Commit**: `git commit -m "Editor: new maps show empty scenery; start marker from the car when missing"`

---

### Task 4: Launcher takes a document; Relaunch; Scenery dropdown

**Files:**
- Modify: `src/MapEditor/Menu/EditorLauncher.cs`, `src/MapEditor/Editor/EditorController.cs` (`ExitToMainMenu`), `src/MapEditor/Editor/MapFiles.cs` (`EditorUiActions`), `src/MapEditor/Editor/UI/MapPanel.cs`

**Interfaces:**
- Consumes:
  - `MapFileRules.NewEmpty`, `MapFileRules.WithHost`, `EditSession.MarkDirty` (Task 1);
  - incomplete builds (Task 2);
  - `EnsureStart` behaviour (Task 3).
- Produces:
  - `public static string EditorLauncher.Launch(MapDocument doc, string file, bool dirty, Level host)`. A null `doc` means `MapFileRules.NewEmpty(CustomLevels.StockHost`-name of `host`, `Application.buildGUID)`. The existing checks and return reasons are unchanged. It stores `_file` and `_dirty`.
  - `public static string EditorLauncher.Launch(MapEntry entry, Level host)` stays, as `Launch(entry?.Doc, entry?.FilePath, false, host)`.
  - On `Done()`, the launcher sets `EditorController.Instance.SessionFile = _file` and, when `_dirty`, calls `Session.MarkDirty()`.
  - `public static string EditorLauncher.Relaunch(MapDocument doc, string file, bool dirty, Level host)`:
    - It refuses with a reason when `Busy`, when `host` is null, or when `EditorController.Instance.Mode != EditorMode.Editing` (test drive included).
    - Otherwise it stores a pending launch and calls `EditorController.Instance.ExitToMainMenu(skipConfirm: true)`.
    - In the `Idle` stage, `Tick` starts the pending launch once `MainMenu.instance` exists and `!NetworkManager.Singleton.IsListening`.
    - If 30 s pass first, or `Launch` returns a reason, it toasts `"Couldn't change the scenery: {reason}. Your changes were not saved"`.
  - `public void EditorController.ExitToMainMenu(bool skipConfirm = false)`.
  - `public static Action<Level> EditorUiActions.ChangeScenery`, wired in `MapFiles` to `Defer("Scenery", ...)`:
    - It does nothing when `level` is the current host (`InitLevelPatch.IsHostLevel`).
    - Otherwise it calls `EditorLauncher.Relaunch(MapFileRules.WithHost(Session.Doc, CustomLevels.StockHost`-name, `SessionFile, true, level)`.
    - A refusal reason is shown as `"Can't change the scenery: {reason}"`.
  - `MapPanel` gets a `Scenery` dropdown (`UiKit.Dropdown`) in the same row as Load, listing `CustomLevels.Stock()` names. It shows the current host, refreshed whenever the panel refreshes, and calls `EditorUiActions.ChangeScenery`.

**Security flag:** `none`

**Does NOT cover:** loading maps of other scenery from the Load menu (non-goal).

- [x] **Step 1: Implement** the launcher changes, then `ExitToMainMenu(skipConfirm)`, then the action, then the dropdown.
- [x] **Step 2: Build.** Expected: 0 errors, 0 warnings.
- [x] **Step 3: Run the tests.** Expected: PASS.
- [x] **Step 4: Commit**: `git commit -m "Editor: Scenery dropdown relaunches on another level, keeping file and unsaved state"`

---

### Task 5: `MapPreview` and level select previews

**Files:**
- Create: `src/MapEditor/Menu/MapPreview.cs`
- Modify: `src/MapEditor/Menu/CustomLevels.cs` (where `level.previewMeshes = host.previewMeshes`), and `src/MapEditor/Plugin.cs` (`MapPreview.Clear()` before `CustomLevels.Sync` in `RefreshAfterRescan`)

**Interfaces:**
- Consumes: `PieceCatalog.Instance.TryGet(string pieceId, out PieceTemplate t)` (existing), `PieceTemplate.Prototype`.
- Produces:
  - `public static Level.LevelPreviewMesh[] MapPreview.Build(MapDocument doc)` (null: no preview). It returns one `LevelPreviewMesh` per distinct material set:
    - **Inputs:** each placed piece's prototype `MeshFilter.sharedMesh` with its `MeshRenderer.sharedMaterials`, transformed by the piece pose (position, rotation, scale from the document, exactly as `MapBuilder` places it) times the filter's local transform under the prototype root.
    - **Merge:** with `CombineInstance`. Each submesh is grouped under its material, and each material becomes one submesh of the output mesh.
    - **Renderer and mesh:** `renderer` is a `MeshRenderer` on one hidden, inactive `DontDestroyOnLoad` GameObject per preview, with `sharedMaterials` in submesh order. The mesh's `indexFormat` is `UInt32` and it is centred by subtracting its bounds centre from the vertices.
    - **Null results:** it returns null when the doc has no pieces, every piece is missing, the total vertex count exceeds 200,000, or the bounds size is zero.
  - `public static Level.LevelPreviewMesh[] MapPreview.Get(MapEntry e)`: cached by `e.Doc.Id` + `File.GetLastWriteTimeUtc(e.FilePath)`.
  - `public static void MapPreview.Clear()`: destroys the cached meshes and renderer objects.
  - In `CustomLevels`: `level.previewMeshes = MapPreview.Get(entry) ?? host.previewMeshes`.

**Security flag:** `none`

**Does NOT cover:** `previewImage` thumbnails (non-goal).

- [x] **Step 1: Read** `MapBuilder`'s piece placement (how a `PieceRef` pose becomes a world transform) and reuse the same maths. Do not invent a second transform convention.
- [x] **Step 2: Implement** `MapPreview`, the `CustomLevels` change and the `Plugin` change. Log `[Preview] '<id>': N meshes, V vertices, M missing pieces` once per build.
- [x] **Step 3: Build.** Expected: 0 errors, 0 warnings.
- [x] **Step 4: Commit**: `git commit -m "Menu: track previews for custom maps in the level select"`

---

### Task 6: Main menu panel: title case, New Map and Edit Map

**Files:**
- Modify: `src/MapEditor/Menu/MainMenuEntry.cs`

**Interfaces:**
- Consumes:
  - `EditorLauncher.Launch(MapDocument doc, string file, bool dirty, Level host)` (Task 4);
  - `EditMapScreen.Open()`, `EditMapScreen.Close()`, `EditMapScreen.IsOpen` (Task 7). This task adds a stub `EditMapScreen` class with those three members (an empty `Open` that logs), and Task 7 fills it in.
- Produces:
  - The MAP EDITOR button label `Map Editor`.
  - The panel rows `New Map` (description `"Start an empty map: choose its scenery in the editor"`) and `Edit Map` (description `"Open one of your maps"`, or `"No maps yet"` with no maps).
  - New Map calls `Launch(null, null, false, DefaultScenery())`. `DefaultScenery()` is `CustomLevels.StockHost("Snake") ?? CustomLevels.Stock()?.FirstOrDefault()`.
  - Edit Map calls `EditMapScreen.Open()` and hides the panel.
  - Removed: the Maps and Hosts views, `MoreRow`, paging, and `View.Hosts`. `GoBack()` returns true (handled) and closes `EditMapScreen` when it is open, closes the panel when it is open, and otherwise returns false.

**Security flag:** `none`

- [x] **Step 1: Implement**, keeping the existing panel copy, spacer and badge stripping, localized Back, side-button handling and the `Busy` guards.
- [x] **Step 2: Build.** Expected: 0 errors, 0 warnings.
- [x] **Step 3: Commit**: `git commit -m "Menu: Map Editor panel with New Map and Edit Map"`

---

### Task 7: The Edit Map screen

**Files:**
- Modify: `src/MapEditor/Menu/EditMapScreen.cs` (the stub from Task 6)

**Interfaces:**
- Consumes:
  - `MapPreview.Get(MapEntry)` (Task 5);
  - `EditorLauncher.Launch(MapEntry, Level)` (Task 4);
  - `MapRepository.Instance.Maps`;
  - `CustomLevels.StockHost(string)`;
  - the main menu's `gameModesPanel` row template and description holder (`MainMenu` fields used by `MainMenuEntry`).
- Produces: `public static void Open()`, `public static void Close()`, `public static bool IsOpen`.
  - **Built on Open:**
    - a full-screen container under the main menu canvas;
    - on the right (about 40% width), a vertical `ScrollRect` with a `VerticalLayoutGroup` content of rows copied from `MainMenu.classicModeButton`, with localization and the `PlayerCount` badge stripped as in `MainMenuEntry`;
    - top-left, a title (map name) and a subtitle (`"{n} pieces · scenery {Host}"`);
    - in the centre-left, a `RawImage` showing a `RenderTexture` (1024×1024, depth 24).
  - **Rows:** maps with a stock host, ordered by name (OrdinalIgnoreCase). Explicit up/down navigation without wrapping.
  - **Selection:** on select (`onEnter`), the title and subtitle update, the current preview is set from `MapPreview.Get`, and the selected row is scrolled into view by setting `verticalNormalizedPosition` from the row's index. On submit: `EditorLauncher.Launch(entry, host)`; the screen closes on success, and a toast shows `"Can't open the map editor: {reason}"` otherwise.
  - **Empty state:** one non-interactive label `"No maps yet: choose New Map"`.
  - **Preview camera:**
    - A `Camera` on a new GameObject: `targetTexture` = the RenderTexture, clear flags solid colour (transparent black), orthographic off, field of view 30, positioned at (0, 0.6, -2.2) looking at the origin, culling mask on layer 31.
    - A `MonoBehaviour` on it calls `Graphics.RenderMesh(new RenderParams(mat) { camera = cam, layer = 31 }, mesh, submesh, Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(0, Time.time * 15f % 360f, 0), Vector3.one * scale))` for each preview mesh and submesh in `Update`. Here `scale = 1 / ground-plane diagonal`, and the camera distance fits the turning bounding sphere with a 10% margin (changed in fix round 1).
    - With no preview it shows the text `"No preview"`.
  - **Close** (also called by `MainMenuEntry.GoBack`, on a successful launch and on `SceneManager.activeSceneChanged`) destroys the container, camera and RenderTexture, and shows the panel again unless a launch started.

**Security flag:** `none`

**Does NOT cover:** gamepad scroll acceleration. Navigation is one row per press.

- [x] **Step 1: Implement.** Reuse `MainMenuEntry`'s strip helpers by making them `internal static` there; don't duplicate them.
- [x] **Step 2: Build.** Expected: 0 errors, 0 warnings.
- [x] **Step 3: Commit**: `git commit -m "Menu: Edit Map screen with a scrollable list and rotating track preview"`

---

### Task 8: Docs and checklist

**Files:**
- Modify: `docs/notes/menu-entry-checklist.md`, `thunderstore/CHANGELOG.md` (the 0.3.0 entry), `thunderstore/README.md`

**Interfaces:** Consumes nothing. Produces nothing.

**Security flag:** `none`

- [x] **Step 1: Checklist.** Replace the panel and paging items with:
  - The main menu shows `Map Editor`, with title case on every label.
  - The panel has exactly `New Map` and `Edit Map`, plus Back.
  - New Map opens the editor on Snake with no track: just the scenery, with the car on the start marker.
  - In the editor, Scenery → Taiga reloads on Taiga within about 15 s. The pieces are kept, the title shows unsaved, and Save writes the same file.
  - Changing Scenery during test drive is refused with a toast.
  - Edit Map lists every map, scrolls with the wheel and the keys, and shows a rotating track preview for the selected map. Back returns to the panel and Escape does the same.
  - With every map file moved out of the maps folder, Edit Map shows "No maps yet".
  - In the Time Trial level select, each custom map shows its own track preview, not the host's.
  - The in-editor New button empties the scenery too.
- [x] **Step 2: CHANGELOG.** In the 0.3.0 entry, replace the panel line with: `Map Editor on the main menu: New Map opens an empty map, Edit Map lists your maps with a 3D track preview. Change a map's scenery from the editor's Map panel. Custom maps show their own track in the level select.`
- [x] **Step 3: README.** Update the "Making a map" section to match: Main menu → Map Editor → New Map or Edit Map; Scenery is in the Map panel; no level chooser.
- [x] **Step 4: Commit**: `git commit -m "Docs: Map Editor screen, scenery and previews"`
