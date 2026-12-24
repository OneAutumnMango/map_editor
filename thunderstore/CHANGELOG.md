# Changelog

## 0.1.0

- Initial Core release.
- Builds a piece catalog of road tiles and props from the stock levels in your own install, automatically shortly after the main menu loads (no game assets are shipped).
- Loads `.ssmap.json` maps (format version 1) built from those stock pieces and builds them onto their host level.
- `ActiveMap` config entry (`[General]`) selects the map to build. Edit `ActiveMap` in the cfg, then press F8 in game; the change applies from the next race or round (or restart the game).
- `ListMapsKey` (default F8) reloads the cfg, rescans the map folders, re-applies `ActiveMap` and logs `id | name | host | file` for each map.
- Online play when everyone has the mod: the host's map is used for everyone, and it is sent automatically to friends who don't have the identical file (saved under `maps/received/`). Clients' own `ActiveMap` is ignored while in someone else's session.
- Checkpoints are not supported yet; a map's checkpoint markers are ignored with a warning.
- A warning is logged when a map's `gameBuild` differs from the running build.
- Pieces missing from the catalog are logged and skipped.
- Maps are discovered in `BepInEx/config/MapEditor/maps/` and `BepInEx/plugins/**/maps/`.
- No editor UI yet.
