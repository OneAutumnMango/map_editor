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
- No editor UI, test drive or publishing UI.
- Only stock pieces from the game's own levels: no custom meshes or spline roads.
- Map format version 1 only. Files with a higher `formatVersion` are rejected; unknown fields are ignored. JSON parsing is lenient: trailing commas and content after the root object are accepted. If a map's `gameBuild` differs from the running game build, a warning is logged and the map is still built.

## Troubleshooting

Check `BepInEx/LogOutput.log` for lines from `MapEditor`. A successful start logs `MapEditor 0.1.0 loaded`.
