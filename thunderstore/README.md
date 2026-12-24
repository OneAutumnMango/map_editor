# MapEditor (Core, 0.1.0)

Loads custom maps for Slip & Skid. A map is a `.ssmap.json` file that places stock road pieces (tiles and props) onto one of the game's existing levels, which acts as the "host" level. When you start the host level with that map active, the host's own road tiles are replaced by the map's pieces, and the start line, finish line and podium are moved to the map's start, finish and podium markers. Checkpoints are not supported yet (see Limitations).

This is the Core release: it is the loader and format only. **There is no in-game editor UI yet.** Maps are written as JSON by hand or by tools.

## Installing

Install through a mod manager (r2modman / Thunderstore), which also installs the required BepInEx pack (`SlipSkid_Modding-BepInExPack_SlipSkid`).

## Putting map files in place

Map files must end in `.ssmap.json`. They are discovered in two places:

- `BepInEx/config/MapEditor/maps/` - your own maps. The folder is created on first start and survives mod updates.
- `BepInEx/plugins/**/maps/` - maps shipped inside other Thunderstore packages (any `maps` folder under `plugins`).

Example maps (a short straight on the Snake host, and a map that references a piece that does not exist) are in the `sample-maps/` folder of the source repository. They are not bundled in this package.

## Choosing a map

1. Start the game once so the config file `BepInEx/config/slipskid.mapeditor.cfg` is created.
2. In the `[General]` section, set `ActiveMap` to the map's `id` (the `id` field inside the `.ssmap.json`, not the file name). Leave it empty to play stock levels.
3. Start the map's host level. If the active map's `host` matches the level, the map is built.

The config file is not watched while the game runs. To change the map mid-session, edit `ActiveMap` in the cfg, then press F8 in game; the change applies from the next race or round (or restart the game). It does not affect a round already in progress. `ActiveMap` is trimmed and compared in lower case (map ids are lowercase).

The `ListMapsKey` setting (also in `[General]`, default **F8**) reloads the cfg file, rescans the map folders, re-applies `ActiveMap` and logs every map found to the BepInEx log as `id | name | host | file`.

## Pieces come from your own install

MapEditor ships no game assets. The piece catalog is built automatically from the levels in your own Slip & Skid installation, a couple of seconds after the main menu first loads. Map files only reference pieces by id, in the form `<sourceLevel>/<kind>/<stableKey>`, where kind is `tile` or `prop`. If a map references a piece that is not in your catalog, a warning is written to the log and that piece is skipped; the rest of the map is still built.

## Limitations

- Solo / local play only; the map is ignored in online sessions (a log line says so). Other players would need the same map file, and multiplayer races with custom maps are not supported.
- Checkpoints are not supported yet. No stock level has `CheckPoint` objects to clone, so a map's checkpoint markers are ignored with a warning in the log.
- No editor UI, test drive, lobby sync or publishing UI.
- Only stock pieces from the game's own levels: no custom meshes or spline roads.
- Map format version 1 only. Files with a higher `formatVersion` are rejected; unknown fields are ignored. JSON parsing is lenient: trailing commas and content after the root object are accepted. If a map's `gameBuild` differs from the running game build, a warning is logged and the map is still built.

## Troubleshooting

Check `BepInEx/LogOutput.log` for lines from `MapEditor`. A successful start logs `MapEditor 0.1.0 loaded`.
