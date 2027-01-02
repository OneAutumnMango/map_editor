# Signs & Decor test checklist (1.6.0)

Not run yet. Install this build first.

## Items

1. The palette's **Signs & Decor** branch has 12 items with pictures. Each places, moves, scales, rotates and saves.
2. Every item stays exactly where placed, on flat and banked road and in the air.
3. Every item can be selected by clicking it (flat and floating text: on the letters). A click under a sign's board, between the posts, does not select the sign.
4. Save, leave the editor, reopen: positions, text and colour are unchanged. Race the map in Time Trial and Classic: it looks the same.

## Collision

5. Drive into the cone, block, sign board and sign posts from all sides: each stops the car, normal and mirrored. The car does not treat their tops or sides as road.
6. Drive through flat arrows, flat text, floating arrow, floating text and light strip: no collision.

## Text and colour

7. Blank sign: type text, change the colour (field and swatch), save, reload, race. The board takes the colour and the writing stays dark.
8. Typing W, X, Delete or Ctrl+Z in the text field does not move or delete anything.
9. With several items selected, one change applies to all that support it and one Ctrl+Z undoes it.
10. A bad colour in the field reverts with a message. `"color": "green"` in the file gives the item's colour and one log warning.
11. Text with `<b>` shows literally. Text stops at 64 characters.
12. Place (after eyedropper), copy/paste, duplicate, repeat, blueprint and undo/redo keep text and colour.
13. Mirror (H, J, K) signs and text: letters stay readable. A mirrored left arrow points right. Mirroring front-to-back (K) turns Floating text around, as intended.

## Records

14. Validate a map. Move, recolour or delete a flat arrow, save: the author time stays. Move a cone or a sign: the author time no longer applies, and undoing brings it back.
15. A map made before 1.6.0 keeps its records and author time.

## Online

16. Host and client, both on 1.6.0, race a map with these items: same places, text and colours, and the cones and signs collide for both.
17. Neither `LogOutput.log` has a `Signs & Decor` error or an exception.
