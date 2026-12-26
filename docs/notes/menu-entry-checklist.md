# Menu entry in-game checklist (0.3.0)

None of this can be run without the game. The log should show `MapEditor 0.3.0 loaded`.

**If the Map Editor button or a panel looks wrong** (misplaced, overlapping, wrong labels, broken navigation), send the
`[Menu]` lines from `BepInEx/LogOutput.log`, with a screenshot if you can.

## Spec checklist

- [ ] The main menu shows `Map Editor`, with title case on every label.
- [ ] The panel has exactly `New Map` and `Edit Map`, plus Back.
- [ ] New Map opens the editor on Snake with no track: just the scenery, with the car on the start marker (if a message
      asks you to press a button to join, it opens after that).
- [ ] In the editor, Scenery → Taiga reloads on Taiga within about 15 s. The pieces are kept, the title shows unsaved,
      and Save writes the same file.
- [ ] Changing Scenery during test drive is refused with a toast.
- [ ] Edit Map lists every map, scrolls with the wheel and the keys, and shows a rotating track preview for the selected
      map. Back returns to the panel and Escape does the same.
- [ ] With every map file moved out of the maps folder, Edit Map shows "No maps yet".
- [ ] An existing map opens with its pieces.
- [ ] The in-editor New button empties the scenery too.
- [ ] Save, then Exit, returns to the main menu. With unsaved changes, Exit needs a second press within 4 s.
- [ ] The map appears in the Time Trial level select and the Classic level select, after the stock levels, and builds
      when picked.
- [ ] In the Time Trial level select, each custom map shows its own track preview, not the host's.
- [ ] A stock level plays stock, also right after playing a map.
- [ ] A controller can navigate the panel and the Edit Map list, including Back.

## Edge cases

- [ ] A map whose host level does not exist (edit `host` in a copy of a map file, then press F8) is skipped in the
      level select and the Edit Map list, with a `Map scan error` line in the log and no crash.
- [ ] Press Back, Escape or a row while the editor is starting: nothing happens and the editor still opens.
- [ ] Make the launch fail (for example wait 30 s without joining when a button press is needed, or leave the lobby):
      no half-started state is left, a message says why, and Map Editor works again afterwards.
- [ ] F8 rescan: in the Time Trial level select, hover a map. Outside the game, edit that map's `.ssmap.json` (for
      example change its name). Press F8. After reopening the level select it shows the new name, and racing the map
      builds the edited version.
