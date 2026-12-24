# Changelog

## 0.1.0

- Initial Core release.
- Harvests road tiles and props from every stock level in your own install (no game assets are shipped).
- Loads `.ssmap.json` maps (format version 1) built from those stock pieces and builds them onto their host level.
- `ActiveMap` config entry selects the map to build; F8 lists the available maps.
- Maps are discovered in `BepInEx/config/MapEditor/maps/` and `BepInEx/plugins/**/maps/`.
- No editor UI yet.
