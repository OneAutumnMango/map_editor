> **AI Disclosure:** this mod was made with AI. I have personally tested most of it (locally).
> Online play is working.

# MapMaker

Make your own Slip & Skid maps in the game, then race them. MapMaker is an in-game map creator, editor and custom map loader:

- **Create:** start a new map, place road pieces, scenery, checkpoints and traps, and set the start, finish and podium.
- **Try it:** test drive at any point, then set an author time with medals.
- **Play and share:** race your maps in Time Trial or Classic, send them to friends or export them for Thunderstore.

A map is a `.ssmap.json` file that places stock road pieces (tiles and props), checkpoints and traps onto one of the game's existing levels, which acts as the "host" level. When you race that map, the host's own road tiles are replaced by the map's pieces, and the start line, finish line and podium are moved to the map's start, finish and podium markers. A custom map keeps its own personal best, can have an author time with medals, and can run several laps.

Press **Map Maker** on the main menu to build maps with the in-game editor (see [Map maker](#map-maker)). Maps are plain JSON, so they can also be written by hand or by tools.

## Installing

This mod was called MapEditor up to 0.6. **Uninstall MapEditor first**: MapMaker does not load while it is installed. Your maps, records and settings move over on the first start. Everyone in an online session needs MapMaker, and for maps with Signs & Decor items, 1.6.0 or newer.

Install through a mod manager (r2modman / Thunderstore), which also installs the required BepInEx pack (`SlipSkid_Modding-BepInExPack_SlipSkid`).

## Map maker

The editor opens from the **Map Maker** button on the main menu, next to Play. That is the only way into it. It runs in a solo Time Trial on your own machine and is **not available online**.

### Getting started

1. On the main menu, press **Map Maker**.
2. Press **New Map** to start an empty map, or **Edit Map** to keep editing one of yours. Edit Map is a scrollable list of your maps with a rotating 3D preview of the selected map's track. Back or Escape goes back a step. A new map starts on the Snake scenery; change it with **Scenery** in the Map panel.
3. The editor opens in a solo time trial: the car is parked and the race HUD is hidden. If the lobby needs a button press to join, a message says so; press one. If the editor cannot open, a message says why (on the first start, wait for the piece catalog: it is built shortly after the main menu loads).
4. Pick a piece in the palette on the left (it is now in your hand), move the ghost into place and press **Enter** to place it. **Esc** drops it.
5. Press **Start** in the Map panel and press Enter to set the start marker, then do the same with **Finish**. Both are needed to play or validate the map, not to test drive it; a map without a Finish can still be saved, as unfinished.
6. Type a name in the Map panel and press **Save** (Ctrl+S).
7. Press **Test drive**, and F5 to come back.
8. Press **Exit** to return to the main menu. With unsaved changes you have to press it twice within 4 seconds, and the changes are discarded.

### Controls

The placement keys are the game's own obstacle placement bindings, so rebinds apply and a gamepad works for them. The hints row at the bottom shows the main keys with your current bindings; its arrow button expands it to the full list (and collapses it again). The defaults are below. The editor reads anchor snap from G on the keyboard rather than the game's Ctrl binding, so Ctrl shortcuts never snap.

| Action | Keyboard and mouse | Gamepad |
|---|---|---|
| Move (with the grid on and a piece held or selected, a tap moves one grid step) | W A S D / arrows | left stick |
| Up / down | E / Q | right stick up / down |
| Cycle speed (slow, standard, fast, faster) | F | X |
| Snap to the surface below (hold) | Shift | LB |
| Anchor snap to a neighbouring piece (hold) | G | LT |
| Next snap joint (while holding G) | X | |
| Snap without turning (with G, hold) | V | |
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
| Place the held piece or marker (you keep holding it) | Enter |
| While holding: drop it and select what you click | LMB |
| With empty hands: select a piece or a marker and move it; click it again to deselect | LMB |
| Add or remove a piece from the selection | Ctrl+LMB |
| Select every piece and both markers | Ctrl+A |
| Drop the held piece or marker; with empty hands, clear the selection | Escape (LMB on empty space also clears the selection) |
| Mirror the held piece or the selection across X / Y / Z | H / J / K |
| Scale tool on / off (the held or the selected piece) | B |
| Pick the piece under the mouse into hand | middle click (drag still orbits), or P |
| Lock the rotation sphere to the world X / Y / Z axis (while the sphere is shown; the same key unlocks) | 1 / 2 / 3 |
| Reset the rotation of the held or selected item | 0 |
| Orbit the camera | hold MMB and move |
| Zoom / camera pitch | mouse wheel or numpad + - / numpad 8, 2 |
| Undo / redo | Ctrl+Z / Ctrl+Y (or Ctrl+Shift+Z) |
| Copy / paste / duplicate the selection | Ctrl+C / Ctrl+V / Ctrl+D |
| Delete the selection | Delete |
| Grid snap on / off (on by default, 1 m) | N |
| Smaller / bigger grid | [ / ] |
| Collapse the palette | Tab |
| Save | Ctrl+S |
| Test drive from what the screen centre looks at, the same as **Drive from here** (while test driving: back to the editor) | F5 |
| Restart the test drive at the start, dashes and jumps refilled (while test driving) | R |
| Infinite jumps / infinite dashes / magma immunity on or off (while test driving) | I / O / P |
| Clear the test drive replay | Backspace |
| Repeat step: place one more piece, continuing from the last two | Ctrl+R |
| Eyedropper: take the piece under the mouse | P |
| Box select (empty hands) | drag with LMB from empty space; Ctrl adds |

The camera also orbits with the gamepad right stick or numpad 4, 6, 8, 2, and zooms with the d-pad.

Every rotation (sphere, yaw / pitch, quarter turn, angle snap and the Selection panel's rotation fields) turns a piece about its centre, so it stays in place instead of swinging round a corner. With angle snap on, the sphere still turns smoothly underneath and the piece shows and keeps the snapped angle. A sphere drag on a selected piece is one undo step.

**Precise rotation:** drag the **X**, **Y** or **Z** letter of the Selection panel's Rotation row sideways to turn that value (0.5° per pixel, in steps with angle snap on); one drag is one undo step, and typing still works. While you hold a piece the panel shows its rotation too (a marker: Y only), and editing it adds no undo step. While the rotation sphere is held, **1**, **2** or **3** locks it to turning about the world X, Y or Z axis; the same key unlocks, and releasing the sphere ends the lock. **0**, or the **Reset angles** button, sets the rotation back to zero about the piece's centre; several selected pieces keep their rotations relative to each other, and it is one undo step.

The Start and Finish markers only turn about the vertical axis: holding RMB or Alt turns them with the mouse or A / D. The quarter turns (R, Shift+R, Alt+R) ease in and out over 0.4 s without overshooting; Shift+R pitches about the world axis nearest the camera's right, Alt+R rolls about the one nearest its forward, so the piece stays square. Alt held alone is the rotation sphere; Alt+R rolls and keeps the sphere off for that hold, and Shift+R does not snap to the surface.

A crosshair marks the centre of the screen. The camera orbits the middle of the piece you are working on (the held ghost or the selected piece). Selecting a piece, undo and redo leave the camera where it is. As soon as you act on the piece (move it, turn it, snap it, scale it), the camera glides to its centre in about 0.4 s and from then on follows and orbits that centre, so the piece stays in the middle of the screen. The selected piece glows yellow. With nothing held or selected, W A S D and E / Q fly the camera at a constant speed (F cycles slow, standard, fast and faster: W A S D at 2, 16, 60 and 120 m/s, E / Q at 1, 8, 30 and 60 m/s), with no grid steps, grid snap or easing.

There are no separate place and select modes: what you can do depends on what is in your hand. Picking a piece or trap in the palette, or pressing **Start**, **Finish** or **Podium**, puts it in your hand: Enter places it (a marker is moved there) and you keep holding it, and a click on a piece or marker drops it and selects that one. **Esc**, or clicking the held card or marker button again, drops it. The editor opens with empty hands, and then a click selects a piece, so W A S D, E / Q, R and the snaps act on it at once; clicking it again deselects it, Ctrl+click adds or removes a piece, and Ctrl+A selects every piece. Several selected pieces move and turn together. Clicking empty space or pressing Escape clears the selection. Ctrl+A and pasting (Ctrl+V) drop the held item and select the result; Ctrl+D duplicates the selection.

**Box select:** with empty hands, drag from empty space to draw a rectangle. The pieces and markers whose centre is inside are selected; with Ctrl held on release they are added to the selection. A drag of less than 6 px counts as a click.

**Repeat step (Ctrl+R)** applies the step between the last two placed or duplicated copies of the same piece once more, so straights and curves chain; the new copy takes the last one's scale and surface. The steps are not saved with the map: after loading one, place two pieces first. **Eyedropper (P)** takes the piece under the mouse into your hand, with its rotation, scale and surface.

**Scale tool (B, or the Scale button; press again to leave):** three arrows with square tips are drawn on top of everything at the centre of the held or selected piece, along its own axes (red, green, blue for its X, Y, Z, coloured by the direction they point in), with a square in the middle for uniform scale. They stay the same size on screen (about 110 px at 1080p) and light up under the mouse. Drag an arrow to stretch or shrink the piece along that axis, or drag the middle square to scale it evenly. The piece's centre stays where it is. Hold Shift to snap the scale to steps of 0.25. Each drag is one undo step; Escape during a drag cancels it. The scale is kept between 0.05 and 100 (negative scales keep their sign). W A S D and the other move keys still move the piece in this mode.

**Scaling several pieces:** with more than one piece selected, the handles sit at the middle of the group and the whole structure scales about it, gaps included. Pieces at odd angles can't stretch exactly along one axis. Typing in a Scale field applies the change on the shown piece to the whole structure.

**Blueprints:** select pieces, type a name in the Selection panel and press **Save as blueprint**. They are listed under **Blueprints**, above All, and work on every map. Click a card, turn it if you like, and press Enter to place the group (one undo step). The **X** on a card removes it (the file is renamed to `.deleted`). A held blueprint can't be scaled, mirrored or face-snapped; do that after placing.

**Grid snap** is on by default with a 1 m step (N toggles it, [ and ] change the step; the choice is kept while the editor stays open).

**Anchor snap (hold G):** bring a piece near another and hold G. The piece moves so that one of its ends or flat outer sides sits flat against one of the other piece's, edges lined up and lowest corners together. It takes the closest joint, counting a turn as extra distance (45° counts as 2 m), and never turns the piece more than 45° on its own. Press **X** while holding G to step through the other joints, including ones that need up to 100° of turn; if only those are in reach, nothing moves until you press X. Hold **V** as well to snap without turning: the piece keeps its rotation and only moves, lowest corners together, using just the joints that are within 45° of lining up (so a few degrees of misalignment stay). Once V is pressed this lasts until G is released. A yellow slab shows the face it joins. You can keep moving while G is held. Releasing G keeps the join shown. Ends must be within about 4 m of each other, or more for big faces (up to `SnapRange`, below). To join a curve by its other end, turn it with R before holding G. On a gamepad, LT snaps, without stepping. Faces come from the piece's mesh, or from its collision surfaces when the mesh can't be read; a piece with neither uses the six sides of its box.

F5 can be changed in the `[Editor]` section of the config file (`TestDriveKey`). `SnapRange` (same section, 10 m by default) is the widest gap between two ends the anchor snap joins, and how far below a piece the surface snap looks for a surface. `DebugSnapLog` (same section, off by default) makes the anchor snap log every piece's faces once and, for each snap outcome, why each nearby piece's faces could or couldn't join; with it off, the log only notes which piece and face a snap joins.

### Panels

- **Map panel (top):** name, id (follows the name until you type your own), author, version, death depth and laps; New, Load, Scenery, Save, Save As, Exit; **Scale**, **Start**, **Finish**, **Podium**; grid and angle snap with their step sizes; **Surfaces** (the surface editor); description (up to 200 characters, shown on Edit Map), **Death plane** (draws a translucent red plane at the height where cars die), Clear replay, Export and Share; **Test drive**, **Drive from here** and **Validate**.
- **Palette (left):** the piece tree with a search box, and a card for each piece. **All** holds every piece, grouped into Straight, Curve and the other categories; Structure and Scenery are split further into subcategories. Click a card to place that piece. The star on a card adds it to **Favourites**; **Favourites** and **Recent** (the last 12 pieces picked, by card or eyedropper) are branches at the top of the tree, shown when not empty and remembered. The options row sets **Columns** (2 to 6, default 3) and **Scroll** speed (1 to 5), and **Expand** widens the palette, with the tree full height on the left and the cards beside it. All three are remembered.
- **Selection (right, shown while something is selected; drag it by its title):** position, rotation, scale and surface of the selected piece, **Reset angles** and Delete. While you hold a piece or marker it shows only the rotation. The Surface list has a large click target; in the opened list the hovered and the current surface are highlighted. A road with edges also has an **Edges** list, which gives all its edges their own surface ("same as road" by default); maps that use it need this version or newer.
- **Tree arrows:** branches in the piece tree (and other sections that fold, such as PIECES) show an arrow pointing right when folded and down when open.

### Surface editor (new in 0.9.0)

**Surfaces** in the Map panel, or **F6** (`PresetPanelKey` in the config file), opens the map's own road surfaces. **New** makes one, **Duplicate** copies it and **Delete** removes it (its pieces go back to its base). Give a piece one with the Selection panel's Surface list. **Save to library** saves the surface to the map and keeps a copy for all your maps (`BepInEx/config/MapMaker/surfaces.json`): it is listed as "(library)", and using it copies it into that map. **Save** changes only the current map, and other maps keep their copy. **Remove from library** leaves maps that use it unchanged. The first time, the surfaces in your own maps are added to the library. Drag the editor by its title.

| Setting | Range | What it does |
|---|---|---|
| Base | the game's surfaces | the look and handling it starts from |
| Tint | six colours | a Magma-based surface keeps its lava look, untinted |
| Acceleration, Friction, Grip, Drift friction | 0 to 5, 1, 3, 5 | the car's handling; "base" means the base surface's value; middle click a slider or its name to go back to it |
| Slowdown | 0 to 3, off by default | a fast car loses speed steadily while on it (40% of top speed per second at 1), never below a quarter of top speed (about 40 km/h) |
| Built-ins | Magnet, Penalty | ready to use; Penalty is green asphalt with Slowdown 1 |
| Magnet | 0 to 3 | above 0, pulls the car onto the surface, also on walls and ceilings |
| Magnet grab / release | 0.5 to 5 m / 0 to 1 s | how near it grabs, and how long it holds after contact is lost |
| Magma time | 0.5 to 30 s, the game's by default | how long a car lasts on magma; crossing to another magma surface never adds time |
| Magma | on / off | kills like the game's magma, with its countdown, which carries on from one magma surface to the next |
| Locked from traps | on / off | traps and round modifiers that change road surfaces leave this one as it is |

Drag a slider or type the number, then press **Save**; one undo takes it back. A test drive closes the editor, and F6 brings it back to tune while you drive. Surfaces are saved in the map, count towards its records, and go to other players with it.

### Checkpoints and traps

The palette's **Traps** branch holds the game's obstacles, grouped by type, including the checkpoint. Surface swap, delete, scatter and game modifier obstacles are left out. In the editor they are still ghosts; in a race or test drive they are the real, working obstacles. A car cannot finish until it has passed every checkpoint. In a test drive, R also puts broken and pushed traps back.

### Signs & Decor (new in 1.6.0)

The palette's **Signs & Decor** branch holds the mod's own items. They are placed, moved, scaled and mirrored like any other piece, and stay exactly where you put them. Mirroring front-to-back (K) turns Floating text around, as intended.

| Item | Id | Collision | Text |
|---|---|---|---|
| Flat arrow (straight, left, right, U-turn), 0.2 m thick | `asset/flat-arrow-straight`, `-left`, `-right`, `-uturn` | no | |
| Flat text | `asset/flat-text` | no | yes |
| Floating arrow | `asset/float-arrow` | no | |
| Floating text | `asset/float-text` | no | yes |
| Light strip (upright, 4 m high) | `asset/light-strip` | no | |
| Arrow sign (board on posts) | `asset/sign-arrow` | yes | |
| Blank sign (board on posts) | `asset/sign-text` | yes | yes |
| Cone | `asset/cone` | yes | |
| Coloured block | `asset/block` | yes | |

With items selected, the Selection panel shows **Text** (for items with text) and **Colour** (a `#RRGGBB` field and eight swatches). A change applies to every selected item that has that property, as one undo step. Place an item first: the held one shows its default text and colour. On signs the colour is the board, and the writing or arrow is dark.

In the map file, a piece takes two optional fields:

```json
{ "piece": "asset/sign-text", "pos": [0, 0, 20], "rot": [0, 0, 0, 1], "scale": [1, 1, 1], "text": "SHORTCUT", "color": "#FFCC00" }
```

- `text`: one line of at most 64 characters. Rich-text tags are shown as typed.
- `color`: `#RRGGBB`. Missing or invalid means the item's own colour.

Text, colour and items without collision never change a map's records or author time; items with collision do. A map with any of these items is saved as `formatVersion` 4, so MapMaker 1.5.1 and older refuse it. **Everyone online needs 1.6.0 or newer.**

### Podium

**Podium** in the Map panel places the marker for the end-of-race podium, with the same controls as Finish. It is optional.

### Saving and loading

- **Save** writes `BepInEx/config/MapMaker/maps/<id>.ssmap.json`. It is refused, with the reason, if the map has no name or Start marker, if the id is invalid or belongs to another map, or if the map is otherwise invalid. A map without a Finish is saved as unfinished: it shows greyed out as "Unfinished" in level select and cannot be played until you add a Finish and save again.
- **Save As** writes a new file and leaves the old one as it was.
- **Load** lists the maps made for the scenery you are on and rebuilds the level with the one you pick.
- **Scenery** picks the stock level whose environment surrounds the map (the map's host). Changing it reloads the editor on that level, keeping the pieces and markers; it counts as an unsaved change, and Save writes the same file. Move the start marker if the new scenery needs it. It is refused during a test drive.
- **New** starts an empty map: just the scenery, with the level's own track hidden.
- **Autosave:** unsaved changes are written every 60 seconds to `BepInEx/config/MapMaker/maps/autosave/`, and also when you leave them behind (exit, New, Load, scenery change, quitting the game). If any are left over, **Edit Map** lists them first, tagged `(autosave)`: open one and save it to keep the changes. A successful save removes it.
- **Edit Map** has **Delete**, **Rename** and **Duplicate** buttons beside the selected map. Rename types the new name over the title: Enter saves it, Escape cancels; the map keeps its id, so records stay with it, and its autosaves are renamed too.\n- Saving over a **different** map (same id) warns first; Save again within 4 seconds to replace it. The old one moves to `maps/deleted/`. Delete needs a second press within 4 seconds and moves the map (and its author ghost) to `maps/deleted/`; move the files back to restore it. Duplicate makes `<id>-copy`. Maps from plugin packages cannot be deleted.
- With unsaved changes, New and Load ask you to press or pick a second time within 4 seconds.
- A saved map appears in the level select (see Playing your maps) and in the **Edit Map** list. Saving a map loaded from the list overwrites its file.

### Test drive

**Test drive** builds the map and starts you at the Start marker (a new map gets one at your car); **Drive from here** (or **F5**) puts you on whatever the middle of the screen is looking at, facing the way the camera does (at the cursor if it sees nothing). F5 returns to the editor with nothing selected (a held piece stays in your hand). Your car is silent while you edit; its sound comes back for test drives, Validate and when you leave the editor. Back in the editor, the game's own race recap shows your run: the line in your car's colours and a ghost car that keeps driving it. Press X (the game's restart ghosts key) to restart the ghost from the point of the run nearest the cursor. The replay is always on while you edit: it stays until you clear it (Backspace or Clear replay), start another test drive, load or start a map, or exit the editor, and the game's round resets no longer hide it. A run that did not reach the finish is replayed as far as it went. If the car died or you restarted, the replay is the last stretch in which the car really moved (not the car waiting at the start after the reset). X with no run yet says "Test drive first". A test drive run is marked as not counting (the timer shows it). A test drive is refused while the results of a finished run are still up.

### Records and medals

A custom map has its own records, and a run on it never reads or writes the stock level's ghosts or sends the "beat the game ghost" event. In Time Trial your best run is saved in `BepInEx/config/MapMaker/records/` and its ghost races you. A record belongs to one layout: changing the pieces, Start, Finish, scenery or laps starts a new one, and undoing the change brings the old one back. Name, author and description do not count, and neither do Signs & Decor items without collision. A stock level carrying pieces you placed but have not built saves nothing. The game's unlock and achievement checks are not blocked.

The **author time** is the time to beat: its ghost races you. Only **Validate** sets it; Time Trial runs and test drives never change it. **Reset time** in the Map panel (press twice, on a saved map) deletes it and its ghost.

Every round you finish while validating counts, and the fastest time is kept, also when you validate again. Save the map in your own maps folder (with Start and Finish), then press Validate in the Map panel: the round restarts with a full countdown, without infinite jumps or dashes. Finish to save the time and the author ghost, or press F5 to cancel. The ghost file sits next to the map file, so share both. Edit Map shows the author time and medal times, and a Time Trial finish on a validated map shows the medal earned:

| Medal | Time to beat or equal |
|---|---|
| Author | the author time |
| Gold | the next whole second above author x 1.06 |
| Silver | the next whole second above author x 1.2 |
| Bronze | the next whole second above author x 1.5 |

### Laps

Set **Laps** (1 to 10) in the Map panel and, for a loop, put Finish where Start is. More than 1 lap needs at least one checkpoint. Each finish crossing with all checkpoints passed, before the last lap, shows `Lap n/N` and brings that player's checkpoints back; the last one finishes, with the time of all laps.

### Export

**Export** in the Map panel writes a saved, finished map to `BepInEx/config/MapMaker/export/<Name>-<version>.zip`, a Thunderstore package with the manifest, a 256x256 icon drawn from the track, a README, the map and its author ghost if it has one. The map's Version must look like `1.0.0`. MapMaker does not upload anything. Set `ModDependency` in the `[Export]` section of the config file to MapMaker's dependency string (`Author-Name-1.2.3`) to list it in the manifest; otherwise add it to `manifest.json` yourself before uploading.

### Share

**Share** in the Map panel copies a saved, finished map (and its author ghost if it has one) to `BepInEx/config/MapMaker/share/<id>/` and opens that folder. Send the files to a friend; they put them straight into their `BepInEx/config/MapMaker/maps/` folder. Friends who join your lobby get the map automatically and do not need this.

## Putting map files in place

Map files must end in `.ssmap.json`. They are discovered in two places:

- `BepInEx/config/MapMaker/maps/` - your own maps. The folder is created on first start and survives mod updates.
- `BepInEx/plugins/**/maps/` - maps shipped inside other Thunderstore packages (any `maps` folder under `plugins`).

Example maps (a short straight on the Snake host, and a map that references a piece that does not exist) are in the `sample-maps/` folder of the source repository. They are not bundled in this package.

## Playing your maps

Maps appear in the **Time Trial** and **Classic** level select, after the stock levels, each as its own entry under the map's name (with a ` (2)` suffix if the name is already taken). The level select shows the map's own track as its 3D preview, with its host level's picture; a map too large to preview (over 200,000 vertices) shows the host level's preview instead. Pick one to race it; pick a stock level to play it unchanged. A map whose host level does not exist is left out, with a warning in the log.

The `ListMapsKey` setting (in `[General]` in `BepInEx/config/slipskid.mapmaker.cfg`, default **F8**) reloads the cfg file, rescans the map folders and logs every map found to the BepInEx log as `id | name | host | file`. Opening the level select or Edit Map also rescans, so added files appear without it; a file that cannot be loaded is named on screen.

## Playing online

Online play works when everyone in the session has MapMaker installed.

- The host picks the map in the level select, and everyone plays it. A client's level select lists the stock levels only.
- If a friend already has the identical map file (same `id` and same file contents, checked with SHA-256), their own copy is used and nothing is sent.
- Otherwise the host sends the file automatically when they join the lobby (and again whenever the host changes the map). It is checked, validated like any other map and saved in `BepInEx/config/MapMaker/maps/received/` as `<id>-<first 8 hash characters>.ssmap.json`, so it is not sent again next time. Received files are only used when a host announces exactly that map; they are not listed as your own maps.
- Only the JSON map is ever sent or loaded. Maps over 5 MB are refused. A received file that fails validation is discarded, and that player plays the stock level.
- If the race starts before a friend's download finishes, their game waits up to 10 seconds before reporting the level as loaded. If the file still is not there, they play the stock level for that round (with a warning in their log) and get the map from the next round. The host's checkpoints still reach them there, so they may be unable to finish that round.
- Transfers are paced (about 160 KB per second in total, shared between friends) so they never flood the connection; lost pieces are re-requested automatically. Maps up to a few hundred KB arrive in seconds, but multi-MB maps take longer (a 5 MB map takes about half a minute). Pick big maps in the lobby, before starting the race: if a download is still running after the 10 second wait, that friend plays the stock level for one round and may be unable to finish it (the host's checkpoints still apply).
- The `received/` folder keeps the 20 most recently used maps; older ones are deleted automatically. A map that a friend's game rejects as invalid is not downloaded again until the next session.
- A player who joins in the middle of a round gets the map from the next round.
- Players without the mod get no map and play the stock level. Mixing players with and without the mod, or different MapMaker versions, is not supported (a version mismatch is logged and that player plays stock, but the host's checkpoints and traps still appear for them, and they may be unable to finish).

Every step is logged with a `[MapSync]` prefix (announce sent/received, local copy found or requested, chunk progress, verified, saved, built), so both players' `LogOutput.log` files show what happened.

## Pieces come from your own install

MapMaker ships no game assets. The piece catalog is built automatically from the levels in your own Slip & Skid installation, a couple of seconds after the main menu first loads. The catalog includes every road section and stage structure (bridges, arches, walls, pyramids, sand mounds, pipes, rails) from all tracks, plus the biome scenery, grouped by shape. Map files only reference pieces by id: `tile/<mesh>/<scale>/<usage>/<sourceLevel>` for track pieces (for example `tile/R001B101/100x100x100/road/Snake`) or `biome/<prefab>/<path>` for scenery. Ids from older maps (`<sourceLevel>/tile/<guid>`, `<sourceLevel>/prop/<path>`) still work. If a map references a piece that is not in your catalog, a warning is written to the log and that piece is skipped; the rest of the map is still built.

## Limitations

- Online play needs the mod on every player's machine (see Playing online). Spectators are not handled.
- Checkpoints are obstacle pieces from the palette's Traps branch. The older `markers.checkpoints` field of the map format is ignored, with a warning in the log.
- Records and medals are Time Trial only. There are no online leaderboards.
- In an online client's level select, the host's map shows as the level it is built on (clients do not list maps). The map is still sent and built.
- The editor is solo only. Export writes a zip; uploading it is up to you.
- Maps with checkpoints or traps opened in an older MapMaker load without them.
- Apart from Signs & Decor, only stock pieces from the game's own levels: no custom meshes, images or spline roads.
- Map files up to `formatVersion` 4. Files with a higher `formatVersion` are rejected; unknown fields are ignored. JSON parsing is lenient: trailing commas and content after the root object are accepted. If a map's `gameBuild` differs from the running game build, a warning is logged and the map is still built.

## Troubleshooting

Check `BepInEx/LogOutput.log` for lines from `MapMaker`. A successful start logs `MapMaker <version> loaded`. Editor messages are prefixed `[Editor]`, main menu messages `[Menu]`, and messages about opening the editor `[Launcher]`.
