# Editor controls checklist

In-game checks for `docs/specs/2026-12-28-editor-controls-design.md`. None of it can be run without the game.

**Setup.** Open the editor from **Map Maker** on the main menu, on a map with a few pieces and Start and Finish.
Watch `BepInEx/LogOutput.log` for `[Editor]` lines.

## Hand model

- [ ] The editor opens with empty hands. The Map panel has no Place or Select button.
- [ ] Picking a piece or trap in the palette, or pressing Start / Finish / Podium, puts it in hand. The Selection panel
      reads "HOLDING" and the hints row shows Place and Drop.
- [ ] Enter while holding a piece places it and keeps holding it; on a marker it sets (moves) it.
- [ ] A click while holding, on a piece or marker, drops the held item and selects it; on nothing it does nothing.
- [ ] Drive from here puts the car on whatever the screen centre looks at, facing the camera's way.
- [ ] Esc while holding drops it: empty hands, nothing selected.
- [ ] Clicking the held card, or the held marker's button, again drops it.
- [ ] With empty hands, click / Ctrl+click / box drag selects pieces and markers.
- [ ] Esc with a selection clears it.
- [ ] P (eyedropper) takes the piece under the mouse into hand, with its rotation, scale and surface.
- [ ] Ctrl+V and Ctrl+A while holding drop the held item and select the result. Ctrl+D duplicates a selection and
      selects the copy. While holding there is nothing selected, so Ctrl+D does nothing: say if it should drop instead.
- [ ] B and the Scale button need a selected piece (a toast otherwise); either one again leaves Scale.

## Empty-hand movement

- [ ] With nothing held or selected, W A S D and E / Q move the camera at a constant speed from the first frame: no
      grid steps, no grid snap, no ease. F cycles slow, standard, fast.
- [ ] Going from empty hands to holding or selecting, and back, never makes the camera jump, except that taking a
      marker that is already set does move the camera to it.
- [ ] With empty hands, holding rotate (RMB / Alt), the yaw / pitch keys and R turn nothing: the next piece picked is
      not rotated, and W A S D keep moving the camera while rotate is held.

## Closest-face snap (G)

- [ ] G joins the closest pair of faces. Among pairs about equally close (within 0.5 m), it takes the one that turns
      the piece least. A size or shape difference does not change which face wins.
- [ ] It never turns a piece more than 100 degrees, and snaps nothing out of range.
- [ ] **Judge this one.** Place an R004 slope (10 m long), yawed 90 degrees. Hold the same piece, same rotation, 10 m
      further along the slope axis past its low end, at the same height, and hold G. It now stands on the target's
      top face, turning about 63 degrees, because that face is about 1 m closer than the low end cap. Before, the two
      end caps met with no turn. Try it 1 m higher too. Which do you want?

## Rotation

- [ ] Dragging the X, Y or Z letter of the Rotation row changes that value (0.5 degrees per pixel, stepped with Angle
      snap on). One drag is one undo step. Typing still works.
- [ ] While holding a piece the fields show and edit its rotation (a marker: Y only), with no undo step.
- [ ] While the rotation sphere is held, 1 / 2 / 3 locks dragging to world X / Y / Z, with a toast naming the axis. The
      same key unlocks. Releasing the sphere ends the lock. Try it with Angle snap on and off.
- [ ] 0 and "Reset angles" zero the held item's or the primary selection's rotation about its centre. A group keeps its
      relative rotations. On a selection it is one undo step.

## Test drive

- [ ] Coming back from a test drive (and from Validate) nothing is selected; a held item stays in hand.
- [ ] A held piece taken with P, or mirrored with H / J / K, keeps its scale, surface and exact rotation across a test
      drive (try it with Angle snap on and a sphere-locked rotation).
- [ ] "Drive from here (F5)" does what F5 does.
- [ ] The three test buttons are on the third row of the Map panel and are all visible at your resolution.

## Car sounds

- [ ] The car is silent while editing.
- [ ] Sound comes back in a test drive, in Validate and after leaving the editor (also check a stock level).
- [ ] Music, ambience and UI sounds are unchanged.

## Review focus

- [ ] Empty the selection with undo (of a placement) and with Delete: empty hands start without the camera jumping.
- [ ] Cut a rotation label drag off with F5 (test drive) and with a selection change: the drag still ends, and the next
      Ctrl+Z undoes it in one step.
- [ ] Tab during a rotation label drag only collapses the palette: the drag carries on and ends on release.
- [ ] After the car is rebuilt while editing (change skin, respawn, restart the round) it is still silent.
- [ ] While typing in a text field, 0, 1, 2, 3 and Esc do nothing to the cursor.
- [ ] Esc, or a click in the world, that ends a text field edit does only that: nothing is dropped, deselected or
      placed. The keys work again right after.
- [ ] G between two road ends where another face is nearer joins the nearer face. Say if that is wrong in practice.
