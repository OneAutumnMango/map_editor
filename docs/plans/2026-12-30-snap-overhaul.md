# G Snap Overhaul Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers-optimized:subagent-driven-development (recommended) or superpowers-optimized:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** G snap considers only joint faces, ranks by distance plus turn, lets X step through joints, and stops lagging.
**Architecture:** `FaceSnap` (pure, `MapMaker.Format`) gains a joint-face filter, a ranked choice list and a small cycle index. `FaceProbe` applies the filter before caching. `PlacementCursor` builds the list only when something changed and shows the cycled entry.
**Tech Stack:** C#, BepInEx 5 / Unity (plugin), xUnit (`tests/MapMaker.Format.Tests`).
**Spec:** docs/specs/2026-12-30-snap-overhaul-design.md
**Assumptions:**
- Joint faces are square to the piece's pose axes; a road end at another angle will NOT be a snap target.
- `_outPos`/`_outRot` are identical frame to frame while there is no input; if they are not, the list is rebuilt every frame and only the filter reduces lag.

## Global Constraints

- Joint face: normal within 5° of +/-X, +/-Y, +/-Z and plane within 0.05 m of the piece's bounds on that side. None: the 8 largest faces.
- Score: `distance + 2 m * (turn / 45°)`. Automatic choices turn 45° or less; nothing turns more than 100°.
- List: automatic by score, then the rest by score; poses within 0.01 m and 1° deduplicated; at most 16; entries moving the piece more than `SnapRange` dropped first.
- Reach, `FrontMargin`, lowest-corner anchoring and `SnapRange` unchanged.
- Cycle key X (not with Ctrl). Gamepad LT: new ranking, no cycling.

## Review Focus

- A road end that is not square to the piece axes (banks, junctions) has no joint face. Expected: still joinable; checked in Task 4.
- X pressed with no choices: nothing happens, no exception (Task 2 test).
- Only 45-100° choices: no preview until X; releasing G without X moves nothing (Task 2 test, Task 4 check).
- A target piece edited, deleted or undone while G is held: the list is rebuilt, no stale index (Task 3).
- Stretched or mirrored pieces (negative scale) keep their end faces (Task 4 check).

---

Run all commands from `map_editor/`. Test command: `dotnet test tests/MapMaker.Format.Tests --filter FaceSnap`.

### Task 1: Joint-face filter

**Files:**
- Modify: `src/MapMaker.Format/Editing/FaceSnap.cs`, `src/MapMaker/Editor/FaceProbe.cs`
- Test: `tests/MapMaker.Format.Tests/Editing/FaceSnapTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: `public static List<FacePatch> FaceSnap.JointFaces(IReadOnlyList<FacePatch> faces)`; constants `JointAngleDeg = 5f`, `JointPlaneTol = 0.05f`, `JointFallback = 8`.

**Security flag:** `none`

**Does NOT cover:** faces angled more than 5° from the piece axes, or set back more than 0.05 m from the bounds.

Bounds are the min/max of every face's `Corners`. A face on side `d` (the axis direction nearest its normal) qualifies when the max of `dot(corner, d)` over all corners of all faces minus `dot(face.Centre, d)` is at most `JointPlaneTol`.

- [ ] **Step 1: Write failing tests** (use the existing `BoxMesh` / `Faces` helpers)
  - `Joint_faces_keep_all_six_box_faces`: box (2,1,4) → `JointFaces` count 6.
  - `Joint_faces_drop_inner_faces`: meshes of box A (0,0,0)-(10,1,10) and box B (0,1,0)-(10,2,1) combined (a road with one border). The +Y face at y = 1 is absent; the +Y face at y = 2 and both +X end faces are present.
  - `Joint_faces_drop_angled_faces`: `Slope()` (45° slab) together with its pose frame → the faces whose normal has `|Y| ≈ 0.707` are absent from the result, the two X sides are present.
  - `No_joint_face_falls_back_to_the_largest_eight`: box mesh rotated by `Quat.AngleAxis(30f, Y) * Quat.AngleAxis(30f, X)` → result count 6 (all faces, fewer than 8), largest area first.
- [ ] **Step 2: Run, expect** a compile failure: `JointFaces` not defined.
- [ ] **Step 3: Implement** `JointFaces`; in `FaceProbe.Get`, apply it to `list` (all sources, including the exception fallback) before `Cache[key] = list`, and when `Plugin.DebugSnapLog.Value` log `[Editor] faces: '<id>' N joint faces of M`.
- [ ] **Step 4: Run tests, expect PASS.** Then `dotnet build MapMaker.sln -c Release`, expect 0 errors.
- [ ] **Step 5: Commit** `Snap: only joint faces`

### Task 2: Ranked choices and cycle index

**Files:**
- Modify: `src/MapMaker.Format/Editing/FaceSnap.cs`
- Create: `src/MapMaker.Format/Editing/SnapCycle.cs`
- Test: `tests/MapMaker.Format.Tests/Editing/FaceSnapTests.cs`

**Interfaces:**
- Consumes: existing `FacePatch`, `FacedPiece`, `AnchorFit`, `JoinInfo`.
- Produces:
  - `public readonly struct SnapChoice { AnchorFit Fit; float Distance; float RotationDeg; float Score; bool Auto; }` (get-only properties).
  - `public static List<SnapChoice> FaceSnap.Rank(Vec3 pos, Quat rot, IReadOnlyList<FacePatch> moving, IReadOnlyList<FacedPiece> targets, float maxDistance, float maxMove, out JoinInfo info)`; constants `AutoTurn = 45f`, `TurnCost = 2f` (metres per `AutoTurn`), `MaxChoices = 16`.
  - `public sealed class SnapCycle { IReadOnlyList<SnapChoice> Choices; int Index; SnapChoice? Current; void Reset(IReadOnlyList<SnapChoice> choices); bool Next(); }`

**Security flag:** `none`

**Does NOT cover:** remembering the cycled entry after the list is rebuilt (the index resets).

Rules: `Auto` is `turn <= AutoTurn + TieRotation`. `maxMove` compares with `|Fit.Pos - pos|`. `Join` keeps its signatures and returns the first `Auto` choice of `Rank(..., maxMove: float.PositiveInfinity)`, else null, setting `info.Distance` / `info.RotationDeg` from it. Remove `TieDistance`. `Reset` sets `Index = 0` if the first choice is `Auto`, else -1. `Next` returns false on an empty list, otherwise `Index = (Index + 1) % Count`.

- [ ] **Step 1: Write failing tests**
  - `Rank_orders_automatic_choices_by_distance_plus_turn`: targets `Facing(45f, 0.1f)`, `Facing(0f, 3.0f)`, moving face as in `JoinFacing` → `[0].Fit.Target == 1`, `[1].Fit.Target == 0`, both `Auto`, `[1].Score` within 0.01 of 2.1.
  - `Turns_over_45_degrees_are_listed_but_not_automatic`: single target `Facing(70f, 0.1f)` → `Rank` has 1 entry with `Auto == false`; `Join` returns null.
  - `Rank_drops_moves_beyond_max_move`: `Facing(0f, 3.0f)` with `maxMove = 2f` → empty.
  - `Rank_drops_duplicate_poses`: the same `Facing(0f, 0.4f)` target twice → 1 entry.
  - `Rank_keeps_at_most_sixteen`: 30 copies of `Facing(0f, 0.1f)` each shifted by `0.05f * i` in Y downwards → 16 entries.
  - `Cycle_starts_on_the_automatic_choice_and_wraps`: two `Auto` choices → `Index` 0, `Next` → 1, `Next` → 0.
  - `Cycle_without_automatic_choice_shows_nothing_until_next`: one non-auto → `Current` null; `Next` true, `Current` not null.
  - `Cycle_of_nothing_stays_empty`: `Next` false, `Current` null.
- [ ] **Step 2: Update existing tests for the new ranking**
  - `The_closest_pair_wins_even_when_it_needs_a_turn` → rename `A_joint_needing_no_turn_beats_a_closer_one_at_45_degrees`: `Target == 1`, `RotationDeg < 0.1f`; drop the `TieDistance` assertion.
  - `Within_half_a_metre_the_smallest_turn_wins` → rename `A_smaller_turn_beats_a_slightly_closer_pair`; assertions unchanged.
  - `Outside_half_a_metre_distance_wins` → rename `A_much_closer_pair_beats_a_smaller_turn`: targets `Facing(0f, 3.0f)`, `Facing(45f, 0.1f)`; assertions unchanged.
  - `Twist_is_the_smallest_that_lines_the_edges_up`: use 30° (expects identity at (0,0,4)) and 150° (expects 180° at (2,1,4)).
  - `R004_ghost_ten_metres_past_the_low_end_takes_the_closer_top_face` → rename `..._takes_the_low_end_cap`: `Distance` = `5 + lift`, `RotationDeg < 0.1f`, face normal `rot * (0,0,-1)`.
  - `Reversed_ghost_joins_an_end_cap_with_the_least_turn` → rename `Reversed_ghost_can_reach_the_top_end_cap`: use `Rank(..., maxMove: float.PositiveInfinity)`; assert some entry has `FaceNormal` ≈ `Up45` and `RotationDeg <= FaceSnap.MaxRotation`.
- [ ] **Step 3: Run, expect** compile failure on `Rank` / `SnapCycle`.
- [ ] **Step 4: Implement** `Rank` (the current `Join` loop plus sort, filter, dedupe, cap) and `SnapCycle`.
- [ ] **Step 5: Run tests, expect PASS.** If any other existing test changes outcome, stop and report it with the chosen face and turn; do not edit its expectation.
- [ ] **Step 6: Commit** `Snap: ranked joints with a turn cost and cycle index`

### Task 3: Editor integration, X key, lag

**Files:**
- Modify: `src/MapMaker/Editor/PlacementCursor.cs`, `src/MapMaker/Editor/EditorInput.cs`, `src/MapMaker/Editor/UI/HintsRow.cs`

**Interfaces:**
- Consumes: `FaceSnap.Rank(pos, rot, moving, targets, FaceSnap.MaxDistance, SnapRange, out info)`, `SnapCycle.Reset/Next/Current/Index/Choices`.
- Produces: `public bool EditorInput.NextJointPressed`.

**Security flag:** `none`

**Does NOT cover:** cycling from a gamepad; cycling while the rotation sphere is on (no snap then, as today).

- [ ] **Step 1: Input.** Add `NextJointPressed => Key(k => k.xKey.wasPressedThisFrame && !Ctrl(k))`. Make `ResetGhostsPressed` also false while `Key(k => k.gKey.isPressed)`.
- [ ] **Step 2: Cache.** In `AnchorSnap`, keep a `SnapCycle _cycle` and the inputs it was built from: `_outPos`, `_outRot`, moving id, moving scale, and a `_snapDirty` flag. Rebuild (collect targets, `Rank`, `Reset`) only when one differs or the flag is set. Set the flag in `OnSynced` and wherever `_anchorLogKey = NoLogKey` is set because G is not held. Compare `_outPos`/`_outRot` as they are before the snap overwrites them.
- [ ] **Step 3: Cycle and apply.** `if (_in.NextJointPressed) _cycle.Next();` then, if `_cycle.Current` has a value, set `_outPos`, `_outRot`, `_anchorPos`, `_anchorRot`, `_anchorLive`, `_anchorFace` from it as today; otherwise leave them (no preview, release moves nothing). The `SnapRange` check inside `AnchorSnap` moves into `Rank`; drop `FarKey` and its log line.
- [ ] **Step 4: Log.** The log key also mixes in `_cycle.Index`. `LogAnchorOutcome` takes the current choice; with `DebugSnapLog` it prints `choice i/n, distance, turn`. When the list has entries but none is shown, log `[Editor] anchor snap: only joints needing over 45° (press X)`.
- [ ] **Step 5: Hints.** After the `Snap` line in `HintsRow.cs`: `Fixed("Next joint", K(kb?.gKey, "G"), K(kb?.xKey, "X"));`
- [ ] **Step 6: Verify.** `dotnet build MapMaker.sln -c Release` → 0 errors; `dotnet test tests/MapMaker.Format.Tests` → all pass.
- [ ] **Step 7: Commit** `Snap: X steps through joints; rebuild only on change`

### Task 4: Docs and in-game check

**Files:**
- Modify: `thunderstore/README.md`, `thunderstore/CHANGELOG.md`
- Create: `docs/notes/snap-test-checklist.md`

**Interfaces:**
- Consumes: the behaviour from Tasks 1-3.
- Produces: nothing.

**Security flag:** `none`

- [ ] **Step 1: README.** Under the row `| Anchor snap to a neighbouring piece (hold) | G | LT |` add `| Next snap joint (while holding G) | X | |`.
- [ ] **Step 2: CHANGELOG.** Above `## 1.2.1` add:

```markdown
## Unreleased

- Snap (G) joins only the ends and outer sides of pieces, and prefers joints that don't turn the piece. It no longer turns a piece more than 45° on its own.
- Press X while holding G to step through the other joints.
- Snap is much faster with large pieces.
```

- [ ] **Step 3: Checklist.** Write these items to `docs/notes/snap-test-checklist.md`, with `DebugSnapLog = true`:
  - Straight, curve (R20, R30), S-bend, slope, banked curve, bank transition, junction, tunnel bend, standalone border: every road end is reachable with G + X.
  - Curve to curve and wall to wall join flush; a mirrored (H/J/K) and a stretched piece too.
  - A joint needing 90°: nothing until X; releasing G without X moves nothing.
  - Ctrl+Z while holding G: one undo, no snap; preview follows the change.
  - X while holding G does not restart the replay; X alone does.
  - LT still snaps.
  - Hold G beside large curves and move: frame rate holds. Note any hitch on the first G near a new piece type.
- [ ] **Step 4: Commit** `Snap: docs and checklist`
- [ ] **Step 5: Hand the checklist to the user** to run in game; fix what fails.
