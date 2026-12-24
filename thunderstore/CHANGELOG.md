# Changelog

## 0.1.0

- Initial Core release.
- Builds a piece catalog of road tiles and props from the stock levels in your own install, automatically shortly after the main menu loads (no game assets are shipped).
- Loads `.ssmap.json` maps (format version 1) built from those stock pieces and builds them onto their host level.
- `ActiveMap` config entry (`[General]`) selects the map to build; changes apply from the next race or round.
- `ListMapsKey` (default F8) rescans the map folders, re-applies `ActiveMap` and logs `id | name | host | file` for each map.
- Pieces missing from the catalog are logged and skipped.
- Maps are discovered in `BepInEx/config/MapEditor/maps/` and `BepInEx/plugins/**/maps/`.
- No editor UI yet.
