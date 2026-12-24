# Map Editor — Sub-project 1: Core (design)

Date: 2026-12-24 · Status: approved (decomposition + approach A)

## Context

In-game map editor for Slip & Skid, shipped as a Thunderstore-compatible BepInEx plugin.
The full project is split into five sub-projects, each with its own spec and plan:

1. **Core** (this spec): piece catalog, map file format, map builder.
2. Editor: free camera, palette, placement gizmo with grid/elevation/angle snap and speed keys, surface picker, undo/redo, copy, save/load.
3. Test drive: start from any piece or checkpoint, record the run, and show the path and trail (reusing `PlayerRaceRecapDisplay`).
4. Multiplayer: the host sends the map JSON to clients over Netcode custom messages, with a version/catalog check.
5. Publishing: export a Thunderstore-ready zip (manifest, icon, README, map JSON).

Everything later depends on Core. Core is done when a hand-written map JSON loads onto a stock host level, can be raced solo start to finish, and surface-swap cards work on its tiles.

## Game facts this relies on (from decompiled Assembly-CSharp)

- Unity Mono build, Unity Netcode for GameObjects, Newtonsoft.Json present.
- `Game.Levels.Level` (ScriptableObject): `name`, `sceneName`, `biomeSurface`, `difficulty`. `LevelManager.instance.levels` lists them.
- `LevelDefinition` (one per level scene): `startLine`, `finishLine`, `endGamePlatform`, `checkpoints`, `tiles` (`List<LevelTileObject>`), `AddTile/RemoveTile/ClearTiles/GetTileFromId`, `RefreshScene()`.
- `World.LevelTileObject`: `SerializableGuid id`, `Mesh nonBatchedMesh`, `SurfaceInfo`, MeshRenderers. Road colliders are on `LevelManager.roadTileLayer`.
- Surface swaps are networked by tile id string (`GameManager.SwapSurfaceLevelTileNetwork`).
- The game already loads scenes additively (`MainMenu.LoadPreviewSceneRoutine`), so harvesting this way is precedented.
- `LevelManager.InitLevel()` runs once a level scene is ready. This is our build hook.

## Scope

In:
- **Piece catalog.** Harvest road tiles (`LevelTileObject`) and props (selected static scenery renderers) from every stock level by loading each one additively, cloning into a hidden `DontDestroyOnLoad` root, and unloading. Cache the list of harvested piece IDs to disk, keyed by the game build GUID, so later starts can skip unchanged levels where possible.
- **Map format** `*.ssmap.json` (see Interfaces), with its own serializer and validator. Pure C#, no UnityEngine, so it is unit-testable.
- **Map builder.** When a custom map is active and a level inits:
  - hide host road tiles and remove them from `LevelDefinition.tiles`;
  - spawn the map's pieces from the catalog and register them with `AddTile`, using deterministic tile ids;
  - move `startLine`, `finishLine` and `endGamePlatform` to map markers;
  - replace host checkpoints with the map's checkpoints (or none);
  - call `RefreshScene()`.
- **Active-map selection for Core only:** a BepInEx config entry `ActiveMap` (map id) plus a hotkey that logs available maps. The real UI belongs to sub-projects 2 and 4.
- **Map discovery:**
  - `BepInEx/config/MapEditor/maps/*.ssmap.json` (user maps, survive mod updates);
  - `BepInEx/plugins/**/maps/*.ssmap.json` (maps shipped as Thunderstore packages).
- **Thunderstore packaging:** `manifest.json`, 256×256 `icon.png`, `README.md`, `CHANGELOG.md`, the plugin DLL under `plugins/`. Depends on `SlipSkid_Modding-BepInExPack_SlipSkid-6.0.697`. A `package.ps1` script produces the zip.

Non-goals (Core):
- Any editor UI, test drive, publishing UI. (Lobby map sync was pulled forward: see the online sync addendum.)
- Custom meshes, spline roads, MapKitLoader compatibility.
- Redistributing game assets: pieces are always harvested from the user's install.
- ~~Multiplayer races~~: now supported when everyone has the mod; see [the online sync addendum](2026-12-24-online-sync-addendum.md).

## Architecture

```
MapEditor.Format   (netstandard2.1, no Unity)  MapDocument, PieceRef, Marker, Serializer, Validator, TileIdHasher
MapEditor          (netstandard2.1, BepInEx plugin, refs game + Format)
  Plugin            entry point, config, Harmony bootstrap
  Catalog/          PieceCatalog, LevelHarvester, CatalogCache
  Building/         MapBuilder, HostLevelAdapter (start/finish/checkpoints/tiles)
  Discovery/        MapRepository (finds and loads *.ssmap.json)
  Patches/          LevelManager.InitLevel postfix, Awake guards during harvest
MapEditor.Format.Tests (net9.0, xUnit)
thunderstore/       manifest.json, icon.png, README.md, CHANGELOG.md
build/package.ps1
```

Data flow:
1. Plugin `Awake` loads config and applies Harmony.
2. In the main menu, `LevelHarvester` walks `LevelManager.levels`. For each level it loads the scene additively with game-manager Awakes suppressed, clones the pieces into the catalog, and unloads it.
3. `MapRepository` indexes map files.
4. The user starts a level. If `ActiveMap` is set and that map's `host` equals the level, the `InitLevel` postfix runs `MapBuilder.Build`.

### Harvest isolation (key risk)

Loading a level scene additively runs `Awake` on its `LevelDefinition`, `LevelManager`, `CheckPoint`, music and other singletons. That can register duplicate checkpoints or replace singleton `instance` fields.

Mitigation:
- Harmony prefixes skip `Awake`/`OnEnable`/`Start` of known game singletons and registrars (`LevelManager`, `LevelDefinition`, `CheckPoint`, `ScorePointZone`, `SpeedCamera`, `StartLine`, `FinishLine`, `MusicManager`, cameras, `NetworkObject`) while `LevelHarvester.IsHarvesting` is true and `gameObject.scene` is the scene being harvested.
- On the `sceneLoaded` callback, every root of that scene is deactivated before the next frame.
- Clones are made from deactivated sources, so their components never wake until the builder activates them in a real level.

The proof-of-concept task verifies this before anything else builds on it.

## Interfaces

### Map file (`*.ssmap.json`, formatVersion 1)
```json
{
  "formatVersion": 1,
  "id": "author.mapname",
  "name": "Map Name",
  "author": "Author",
  "version": "1.0.0",
  "host": "LevelName",
  "gameBuild": "e64592a2e50e4642ac641c4eb3106496",
  "difficulty": 3,
  "isReversible": false,
  "pieces": [
    { "piece": "tile/R001B101/100x100x100/road/LevelName", "pos": [0,0,0], "rot": [0,0,0,1], "scale": [1,1,1], "surface": "Asphalt" }
  ],
  "markers": {
    "start":  { "pos": [0,0,0], "rot": [0,0,0,1] },
    "finish": { "pos": [0,0,0], "rot": [0,0,0,1] },
    "podium": { "pos": [0,0,0], "rot": [0,0,0,1] },
    "checkpoints": [ { "pos": [0,0,0], "rot": [0,0,0,1] } ]
  },
  "deathDepth": -50
}
```
- `deathDepth` is the distance in metres below the lowest placed piece at which players die; the sign is ignored (-50 and 50 mean the same) and values under 5 are raised to 5.
- Piece ids are described in [Piece catalog and ids](#piece-catalog-and-ids): `tile/<mesh>/<scaleKey>/<usage>/<level>` or `biome/<prefab>/<path>`. The 0.1 ids `<sourceLevel>/tile/<guid>` and `<sourceLevel>/prop/<transformPath>` are still accepted and resolve through aliases.
- `surface` is optional (default: the piece's own) and names a `Surface` asset.
- Unknown JSON fields are ignored, so later sub-projects can add fields without breaking older readers.
- `formatVersion` greater than the supported version is rejected with a clear message.

### Piece catalog and ids

Analysis behind this: `docs/notes/level-contents.md`. Nearly every stage part (bridges, arches, walls, pyramids, sand mounds, pipes, rails) is a road tile (`LevelTileObject`) placed upright, upside down, on its side or stretched. So the catalog offers every tile type of every stock level, plus the biome scenery.

- **Tile entries.** Root tiles are grouped per level by (mesh, scaleKey, usage). Usage comes from the tile's rotation: `road` (road normal up), `upside-down`, `vertical` (normal horizontal) or `other` (tilted). Each group becomes one entry per source track, because materials and surfaces differ per track. The entry's prototype is a clone of one representative instance: the one with the most common yaw-free rotation, then the smallest tile guid. Its native rotation has the world yaw removed (`road` = exactly Euler(270,0,0), `upside-down` = Euler(90,0,0)). Prototype preparation is unchanged: nonBatchedMesh, layer-16 duplicates for physical blocking, SurfaceInfo. The car reads surfaces only from the Default-layer tile colliders (its `floorLayerMask` excludes layer 16). A surface swap at build also updates the root tile's own layer-16 copy, for consistency only. The 3695 stock root tiles give about 500 tile entries in 304 (mesh, scale, usage) groups.
- **Families.** At harvest each distinct (mesh, scale, nested layout) is measured once: a collider-only copy is raycast on a grid of cells up to 1 m at the canonical rotation, taking about 0.1 s for all 264 (mesh, scale, layout) profiles. The deterministic rule set (`ShapeClassifier`, pure code in Format) reads the openings and height profiles and assigns a family plus a readable label:
  - Straight, Curve, Slope, Bank/Wall-ride, Junction, Tunnel/Pipe, Structure, Obstacle, Special;
  - Scenery holds the biome props;
  - stretched instances (scale ratio > 1.5) and standalone `Border###` walls are Structure;
  - an 8-entry override table fixes known misreads. For example, `R060` (Sand storm mounds) and `R109`/`R110` (pyramid faces) are Obstacle.
- **Tree** (`IPieceCatalog.Tree`, a `PieceTreeNode`). Tiles: `Family > "code · label" > "usage · border · scale" > source track`. Tiles placed vertical, upside down or tilted are stage structures (bridge supports, walls, arches). They are filed under Structure (still `shape > variant > track`) unless their family is already Obstacle or Structure. `PieceInfo.Family` keeps the shape family; ids are unaffected. Scenery: `Scenery > biome > top-level group`. Node `Path`s join names with ` > `, because family names contain `/`. Children are sorted deterministically, and every node knows its piece count.
- **Ids** never depend on level order:
  - tiles: `tile/<mesh>/<scaleKey>/<usage>/<level>`. The scaleKey is the lossyScale rounded to integers, e.g. `100x100x1000`. A second nested-tile layout of the same mesh (some instances lack border pieces) gets `~2`;
  - biome props: `biome/<prefab>/<path>`, where a path segment whose name a sibling shares gets `~<siblingIndex>`;
  - scene props under `environmentVisualRoot` keep `<level>/prop/<path>`. All stock levels leave that root empty.
- **Aliases.** `PieceCatalog.TryGet` also resolves the 0.1 ids:
  - `<level>/tile/<guid>[#n]` maps to its group's entry, keeping that instance's own native rotation, scale and (if it differs from the representative's) root surface. Nested Border tiles come from the representative.
  - `<anyLevel>/prop/<path>[#n]` maps to the `biome/...` entry.

  Each alias has exactly one target; a conflicting registration is refused and logged. `PieceInfo.Aliases` lists them.
- **Debug.** `[Debug] DumpCatalog` writes `catalog-dump.txt` (one line per piece with family, code, usage, scale and instance count) and `catalog-tree.txt` (the indented tree with counts, the alias table with the `rot` that reproduces an old placement under the new id, and an alias self-check).

### Tile ids
Each spawned tile gets `SerializableGuid` = `TileIdHasher(map.id, map.version, pieceIndex)`, a deterministic UUIDv5-style hash. Every client building the same file then produces the same ids, so networked surface swaps resolve.

### Code contracts
- `IPieceCatalog`
  - `bool TryGet(string pieceId, out PieceTemplate t)`
  - `IReadOnlyList<PieceInfo> All`, `bool IsReady`, `PieceTreeNode Tree`
  - `PieceInfo` carries id, display name, source level, kind, bounds, native rotation/scale, `Family`, `ShapeCode`, `ShapeLabel`, `Usage`, `ScaleKey` and `Aliases`.
  - `PieceTreeNode { Name, Path, Children, PieceIds, Count }`.
- `MapValidator.Validate(MapDocument) -> ValidationResult` (errors and warnings, each with a JSON path).
- `MapBuilder.Build(MapDocument, LevelDefinition) -> BuildReport` (spawned count, missing pieces, warnings).

## Error handling

| Case | Behaviour |
|---|---|
| Missing piece id (game updated, different build) | Skip the piece, add it to `BuildReport`, log a warning with the id. Logged warning in Core; in-game toast deferred to sub-project 2 (editor UI). |
| `gameBuild` differs from the running build | Warning only (logged: `Map '<id>' was made for game build X, running Y`); build anyway. The running build is `Application.buildGUID`, the same 32-hex form as the `gameBuild` field. |
| Invalid JSON or schema | Map is not listed; error logged with file and JSON path. |
| `host` level not found | Map is not listed; error logged. |
| Harvest of one level throws | Skip that level, unload it, continue; log it. |
| Missing start or finish marker | Validation error; map is not loadable. |
| Online session | Superseded by [the online sync addendum](2026-12-24-online-sync-addendum.md): the host's map is used for everyone and sent to clients that lack the identical file. (The earlier rule, map ignored online, was removed.) |
| Build throws midway | Destroy spawned pieces, restore host tiles and markers, log the error. The level stays playable as stock. |

## Testing

- **Unit (xUnit, `MapEditor.Format.Tests`):** serializer round-trip, unknown-field tolerance, version rejection, validator rules, and that `TileIdHasher` is deterministic and unique per index.
- **In-game smoke checklist**, run against an r2modman profile and checked in `LogOutput.log` plus visually:
  1. Harvest completes and logs piece counts per level, with no duplicate-singleton errors.
  2. Main menu, lobby and stock races still behave normally with no map active.
  3. A sample map (three pieces in a straight line, start, finish) loads on its host and is drivable to the finish.
  4. A surface-swap card applied to a spawned tile changes it.
  5. A missing-piece map builds with a warning and does not crash.
- A `sample-maps/` folder in the repo holds the smoke-test maps.

## Failure-mode check

1. **Stock road meshes are statically batched, so the clones render nothing or the whole combined mesh.** Critical. Mitigation: the clone uses `LevelTileObject.nonBatchedMesh` where present. The proof of concept (plan Task 2) measures this first. If no usable per-piece mesh exists, fall back to the `MeshCollider.sharedMesh` for the visual and flag it.
2. **Harvest side effects** (duplicate singletons, music, network objects). Critical. Mitigation: the Awake guards and root deactivation above, proven in the proof of concept. Fallback: harvest only from the level currently loaded, which restricts props from other tracks until it is solved.
3. **Players spawn or respawn relative to host data we did not move** (spawn points, death plane, respawn on fall). Minor-to-critical, unknown. Mitigation: the proof of concept reads `CheckForFallFromTrack` and the spawn code. Any extra transforms found get added to `HostLevelAdapter`. `deathDepth` is in the format from day one.
4. **Harvest time on every launch.** Minor. Mitigation: harvest lazily, on first need rather than at boot, and log the timing. A persistent catalog cache is a later optimisation.

## Rollout

- Plugin GUID `slipskid.mapeditor`. Thunderstore name `MapEditor`; the namespace (team) is chosen at publish time.
- Version 0.1.0 = Core, published only if the user chooses. Not required for later sub-projects.
