# Changelog

## 0.2.0

- In-game map editor: press F7 in a solo or local race (never online).
- Palette with a searchable piece tree and thumbnails; selection inspector (position, rotation, scale, surface); Start and Finish markers.
- Placement uses the game's own obstacle placement controls, with surface, anchor, grid and angle snap, undo / redo, copy, paste and duplicate.
- New, Load, Save, Save As and Set active. Saved maps use the same format as before (version 1).
- Test drive from the Start marker or the cursor (F5). Back in the editor, the game's own race recap replays the run: its line and a looping ghost car, which X restarts near the cursor. If the recap cannot be shown, the editor draws its own trail instead.
- Free rotation with the game's rotation sphere (hold RMB / Alt, then grab with LMB / Space and drag). Every rotation turns a piece about its centre, and the quarter turn eases in and out without overshooting.
- The camera orbits the moved piece's centre: rotating, selecting, undo and redo do not move it. The selected piece is highlighted.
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
- Maps are discovered in `BepInEx/config/MapEditor/maps/` and `BepInEx/plugins/**/maps/`.
- No editor UI yet.
