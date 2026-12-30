# Editor manual test checklist (0.2.0)

Built from the test lists of tasks E1 to E5. None of it can be run without the game.

**Setup.** Solo time trial on a stock level unless a step says otherwise. Watch `BepInEx/LogOutput.log` for
`[Editor]` lines. Saved maps are in `BepInEx/config/MapMaker/maps`. The log should show `MapMaker 0.2.0 loaded`.

## 1. Open, close, refusals

- [ ] At the main menu, F7 shows a toast "Can't open the editor: ..." that fades after about 4 s. Nothing changes.
- [ ] In a race, F7 opens the editor: the car stops and ignores driving input, the cursor stays visible, the camera
      orbits the ghost, and the race HUD is hidden (no control hints, timer or camera hints).
- [ ] F7 again: all panels go, the HUD returns, the camera and controls go back to driving, the cursor hides.
- [ ] Enter while driving fast, then exit: the car resumes its motion and does not fall through the road.
- [ ] On a slope, leave the editor open for 10 s: the car does not creep or die.
- [ ] F7 on a dead or finished car is refused with a reason.
- [ ] While editing, restart the time trial: the car is parked at its new place and the editor keeps control. On
      exit the car does not lurch with old speed.
- [ ] While editing, quit to the menu: no exceptions, menus work, and the next race gives a fresh session.
- [ ] Online host and online client: F7 is refused.
- [ ] Party mode: F7 is refused in the selection and placement phases, and an open editor closes itself when the
      placement phase starts.

## 2. Camera and movement

- [ ] Moving the mouse does not orbit; holding MMB does, with no drift after release. Numpad 8/2 pitch.
- [ ] The wheel zooms in and out (about 15% per notch); numpad +/- zoom smoothly. The wheel over a panel scrolls the
      panel and does not zoom.
- [ ] W/A/S/D move the ghost relative to the camera, E/Q move it up and down; F cycles slow, standard, fast.
- [ ] R makes a quarter turn; numpad 7/9 yaw, 1/3 pitch. With a large piece whose pivot is a corner (a long road
      piece), each of these turns it about its middle: the middle stays where it was. The same for a scaled piece
      selected with empty hands.
- [ ] Hold RMB (or Alt) while holding a piece: the game's rotation sphere appears round the ghost, the camera stops orbiting
      (also with MMB, numpad 4/6/8/2 and the right stick), and W/A/S/D do not move the ghost. Moving the mouse moves
      the grab marker over the sphere; holding LMB (or Space) and moving turns the ghost freely about its middle.
      Releasing RMB hides the sphere; LMB with RMB held never selects or deselects a piece.
- [ ] Sphere on a selection: drag a selected piece, release RMB: the piece keeps the pose, and one Ctrl+Z undoes the
      whole drag. Holding RMB mid-drag and pressing a top bar button (Scale, Start), pressing F5, or pressing F7 keeps the drag.
- [ ] R turns smoothly (speeds up, slows down, no overshoot and settle back) in about 0.4 s, about the middle.
      Pressing R again mid-turn carries on smoothly from where the piece is to the next quarter (no snap).
- [ ] Camera: R, numpad yaw/pitch, the sphere and inspector rotation edits never move the camera. W/A/S/D, E/Q
      and Shift/G snaps carry it along. Clicking another piece, Ctrl+Z / Ctrl+Y and changing the palette piece
      leave the camera exactly where it is (no jump, orbit or zoom change), and so does dropping the held piece.
      Taking the Start/Finish marker still takes the camera to the marker. After a test drive
      (F7) the camera and ghost come back where they were, also while holding a marker or nothing.
- [ ] The selected piece glows yellow (pulsing), also in Scale, and follows a drag; flat road tops show no
      flicker (the glow sits about 3 cm outside the piece). It goes on deselect (click
      the sky), Delete, undo of the placement, test drive and F7. Clicking through the glow still picks, anchor snap
      against the selected piece stays flush, and palette thumbnails never show the glow.
- [ ] Grid on: R, numpad yaw/pitch and the sphere keep the piece's middle in place (no re-snap jump); the next
      W/A/S/D move snaps it to the grid again.
- [ ] Sphere with Angle snap on: the ghost turns in steps while dragging and keeps the snapped angle; its middle
      does not jump.
- [ ] Holding the Start or Finish marker: holding RMB and moving the mouse (or A/D) yaws the marker, no sphere.
- [ ] Inspector: change only a rotation value of a corner-pivoted piece: it turns about its middle (its position
      fields change); change position and rotation together: the typed position is kept.
- [ ] Shift drops the ghost onto the surface below.
- [ ] Gamepad: left stick moves, right stick orbits, Start (one press) places.
- [ ] (E8) R yaws, Shift+R pitches and Alt+R rolls by 90°, each a smooth 0.4 s accelerate/decelerate turn with no
      overshoot, about the piece's middle; the camera does not move. Pressing again mid-turn continues smoothly.
      Shift+R does not drop the piece onto the surface; Alt+R does not show the rotation sphere (Alt alone still
      does, and orbiting works again after Alt+R). Try holding, selected and in Scale, with Grid on and off.
- [ ] (E8) Anchor snap joins the closest faces: place a 45° slope, bring a second identical slope near its top end and
      hold G: a yellow slab covers the top end cap and the second slope continues it as one straight, even 45° slope
      (no step, no kink, no gap). Release G: it stays. Then flat road against flat road (end to end, flush), a
      small block against a tall one (bottoms line up, not centred), a piece twisted a little (it turns the least that
      lines the edges up), a scaled piece and a yawed target. Holding G and moving jumps to the best pair of faces
      (closest lowest corners within about 4 m, or 1.2 x the face diagonal for big faces; among pairs within 0.5 m of the
      closest, the least turn; sizes and shapes do not matter; never more than 100° of turn): a ghost in the same orientation dropped a
      few metres past either end of a slope continues it without turning; a reversed ghost turns the least it needs. The log lists each piece's faces once ("faces: '<id>' N planar
      faces (mesh|rays|box: ...)"); stock pieces should say "rays" (their meshes are unreadable, so their colliders are
      ray-cast); "box" means no colliders either. While G is held the log notes which piece and face it joins, once
      per change. With `[Editor] DebugSnapLog = true` it also gives the distance and turn or why nothing
      snapped, one line per near piece (pairs behind, beyond reach, over the turn cap, ok), and dumps each piece's faces
      once ("faces of '<id>' ...": centre, normal, half sizes, area); with it off, none of that is logged. A 10 m R004 slope dropped 10 m past another's low end at
      the same height snaps onto its top face, with a turn (the top face is closer than the low end cap). Report a joint that lands off (name both
      pieces).
- [ ] (E8) Camera re-centre: select a piece far from the screen centre: the camera does not move. Press W (or R,
      Shift, G snap, a scale drag): the camera glides to the piece's centre in about 0.4 s, then follows it; MMB
      orbit turns around the piece's centre. Same for a held ghost. Selecting another piece or undo
      stops the glide and keeps the camera.
- [ ] (E8) The anchor face preview is a see-through yellow slab on the matched target face, shown only while G holds a fit.
- [ ] (E8) Anchor snap on a selected piece is one undo step; Ctrl+Z while holding G drops the snap (no anchor kept).

## 3. Placing, selecting, editing

- [ ] (E8) One Enter press places exactly one piece, at once; holding Enter places no more.
- [ ] (E8) LMB with empty hands on a placed piece selects it; W A S D, E / Q and R act on it immediately; the camera
      does not move. LMB on the sky or Escape clears the selection. A piece hidden behind level
      geometry is not selected. Delete leaves empty hands.
- [ ] (E8) Grid snap is on (1 m) in a fresh editor session; N turns it off; after a test drive it stays as set.
- [ ] (E8) Scale tool: with nothing selected, B (and the Scale button) shows "select a piece first". Select a piece,
      press B: red, green and blue arrows (about 110 px) with square tips and a middle square appear at its centre,
      the same size on screen at any zoom, drawn over the piece even when the centre is inside it (also on a scale-10
      piece); the log says "scale handles: screen overlay"; the one under the mouse lights up. Drag an arrow: the piece stretches
      along that axis only, its middle stays put; drag back to shrink. Middle cube: uniform. Shift: 0.25 steps.
      Release: one Ctrl+Z undoes the whole drag (scale and position together). Escape mid-drag cancels. Clicking an
      arrow never selects another piece; clicking another piece selects it (stays in Scale); clicking the sky
      clears the selection and leaves Scale. B again leaves Scale. Scale a road piece, test drive: the collider matches. Palette
      thumbnails never show the arrows.
- [ ] Delete removes the selected piece. Ctrl+D duplicates it to the right. Ctrl+C then Ctrl+V pastes at the cursor.
- [ ] Ctrl+Z / Ctrl+Y undo and redo. Ctrl+S, Ctrl+D and Ctrl+Z never nudge or snap the ghost.
- [ ] Selecting: the cursor jumps to the selected piece; one Ctrl+Z undoes a whole drag.
- [ ] With a piece selected: hold G near a neighbour, press Ctrl+Z, release: exactly one undo, no anchor snap, redo still works.
- [ ] Holding the Start / Finish marker: Enter sets the green and red markers; Ctrl+Z undoes and the cursor follows.
- [ ] Moving the ghost below the level's fog plane tints it invalid and placing is refused.
- [ ] N toggles grid snap on and off, the same as the Grid button (N while typing in a field does nothing).
- [ ] Grid on: 1 m steps; `[` `]` and the size button change the step. Angle on: 15 degree steps; the button cycles.
      Grid and angle work independently.
- [ ] Undo/redo, interleaved: place 2 pieces, move 1, change a surface, delete the other, paste. Then Ctrl+Z until
      nothing is left and Ctrl+Y to the end. After every step the visible pieces, surfaces and selection match, with no
      leftovers or duplicates.

## 4. Panels

- [ ] Palette: the tree expands, cards are in 3 columns (the default) inside the panel, thumbnails fill in (report blank or black
      ones). Clicking a card puts that piece in hand.
- [ ] Search for a code or track name. While typing, movement keys, F, R, G, N, Enter, T, Tab, Delete, Backspace,
      Ctrl+Z/C/V/D, `[` `]`, F5 and F7 do nothing to the editor.
- [ ] Repeat the previous check while typing in one of the inspector's number fields.
- [ ] Tab (or the arrow button) collapses and restores the palette. T hides and shows the hints row.
- [ ] Inspector: edit position, rotation, scale and surface of a piece; each undoes in one step. Scale 0 is refused.
      "Delete piece" removes it.
- [ ] Click another piece while a field is focused: the edit goes to the original piece, and the clicked piece is not
      changed (and is not selected by that click).
- [ ] Name field: clicking selects all; the id follows the name. An invalid id ("A B") is refused. Depth takes
      numbers only.
- [ ] After clicking a button, Enter places a piece and does not press the button again.
- [ ] No labels overlap or end in "..." at your resolution (also try a narrow window).
- [ ] Rebind a placement key in the game's settings and reopen: the hints row shows the new key.
- [ ] (E8) Hints row: by default only the main keys (Move, Up/down, Turn R, Place Enter, Select click, Orbit, Zoom,
      Undo/redo, Delete, Test drive F5 / F7 exit); the arrow button expands to the full list (with Shift+R pitch,
      Alt+R tilt, B scale, Enter place without "(hold)") and collapses again; the state is kept while the game runs.
- [ ] (E8) Key caps: Ctrl, Shift, Alt, Bksp, Wheel, Tab, Del, Enter are readable (no tiny text) and never cut off
      ("Whe..." / "Backspa..." must not appear).
- [ ] (E8) Inspector Surface: the whole row opens the list; the list shows the hovered item and the current surface
      clearly (accent background, dark text), items are tall enough, a long list scrolls.
- [ ] (E8) Palette tree: branches show an arrow pointing right when folded and down when open (no square boxes); PIECES and other folding sections
      use the same arrows.
- [ ] (E8) Map panel: a Scale button before Start (lit while scaling); the replay button reads "Clear replay".

## 5. Save, load, new

- [ ] Save without a Finish marker succeeds as unfinished (see 0.4.0 below). With a Finish, the file appears (no `.tmp` left),
      the marker reads "saved", and Load lists the map without pressing F8.
- [ ] Move a piece, Ctrl+S: saved to the same file.
- [ ] New map named like an existing one: the id gets a suffix. Setting the taken id by hand and saving is refused;
      Save As saves under a free id.
- [ ] Id `con`: save refused (reserved name).
- [ ] With unsaved changes: F7, New and Load each need a second press or pick within 4 s.
- [ ] Load rebuilds the level with the map; New empties the scenery (the level's track hidden) with the start marker at the car.
- [ ] Round trip: build a map with a rotated piece, a scaled piece and a piece with a changed surface, plus Start and
      Finish. Save it and note the inspector values. New, then Load: layout, values and markers are identical. Then
      Set active, quit to the lobby and re-enter the level: the same layout.

## 6. Test drive

- [ ] Test drive with no pieces is refused with a toast.
- [ ] With no Finish: Test drive starts at the Start marker, F5 at the cursor, R goes back to Start, F5 returns. Validate is refused.
- [ ] Test drive: the car is at the Start marker facing its arrow, drives normally, and the finish works. No line
      is drawn while driving.
- [ ] F5: the car drops at the cursor, facing the ghost's way.
- [ ] F7 or F5 returns to the editor with the same cursor, camera, piece, mode and snaps. The game's race recap
      shows the run: its line in the car's colours, and a ghost car that drives the run and loops. The log says
      "replay: showing the test-drive run ... private copy" (if it says showing the run failed, report it).
- [ ] Back in the editor, move the cursor next to a point of the line and press X: the ghost car restarts from
      there. X with no run says "Test drive first"; Ctrl+X does nothing. Clicking the ghost car does not clear the
      selection, and Shift (surface snap) never lands the ghost on the ghost car.
- [ ] (E8) Replay always on: with the replay showing, let the game reset the round (death, finish): the replay
      stays up and X keeps working. No "trail" ever appears.
- [ ] (E8) Die in a test drive (drive off), wait for the countdown, F7: the replay shows the drive up to the death
      (the log lists a "segment ... kept as the run"), not a car standing at the start. Same after dying 3 times.
- [ ] Stop a test drive half-way (F7 before the finish): the partial run is replayed.
- [ ] Test drive, F7, test drive, F7: one copy of each piece, no doubled colliders, one car, one ghost car, no
      exceptions. The second test drive hides the first replay while driving; back in the editor only the new run
      shows.
- [ ] Drive off the map: respawn and drive on; back in the editor the replay starts from the respawn. Respawn and
      return at once (car not moved since): the replay is the drive before the respawn.
- [ ] Cross the finish in a test drive: no results panel, the car returns to the start and counts down, the timer
      stays shown as forbidden. F7 during the countdown: the replay ends at the finish line. Driving on after the
      restart and then F7: the replay is that newer drive (the last stretch driven).
- [ ] Backspace and "Clear replay" remove the replay (line and ghost car); X then says "Test drive first".
- [ ] With a replay showing: New, Load and F7 (closing the editor) each remove it; it never shows in a normal race
      afterwards, and the game's own recap in a party obstacle phase still works.
- [ ] No new file under `ghosts/` after any of the above.

## 7. Active map and records

- [ ] Set active with unsaved changes says to save first. After saving, the button is highlighted and the cfg's
      `ActiveMap` is the id. A new time trial on that level builds the map.
- [ ] With the ActiveMap built, F7 edits it, and Save overwrites its own file.
- [ ] Note the timestamp of `ghosts/<level>/player_ghost_*.skid`. Finish a normal run on a custom map faster than the
      stock personal best: the file is unchanged and the log says personal-best ghosts are not saved.
- [ ] The same on a stock level with pieces placed but never built (place, close the editor, race).
- [ ] After reloading the level with `ActiveMap` empty, stock runs save records again.
- [ ] Clean session (nothing unsaved): Load another map, close, restart the round: the ActiveMap (or stock) builds.
- [ ] Unsaved edits, editor closed, change `ActiveMap` (F8): a toast says the level keeps the unsaved changes.
- [ ] With the editor open and saved, restart the round: the editor follows the rebuilt level, one copy of each piece.
- [ ] Set an ActiveMap that references a piece id the catalog lacks: a "missing from the catalog" toast appears.

## Known limitations (not bugs to report)

- The results screen on a custom map shows the stock level's author and personal best times, and stock ghost cars
  may drive. Unlock and achievement checks are not blocked.
- Leaving the level loses unsaved edits.

## 0.4.0 editor tools

- [ ] Save a map with no Finish: the toast reads "Saved (unfinished: no finish marker, not playable yet)".
- [ ] In Time Trial and Classic level select the map shows greyed out, its row and the preview label read "Unfinished", and it can't be started.
- [ ] Edit Map lists it with " · unfinished" in the subtitle. Add a Finish and save: it becomes playable.
- [ ] Test drive, press R: the car is back at the start, the timer and checkpoints reset, toast "Restarted at the start". The strip shows "R Restart".
- [ ] In a real Time Trial (not a test drive) R still sets the game's rewind spot.
- [ ] Palette: Columns 2 and 6 fit the cards; Scroll 1 and 5 change wheel speed in the grid and the tree; Expand puts the tree full height on the left and the cards beside it, equally tall. All three persist after a restart.
- [ ] H / J / K on one piece flips it about its centre (it stays in place), also on a road. One Ctrl+Z undoes it.
- [ ] H / J / K on several pieces mirrors the arrangement about its centre; one Ctrl+Z undoes it.
- [ ] Drive over a mirrored box-shaped piece: the collision matches what is shown.
- [ ] Holding a piece: a click places the held piece and selects nothing; clicking on a panel never places.
- [ ] Empty hands: click selects a piece and moves it; clicking it again deselects; empty space clears; Ctrl+click adds and removes; Ctrl+A selects all. Every selected piece glows.
- [ ] Move and turn (R, numpad, sphere) several pieces: the layout is kept; one Ctrl+Z restores all of them.
- [ ] Delete several pieces, and copy / paste / duplicate them: one undo step each, the new pieces are selected.
- [ ] Selection panel reads "N pieces selected"; entering Scale with several selected keeps them all.
- [ ] Several selected, Scale: handles at the group pivot; dragging an arrow or the centre stretches the whole structure (no gaps or overlaps with right-angled pieces); one Ctrl+Z undoes all; Escape mid-drag restores all.
- [ ] Several selected, inspector Scale: typing a value stretches the whole structure by the change on the shown piece (one Ctrl+Z).
- [ ] Blueprint: select pieces, name, "Save as blueprint"; it shows as Blueprints, above All; click its card, turn, Enter places all (one Ctrl+Z), also on another map with its surface presets; X removes it.
- [ ] Hold G near another piece: anchor snap joins them. Ctrl+C / V / D / Z / A never snap or move anything.
- [ ] N toggles the grid; the toolbar Grid button still works.

## 0.4.0 round 2

- [ ] Select a piece and deselect it without input: it doesn't move or rise at any point.
- [ ] Grid on: tapping W / A / S / D / E / Q moves one grid step each; holding moves smoothly.
- [ ] New Map, then Load a map: its pieces are in view. Load, then Load another: the camera moves to it. Test drive, back, Load: visible.
- [ ] Test drive: use the dash, press R: the dash is back.
- [ ] I and O toggle infinite jumps and dashes (toast and strip labels); the strip buttons click with the cursor shown. A real race has normal jumps and dashes.
- [ ] Empty hands: click the Start marker, move it; Ctrl+A includes both markers; a group move with markers undoes in one step; Delete leaves the markers.
- [ ] Palette: Expand arrow points > collapsed and < expanded; scroll speed 1-5 changes the wheel distance; default 2.
