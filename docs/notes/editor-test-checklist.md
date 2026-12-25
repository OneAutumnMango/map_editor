# Editor manual test checklist (0.2.0)

Built from the test lists of tasks E1 to E5. None of it can be run without the game.

**Setup.** Solo time trial on a stock level unless a step says otherwise. Watch `BepInEx/LogOutput.log` for
`[Editor]` lines. Saved maps are in `BepInEx/config/MapEditor/maps`. The log should show `MapEditor 0.2.0 loaded`.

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
- [ ] R makes a quarter turn; numpad 7/9 yaw, 1/3 pitch; holding RMB and moving the mouse (or A/D) yaws, and the
      ghost does not move meanwhile.
- [ ] Shift drops the ghost onto the surface below. Ctrl near a piece (within 2 m) joins it flush against a side.
- [ ] Gamepad: left stick moves, right stick orbits, Start (hold) places.

## 3. Placing, selecting, editing

- [ ] Hold Enter for 0.5 s places a piece.
- [ ] LMB on a piece selects it; on the sky clears the selection; on a piece hidden behind level geometry does not
      select it.
- [ ] Delete removes the selected piece. Ctrl+D duplicates it to the right. Ctrl+C then Ctrl+V pastes at the cursor.
- [ ] Ctrl+Z / Ctrl+Y undo and redo. Ctrl+S, Ctrl+D and Ctrl+Z never nudge or snap the ghost.
- [ ] Mode Move: the cursor jumps to the selected piece; one Ctrl+Z undoes a whole drag.
- [ ] Mode Move: hold Ctrl near a neighbour, press Z, release: exactly one undo, no anchor snap, redo still works.
- [ ] Modes Start and Finish: hold Enter sets the green and red markers; Ctrl+Z undoes and the cursor follows.
- [ ] Moving the ghost below the level's fog plane tints it invalid and placing is refused.
- [ ] G toggles grid snap on and off, the same as the Grid button (Ctrl+G and G while typing in a field do nothing).
- [ ] Grid on: 1 m steps; `[` `]` and the size button change the step. Angle on: 15 degree steps; the button cycles.
      Grid and angle work independently.
- [ ] Undo/redo, interleaved: place 2 pieces, move 1, change a surface, delete the other, paste. Then Ctrl+Z until
      nothing is left and Ctrl+Y to the end. After every step the visible pieces, surfaces and selection match, with no
      leftovers or duplicates.

## 4. Panels

- [ ] Palette: the tree expands, cards are in 3 columns inside the panel, thumbnails fill in (report blank or black
      ones). Clicking a card changes the ghost and switches to Place.
- [ ] Search for a code or track name. While typing, movement keys, F, R, G, Enter, T, Tab, Delete, Backspace,
      Ctrl+Z/C/V/D, `[` `]`, F5 and F7 do nothing to the editor.
- [ ] Repeat the previous check while typing in one of the inspector's number fields.
- [ ] Tab (or the arrow button) collapses and restores the palette. T hides and shows the hints row.
- [ ] Inspector: edit position, rotation, scale and surface of a piece; each undoes in one step. Scale 0 is refused.
      "Delete piece" removes it.
- [ ] Click another piece while a field is focused: the edit goes to the original piece, and the clicked piece is not
      changed (and is not selected by that click).
- [ ] Name field: clicking selects all; the id follows the name. An invalid id ("A B") is refused. Depth takes
      numbers only.
- [ ] After clicking a button, holding Enter places a piece and does not press the button again.
- [ ] No labels overlap or end in "..." at your resolution (also try a narrow window).
- [ ] Rebind a placement key in the game's settings and reopen: the hints row shows the new key.

## 5. Save, load, new

- [ ] Save without a Finish marker is refused with "set a Finish marker". With it, the file appears (no `.tmp` left),
      the marker reads "saved", and Load lists the map without pressing F8.
- [ ] Move a piece, Ctrl+S: saved to the same file.
- [ ] New map named like an existing one: the id gets a suffix. Setting the taken id by hand and saving is refused;
      Save As saves under a free id.
- [ ] Id `con`: save refused (reserved name).
- [ ] With unsaved changes: F7, New and Load each need a second press or pick within 4 s.
- [ ] Load rebuilds the level with the map; New puts the level back to stock with the start marker at the car.
- [ ] Round trip: build a map with a rotated piece, a scaled piece and a piece with a changed surface, plus Start and
      Finish. Save it and note the inspector values. New, then Load: layout, values and markers are identical. Then
      Set active, quit to the lobby and re-enter the level: the same layout.

## 6. Test drive

- [ ] Test drive with no pieces, or without Start and Finish, is refused with a toast.
- [ ] Test drive: the car is at the Start marker facing its arrow, drives normally, and the finish works. A trail
      follows it.
- [ ] F5: the car drops at the cursor, facing the ghost's way.
- [ ] F7 or F5 returns to the editor with the same cursor, camera, piece, mode and snaps; the trail is visible.
- [ ] Test drive, F7, test drive, F7: one copy of each piece, no doubled colliders, one car, no exceptions.
- [ ] Drive off the map: respawn, and the trail starts a new line.
- [ ] Cross the finish in a test drive: no results panel, the car returns to the start and counts down, the timer
      stays shown as forbidden.
- [ ] Backspace and "Clear trail" remove the trail.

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
