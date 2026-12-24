# MapEditor (Core, 0.1.0)

Loads custom maps for Slip & Skid. A map is a `.ssmap.json` file that places stock road pieces (tiles and props) onto one of the game's existing levels, which acts as the "host" level. When you start the host level with that map active, the host's own road tiles are replaced by the map's pieces, and the start line, finish line and checkpoints are moved to the map's markers.

This is the Core release: it is the loader and format only. **There is no in-game editor UI yet.** Maps are written as JSON by hand or by tools.

## Installing

Install through a mod manager (r2modman / Thunderstore), which also installs the required BepInEx pack (`SlipSkid_Modding-BepInExPack_SlipSkid`).

## Putting map files in place

Map files must end in `.ssmap.json`. They are discovered in two places:

- `BepInEx/config/MapEditor/maps/` - your own maps. These survive mod updates.
- `BepInEx/plugins/**/maps/` - maps shipped inside other Thunderstore packages (any `maps` folder under `plugins`).

Example maps (a short straight on the Snake host, and a map that references a piece that does not exist) are in the `sample-maps/` folder of the source repository. They are not bundled in this package.

## Choosing a map

1. Start the game once so the config file `BepInEx/config/slipskid.mapeditor.cfg` is created.
2. Set `ActiveMap` to the map's `id` (the `id` field inside the `.ssmap.json`, not the file name).
3. Start the map's host level. If the active map's `host` matches the level, the map is built.

In game, press **F8** to list the discovered maps in the BepInEx log and cycle the active map.

## Pieces come from your own install

MapEditor ships no game assets. On first start it harvests the available tiles and props from every stock level in your own Slip & Skid installation and caches the list on disk (keyed by game build). Map files only reference pieces by id, in the form `<sourceLevel>/<kind>/<stableKey>`, where kind is `tile` or `prop`. A map that references a piece your install does not have is reported in the log.

## Limitations

- Single-player / host-only. Other players would need the same map file, and multiplayer races with custom maps are not supported.
- No editor UI, test drive, lobby sync or publishing UI.
- Only stock pieces from the game's own levels: no custom meshes or spline roads.
- Map format version 1 only. Files with a higher `formatVersion` are rejected; unknown fields are ignored.

## Troubleshooting

Check `BepInEx/LogOutput.log` for lines from `MapEditor`. A successful start logs `MapEditor 0.1.0 loaded`.
