# Editor Tools Round 2 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers-optimized:subagent-driven-development. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Fix the problems found when the user tested 0.4.0, and add the follow-ups they asked for.

**Architecture:** These are fixes and additions to the existing editor (branch `editor-tools`). Pure logic goes in `MapEditor.Format`, with xUnit tests. Unity-side changes stay in the files that already own the behaviour.

**Tech Stack:** C# netstandard2.1, BepInEx 6 / HarmonyX, Unity (URP, UGUI, TextMeshPro, Unity.InputSystem 1.14.1), xUnit.

**Spec:** `docs/specs/2026-12-26-editor-tools-design.md`. This plan adds to it; its "Round 2" section is written in Task 14.

**Assumptions:** The game's dash and jump counts live on the car or player (`SphereCarController` / `PlayerData` in `decompiled/`). Infinite counts are done by topping them up each frame during a test drive only. That will NOT work if the counts are server-authoritative network variables that a client can't write. Test drive is always local host, so it should.

## Global Constraints

- **User reports, verbatim:**
  - "if i select it it moves and slightly raises ... when i deselect it goes back (if i didnt move)"
  - "if im tapping wasd each tap should move a grid step"
  - "restarting testing doesnt reset dashes"
  - "2 separate toggles next to the bottom when test driving" (infinite jumps, infinite dashes)
  - "let the start and finish be selectable and movable and get included in ctrl+A"
  - "when creating a new map ... when i load it it doesnt show in the editor but does in test drive" (after New Map, the Load dropdown's map is invisible in the editor; the placement ghost is visible)
- **Test-drive strip labels:**
  - `R Restart`
  - `F5 Back to editor`
  - `I Infinite jumps: on` / `off`
  - `O Infinite dashes: on` / `off`
  - The toggles also respond to a mouse click when the cursor is visible.
  - Their state is remembered in config section `TestDrive`: `InfiniteJumps` (bool, false) and `InfiniteDashes` (bool, false).
- **Infinite jumps and dashes apply only while a test drive is running.** Real races are untouched.
- **Grid steps:** with the grid on, each W/A/S/D/E/Q tap moves the cursor or selection exactly one grid step, camera-relative and snapped to the grid axes. Holding the key keeps moving as today.
- **Scroll default:** the palette's `ScrollSpeed` defaults to 2. This is already changed in `Plugin.cs`.
- Never launch the game from an agent. Build: `dotnet build -c Release` from `map_editor/` (0 errors, 0 warnings). Tests: `dotnet test tests/MapEditor.Format.Tests` (all pass). LF line endings. Commit trailer: `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

1. **Selecting changes nothing.** Selecting a piece and deselecting without input leaves the document and the piece's rendered pose bit-identical. Nothing is committed and nothing moves.
2. **Markers in a group.** A group move or turn that includes Start/Finish moves them with the pieces, in one undo step. Deleting, mirroring or copying never deletes or duplicates a marker.
3. **Infinite toggles leaking.** Infinite jumps and dashes never apply outside test drive, and they stop the moment the test drive ends.
4. **Load after New.** Loading any map after New Map, after another Load, or after a test drive always shows that map's pieces in the editor, exactly once.

---

### Task 10: Selecting must not move a piece; grid-step taps

**Files:** Modify `src/MapEditor/Editor/PlacementCursor.cs` (and `EditorInput.cs` if needed). Test: any pure helper's tests in `tests/MapEditor.Format.Tests`.

**Interfaces:** Consumes / produces nothing new for other tasks.

**Security flag:** `none`

**Does NOT cover:** gamepad stick steps. The stick keeps moving smoothly.

- [ ] **Step 1: Find the cause.** Find why selecting a piece shows it moved and slightly raised, and why it goes back on deselect without input. The rendered object is posed from the cursor's seeded pose, not the document pose. Suspects:
  - the CentrePivot / visual-centre seed;
  - surface or anchor snap applied to the seed;
  - grid snap applied to the seed;
  - the "raise" offset used for placement ghosts.

  Write the cause in the report, with file:line.
- [ ] **Step 2: Fix it.** On selection the driven pose equals the document pose exactly. The rendered piece doesn't move until the user gives movement or rotation input. The first input applies snapping as usual. Add a regression test for any pure seeding helper.
- [ ] **Step 3: Grid-step taps.**
  - With the grid on, a W/A/S/D/E/Q key press that is released before the hold-repeat threshold moves exactly one grid step. Use 0.2 s, or the existing hold logic's threshold if there is one.
  - Horizontal steps move along the grid axis closest to the camera-relative direction; E/Q move vertically.
  - Holding past the threshold moves continuously, as today.
  - This works for the Place ghost and for a driven selection, including a group.
- [ ] **Step 4: Verify.** Build 0/0 and tests pass. Commit with message `Editor: selecting never moves a piece; grid-step taps`.

### Task 11: After New Map, Load shows the loaded map

**Files:** Modify whichever of `src/MapEditor/Editor/EditorController.cs`, `src/MapEditor/Editor/LiveScene.cs`, `src/MapEditor/Editor/MapFiles.cs` and `src/MapEditor/Patches/InitLevelPatch.cs` own the cause.

**Interfaces:** Produces nothing for other tasks.

**Security flag:** `none`

**Does NOT cover:** changing what New Map shows. It stays empty scenery, with the host track hidden.

- [ ] **Step 1: Find the cause.** Trace `MapFiles.New` → `ReplaceSession(build: true)` → `InitLevel` → `OnLevelRebuilt`, then `MapFiles.Load` → `ReplaceSession(build: true)` again. The map's pieces must be visible in the editor afterwards; the build log says it built them. Suspects:
  - the new root destroyed or disabled by `OnLevelRebuilt` / `FollowBuild`;
  - the incomplete build's host-hiding also hiding the new map root;
  - `Scene.Adopted` / `Root` confusion between the empty build and the next.

  Write the cause in the report, with file:line.
- [ ] **Step 2: Fix it.** Add a regression test for any pure decision helper you extract. Otherwise describe in the report the exact in-game steps that prove the fix:
  - New Map → Load "Active Test" → the pieces are visible;
  - Load → Load another map;
  - test drive → back → Load.
- [ ] **Step 3: Verify.** Build 0/0 and tests pass. Commit with message `Editor: maps loaded after New Map show in the editor`.

### Task 12: Restart resets dashes; infinite jumps and dashes toggles

**Files:** Modify `src/MapEditor/Editor/TestDrive.cs`, `src/MapEditor/Editor/UI/HintsRow.cs`, `src/MapEditor/Editor/UI/EditorCanvas.cs` and `src/MapEditor/Plugin.cs`. Add a key check where test-drive keys are read; avoid `EditorController.cs` unless unavoidable, because Task 11 may edit it.

**Interfaces:** Produces `Plugin.TestDriveInfiniteJumps` and `Plugin.TestDriveInfiniteDashes` (`ConfigEntry<bool>`).

**Security flag:** `none`

**Does NOT cover:** real races, which are never affected.

- [ ] **Step 1: Find the counts.** In `C:/msys64/home/david/slipandskid_modding/decompiled`, find how the car's dash and jump counts are stored, used, refilled and reset (`SphereCarController`, `PlayerData`, game rules or modifiers). Write the fields and methods in the report.
- [ ] **Step 2: Restart resets them.** `TestDrive.Restart()`, and the from-start `Start`, restore dashes and jumps to what a fresh race start gives.
- [ ] **Step 3: Infinite toggles.**
  - While a test drive is running and a toggle is on, keep the corresponding count topped up, or bypass its consumption.
  - Pick the least invasive hook: a per-frame top-up in `TestDrive.Tick`, or a Harmony prefix gated on `TestDrive.Running`.
  - Keys I and O toggle them during a test drive, ignored while typing. Check that the game's Player map doesn't use I or O; if it does, pick free keys and say so.
- [ ] **Step 4: Strip.**
  - The test-drive strip shows the two toggle labels from Global Constraints, updating live.
  - They respond to a click when the cursor is visible, styled like the editor's on/off buttons.
  - Toasts: `Infinite jumps on` / `off` and `Infinite dashes on` / `off`.
- [ ] **Step 5: Verify.** Build 0/0 and tests pass. Commit with message `Test drive: restart resets dashes; infinite jumps and dashes toggles`.

### Task 13: Start and Finish are selectable, movable, and in Ctrl+A

**Files:** Modify `src/MapEditor/Editor/PlacementCursor.cs`, `src/MapEditor/Editor/Picker.cs`, `src/MapEditor/Editor/SelectionHighlight.cs` and `src/MapEditor/Editor/UI/InspectorPanel.cs`, and `src/MapEditor.Format/Editing/Selection.cs` / `GroupEdits.cs` if the model needs it. Test: `tests/MapEditor.Format.Tests`.

**Interfaces:** Consumes Task 10's PlacementCursor changes, so it runs after Task 10.

**Security flag:** `none`

**Does NOT cover:** checkpoints. There are none in the format's markers today, so check, and say so if there are.

- [ ] **Step 1: Model.**
  - The selection can hold the Start and Finish markers as well as piece indexes, for example as reserved marker entries, without breaking index shifting.
  - Moves and turns of markers are committed through `SetMarkers`. A group move including markers is one `Batch` of the piece `SetPose`s plus one `SetMarkers`.
  - Add tests: select-all includes the markers; a group move batch moves pieces and markers, undone in one step; deleting a selection with markers deletes only the pieces; copying copies only the pieces.
- [ ] **Step 2: Picking.** In Select, clicking a marker's visual selects it (Ctrl+click toggles it). Use the existing marker visuals or add colliders on an editor-only layer. Ctrl+A includes both markers.
- [ ] **Step 3: Driving.**
  - A selected marker moves and turns with the cursor, alone or in a group, with the same commit points and undo merging as pieces.
  - A marker alone ignores mirror (toast `Markers can't be mirrored`) and Scale.
  - Mirroring a group that includes markers mirrors only the pieces, and leaves the markers where they are.
- [ ] **Step 4: Feedback.**
  - A selected marker is highlighted.
  - The Selection panel shows `Start marker` or `Finish marker` with position and rotation, editable when it is the only thing selected.
  - With several things selected, the title counts all of them (`N selected`).
- [ ] **Step 5: Verify.** Build 0/0 and tests pass. Commit with message `Editor: Start and Finish markers are selectable, movable and included in Ctrl+A`.

### Task 14: Docs

**Files:** Modify `docs/specs/2026-12-26-editor-tools-design.md`, `thunderstore/README.md`, `thunderstore/CHANGELOG.md` and `docs/notes/editor-test-checklist.md`.

- [ ] **Step 1: Spec.** Add a "Round 2" section listing Tasks 10–13 and the scroll default of 2.
- [ ] **Step 2: Changelog.** Add lines to the 0.4.0 changelog.
- [ ] **Step 3: README.** Update the README keys: I / O in test drive, and grid-step taps.
- [ ] **Step 4: Checklist.** Add checklist items for each task.
- [ ] **Step 5: Commit** with message `Docs: editor tools round 2`.
