# Editor controls: one mode, snap, rotation, test drive

Date: 2026-12-28. Base: `main` (0.7.0).

## Scope

1. Merge Place and Select into one hand-based model.
2. Constant-speed cursor movement with empty hands.
3. G snap joins the closest faces.
4. Rotation: scrubbable fields, sphere axis lock, reset.
5. Nothing selected after a test drive.
6. "Drive from here" button.
7. Car sounds muted while editing.

## Non-goals

- Gamepad binding for dropping the held item, axis lock or reset.
- Scrubbing position or scale fields.
- Placing the car at a clicked spot, or with full rotation (test drive keeps yaw only).
- Changing movement or easing while an item is held or a selection is moved.

## Behaviour

### Hand model

The internal `CursorMode.Place` / `Marker*` states mean "holding an item"; `Select` means "empty hands". The user never picks a mode, and the Place and Select buttons are removed.

| Action | Result |
|---|---|
| Pick a piece or trap in the palette, or press Start / Finish / Podium | It is in hand |
| Click or Enter while holding a piece | Places it, still holding |
| Click or Enter while holding a marker | Sets (moves) it, still holding |
| Esc while holding | Drops it (empty hands, nothing selected) |
| Click the held card or marker button again | Drops it |
| Click / Ctrl+click / box drag with empty hands | Selects, as Select does today |
| Esc with a selection | Clears it |
| P (eyedropper) | Takes the piece under the mouse into hand |
| Ctrl+V, Ctrl+D, Ctrl+A | Drops the held item and selects the result |
| B (scale) | Needs a selected piece, as today |

The editor opens with empty hands.

### Empty-hand movement

With empty hands and nothing selected, WASD and E/Q move the camera focus at `MoveSpeed` from the first frame: no grid taps, no grid output snap, no ease. F cycles the speed as today.

### Closest-face snap (G)

`FaceSnap.Join` ranks face pairs by distance. Among pairs within 0.5 m of the nearest, the smallest turn wins. Size/shape mismatch no longer affects the ranking. The turn cap (`FaceSnap.MaxRotation`) and the snap range stay.

### Rotation

- Dragging the X, Y or Z label (new) of the inspector's Rotation row horizontally changes that Euler value (0.5° per pixel; angle snap applies when on). One drag is one undo step. Typing still works.
- The inspector's rotation fields also show and edit the held item (a marker: Y only). Editing the held item adds no undo step.
- While the rotation sphere is held, 1 / 2 / 3 locks it to world X / Y / Z (dragging turns about that axis only); the same key unlocks. The lock ends when the sphere is released. A toast names the axis.
- `0` or a "Reset angles" button zeroes the held item's or the primary selection's rotation (a group keeps its relative rotations), turning about the centre; for a selection, one undo step.

### Test drive

- Returning (including from Validate) clears the selection. The held item stays.
- A "Drive from here (F5)" button does what F5 does: the car drops at the cursor, which with empty hands is the camera focus.

### Car sounds

The player's car is silent while the editor mode is Editing. Sound returns for test drives, Validate and on leaving the editor. Other audio (music, ambience, UI) is unchanged.

## Architecture

| Unit | Change |
|---|---|
| `Editor/PlacementCursor.cs` | State transitions, empty-hand movement, axis lock, reset |
| `Editor/UI/PalettePanel.cs`, `MapPanel.cs`, `HintsRow.cs` | Remove mode buttons, palette toggle-off, updated hints, drive button |
| `Editor/UI/InspectorPanel.cs` | Label scrub, held-item rotation, reset button |
| `Editor/EditorInput.cs` | 0, 1, 2, 3 keys |
| `Editor/EditorController.cs` | Clear selection on resume, mute on enter/resume, unmute on suspend/exit |
| `MapMaker.Format/Editing/FaceSnap.cs` | New ranking |

Pure logic (face ranking, scrub value, axis-locked angle) goes in `MapMaker.Format` so it can be unit tested.

## Error handling

If muting fails, log one warning and keep editing with sound.

## Testing

- Unit tests: new `FaceSnap` ranking (update existing expectations in `FaceSnapTests.cs`), scrub value, axis-locked angle.
- In-game checklist: each row of the hand-model table, empty-hand movement, scrub and undo, axis lock, reset, test drive return, silence in the editor and sound in test drive and stock levels.

## To verify during planning

- How to mute the car: the game may rewrite volumes every frame, and pooled audio players may not be children of the car. This may need a Harmony patch.
- 0, 1, 2, 3 are unbound in the game's `ObstaclePlacement` action map.
