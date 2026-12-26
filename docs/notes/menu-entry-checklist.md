# Menu entry in-game checklist (0.3.0)

None of this can be run without the game. The log should show `MapEditor 0.3.0 loaded`.

**If the MAP EDITOR button or panel looks wrong** (misplaced, overlapping, wrong labels, broken navigation), send the
`[Menu]` lines from `BepInEx/LogOutput.log`, with a screenshot if you can.

## Spec checklist

- [ ] The MAP EDITOR button appears on the main menu.
- [ ] NEW MAP opens the editor on the chosen level (if a message asks you to press a button to join, it opens after that).
- [ ] An existing map opens with its pieces.
- [ ] Save, then Exit, returns to the main menu. With unsaved changes, Exit needs a second press within 4 s.
- [ ] The map appears in the Time Trial level select and the Classic level select, after the stock levels, and builds
      when picked.
- [ ] A stock level plays stock, also right after playing a map.
- [ ] Escape and Back navigate the panel: level list to map list, map list to main menu.
- [ ] A controller can navigate the panel, including MORE... (shown only with more than 5 maps; NEW MAP is not counted) and Back.

## Edge cases

- [ ] A map whose host level does not exist (edit `host` in a copy of a map file, then press F8) is skipped in the
      level select and the MAP EDITOR list, with a `Map scan error` line in the log and no crash.
- [ ] Press Back, Escape or a row while the editor is starting: nothing happens and the editor still opens.
- [ ] Make the launch fail (for example wait 30 s without joining when a button press is needed, or leave the lobby):
      no half-started state is left, a message says why, and MAP EDITOR works again afterwards.
- [ ] F8 rescan: in the Time Trial level select, hover a map. Outside the game, edit that map's `.ssmap.json` (for
      example change its name). Press F8. After reopening the level select it shows the new name, and racing the map
      builds the edited version.
