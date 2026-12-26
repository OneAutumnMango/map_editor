# Editor tools: unfinished saves, restart, palette options, mirror, multi-select

Date: 2026-12-26. Branch: `editor-tools` (from `main` at 9fc531f). Status: approved in chat; written for review.

## Goal

Eight editor improvements requested after the 0.3.0 menu redesign:

1. Save a map without a finish. It shows as unfinished and can't be played.
2. R restarts a test drive at the start.
3. Piece selection: choose the number of columns.
4. Piece selection: choose the scroll speed.
5. Piece selection: expand, with the tree full height and the grid beside it.
6. H / J / K mirror across X / Y / Z.
7. Place and Select tools, multi-select (click, click again, Ctrl+click, Ctrl+A) and group moves.
8. Anchor snap moves from Ctrl to G, so shortcuts never snap.

## Non-goals

- R in real races. Time Trial keeps the game's R (rewind spot) on every level.
- Scaling several pieces at once. Scale acts on one piece.
- Marquee (drag-box) selection.
- Gamepad bindings for the new keyboard keys (H/J/K, N, Ctrl+A). The gamepad keeps LT for anchor snap.
- A new file field for "unfinished". A map is unfinished exactly when it has no finish marker.

## 1. Saving without a finish

- `MapFiles.Save` refuses on every validation error except `markers.finish`. A map whose only error is a missing finish saves.
- After such a save the toast reads: `Saved (unfinished: no finish marker, not playable yet)`.
- The format library gets `MapFileRules.IsUnfinished(MapDocument doc)`. It is true when `doc.Markers?.Finish == null`.
- `MapValidator` is unchanged. Unfinished maps still fail validation, so every build path except the editor override refuses them: races, clients and test drive. Test drive already refuses without a finish.
- **Level select.** `CustomLevels.Sync` puts unfinished maps in `LevelManager.lockedLevels`, after the stock locked levels, not in `levels`.
  - The game draws locked levels greyed out, plays its locked sound, and can't start them (`LevelSelect` lines 386, 423 and 625–640).
  - While an unfinished map's entry is shown, the locked label (`isLockedLevelLabel`) reads `Unfinished`. A Harmony postfix sets it after the game writes its localized text.
  - A client session gets neither list, as today.
  - `CustomLevels.Stock` and the host lookup keep excluding map entries from both arrays.
- **Edit Map.** The subtitle adds ` · unfinished`, so it reads `N pieces · scenery X · unfinished`.
- **Discovery.** The scanner already lists maps that fail validation as broken. An unfinished map, one whose only error is a missing finish, must be listed as a normal map with an `Unfinished` flag. Maps with any other error stay broken.

## 2. R restarts the test drive

- During test drive, pressing R on the keyboard calls `TestDrive.Restart()`.
- It does what a fresh test drive from the start does:
  - puts the car at the start marker,
  - resets the race objects, the checkpoints and the timer,
  - clears the replay trail of the aborted run.
- The toast reads `Restarted at the start`.
- The game's `SetRewindSpot` runs on the same R in Time Trial. While a test drive is running, a Harmony prefix on `SphereCarController.SetRewindSpot` skips it, so only the restart happens. Outside a test drive the prefix does nothing, so real races keep the game's R.
- The hints row in test drive lists `R Restart`.

## 3–5. Piece selection options

An options row sits under the palette header: `Columns − N +` · `Scroll − N +` · `Expand`.

- **Columns:** 2 to 6, default 3.
  - The card width is fitted to the grid's width: `(gridWidth − padding − spacing·(n−1)) / n`.
  - The card height keeps today's ratio (150 / 116). The thumbnail size follows the card width.
- **Scroll speed:** 5 steps, default 3. Each mouse-wheel notch moves the list 20, 40, 70, 110 or 160 pixels (the ScrollRect's own wheel scrolling is off, because it scaled the raw wheel delta and jumped from top to bottom). It applies to both the card grid and the tree. The Expand button shows an arrow: > to expand, < to contract.
- **Expand:** a toggle, off by default.
  - Off: today's layout, with the tree (250 px) above the grid in a 410 px-wide panel.
  - On: the panel is `2 × Width` wide. The tree takes the left column at full panel height (below header, search and options). The card grid takes the right column at the same height.
  - Columns apply to the grid in both layouts.
- **Remembered:** three BepInEx config entries in section `Palette`: `Columns` (int, 3), `ScrollSpeed` (int, 3) and `Expanded` (bool, false). They are read when the panel is built and written when changed.
- Changing an option relays out the panel in place. It keeps the search text, the tree expansion and the scroll position as far as possible.

## 6. Mirror (H / J / K)

- H, J and K mirror across X, Y and Z, in world axes. They are keyboard keys, ignored while typing in a text field and with Ctrl held.
- **One piece selected, or the cursor's held piece in Place:**
  - Negate scale component 0, 1 or 2 (X / Y / Z). The piece's local axes are used, which equals world when unrotated. The piece's visual centre stays put (as with the scale tool), so it is one `SetTransform`.
  - The held piece in Place mode flips the scale the next place will use.
- **Several selected:** mirror the arrangement across a plane through the group centre, using a world-axis plane.
  - For each piece, the position is reflected (M is the world reflection).
  - The rotation R becomes `M · R · F_i` and local scale `i` is negated, where `F_i` flips local axis `i`. That product is a proper rotation for any `i`, and the piece's world transform is exactly the mirror image for any rotation. `i` is the local axis best aligned with the mirrored world axis, so 90°-step pieces keep their rotation.
  - The math lives in `PoseMath.Mirror(...)` in the format library, with unit tests.
  - It is one composite command, so one undo step.
- The toast reads `Mirrored across X` (or Y / Z).
- Negative scale is already valid (`MapValidator` only refuses zero, NaN and ∞).

## 7. Place and Select tools, multi-select, group moves

**Modes.** `CursorMode` becomes `Place, Select, Scale, MarkerStart, MarkerFinish`. `Select` replaces `MoveSelected`. The Mode bar buttons are `Place`, `Select`, `Scale`, `Start` and `Finish`.

**Place.**
- The held piece follows the cursor. Left click places it, and so does Enter, as today.
- Clicking never selects anything. Clicking UI never places.
- While rotating (rotation sphere held), LMB stays the sphere's Grab.

**Select.**
- Clicking a piece makes the selection that piece alone, and the cursor drives the selection (the old move behaviour).
- Clicking a selected piece again removes it from the selection.
- Clicking empty space clears the selection and stays in Select.
- Ctrl+click toggles a piece in or out of the selection, keeping the rest.
- Ctrl+A selects every piece. It works in any tool and switches to Select.
- Escape clears the selection (as today, after cancelling a scale drag).

**Selection model.**
- `EditSession.Selected` (`int?`) is replaced by `EditSession.Selection`, an ordered set of piece indexes in which the last added is the "primary".
- It has `Primary` (`int?`), `Set(int)`, `Toggle(int)`, `SelectAll()`, `Clear()` and `Contains(int)`.
- Inserts and removals keep each index on its piece, as `Selected` does today. Out-of-range entries drop.
- All current users of `Selected` move to `Selection` or `Primary`: panels, copy, delete, duplicate, scale, the surface picker and the highlight.

**Group move.**
- The cursor drives a pivot at the selection's centre, the centre of the pieces' world bounds.
- Every selected piece keeps its offset from the pivot. Turning (R, the numpad, the rotation sphere) rotates the offsets and each piece's rotation about the pivot.
- A move or turn is committed as one composite command of `SetPose`s, merged within the session's merge window as single moves are today. One undo step restores every piece.
- Anchor and surface snap use the primary piece. The others follow by the same delta.

**Group actions.**
- Delete removes every selected piece, in one undo step.
- Ctrl+C copies every selected piece. Paste and Ctrl+D (duplicate) keep their relative layout, and the new pieces become the selection.
- H/J/K mirror the group (section 6).
- The surface picker applies to every selected piece.

**Scale.**
- Scale acts on the primary piece only. With several selected, entering Scale keeps only the primary selected and shows the toast `Scale works on one piece: kept the last one clicked`.

**Feedback.**
- Every selected piece gets the existing selection highlight.
- The Selection panel shows the primary piece's details. With more than one piece, its title reads `N pieces selected` and per-piece fields (scale) are disabled.

**Composite command.** `Commands.cs` gains `Batch : IEditCommand`, a list of commands done in order and undone in reverse, with one `EditChange` list. A merge applies when two consecutive batches are pose-only edits of the same index set.

## 8. Snap key G

- Anchor snap is held on G on the keyboard, instead of Ctrl. The editor stops reading the game's `EnableAnchorSnap` keyboard binding. It keeps that action's gamepad binding (LT), and adds a G key check of its own.
- The grid toggle moves from G to N. The toolbar Grid button is unchanged.
- With Ctrl held, nothing snaps, so Ctrl+A, C, V, D, S and Z are plain shortcuts.
- Shift (surface snap) is unchanged.

## Keys after this change (editor, keyboard)

| Key | Action |
|---|---|
| LMB | Place: place · Select: select / deselect |
| Ctrl+LMB | toggle a piece in or out of the selection |
| Ctrl+A | select all |
| G (hold) | anchor snap |
| Shift (hold) | surface snap |
| N | grid on/off |
| H / J / K | mirror X / Y / Z |
| R | turn 90° (editor) · restart (test drive) |

The hints row and `docs/notes/editor-test-checklist.md` list these keys. The CHANGELOG gets a 0.4.0 entry.

## Error handling

- Unfinished maps never reach a race build: validation still fails on them, and only the editor override builds incomplete maps (unchanged from 0.3.0).
- Unfinished maps never reach a client: client sessions get no map entries at all.
- Mirror and group edits go through commands, so a failure leaves the document unchanged, and undo is exact.
- `Restart` is refused, with a toast, outside test drive or while the finished-run recap is up (the same reasons `Start` checks).
- Palette options clamp out-of-range config values to their ranges.

## Testing

Unit tests in `MapEditor.Format.Tests`:
- `IsUnfinished`.
- Save acceptance with only the finish missing, through a pure helper that filters validation errors.
- Every `Selection` operation, including index shifts on insert and remove.
- `Batch` do, undo, redo and merge.
- `PoseMath.Mirror` for single pieces and groups (reflections of positions and 90°-step rotations; mirroring twice is the identity).
- The group-move offset math, through a pure helper.

In game, using the checklist:
- unfinished map greyed out in Time Trial and Edit Map;
- R restart in test drive while R in a real Time Trial still sets a rewind spot;
- palette options persist across restarts;
- expand layout;
- mirror visuals, including on box-collider pieces (drive over a mirrored piece);
- click, re-click and Ctrl+click selection; Ctrl+A; group move and turn with undo;
- G snap with Ctrl shortcuts not snapping.

## Risks

- **Mirrored colliders.** Negative scale on a BoxCollider makes Unity use its absolute size. This works, but logs a warning in some versions. Mesh colliders flip their winding. Checked in game; if a piece type misbehaves, it is listed in the checklist.
- **Selection refactor reach.** `Selected` is used across the editor. It is done as the first task, with no behaviour change (one-element selection), and reviewed before the multi-select behaviour builds on it.
- **Locked level count.** `LevelSelect` sizes its entries as `levels + 1 + lockedLevels` (line 386). Adding entries to `lockedLevels` must be done before the level select is built, the same moment `levels` is rebuilt today.

## Round 2 (after the first in-game test)

- **Selecting never moves anything.** Until the first input, a selected piece or marker is drawn at its saved pose (grid and angle snap wait for the first move, turn or snap).
- **Grid-step taps.** With the grid on, a W A S D E Q press shorter than 0.2 s moves exactly one grid step (horizontal along the grid axis nearest the camera direction). Holding moves smoothly.
- **Load focuses the map.** Load takes the cursor and camera to the map's start marker (else its first piece). New is unchanged.
- **Test drive.** Restart (and every start) refills dashes and jumps. I / O toggle infinite jumps / dashes (config `[TestDrive] InfiniteJumps`, `InfiniteDashes`), shown as clickable buttons on the test-drive strip. Test drive only.
- **Markers in the selection.** Start and Finish can be clicked in Select, are included in Ctrl+A, and move and turn with a group in one undo step. Delete, copy and mirror act on pieces only. Checkpoints and the podium are not selectable.
- **Palette.** Scroll speed defaults to 2; the Expand button is an arrow (> expand, < contract).
