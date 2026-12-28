# Editor Controls Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers-optimized:subagent-driven-development (recommended) or superpowers-optimized:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** One hand-based editing mode, constant-speed movement, closest-face snap, better rotation control, a drive-from-here button and a silent car in the editor.

**Architecture:** `CursorMode.Place`/`Marker*` mean "holding", `Select` means "empty hands"; the app switches between them. Pure maths goes in `MapMaker.Format` with xUnit tests; `MapMaker` (Unity) is verified by building and by an in-game checklist.

**Tech Stack:** C# (netstandard2.1), Unity + BepInEx plugin, Unity Input System, TextMeshPro, xUnit (net9.0).

**Spec:** `docs/specs/2026-12-28-editor-controls-design.md`

**Assumptions:**
- The player's car audio sources are all listed in `CarEffects.splitScreenAudioPlayers.sources`; a source outside it stays audible.
- Keys 0-3 (top row) are unbound in the game's `ObstaclePlacement` map (checked in `decompiled/PlayerInputs.cs`); a user's own rebind to them would double-act.

## Global Constraints

- Branch `editor-controls` off `main`. Do not change the version number or changelog.
- Tests: `dotnet test tests/MapMaker.Format.Tests` (615 pass before this work).
- Build: `dotnet build -c Release src/MapMaker` must end with `0 Error(s)` (it also deploys into the dev profile).
- CI compiles against stubs: `dotnet build -c Release src/MapMaker -p:GameManaged=$PWD/lib/game` must also succeed.
- `MapMaker.Format` has no Unity references.
- Values: face tie window 0.5 m; scrub 0.5° per pixel; lock keys 1/2/3; reset key 0 (top row); button text `Drive from here (F5)` using the configured `Plugin.EditorTestDriveKey`.

## Review Focus

- Selection emptied by undo or delete: empty hands begin without the camera jumping (Task 4).
- A scrub drag cut off by Tab, a test drive or a selection change: the gesture still ends (Task 6).
- Car effects recreated while editing (skin reload, respawn): the new car is muted too (Task 7).
- Typing in a text field: 0-3 and Esc do nothing to the cursor (Tasks 3, 5).
- G snap between road ends where another face is nearer: it now joins the nearer one, as the spec says (Task 1 pins it).

---

### Task 1: Closest-face snap

**Files:**
- Modify: `src/MapMaker.Format/Editing/FaceSnap.cs`, `src/MapMaker/Editor/PlacementCursor.cs` (`LogAnchorOutcome` only)
- Test: `tests/MapMaker.Format.Tests/Editing/FaceSnapTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: `FaceSnap.TieDistance = 0.5f`; `FaceSnap.Join` signatures unchanged; `JoinInfo.Mismatch` and `JoinInfo.Score` removed, `FaceSnap.Mismatch`, `RotationWeight`, `AreaWeight`, `AspectWeight` removed.

**Security flag:** `none`

**Does NOT cover:** pairs beyond `Reach`, behind the target face, or over `MaxRotation` (100°); those still never snap.

- [x] **Step 1: Write failing test.** Replace `A_closer_but_turned_and_mismatched_pair_loses_to_the_matching_end_cap` with `The_closest_pair_wins_even_when_it_needs_a_turn`, same scene (slope + plate), asserting:

```csharp
Assert.Equal(0, fit.Value.Target); // the plate
Assert.True(info.Distance <= info.Nearest + FaceSnap.TieDistance);
Assert.True(info.RotationDeg > 30f);
```

Add `Within_half_a_metre_the_smallest_turn_wins`: two targets whose best pairs are 0.1 m (needs 45°) and 0.4 m (needs 0°) away; assert the 0° target. Add `Outside_half_a_metre_distance_wins`: 0.1 m (45°) against 1.0 m (0°); assert the 45° target.

- [x] **Step 2:** Run `dotnet test tests/MapMaker.Format.Tests --filter FaceSnap`. Expected: the new tests FAIL.
- [x] **Step 3: Implement** in `Join`: collect every qualifying candidate, take `dMin`, then among those with `Distance <= dMin + TieDistance` pick the smallest `RotationDeg`, ties by `Distance`. Delete the score and mismatch code and drop them from the log line.
- [x] **Step 4:** Run the same command. Expected: PASS. If another existing test now fails, report it with the pair it picked; change its expectation only if that pick follows the rule above.
- [x] **Step 5:** Commit `Snap joins the closest faces`.

### Task 2: Pure rotation helpers and undo gesture

**Files:**
- Create: `src/MapMaker.Format/Editing/RotationInput.cs`
- Modify: `src/MapMaker.Format/Editing/EditSession.cs`
- Test: `tests/MapMaker.Format.Tests/Editing/RotationInputTests.cs`

**Interfaces:**
- Consumes: `Quat`, `Vec3` (as used by `PoseMath.cs`)
- Produces:
  - `static float RotationInput.Scrub(float startDeg, float pixels, float snapStep)`: `start + pixels * 0.5`, snapped when `snapStep > 0`, wrapped to (-180, 180].
  - `static Quat RotationInput.TwistAbout(Quat delta, Vec3 axis)`: the part of `delta` that rotates about unit `axis`.
  - `void EditSession.BeginGesture()`, `void EditSession.EndGesture()`: while open, mergeable commands merge regardless of `MergeWindow`; the first command of a gesture never merges into one made before it.

**Security flag:** `none`

**Does NOT cover:** commands `TryMerge` cannot merge (add, delete, scale); they stay separate steps.

- [x] **Step 1: Write failing tests:**

```csharp
Assert.Equal(10f, RotationInput.Scrub(0f, 20f, 0f), 3);
Assert.Equal(15f, RotationInput.Scrub(0f, 26f, 15f), 3);
Assert.Equal(-175f, RotationInput.Scrub(175f, 20f, 0f), 3);
// TwistAbout(AngleAxis(90, Y), Y) == AngleAxis(90, Y); TwistAbout(AngleAxis(90, X), Y) == identity
// Gesture_merges_across_pauses: fake clock, two SetPose on one index 5 s apart inside a gesture -> one Undo restores the original
// Gesture_does_not_swallow_the_previous_move: move, BeginGesture, move at the same time -> two Undo steps
// After_EndGesture_the_window_applies_again: two moves 1 s apart -> two steps
```

- [x] **Step 2:** `dotnet test tests/MapMaker.Format.Tests --filter "RotationInput|EditSession"`. Expected: FAIL (does not compile).
- [x] **Step 3: Implement** the signatures above (`EndGesture` also clears the merge target).
- [x] **Step 4:** Same command. Expected: PASS.
- [x] **Step 5:** Commit `Add rotation input maths and undo gestures`.

### Task 3: Hand model

**Files:**
- Modify: `src/MapMaker/Editor/PlacementCursor.cs`, `UI/MapPanel.cs`, `UI/PalettePanel.cs`

**Interfaces:**
- Consumes: nothing
- Produces: `bool PlacementCursor.Holding` (mode is `Place` or a `Marker*`), `void PlacementCursor.Drop()` (mode `Select`, selection cleared).

**Security flag:** `none`

**Does NOT cover:** gamepad dropping; right mouse (it stays rotate).

- [x] **Step 1:** Initial `_mode` is `CursorMode.Select`.
- [x] **Step 2:** In `Tick`, a click in a marker mode places (as in `Place`) instead of calling `Pick()`. Esc order: cancel box, else cancel scale drag, else `Drop()` if `Holding`, else `Deselect()`.
- [x] **Step 3:** Paste, Duplicate and SelectAll set `Mode = CursorMode.Select` before adding/selecting, so the result is selected. Repeat (Ctrl+R) is unchanged.
- [x] **Step 4:** Remove the Place and Select buttons and their `SetOn` lines from `MapPanel`. Start, Finish and Podium call `Drop()` when their mode is already active.
- [x] **Step 5:** In `PalettePanel.Pick(id)`: if mode is `Place` and `CurrentPieceId == id`, `Drop()` (no recent push). The card highlight stays tied to `Place` mode.
- [x] **Step 6:** Update the doc comments and the "click it" toasts/logs that mention Select or Place modes. Build. Expected: `0 Error(s)`.
- [x] **Step 7:** Commit `Merge Place and Select into one hand model`.

### Task 4: Empty-hand movement

**Files:**
- Modify: `src/MapMaker/Editor/PlacementCursor.cs`

**Interfaces:**
- Consumes: `Holding` (Task 3)
- Produces: `bool PlacementCursor.EmptyHands` (`Mode == Select && Selection.Total == 0`)

**Security flag:** `none`

**Does NOT cover:** holding an item or moving a selection; grid taps and easing stay.

- [x] **Step 1:** When `EmptyHands` becomes true (deselect, drop, undo, delete, editor open), teleport the cursor to the current camera target (`_lastCamTarget`) with zero camera offset, so the camera does not move and `Position` is the focus point. `LocalCentre()` returns zero while empty.
- [x] **Step 2:** While `EmptyHands`: call `GridTaps` with `steps: false`, hold the grid in `OutputPose`, and set the shown pose to the output pose without `_ease`.
- [x] **Step 3:** Build. Expected: `0 Error(s)`.
- [x] **Step 4:** Commit `Move at constant speed with empty hands`.

### Task 5: Axis lock and reset

**Files:**
- Modify: `src/MapMaker/Editor/EditorInput.cs`, `PlacementCursor.cs`

**Interfaces:**
- Consumes: `RotationInput.TwistAbout` (Task 2), `Holding`, `EmptyHands`
- Produces: `void PlacementCursor.ResetRotation()`; `int EditorInput.LockAxisPressed` (0/1/2 for keys 1/2/3, else -1); `bool EditorInput.ResetRotationPressed` (key 0). Both read through `Key(...)`, so false while typing and without Ctrl.

**Security flag:** `none`

**Does NOT cover:** markers (no sphere; reset sets their yaw to 0); locking outside a sphere drag.

- [x] **Step 1:** Add the two input properties.
- [x] **Step 2:** While the sphere is on, `LockAxisPressed` toggles a locked world axis and shows a toast `Rotation locked to X` / `Rotation unlocked`. `SphereDrag` passes `GetGrabRotation`'s result through `TwistAbout` when locked. `EndSphere` clears the lock.
- [x] **Step 3:** `ResetRotation()`: no-op when `EmptyHands` or scale-dragging; otherwise turn about the centre so the held or primary rotation becomes identity (a group keeps relative rotations). One undo step for a selection; none while holding.
- [x] **Step 4:** Build. Expected: `0 Error(s)`.
- [x] **Step 5:** Commit `Add rotation axis lock and reset`.

### Task 6: Inspector rotation: held item, scrub, reset button

**Files:**
- Modify: `src/MapMaker/Editor/UI/InspectorPanel.cs`, `PlacementCursor.cs`
- Create: `src/MapMaker/Editor/UI/ScrubHandle.cs`

**Interfaces:**
- Consumes: `RotationInput.Scrub`, `BeginGesture`/`EndGesture` (Task 2), `Holding`, `ResetRotation()`
- Produces: `Vector3 PlacementCursor.HeldEuler`, `void PlacementCursor.SetHeldEuler(Vector3 euler)` (turns about the centre; markers use `euler.y` only); `ScrubHandle : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler` with `Action Began`, `Action<float> Dragged` (pixels since start), `Action Ended`; `Ended` also fires from `OnDisable`.

**Security flag:** `none`

**Does NOT cover:** position or scale scrubbing; editing several pieces at once (the fields edit the primary, as typing does).

- [x] **Step 1:** Add `HeldEuler` and `SetHeldEuler`.
- [x] **Step 2:** When `Holding`, the inspector shows the body with the title `HOLDING`, the item name and only the Rotation row (Y only for a marker), fed from `HeldEuler`; commits call `SetHeldEuler` and add no undo step.
- [x] **Step 3:** The Rotation row gets a draggable `X`, `Y`, `Z` label before each field (narrow enough to fit `Width = 330`). Drag: `BeginGesture`, then per move set that field to `Scrub(start, pixels, AngleOn ? AngleStep : 0)` and run the normal commit; `Ended` calls `EndGesture` once.
- [x] **Step 4:** Add a `Reset angles` button under the Rotation row calling `ResetRotation()`.
- [x] **Step 5:** Build. Expected: `0 Error(s)`.
- [x] **Step 6:** Commit `Scrub and reset rotation in the inspector`.

### Task 7: Test drive return, drive button, silent car

**Files:**
- Modify: `src/MapMaker/Editor/EditorController.cs`, `UI/MapPanel.cs`, `Editor/MapFiles.cs` (where `EditorUiActions.TestDrive` is assigned), `UI/HintsRow.cs`

**Interfaces:**
- Consumes: `EmptyHands` behaviour (Task 4)
- Produces: `EditorUiActions.DriveHere`

**Security flag:** `none`

**Does NOT cover:** other players' cars, ghost cars, music, ambience, UI sounds.

- [x] **Step 1:** In `ResumeEditing`, call `Session.Selection.Clear()` before `CreatePlacement`.
- [x] **Step 2:** Add `EditorUiActions.DriveHere`, deferred like `TestDrive`, calling `Drive.Start(fromCursor: true)`; button `Drive from here (F5)` next to Test drive. Check the row still fits the panel width.
- [x] **Step 3:** Add `private void SetCarMuted(bool muted)` using `Player.controller.effects.splitScreenAudioPlayers.Mute()` / `.UnMute()`. Call with true every Editing frame (`Mute` is a no-op when already muted), false in `SuspendForTestDrive` and `Exit`. Catch and log one warning; keep editing.
- [x] **Step 4:** Hints row: add `Esc` drop, `0` reset angles, `1/2/3` lock axis (in the rotate hints).
- [x] **Step 5:** Run both build commands. Expected: `0 Error(s)`. If the stub build fails on a missing type, regenerate with `build/make-stubs.ps1` and commit the changed stubs.
- [x] **Step 6:** Commit `Deselect after test drive, drive from here, mute the car`.

### Task 8: Docs and in-game checklist

**Files:**
- Create: `docs/notes/editor-controls-checklist.md`
- Modify: `thunderstore/README.md` (editor controls section)

**Interfaces:** Consumes: nothing. Produces: nothing.

**Security flag:** `none`

- [x] **Step 1:** Write the checklist: one checkbox per row of the spec's hand-model table and per bullet of its other behaviour sections, plus the five Review Focus lines.
- [x] **Step 2:** Update the README's controls text to the new behaviour (no Place/Select modes; Esc; 0; 1/2/3; drag X/Y/Z; Drive from here).
- [x] **Step 3:** `dotnet test tests/MapMaker.Format.Tests`. Expected: 0 failed.
- [x] **Step 4:** Commit `Document the new editor controls`. The user runs the checklist in game.
