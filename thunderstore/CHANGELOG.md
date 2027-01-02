# Changelog

## 1.6.1

- Fixed road edges turning magenta when a surface changer trap swapped a piece whose surface the map had set.

## 1.6.0

- New palette branch **Signs & Decor**: flat arrows, flat and floating text, arrow sign, blank sign, floating arrow, cone, coloured block and light strip.
- Their text and colour are set in the Selection panel (`text` and `color` in the map file).
- Signs, cones and blocks are solid. Flat and floating items and the light strip have no collision.
- Maps using these items need 1.6.0 or newer: everyone online needs the update.

## 1.5.1

- The no-trap box at the start now moves with the start.
- Validating: the infinite jumps, infinite dashes and magma immunity buttons show as off and greyed out.

## 1.5.0

- New built-in surface **Penalty**: green asphalt with Slowdown 1.
- Surfaces: **Slowdown** makes a penalty road that steadily slows fast cars; slow cars drive on it as usual.
- Hover over Slowdown or a magnet setting to see what it does.
- Surfaces: **Save to library** keeps a surface for use in all your maps. The surfaces in your existing maps are added to the library the first time.

## 1.4.0

- A crosshair marks the centre of the screen while editing.
- F has a fourth speed, **faster**, twice as fast as fast.
- Fixed piece pictures going missing in large categories such as All.
- Piece pictures are rendered in the background when the editor opens, and switching categories reuses them.

## 1.3.0

- Snap (G) joins only the ends and outer sides of pieces, and prefers joints that don't turn the piece. It no longer turns a piece more than 45° on its own.
- Press X while holding G to step through the other joints.
- Hold V with G to snap without turning the piece.
- Snap does less work with large pieces.

## 1.2.1

- Surfaces: **Magma time** sets how long a car lasts on a magma surface (0.5 to 30 s).

## 1.2.0

- Roads with edges have an Edges list, to give the edges a different surface from the road. Maps that use it need this version or newer.
- Piece list: Structure and Scenery are split into subcategories.

## 1.1.0

- Blueprints: select pieces, name them and Save as blueprint, then place the whole group again from Blueprints in the piece list.
- Scale works on several pieces at once: the selection grows or shrinks as one structure, with the handles or the Scale fields.

## 1.0.1

- Added a link to the source code on the mod page.

## 1.0.0

- Online play is working.

## 0.9.4

- Validate: every round you finish counts until you leave the test drive, and the fastest time becomes the author time.

## 0.9.3

- Surfaces can be locked so traps and round modifiers cannot change them. The built-in Magnet starts locked.
- Surface editor: middle click a slider or its name to reset it.

## 0.9.2

- The area where traps cannot be placed now moves with the finish, as it does with the start.
- Editor: the piece list is All, split into Straight, Curve and the other categories, with no folders below them.
- Editor: typing a scale for a held block works.

## 0.9.1

- Editor: middle click a block to take it into your hand (dragging still orbits).
- Editor: scale a block before placing it, with B or in the Holding panel.
- Test drive: magma immunity (P).
- A surface chosen for a piece now covers its borders too.
- The built-in Magnet surface defaults to strength 1.5.

## 0.9.0

### New: the surface editor

Make your own road surfaces and put them on your pieces. Open it with **Surfaces** in the Map panel, or F6.

- Start from any game surface, then tune acceleration, friction, grip and drift friction with sliders or typed values, and pick a tint.
- **Magnet**: a new kind of surface that holds the car on walls and ceilings. One is built in, ready to tune.
- **Magma**: tick it to give any surface the game's magma countdown. It keeps running from one magma surface to the next.
- Changes apply when you press Save, also during a test drive (F6).

### Also

- Editor: the camera no longer sticks on the car after loading a map.
- Editor: zoom out to 500 m.
- The Selection panel only shows when something is selected. Drag it, or the surface editor, by its title.
- Maps that use these surfaces need 0.9.0: older versions can't open them. Online, everyone needs the same build.

## 0.8.0

- Editor: no separate place and select modes. You either hold something (Enter places it) or your hands are empty; a click selects.
- Snap joins the closest faces.
- Rotation: drag a value in the inspector, lock an axis, or reset the angles, including while placing.
- The camera moves at a constant speed, and car sounds are off in the editor.
- Drive from here puts the car on whatever is at the screen centre. Test drive no longer needs Start and Finish markers.
- Edit Map: rename a map.
- Saving over a different map now warns and asks you to Save again.
- Text fields show their cursor and selection.

## 0.7.0

- MapEditor is now MapMaker, a new package. Uninstall MapEditor: your maps, records and settings move over.

## 0.6.1

- No changes to the mod: fixes publishing to Thunderstore. Includes everything under 0.6.0.

## 0.6.0

- Map files added while the game runs appear when level select or Edit Map opens; files that can't be loaded are named on screen.
- Online problems (version mismatch, failed or slow download, pieces not loaded) are shown on screen, not only logged.
- Saving a map over 5 MB is refused.
- Share in the Map panel: a folder with the map and its author ghost, to send to a friend.
- Online: a friend's level select no longer highlights the wrong entry, and a mod version mismatch is logged as one. The sync protocol changed: everyone needs the same build.

## 0.5.0

- Checkpoints and traps: the game's obstacles are pieces in the palette's Traps branch. A race needs every checkpoint before the finish.
- Custom maps keep their own personal best and ghost per layout. Validate sets an author time and ghost (Reset time clears them), with Gold, Silver and Bronze medal times shown on Edit Map and a medal toast after a Time Trial run.
- Laps: 1 to 10 (more than 1 needs a checkpoint).
- Box select: drag from empty space in the Select tool, Ctrl adds.
- Ctrl+R repeats the step between the last two copies of a piece; P takes the piece under the mouse.
- Favourites and Recent branches in the piece palette.
- Autosave every 60 s, with leftovers listed in Edit Map. Delete and Duplicate maps from Edit Map.
- Podium marker, map description and a death plane view.
- Export writes a map as a Thunderstore zip.
- Online: the sync protocol changed, so a 0.4.0 player stays on the stock level. They still receive the host's checkpoints and may be unable to finish, as may a player whose map download outlasts the 10 second wait. Everyone should update.

## 0.4.0

- Save a map without a finish: it is marked unfinished, shows greyed out as "Unfinished" in the level select and can't be played until it has a finish. Edit Map tags it " · unfinished".
- R restarts a test drive at the start (timer, checkpoints, replay, dashes and jumps reset). Real races keep the game's own R.
- Test drive toggles for infinite jumps (I) and infinite dashes (O), also clickable on the bottom strip. Remembered; test drive only.
- Piece selection options: 2 to 6 columns, five scroll speeds, and Expand (the arrow button: the tree fills the height on the left with the cards beside it). All three are remembered. Each wheel notch scrolls a fixed distance; the default speed is 2.
- H / J / K mirror the selection across X / Y / Z. One piece flips about its centre; several pieces flip as one arrangement. One undo step.
- Place and Select tools. In Place a click places the piece. In Select a click selects a piece and moves it, clicking it again deselects it, Ctrl+click adds or removes pieces, Ctrl+A selects all. Selecting never moves a piece. The Start and Finish markers can be selected and moved too, alone or with pieces, and Ctrl+A includes them. Several pieces move, turn, delete, copy, paste and change surface together, each as one undo step. Scale works on one piece.
- Anchor snap is held on G (gamepad LT unchanged), so Ctrl shortcuts never snap. The grid toggle moves to N. With the grid on, each W A S D E Q tap moves one grid step (hold to move smoothly).
- Snaps have a range (10 m, config `SnapRange`): the anchor snap doesn't pull a piece from farther away.
- The start gate and finish structure follow the Start and Finish markers while you move them.
- Loading a map takes the camera to it (after New Map it could be far out of view).

## 0.3.0

- Map Maker on the main menu: New Map opens an empty map, Edit Map lists your maps with a 3D track preview. Change a map's scenery from the editor's Map panel. Custom maps show their own track in the level select.
- The main menu is the only way into the editor (F7 removed). Maps appear in the Time Trial and Classic level select (ActiveMap and Set active removed). Exit button in the editor.

## 0.2.0

- In-game map maker: press F7 in a solo or local race (never online).
- Palette with a searchable piece tree and thumbnails; selection inspector (position, rotation, scale, surface); Start and Finish markers.
- Placement uses the game's own obstacle placement controls, with surface, anchor, grid and angle snap, undo / redo, copy, paste and duplicate.
- New, Load, Save, Save As and Set active. Saved maps use the same format as before (version 1).
- Test drive from the Start marker or the cursor (F5). Back in the editor, the game's own race recap replays the run: its line and a looping ghost car, which X restarts near the cursor. The replay is always on while editing (the game's round resets can't hide it), keeps the last stretch the car actually drove after a death or restart, and replaces the old trail.
- Free rotation with the game's rotation sphere (hold RMB / Alt, then grab with LMB / Space and drag). Every rotation turns a piece about its centre, and the quarter turn eases in and out without overshooting.
- The camera orbits the moved piece's centre: rotating, selecting, undo and redo do not move it. The selected piece is highlighted.
- Scale tool (B or Mode: Scale): Unity-style X / Y / Z handles and a uniform centre handle; drag to scale about the piece's centre, Shift snaps to 0.25; one undo step per drag.
- Shift+R pitches and Alt+R rolls a piece by 90° (R still yaws), with the same smooth 0.4 s turn.
- Clicking a piece selects it and makes it the piece you move; clicking empty space or Escape goes back to Place.
- Enter places on a single press (no hold, no repeat). Grid snap is on by default (1 m).
- Anchor snap (Ctrl) now joins the best pair of flat faces, taken from the pieces' real shapes (close lowest corners, matching size and shape, least turning): the faces press flat together, the piece twists the least that lines the edges up, and the lowest corners meet. Slopes chain into one even slope and smaller pieces line up at the bottom. A yellow slab marks the joined face. It works with rotated and scaled pieces and keeps the join when Ctrl is released; faces come from the mesh or, for the stock pieces whose meshes can't be read, from their collision surfaces.
- Editor UI: the hints row shows the main keys and expands to the full list; readable key caps; a larger Surface list with clear highlights; arrows on the piece tree branches.
- Runs on a custom map never save personal bests or ghosts.
- New `[Editor]` config entries: `ToggleKey` (F7) and `TestDriveKey` (F5).

## 0.1.0

- Initial Core release.
- Builds a piece catalog of road tiles and props from the stock levels in your own install, automatically shortly after the main menu loads (no game assets are shipped).
- Loads `.ssmap.json` maps (format version 1) built from those stock pieces and builds them onto their host level.
- `ActiveMap` config entry (`[General]`) selects the map to build. Edit `ActiveMap` in the cfg, then press F8 in game; the change applies from the next race or round (or restart the game).
- `ListMapsKey` (default F8) reloads the cfg, rescans the map folders, re-applies `ActiveMap` and logs `id | name | host | file` for each map.
- Online play when everyone has the mod: the host's map is used for everyone, and it is sent automatically to friends who don't have the identical file (saved under `maps/received/`). Clients' own `ActiveMap` is ignored while in someone else's session.
- Checkpoints are not supported yet; a map's checkpoint markers are ignored with a warning.
- A warning is logged when a map's `gameBuild` differs from the running build.
- The catalog includes every road section and stage structure from all tracks (bridges, arches, walls, pyramids, sand mounds, pipes, rails), one entry per shape, usage (road, upside-down, vertical), scale and source track. Entries are grouped in a tree by shape family, then code, then variant, then track. Ids no longer depend on level order (`tile/<mesh>/<scale>/<usage>/<level>`, `biome/<prefab>/<path>`). The older `<level>/tile/<guid>` and `<level>/prop/<path>` ids keep working.
- Pieces missing from the catalog are logged and skipped.
- Maps are discovered in `BepInEx/config/MapMaker/maps/` and `BepInEx/plugins/**/maps/`.
- No editor UI yet.
