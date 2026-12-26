# Editor Tools Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers-optimized:subagent-driven-development (recommended) or superpowers-optimized:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add the eight editor improvements:
- unfinished saves, shown locked in level select;
- R to restart a test drive;
- palette columns, scroll speed and expand;
- H/J/K mirror;
- Place/Select tools with multi-select and group moves;
- G to anchor-snap.

**Architecture:**
- The pure logic lives in `MapEditor.Format`, with xUnit tests: unfinished rules, the save error filter, `Selection`, the `Batch` command, mirror and group-turn maths.
- The Unity side (`MapEditor`) wires them into the cursor, input, panels, test drive and level select.
- The selection refactor lands first with no behaviour change. Multi-select then builds on it.

**Tech Stack:** C# netstandard2.1, BepInEx 6 / HarmonyX, Unity (URP, UGUI, TextMeshPro, Unity.InputSystem), xUnit.

**Spec:** `docs/specs/2026-12-26-editor-tools-design.md`

**Assumptions:**
- **Locked levels:** `LevelManager.lockedLevels` entries are drawn greyed out and can't be started (`decompiled/Menus/LevelSelect.cs` lines 386, 423, 625–640). This will NOT work if the level select caches `lockedLevels` before `CustomLevels.Sync` runs. The sync already runs before the level select is built, as for `levels`.
- **Test drive's game mode:** the editor's test drive runs with `GameModeType.TimeTrial`, so the game's `SetRewindSpot` would fire on R. The prefix is harmless if it doesn't.
- **Copy and paste:** `EditSession`'s clipboard already holds a list of `PieceRef`, and `Paste` already takes many pieces.

## Global Constraints

- Keys (editor, keyboard):
  - LMB: place in Place, select/deselect in Select. Ctrl+LMB toggles a piece in the selection. Ctrl+A selects all.
  - G (hold): anchor snap. Shift (hold): surface snap. N: grid toggle.
  - H / J / K: mirror X / Y / Z. R: turn 90° in the editor, restart in test drive.
- Toast texts, verbatim:
  - `Saved (unfinished: no finish marker, not playable yet)`
  - `Restarted at the start`
  - `Mirrored across X` (and `Y` / `Z`)
  - `Scale works on one piece: kept the last one clicked`
- Selection panel title with several pieces: `N pieces selected`. Locked label in level select: `Unfinished`. Edit Map subtitle suffix: ` · unfinished`.
- Palette config section `Palette`: `Columns` (int, default 3, range 2–6), `ScrollSpeed` (int, default 3, range 1–5, sensitivity values 10/20/35/55/80), `Expanded` (bool, default false). Panel width is `2 × PalettePanel.Width` when expanded.
- Mode bar buttons: `Place`, `Select`, `Scale`, `Start`, `Finish`.
- Version 0.4.0.
- Never launch the game from an agent. The user tests in game with `docs/notes/editor-test-checklist.md`.
- Every Harmony patch body and Unity callback is wrapped in try/catch with a `Plugin.Log` error.
- Build: `dotnet build -c Release` from `map_editor/` (0 errors, 0 warnings). Tests: `dotnet test tests/MapEditor.Format.Tests` (all pass).
- LF line endings. Commit trailer: `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

1. **Indexes shifting under a multi-selection.** Deleting, undoing or pasting while several pieces are selected must keep each selected index on its piece, or drop it. A stale index must never drive or delete the wrong piece.
2. **One undo step per group action.** A group move, turn, delete, mirror or paste is undone in a single Ctrl+Z, and redo restores it exactly.
3. **Unfinished maps reaching a race.** An unfinished map must never be startable from level select, never sent to clients, and never built outside the editor.
4. **R in a real race.** In a Time Trial that isn't a test drive, R still sets the game's rewind spot. The restart only happens in test drive.
5. **Ctrl shortcuts while moving.** Holding Ctrl for Ctrl+C/V/D/Z/A never snaps or moves the selection, and G snap works with no Ctrl held.

---

## File Structure

- `src/MapEditor.Format/Editing/MapFileRules.cs`: `IsUnfinished` and `SaveBlockingErrors` (Task 1).
- `src/MapEditor.Format/MapFileScanner.cs`: `MapEntry.Unfinished`, and unfinished maps accepted (Task 1).
- `src/MapEditor.Format/Editing/Selection.cs` (new): the ordered selection set (Task 3).
- `src/MapEditor.Format/Editing/EditSession.cs`: `Selection` replaces `Selected`; copy many (Task 3).
- `src/MapEditor.Format/Editing/Commands.cs`: `Batch` (Task 3).
- `src/MapEditor.Format/Editing/PoseMath.cs`: `Mirror`, `MirrorGroup` and `RotateAbout` (Task 4).
- `src/MapEditor/Editor/MapFiles.cs`, `src/MapEditor/Menu/CustomLevels.cs`, `src/MapEditor/Menu/LevelSelectPatches.cs` and `src/MapEditor/Menu/EditMapScreen.cs`: unfinished saves and listing (Task 2).
- `src/MapEditor/Editor/PlacementCursor.cs`, `src/MapEditor/Editor/SelectionHighlight.cs`, `src/MapEditor/Editor/UI/InspectorPanel.cs` and `src/MapEditor/Editor/UI/MapPanel.cs`: tools and multi-select (Tasks 3 and 5).
- `src/MapEditor/Editor/EditorInput.cs`, `src/MapEditor/Editor/EditorController.cs` and `src/MapEditor/Editor/UI/HintsRow.cs`: keys (Tasks 6 and 7).
- `src/MapEditor/Editor/TestDrive.cs` and new `src/MapEditor/Patches/RewindSpotPatch.cs`: restart (Task 7).
- `src/MapEditor/Editor/UI/PalettePanel.cs` and `src/MapEditor/Plugin.cs`: palette options (Task 8).
- Docs and version (Task 9).

**Waves:**
1. Tasks 1, 3 and 4, in parallel. They touch disjoint files.
2. Tasks 2 and 8, in parallel.
3. Task 5.
4. Task 6.
5. Task 7. It follows Task 6 because both edit `EditorInput` and `HintsRow`.
6. Task 9.

---

### Task 1: Unfinished rules and scanner (format)

**Files:**
- Modify: `src/MapEditor.Format/Editing/MapFileRules.cs`
- Modify: `src/MapEditor.Format/MapFileScanner.cs`
- Test: `tests/MapEditor.Format.Tests/Editing/MapFileRulesUnfinishedTests.cs` (new), `tests/MapEditor.Format.Tests/MapFileScannerTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces:
  - `public static bool MapFileRules.IsUnfinished(MapDocument doc)`
  - `public static List<ValidationIssue> MapFileRules.SaveBlockingErrors(ValidationResult v, bool saveAs)`, using the validator's actual result and issue type names.
  - `public bool MapEntry.Unfinished { get; set; }`

**Security flag:** `none`

**Does NOT cover:** a map with a missing finish **and** any other error. That map stays an error in the scanner and stays unsaveable.

- [ ] **Step 1: Write failing tests**
  - `IsUnfinished_NoFinish_True`: a doc with `Markers.Finish = null` gives true.
  - `IsUnfinished_WithFinish_False`.
  - `IsUnfinished_NullMarkers_True`.
  - `SaveBlockingErrors_OnlyFinishMissing_Empty`: validate a valid doc with the finish removed; the result is empty.
  - `SaveBlockingErrors_KeepsOtherErrors`: a doc with no finish and an empty piece id keeps the piece error and drops `markers.finish`.
  - `SaveBlockingErrors_SaveAsDropsIdError`: with `saveAs: true`, an `id` error is dropped. This matches today's filter in `MapFiles.Save`.
  - `Scan_UnfinishedMap_ListedWithFlag`: write a valid map file without a finish. The scan has 1 map with `Unfinished == true` and 0 errors.
  - `Scan_FinishedMap_FlagFalse`.
  - `Scan_UnfinishedAndBroken_IsError`: no finish plus another error gives 0 maps and 1 error.
- [ ] **Step 2: Run tests and see them fail.** `dotnet test tests/MapEditor.Format.Tests --filter "Unfinished|SaveBlocking"` → FAIL, because the members don't exist.
- [ ] **Step 3: Implement.**
  - `SaveBlockingErrors` returns the error issues whose path isn't `markers.finish`, and isn't `id` when `saveAs` is set.
  - In the scanner (around `MapFileScanner.cs:160`), a validation with errors is accepted when `SaveBlockingErrors(validation, false)` is empty. The entry then gets `Unfinished = true`, and the issues are not added to `Errors`.
- [ ] **Step 4: Run tests and see them pass.** `dotnet test tests/MapEditor.Format.Tests` → all pass.
- [ ] **Step 5: Commit** with message `Format: unfinished maps (IsUnfinished, SaveBlockingErrors, scanner flag)`.

### Task 2: Unfinished saves, locked in level select, tagged in Edit Map

**Files:**
- Modify: `src/MapEditor/Editor/MapFiles.cs`
- Modify: `src/MapEditor/Menu/CustomLevels.cs`
- Modify: `src/MapEditor/Menu/LevelSelectPatches.cs`
- Modify: `src/MapEditor/Menu/EditMapScreen.cs`

**Interfaces:**
- Consumes: `MapFileRules.IsUnfinished(MapDocument)`, `MapFileRules.SaveBlockingErrors(ValidationResult, bool)` and `MapEntry.Unfinished` (Task 1).
- Produces: nothing.

**Security flag:** `none`

**Does NOT cover:** client sessions. They keep getting no map entries, either locked or playable.

- [ ] **Step 1: Save.**
  - In `MapFiles.Save` (around line 129), replace the inline filter with `MapFileRules.SaveBlockingErrors(v, saveAs)`.
  - After a successful write, when `MapFileRules.IsUnfinished(doc)`, show the toast `Saved (unfinished: no finish marker, not playable yet)` for 5 s instead of the normal saved toast.
- [ ] **Step 2: Level select.**
  - In `CustomLevels.Sync`, keep the captured stock locked levels the same way `_stock` is kept.
  - Unfinished entries get their own `Level` objects, created as finished ones are. They are appended to `lm.lockedLevels` after the stock locked levels. Finished entries go to `lm.levels` as today.
  - `MapByLevel` covers both. `Stock` excludes map entries from both arrays.
  - The client path puts no map entries in either array.
  - The log line adds `, N unfinished`.
- [ ] **Step 3: Locked label.**
  - In `LevelSelectPatches`, add a postfix after the game writes `isLockedLevelLabel` for the shown level, the method containing `LevelSelect.cs:282`.
  - When the shown level is an unfinished map (`CustomLevels.MapByLevel` lookup with `Unfinished`), set `isLockedLevelLabel.text = "Unfinished"`.
- [ ] **Step 4: Edit Map.** The subtitle appends ` · unfinished` when `entry.Unfinished`.
- [ ] **Step 5: Verify.** `dotnet build -c Release` → 0 warnings, 0 errors. `dotnet test tests/MapEditor.Format.Tests` → pass.
- [ ] **Step 6: Commit** with message `Unfinished maps: save without a finish, locked in level select, tagged in Edit Map`.

### Task 3: Selection set and Batch command (no behaviour change)

**Files:**
- Create: `src/MapEditor.Format/Editing/Selection.cs`
- Modify: `src/MapEditor.Format/Editing/EditSession.cs`, `src/MapEditor.Format/Editing/Commands.cs`
- Modify: `src/MapEditor/Editor/PlacementCursor.cs`, `src/MapEditor/Editor/UI/InspectorPanel.cs` (every `.Selected` use)
- Test: `tests/MapEditor.Format.Tests/Editing/SelectionTests.cs` (new), `tests/MapEditor.Format.Tests/Editing/EditSessionTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces:
  - `public sealed class Selection` with:
    - `int? Primary { get; }`, `IReadOnlyList<int> Indexes { get; }`, `int Count { get; }`, `bool Contains(int i)`
    - `void Set(int i)`: the selection becomes only `i`.
    - `void Toggle(int i)`: adds `i` as primary, or removes it.
    - `void SelectAll()`: primary is the last index.
    - `void Clear()`
    - `event Action Changed`
  - `EditSession.Selection` (`Selection`, never null). `EditSession.Selected` is removed.
  - `EditSession.Copy()` copies every selected piece, in index order.
  - `public sealed class Batch : IEditCommand` with `Batch(IReadOnlyList<IEditCommand> commands)` and `IReadOnlyList<IEditCommand> Commands { get; }`.

**Security flag:** `none`

**Does NOT cover:** any new user-facing behaviour. Every Unity caller uses `Selection.Primary` or `Selection.Set`, so the editor behaves exactly as before.

- [ ] **Step 1: Write failing tests**
  - `Set_ReplacesSelection`.
  - `Toggle_AddsAsPrimary_ThenRemoves`: the primary falls back to the previous last-added entry.
  - `SelectAll_SelectsEveryPiece_PrimaryLast`.
  - `OutOfRange_Ignored`.
  - `Remove_ShiftsIndexes`: select {1, 3}, then execute `RemovePiece(2)`. The selection is {1, 2}.
  - `Remove_SelectedPiece_Drops`: select {1, 3}, then `RemovePiece(3)`. The selection is {1}.
  - `Insert_ShiftsIndexes`: select {2}, then `AddPiece(at: 0)`. The selection is {3}.
  - `UndoRedo_KeepsSelectionOnPieces`.
  - `Copy_CopiesAllSelected_InIndexOrder`.
  - `Batch_DoUndoRedo`: two `SetPose`s in a `Batch`. One `Undo` restores both, and `Redo` re-applies both.
  - `Batch_ChangesCombined`: one `Changed` event lists both indexes.
  - `Batch_PoseOnlySameIndexes_MergesWithinWindow`: two pose batches on {1, 2} within `MergeWindow` give one undo step.
- [ ] **Step 2: Run tests and see them fail.** `dotnet test tests/MapEditor.Format.Tests --filter "Selection|Batch"` → FAIL.
- [ ] **Step 3: Implement.**
  - Selection index shifting moves from `EditSession`'s single `_selected` handling into `Selection` (adjust on Added/Removed changes, as today).
  - The `Batch` merge rule matches today's `SetPose` merge (same index set, within `MergeWindow`).
  - Migrate every `.Selected` caller to `Selection.Primary` / `Selection.Set(i)` / `Selection.Clear()`.
- [ ] **Step 4: Verify.** `dotnet test tests/MapEditor.Format.Tests` → all pass. `dotnet build -c Release` → 0 warnings, 0 errors.
- [ ] **Step 5: Commit** with message `Editing: Selection set and Batch command (no behaviour change)`.

### Task 4: Mirror and group-turn maths

**Files:**
- Modify: `src/MapEditor.Format/Editing/PoseMath.cs`
- Test: `tests/MapEditor.Format.Tests/Editing/MirrorTests.cs` (new)

**Interfaces:**
- Consumes: nothing.
- Produces (in a `public static class PoseOps` in `PoseMath.cs`, using the existing `Quat` and `Vec3`):
  - `float[] MirrorScale(float[] scale, int axis)`: negates component `axis` (0, 1 or 2) and returns a new array.
  - `(Vec3 pos, Quat rot, float[] scale) MirrorAbout(Vec3 pos, Quat rot, float[] scale, int worldAxis, Vec3 centre)`. The position is reflected across the world plane through `centre` normal to `worldAxis`. The rotation becomes `M · R · F_i`, a proper rotation, and scale `i` is negated. `i` is the local axis whose world direction (`rot * e_i`) has the largest absolute component on `worldAxis`.
  - `(Vec3 pos, Quat rot) RotateAbout(Vec3 pos, Quat rot, Vec3 pivot, Quat turn)`: the position is `pivot + turn * (pos − pivot)` and the rotation is `turn * rot`.

**Security flag:** `none`

**Does NOT cover:** bounds-based centres. The caller passes `centre`.

- [ ] **Step 1: Write failing tests**
  - `MirrorScale_NegatesAxis`: X gives `[-1, 1, 1]`; applying it again restores the original.
  - `MirrorAbout_Identity_X`: pos (3, 0, 0), centre 0, identity rotation, scale 1 → pos (−3, 0, 0), rotation ≈ identity, scale `[-1, 1, 1]`.
  - `MirrorAbout_Yaw90_X`: rotation yaw 90°, mirror X. The rotation is a proper rotation (unit quaternion), the scale has exactly one negative component, and the world matrix `R·S` equals `M·R0·S0` within 1e-4.
  - `MirrorAbout_ArbitraryRotation_WorldMatrixReflected`: rotation (17°, 33°, 71°), each axis. `R'·S'` equals `M·R·S` within 1e-4.
  - `MirrorAbout_Twice_Identity`: mirroring twice returns the original world matrix and position.
  - `MirrorAbout_UsesCentre`: centre (10, 0, 0), pos (12, 0, 0) → (8, 0, 0).
  - `RotateAbout_90Yaw`: pivot 0, pos (1, 0, 0), turn yaw 90° → pos (0, 0, −1) per Unity's left-handed convention, as `Quat * Vec3` already does. Rotation = turn.
- [ ] **Step 2: Run tests and see them fail.** `dotnet test tests/MapEditor.Format.Tests --filter Mirror` → FAIL.
- [ ] **Step 3: Implement.** Convert quaternion ↔ 3×3 matrix for `M · R · F_i`. A small private matrix helper is fine.
- [ ] **Step 4: Run tests and see them pass.** `dotnet test tests/MapEditor.Format.Tests` → all pass.
- [ ] **Step 5: Commit** with message `PoseMath: mirror (single and about a centre) and rotate-about`.

### Task 5: Place and Select tools, multi-select, group moves

**Files:**
- Modify: `src/MapEditor/Editor/PlacementCursor.cs`, `src/MapEditor/Editor/SelectionHighlight.cs`, `src/MapEditor/Editor/EditorInput.cs`
- Modify: `src/MapEditor/Editor/UI/InspectorPanel.cs`, `src/MapEditor/Editor/UI/MapPanel.cs` (mode bar)

**Interfaces:**
- Consumes:
  - `Selection` (`Primary`, `Indexes`, `Set`, `Toggle`, `SelectAll`, `Clear`, `Contains`, `Changed`), `Batch(IReadOnlyList<IEditCommand>)` and multi-piece `EditSession.Copy()` (Task 3).
  - `PoseOps.RotateAbout(Vec3, Quat, Vec3, Quat)` (Task 4).
- Produces:
  - `CursorMode { Place, Select, Scale, MarkerStart, MarkerFinish }`
  - `public bool EditorInput.SelectAll` (Ctrl+A this frame)
  - `public bool EditorInput.CtrlHeld`

**Security flag:** `none`

**Does NOT cover:** scaling several pieces at once, or marquee selection.

- [ ] **Step 1: Modes.**
  - Rename `MoveSelected` to `Select`, everywhere.
  - Mode bar labels: `Place`, `Select`, `Scale`, `Start`, `Finish`.
  - `Drives` is true for `Select` when the selection is non-empty, and for `Scale`.
- [ ] **Step 2: Clicks.**
  - **Place:** LMB (not over UI, not while `RotateHeld`) places the held piece, exactly as Enter does today. It never picks.
  - **Select:** LMB picks, and the hit index `i` decides what happens:
    - Ctrl held: `Toggle(i)`.
    - `i` already selected and no Ctrl: remove it, using `Toggle(i)`.
    - Else: `Set(i)`.
    - Miss with no Ctrl: `Clear()`. The mode stays Select.
  - `EditorInput.SelectAll` (Ctrl+A, not while typing) calls `SelectAll()` and switches to Select.
- [ ] **Step 3: Group drive.**
  - The pivot is the centre of the combined world renderer bounds of the selected pieces' built objects. It is reseeded when the selection changes, or when the document changes a selected piece outside the drive.
  - The cursor drives the pivot. Each frame the drive has moved, every selected piece gets `PoseOps.RotateAbout(start pose, pivot0 → pivot delta, turn)`.
  - Commit one `Batch` of `SetPose` per drive step, with the same commit points as today's single-piece commits. Anchor and surface snap compute the delta from the primary piece.
  - Turning (R, numpad, sphere) turns about the pivot.
- [ ] **Step 4: Group actions.**
  - Delete: one `Batch` of `RemovePiece`, in descending index order.
  - Copy uses the multi-copy. Paste and Duplicate add every clipboard piece, keeping offsets, as one `Paste` command. The new pieces become the selection.
  - The surface picker applies a `Batch` of `SetSurface` to every selected piece.
- [ ] **Step 5: Scale with several pieces.** Entering Scale with `Count > 1` calls `Set(Primary)` and shows the toast `Scale works on one piece: kept the last one clicked`.
- [ ] **Step 6: Feedback.**
  - `SelectionHighlight` takes a list of GameObjects and outlines each. Keep one overlay per object.
  - `InspectorPanel`: with `Count > 1`, the title is `N pieces selected` and the scale fields are disabled. Other fields show the primary piece.
- [ ] **Step 7: Verify.** `dotnet build -c Release` → 0 warnings, 0 errors. `dotnet test tests/MapEditor.Format.Tests` → pass.
- [ ] **Step 8: Commit** with message `Editor: Place/Select tools, multi-select (click, re-click, Ctrl+click, Ctrl+A), group move/turn/delete/copy`.

### Task 6: Mirror keys, G snap, N grid

**Files:**
- Modify: `src/MapEditor/Editor/EditorInput.cs`, `src/MapEditor/Editor/PlacementCursor.cs`, `src/MapEditor/Editor/EditorController.cs`, `src/MapEditor/Editor/UI/HintsRow.cs`

**Interfaces:**
- Consumes:
  - `PoseOps.MirrorScale(float[], int)` and `PoseOps.MirrorAbout(Vec3, Quat, float[], int, Vec3)` (Task 4).
  - `Selection` and `Batch` (Task 3).
  - `CursorMode.Select` and the group pivot (Task 5).
- Produces: `public int EditorInput.MirrorAxis` (0, 1 or 2 when H, J or K was pressed this frame; −1 otherwise).

**Security flag:** `none`

**Does NOT cover:** gamepad mirror buttons.

- [ ] **Step 1: Keys.**
  - `MirrorAxis`: H → 0, J → 1, K → 2. Ignored with Ctrl held or while typing.
  - `ToggleGrid` moves from G to N.
  - `AnchorSnapHeld` is true when G is held on the keyboard (no Ctrl), or when the `EnableAnchorSnap` action is held from a gamepad. Ignore that action when its active control is a keyboard key: check `ctx.control.device is Keyboard`.
- [ ] **Step 2: Mirror.**
  - **One piece selected, or Place mode with the held piece:**
    - For a selected piece: `SetScale(i, before, MirrorScale(before, axis))`.
    - In Place: flip the cursor's held scale, applied to the next placement.
  - **Several selected:** one `Batch` of `SetTransform` from `MirrorAbout(..., axis, pivot)` for each piece.
  - Toast: `Mirrored across X` / `Y` / `Z`.
- [ ] **Step 3: Hints.** The hints row lists `G Snap`, `N Grid`, `H J K Mirror`, `Ctrl+A All` and `Ctrl+Click Multi`. Remove the old Ctrl snap hint.
- [ ] **Step 4: Verify.** `dotnet build -c Release` → 0 warnings, 0 errors.
- [ ] **Step 5: Commit** with message `Editor: H/J/K mirror, G anchor snap, N grid toggle`.

### Task 7: R restarts the test drive

**Files:**
- Modify: `src/MapEditor/Editor/TestDrive.cs`, `src/MapEditor/Editor/EditorController.cs`, `src/MapEditor/Editor/UI/HintsRow.cs`
- Create: `src/MapEditor/Patches/RewindSpotPatch.cs`

**Interfaces:**
- Consumes: nothing new.
- Produces:
  - `public void TestDrive.Restart()`
  - `public static bool TestDrive.Running` (true between a successful `Start` and `Stop`)

**Security flag:** `none`

**Does NOT cover:** real races. Outside a test drive the prefix returns true, so the game's R is untouched.

- [ ] **Step 1: Restart.**
  - While `Mode == TestDrive`, a keyboard R press (`Keyboard.current.rKey.wasPressedThisFrame`, not while typing) calls `Restart()`.
  - `Restart()` refuses with a toast for the same reasons `Start` checks (`FinishedRunReason`).
  - Otherwise it runs the from-start path of `Start`: `ResetRaceObjects`, clears the player's checkpoints and timer as `Start` does, `PlaceCar` at the start marker, and clears the replay trail of the aborted run.
  - Toast: `Restarted at the start`.
- [ ] **Step 2: Patch.** A Harmony prefix on `SphereCarController.SetRewindSpot(InputAction.CallbackContext)` returns false while `TestDrive.Running`, and true otherwise. Wrap it in try/catch, returning true on error.
- [ ] **Step 3: Hints.** In test drive, the hints row lists `R Restart`.
- [ ] **Step 4: Verify.** `dotnet build -c Release` → 0 warnings, 0 errors.
- [ ] **Step 5: Commit** with message `Test drive: R restarts at the start (game's rewind spot off during test drive)`.

### Task 8: Palette options (columns, scroll speed, expand)

**Files:**
- Modify: `src/MapEditor/Editor/UI/PalettePanel.cs`, `src/MapEditor/Plugin.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: `Plugin.PaletteColumns` (`ConfigEntry<int>`), `Plugin.PaletteScrollSpeed` (`ConfigEntry<int>`) and `Plugin.PaletteExpanded` (`ConfigEntry<bool>`), in config section `Palette`.

**Security flag:** `none`

**Does NOT cover:** resizing the panel by dragging.

- [ ] **Step 1: Config.** Bind the three entries in `Plugin` with the defaults and ranges from Global Constraints (`AcceptableValueRange` for the ints). Clamp on read.
- [ ] **Step 2: Options row.**
  - Under the header and search: `Columns − N +`, `Scroll − N +` and an `Expand` toggle, built with `UiKit` like the existing controls.
  - Each change writes its config entry and relays out the panel in place, keeping the search text, the tree expansion and the scroll position.
- [ ] **Step 3: Columns.**
  - `grid.constraintCount = columns`.
  - `cellSize.x = (gridWidth − padding.left − padding.right − spacing.x·(columns−1)) / columns`.
  - `cellSize.y = cellSize.x × 150 / 116`.
  - The card thumbnail size follows `cellSize.x − 16`.
- [ ] **Step 4: Scroll.** Set `scrollSensitivity` on the grid's and the tree's ScrollRects to `{10, 20, 35, 55, 80}[speed − 1]`.
- [ ] **Step 5: Expand.**
  - On: the panel width is `2 × Width`.
  - Below the header, search and options rows, the tree fills the left half at full remaining height. The grid fills the right half at the same height. The info line stays under the grid.
  - Off: today's layout (tree 250 px above the grid).
- [ ] **Step 6: Verify.** `dotnet build -c Release` → 0 warnings, 0 errors.
- [ ] **Step 7: Commit** with message `Palette: columns, scroll speed and expand options (remembered)`.

### Task 9: Docs and version

**Files:**
- Modify: `docs/notes/editor-test-checklist.md`, `thunderstore/CHANGELOG.md`, `thunderstore/README.md`
- Modify: `src/MapEditor/MapEditor.csproj`, `src/MapEditor/Plugin.cs` (`BepInPlugin` version and load log), `src/MapEditor.Format/MapEditor.Format.csproj`, `thunderstore/manifest.json`

**Interfaces:**
- Consumes: nothing.
- Produces: nothing.

**Security flag:** `none`

- [ ] **Step 1: Version.** Every `0.3.0` listed above becomes `0.4.0`.
- [ ] **Step 2: CHANGELOG.** Add a `0.4.0` section with one line per spec item (1–8), in the spec's wording.
- [ ] **Step 3: README.** Update the key table to the Global Constraints keys.
- [ ] **Step 4: Checklist.** Add a section `0.4.0 editor tools` with these unchecked items:
  - an unfinished save, with its toast;
  - the map greyed out as `Unfinished` in Time Trial and Classic;
  - ` · unfinished` in Edit Map;
  - R restart in test drive;
  - R still setting a rewind spot in a real Time Trial;
  - columns 2 and 6;
  - scroll speeds 1 and 5;
  - expand on and off, and all three options persisting after a restart;
  - H/J/K on a single piece and on a group;
  - a mirrored box piece driving correctly;
  - Place click placing;
  - Select click, re-click deselect, Ctrl+click add and remove, Ctrl+A;
  - group move and turn, with one-step undo;
  - group delete and copy/paste;
  - Scale with several pieces showing its toast;
  - G snap, with Ctrl+C/V/D/Z not snapping;
  - N grid.
- [ ] **Step 5: Verify.** `dotnet build -c Release` → 0 warnings, 0 errors. `dotnet test tests/MapEditor.Format.Tests` → pass.
- [ ] **Step 6: Commit** with message `Docs and version 0.4.0`.
