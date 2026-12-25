# MapEditor 0.2.0

An in-game map editor and custom map loader for Slip & Skid. A map is a `.ssmap.json` file that places stock road pieces (tiles and props) onto one of the game's existing levels, which acts as the "host" level. When you start the host level with that map active, the host's own road tiles are replaced by the map's pieces, and the start line, finish line and podium are moved to the map's start, finish and podium markers. Checkpoints are not supported yet (see Limitations).

Press **F7** in a solo race to build maps with the in-game editor (see [Map editor](#map-editor)). Maps are plain JSON, so they can also be written by hand or by tools.

## Installing

Install through a mod manager (r2modman / Thunderstore), which also installs the required BepInEx pack (`SlipSkid_Modding-BepInExPack_SlipSkid`).

## Map editor

The editor runs inside a race on your own machine. It is **solo / local only**: it does not open in an online session (as host or as client) or during the party placement phase.

### Getting started

1. Start a solo race (time trial recommended) on the level you want to build on. That level is the map's host.
2. Press **F7**. The car is parked, the race HUD is hidden and the editor appears. If it cannot open, a message says why (on the first start, wait for the piece catalog: it is built shortly after the main menu loads).
3. Pick a piece in the palette on the left, move the ghost into place and press **Enter** to place it.
4. Choose **Mode: Start** and press Enter to set the start marker, then do the same with **Mode: Finish**. Both are needed to save and to test drive.
5. Type a name in the top bar and press **Save** (Ctrl+S).
6. Press **Test drive**, and F7 to come back.
7. Press **Set active** to make this the map that normal races on that level load.

Press F7 to close the editor. With unsaved changes you have to press it twice; the changes are kept while the level stays loaded, and are lost when you leave the level.

### Controls

The placement keys are the game's own obstacle placement bindings, so rebinds apply and a gamepad works for them. The hints row at the bottom shows the main keys with your current bindings; its arrow button expands it to the full list (and collapses it again). The defaults are:

| Action | Keyboard and mouse | Gamepad |
|---|---|---|
| Move | W A S D / arrows | left stick |
| Up / down | E / Q | right stick up / down |
| Cycle speed (slow, standard, fast) | F | X |
| Snap to the surface below (hold) | Shift | LB |
| Anchor snap to a neighbouring piece (hold) | Ctrl | LT |
| Quarter turn (90° yaw) | R | B |
| 90° pitch / 90° roll (tilt) | Shift+R / Alt+R | - |
| Rotation sphere (hold): the camera locks and a sphere appears around the piece | RMB or Alt | RT |
| Grab the sphere (hold, while the sphere is shown) and move the mouse or W A S D to rotate freely | LMB or Space | A |
| Yaw / pitch | numpad 7, 9 / numpad 1, 3 | d-pad |
| Place (one press, one piece) | Enter | Start |
| Restart the test drive replay near the cursor | X | R3 |
| Show or hide the hints row | T | L3 |

Editor keys (mouse and keyboard):

| Action | Key |
|---|---|
| Select a piece (it becomes the piece you move) | LMB |
| Deselect and go back to Place | Escape, or LMB on empty space |
| Scale tool on / off (needs a selected piece) | B |
| Orbit the camera | hold MMB and move |
| Zoom / camera pitch | mouse wheel or numpad + - / numpad 8, 2 |
| Undo / redo | Ctrl+Z / Ctrl+Y (or Ctrl+Shift+Z) |
| Copy / paste / duplicate the selected piece | Ctrl+C / Ctrl+V / Ctrl+D |
| Delete the selected piece | Delete |
| Grid snap on / off (on by default, 1 m) | G |
| Smaller / bigger grid | [ / ] |
| Collapse the palette | Tab |
| Save | Ctrl+S |
| Test drive from the cursor | F5 |
| Clear the test drive replay | Backspace |
| Open or close the editor | F7 |

The camera also orbits with the gamepad right stick or numpad 4, 6, 8, 2, and zooms with the d-pad.

Every rotation (sphere, yaw / pitch, quarter turn, angle snap and the Selection panel's rotation fields) turns a piece about its centre, so it stays in place instead of swinging round a corner. With angle snap on, the sphere still turns smoothly underneath and the piece shows and keeps the snapped angle. A sphere drag on a selected piece is one undo step. The Start and Finish markers only turn about the vertical axis: holding RMB or Alt turns them with the mouse or A / D. The quarter turns (R, Shift+R, Alt+R) ease in and out over 0.4 s without overshooting; Shift+R pitches about the world axis nearest the camera's right, Alt+R rolls about the one nearest its forward, so the piece stays square. Alt held alone is the rotation sphere; Alt+R rolls and keeps the sphere off for that hold, and Shift+R does not snap to the surface.

The camera orbits the middle of the piece you are working on (the ghost in Place, the selected piece in Move and Scale). Selecting a piece, undo and redo leave the camera where it is. As soon as you act on the piece (move it, turn it, snap it, scale it), the camera glides to its centre in about 0.4 s and from then on follows and orbits that centre, so the piece stays in the middle of the screen. The selected piece glows yellow.

Clicking a placed piece selects it and switches to **Move**, so W A S D, E / Q, R and the snaps act on it at once. Clicking empty space or pressing Escape deselects it and goes back to **Place**. Deleting the moved piece also goes back to Place.

**Scale tool (B, or Mode: Scale):** three arrows with square tips are drawn on top of everything at the selected piece's centre, along its own axes (red, green, blue for its X, Y, Z, coloured by the direction they point in), with a square in the middle for uniform scale. They stay the same size on screen (about 110 px at 1080p) and light up under the mouse. Drag an arrow to stretch or shrink the piece along that axis, or drag the middle square to scale it evenly. The piece's centre stays where it is. Hold Shift to snap the scale to steps of 0.25. Each drag is one undo step; Escape during a drag cancels it. The scale is kept between 0.05 and 100 (negative scales keep their sign). W A S D and the other move keys still move the piece in this mode.

**Grid snap** is on by default with a 1 m step (G toggles it, [ and ] change the step; the choice is kept while the editor stays open).

**Anchor snap (hold Ctrl):** bring a piece near another and hold Ctrl. The two closest flat faces snap together: the editor finds every flat face of both pieces from their real shapes, picks the best pair (lowest corners close together, within about 4 m or more for big faces, faces of a similar size and shape, and as little turning as possible: a piece already lined up joins without turning, and it never flips a piece over by more than 100°), turns the moving piece so the faces press flat against each other, twists it the least that lines their edges up, and moves it so the two lowest corners meet. So two 45° slopes joined end to end make one straight 45° slope, flat road joins flat road end to end, and a smaller piece against a bigger one lines up along the bottom. A yellow slab shows the face it joins. You can keep moving while Ctrl is held: it jumps to the closest pair. Releasing Ctrl keeps the join. Faces come from the piece's mesh, or from its collision surfaces when the mesh can't be read; a piece with neither uses the six faces of its box.

F7 and F5 can be changed in the `[Editor]` section of the config file (`ToggleKey`, `TestDriveKey`). `DebugSnapLog` (same section, off by default) makes the anchor snap log every piece's faces once and, for each Ctrl outcome, why each nearby piece's faces could or couldn't join; with it off, the log only notes which piece and face a snap joins.

### Panels

- **Top bar:** name, id (follows the name until you type your own), author, version and death depth; New, Load, Save, Save As, Set active; the mode (**Place**, **Move** the selected piece, **Scale** it, **Start**, **Finish**); grid and angle snap with their step sizes; Clear replay; Test drive.
- **Palette (left):** the piece tree with a search box, and a card for each piece. Click a card to place that piece.
- **Selection (right):** position, rotation, scale and surface of the selected piece, and Delete. The Surface list has a large click target; in the opened list the hovered and the current surface are highlighted.
- **Tree arrows:** branches in the piece tree (and other sections that fold, such as PIECES) show an arrow pointing right when folded and down when open.

### Saving and loading

- **Save** writes `BepInEx/config/MapEditor/maps/<id>.ssmap.json`. It is refused, with the reason, if the map has no name or Start / Finish marker, or if the id is invalid or belongs to another map.
- **Save As** writes a new file and leaves the old one as it was.
- **Load** lists the maps made for the level you are on and rebuilds the level with the one you pick.
- **New** starts an empty map and puts the level back to stock.
- With unsaved changes, New and Load ask you to press or pick a second time within 4 seconds.
- **Set active** (after saving) writes the map's id to `ActiveMap`. It applies from the next race or level load.

### Test drive

**Test drive** builds the map and starts you at the Start marker; **F5** starts you at the cursor instead. F7 or F5 returns to the editor. Back in the editor, the game's own race recap shows your run: the line in your car's colours and a ghost car that keeps driving it. Press X (the game's restart ghosts key) to restart the ghost from the point of the run nearest the cursor. The replay is always on while you edit: it stays until you clear it (Backspace or Clear replay), start another test drive, load or start a map, or close the editor, and the game's round resets no longer hide it. A run that did not reach the finish is replayed as far as it went. If the car died or you restarted, the replay is the last stretch in which the car really moved (not the car waiting at the start after the reset). X with no run yet says "Test drive first". A test drive run is marked as not counting (the timer shows it). After a finished run outside a test drive, close the editor and press Close on the results before test driving again.

### Records

Runs on a custom map (including a stock level carrying pieces you placed but have not built) **never save personal bests or ghosts**, and do not send the "beat the game ghost" event. The results screen may still show the stock level's author and personal best times, and the game's unlock and achievement checks are not blocked.

## Putting map files in place

Map files must end in `.ssmap.json`. They are discovered in two places:

- `BepInEx/config/MapEditor/maps/` - your own maps. The folder is created on first start and survives mod updates.
- `BepInEx/plugins/**/maps/` - maps shipped inside other Thunderstore packages (any `maps` folder under `plugins`).

Example maps (a short straight on the Snake host, and a map that references a piece that does not exist) are in the `sample-maps/` folder of the source repository. They are not bundled in this package.

## Choosing a map

1. Start the game once so the config file `BepInEx/config/slipskid.mapeditor.cfg` is created.
2. Press **Set active** in the editor, or by hand: in the `[General]` section, set `ActiveMap` to the map's `id` (the `id` field inside the `.ssmap.json`, not the file name). Leave it empty to play stock levels.
3. Start the map's host level. If the active map's `host` matches the level, the map is built.

The config file is not watched while the game runs. To change the map mid-session, edit `ActiveMap` in the cfg, then press F8 in game; the change applies from the next race or round (or restart the game). It does not affect a round already in progress. `ActiveMap` is trimmed and compared in lower case (map ids are lowercase).

The `ListMapsKey` setting (also in `[General]`, default **F8**) reloads the cfg file, rescans the map folders, re-applies `ActiveMap` and logs every map found to the BepInEx log as `id | name | host | file`.

## Playing online

Online play works when everyone in the session has MapEditor installed.

- The host's `ActiveMap` decides the map for everyone. A client's own `ActiveMap` is ignored while it is in someone else's session.
- If a friend already has the identical map file (same `id` and same file contents, checked with SHA-256), their own copy is used and nothing is sent.
- Otherwise the host sends the file automatically when they join the lobby (and again whenever the host changes the map). It is checked, validated like any other map and saved in `BepInEx/config/MapEditor/maps/received/` as `<id>-<first 8 hash characters>.ssmap.json`, so it is not sent again next time. Received files are only used when a host announces exactly that map; they are not listed as your own maps.
- Only the JSON map is ever sent or loaded. Maps over 5 MB are refused. A received file that fails validation is discarded, and that player plays the stock level.
- If the race starts before a friend's download finishes, their game waits up to 10 seconds before reporting the level as loaded. If the file still is not there, they play the stock level for that round (with a warning in their log) and get the map from the next round.
- Transfers are paced (about 160 KB per second in total, shared between friends) so they never flood the connection; lost pieces are re-requested automatically. Maps up to a few hundred KB arrive in seconds, but multi-MB maps take longer (a 5 MB map takes about half a minute). Pick big maps in the lobby, before starting the race: if a download is still running after the 10 second wait, that friend plays the stock level for one round.
- The `received/` folder keeps the 20 most recently used maps; older ones are deleted automatically. A map that a friend's game rejects as invalid is not downloaded again until the next session.
- A player who joins in the middle of a round gets the map from the next round.
- Players without the mod get no map and play the stock level. Mixing players with and without the mod, or different MapEditor versions, is not supported (a version mismatch is logged and that player plays stock).

Every step is logged with a `[MapSync]` prefix (announce sent/received, local copy found or requested, chunk progress, verified, saved, built), so both players' `LogOutput.log` files show what happened.

## Pieces come from your own install

MapEditor ships no game assets. The piece catalog is built automatically from the levels in your own Slip & Skid installation, a couple of seconds after the main menu first loads. The catalog includes every road section and stage structure (bridges, arches, walls, pyramids, sand mounds, pipes, rails) from all tracks, plus the biome scenery, grouped by shape. Map files only reference pieces by id: `tile/<mesh>/<scale>/<usage>/<sourceLevel>` for track pieces (for example `tile/R001B101/100x100x100/road/Snake`) or `biome/<prefab>/<path>` for scenery. Ids from older maps (`<sourceLevel>/tile/<guid>`, `<sourceLevel>/prop/<path>`) still work. If a map references a piece that is not in your catalog, a warning is written to the log and that piece is skipped; the rest of the map is still built.

## Limitations

- Online play needs the mod on every player's machine (see Playing online). Spectators are not handled.
- Checkpoints are not supported yet. No stock level has `CheckPoint` objects to clone, so a map's checkpoint markers are ignored with a warning in the log.
- The editor is solo / local only, and places stock pieces and the Start and Finish markers. It has no podium or checkpoint markers and no publishing UI.
- Only stock pieces from the game's own levels: no custom meshes or spline roads.
- Map format version 1 only. Files with a higher `formatVersion` are rejected; unknown fields are ignored. JSON parsing is lenient: trailing commas and content after the root object are accepted. If a map's `gameBuild` differs from the running game build, a warning is logged and the map is still built.

## Troubleshooting

Check `BepInEx/LogOutput.log` for lines from `MapEditor`. A successful start logs `MapEditor 0.2.0 loaded`. Editor messages are prefixed `[Editor]`.
