# Level contents: what the stock stages are made of (2026-12-24)

Source: `[Debug] DumpScenes = true` (code: `src/MapEditor/Catalog/SceneDumper.cs`). During the main-menu harvest it writes
`BepInEx/config/MapEditor/scenes/<Level>.txt` for all 16 levels and `biome_<Prefab>.txt` once per biome prefab. Each level file has:
- the full hierarchy, with name, active state, layer, world position and rotation, component types, mesh (vertex count, readable flag, `batched` for static-batch meshes), own world bounds, subtree bounds, and `TILE` / `tiles=n`;
- the `LevelDefinition` references (biomes, rush biome, in-scene obstacles, visual roots);
- one **profile per distinct road mesh + scale**. A collider-only copy of one instance is put far away (y = -20000) in the canonical upright rotation `Euler(270, 0, 0)` with the instance's scale. Its own `MeshCollider` is raycast top-down on a grid of about 1 m cells (at most 20 per axis). The profile records road height per cell, `#` where only a nested Border collider is hit, and `.` for nothing. A `layers` grid is added if any cell has stacked up-facing surfaces; none do.

Why raycasts: every tile mesh (`nonBatchedMesh`) and every combined mesh has `isReadable = false`. Vertices cannot be read at runtime. `Collider.Raycast` on a collider-only copy works: it compiles against the stripped PhysicsModule and gives exact, uncontaminated results. Only the level-wide `CollisionMesh` is readable, but sampling it picks up neighbouring tiles.

## (a) Where the non-road stage parts live

**Short answer: nearly everything you can see or touch on a stage is a road tile (`LevelTileObject`).** That includes bridges, pillars, arches, pyramids, pipes and rails. The rest is a fixed set of race infrastructure plus six shared biome backdrops.

| Place | What is there | Examples |
|---|---|---|
| Level scene, outside tiles | Only infrastructure: reflection probes, `CollisionMesh` (layer 16, readable, level-wide), `LevelDefinition` (+ `FogPlane`, empty `EnvironmentVisualRoot`), lighting, `GravityPlane` (the single global gravity plane), `StartLine` (gate + spawn points), `FinishLine`, `ObstacleDefinition` (forbidden-zone boxes), `CameraManager` (cameras, Cinemachine, shadow projectors), `EffectsManager`, `EndGamePlatform`. | No decorative or structural meshes. The only extra meshes are 4 podium copies `R060B101` under `EndGamePlatform/MainHolder`. They are plain MeshRenderers (not LevelTileObjects) and static-batched, so they cannot be cloned. |
| Level scene, tiles (root `R###B###` and standalone `Border###…`) | All drivable road **and** all stage structures. Structures are the same tile meshes placed **vertical / on their side** (rot.x ≠ 270 or rot.z ≠ 0), **upside down** (rot.x = 90), or **stretched** (non-uniform scale up to ×40). | **Aqueduc arches/walls:** `R086` triangular plates stretched ×10 and stood vertical (112), `R001` stood vertical as pillars/walls (53), standalone `Border016` walls (42), `R016` quarter-pipes upside down as arch soffits (31), `Border099` columns (×40 tall), `R125` (one 50×30×50 ring wall). **Bridge:** `R163` half-cylinders on their side (113) as bridge supports, `R172`/`R173` bars as railings. **Pyramids:** `R109`/`R110` pyramid-face wedges (Danibugne 360, Bridge 131, plus a few in Dermz city, Nice Ice and Ozone). In **Sand storm** the mounds blocking the track are `R060` corner pieces: groups of 4 rotations around a point, each upright at y=90 with an inverted copy at y=88. **Core 7 meltdown:** `Border067` 30 m curved walls (90), `R163`/`R167` pipes on their side, `R172`/`R173` rails. **Taiga:** `R172` bars stood vertical (116, posts/trunks), `R176`/`R177` irregular 14 m banks. **Ozone:** `R001` stood vertical (88) with standalone `Border001` posts (60). **Pizza pizza:** `R104`/`R105`/`R106` quarter-disc plates stood vertical; `R163`/`R165` inverted. **Umbrellas:** vertical `R000`/`R001`/`R017`/`R173`. |
| Inside tile hierarchies | Only `Border###B###I###` children (also LevelTileObjects, with their own collider and SurfaceInfo) plus our own `RoadCombined_*` copies. No props. | `R043B111` has 3 borders (left, centre divider, right); `R080B111` has 5. |
| Biome prefabs (`LevelDefinition.environmentBiomes[i].prefabToInstantiate`, instantiated under `environmentVisualRoot` at runtime) | Backdrop scenery. **All 16 levels reference the same 6 biomes** (Asphalt, Dirt, Ice, Magma, Mud, Sand) plus `rushModeEnvironmentBiome` → `RushModeEnvironmentBiomeVisuals`, which the harvester does not take yet: 406 meshes (tornadoes plus an `OtherBiomes` copy). The biome is chosen at runtime from tile surface counts. Biome meshes have **no colliders** (only `MeshFilter, MeshRenderer`; a few `Flame` objects and particle `Planes` have BoxColliders). | Sand: `Pyramid` (16 `R109`/`R110` faces at ×30 scale), 11 `Pyramid_small` groups, `SandArch`, 14 `SandStone`, 20 `Cactus`, `Train`, `Track_crashed`, `City`. Dirt: `Trees`, `Moais`, `Sheeps`/`Cows`/`Horses`, `Island`, `Waterfall`, `Dandelion`. Asphalt: `CityCrane`, `CitySkyScraper`, `NuclearPlantFull`, `Track` (train + `TrackPillar`). Ice: `Iceberg`, `Volcano`, `NuclearPlant`. Magma: `CarSkin_Accessory_Tank`/`Missile`, `Bullets`, `Volcano`. Mud: `DrownCity`. Each also has Mountains and particle systems. |
| `LevelDefinition` fields | `inSceneObstacles` is **empty in all 16 levels**. `environmentVisualsHolder` is null everywhere. `checkpoints`, `scorePointZones` and `speedCameras` are all empty. | — |
| Runtime-spawned obstacles | `ObstacleDescription.prefab` (an `Obstacle` NetworkBehaviour). The pool is `ObstacleManager.allowedObstacleDescriptions` / `hiddenObstacleDescriptions` (party-mode obstacles players place), spawned with `NetworkObject.SpawnWithOwnership`. Stock levels contain none (census: `Obstacle=0`, `NetworkObject=0` in every scene). | Not stage parts. A later option for maps: list obstacles by `ObstacleDescription.id` and let the host spawn them through the stock `LevelDefinition.inSceneObstacles` / `SpawnInSceneObstacles` path. That path is already networked, so every client gets them. |
| Other level-specific scriptable objects | `Level` (preview meshes, surface counts, thumbnails) and `LevelEnvironmentBiome` (lighting, fog, skybox, `prefabToInstantiate`). Neither holds stage-part prefabs. | — |

Census (root LevelTileObjects by placement): Aqueduc 219 vertical + 33 inverted of 431; Bridge 143 vertical of 426; Core 7 meltdown 199 + 27 of 461; Taiga 121 of 408; Ozone 148 of 315; Pizza pizza 59 + 27 of 160; Umbrellas 70 of 202; Drazgon 9 + 42 of 109; Dermz city 23 + 33 of 191; Sand storm 20 inverted of 149. Bobsleigh, Danibugne, Nice Ice, Ribambelle, Snake and Swing are road-only (all at rot.x = 270).

**Consequence for the catalog:** the harvester already clones every one of these structures, because it clones every root tile. It has 3695 root tiles in all, standalone Borders included. They are just not presented usefully. There are only **257 distinct (mesh, scale) combinations** (182 distinct meshes). See (d) for deduplication.

## (b) Tile shape codes

Tile names are `R<code>B<border>` (e.g. `R001B101`), and the mesh has the same name (a few have `.001` suffixes). Nested borders are `Border<code>B<border>I<index>`, where `I000`, `I001`… number the border pieces. Standalone root borders also exist (8 codes, table below), used as walls, posts and columns. **103 distinct `R` codes** appear across the 16 levels, plus 8 standalone `Border` codes. Bounds are always given in the canonical frame (rotation `Euler(270,0,0)`, scale 100 = the FBX import scale; X/Z horizontal, Y up). In that frame the travel direction of bordered pieces is along X, with the borders on the ±Z edges.

**Border variant `B<d1><d2><d3>`** (from the nested Border colliders):
- `B000`: no border (also the usual variant for structural or upside-down use).
- `B100` and `B001`: one side wall. Canonical R001: `B001` has its wall on the +Z edge, `B100` on the −Z edge.
- `B101`: walls on both sides; by far the most common.
- `B111`: both sides plus a **centre divider** (junctions: `R043B111` Y-split, `R080B111` with 5 border pieces).
- `B010`: walls only at the ends/sides perpendicular to the B101 walls. On `R003` the two `I0xx` borders are 1 m-high curbs along the X ends, so the piece is used as a cambered straight travelling along Z. On `R016` it is a single 10 m wall at one end.
- `B020`, `B021`, `B031`, `B120`, `B130` (only `R003` and `R016`, Ozone/Nice Ice/Bobsleigh): one full wall plus a **1 × 1.2 × 1 m corner post**. Digits 2 and 3 mark the post at either end of that side. On `R003` these make 90° corner tiles with two walls.
- Rule: treat the code as an opaque variant id. Read the real wall layout from the Border colliders (`#` cells in the profile). The digit position does not map one-to-one to a canonical side for every code.
- A bordered tile's road surface is ~8–9 m wide on a 10 m grid; the borders are 1 m thick. Tiles sit on a 10 m grid. The pivot is usually the canonical +X/+Z bounds corner at y = 1 (1634 of 3695 instances), but it varies (y = 5 or 3, the −X/−Z corner, mid-edge). So the editor must place by bounds or snap points, never by pivot.


Full table (root-tile counts include every border and scale variant; the family column comes from (c)):

| Code | Root tiles | Levels | Border variants | Typical canonical size x × y × z (m) | Non-unit scales (÷100) | Family — subtype (instance-weighted majority) | Other variants |
|---|---|---|---|---|---|---|---|
| Border001 | 84 | Aqueduc, Ozone | B101 | 10 × 1 × 1 | (0.4,1,1), (1,1,3), (1,2,1) … | **Structure** — Border wall/post (standalone) |  |
| Border004 | 16 | Aqueduc | B101 | 10 × 6 × 1 |  | **Structure** — Border wall/post (standalone) |  |
| Border016 | 42 | Aqueduc | B101 | 10 × 10 × 1 |  | **Structure** — Border wall/post (standalone) |  |
| Border017 | 2 | Aqueduc | B100 | (stretched only) | (1,1,20) | **Structure** — Border wall/post (standalone) |  |
| Border018 | 4 | Aqueduc | B001 B101 | (stretched only) | (1,1,20) | **Structure** — Border wall/post (standalone) |  |
| Border021 | 2 | Aqueduc | B101 | (stretched only) | (1,1,20) | **Structure** — Border wall/post (standalone) |  |
| Border067 | 90 | Core 7 meltdown | B001 | 30 × 10 × 30 |  | **Structure** — Border wall/post (standalone) |  |
| Border099 | 17 | Aqueduc | B001 | (stretched only) | (1,9.99,1), (1,19.98,1), (1,20,1) … | **Structure** — Border wall/post (standalone) |  |
| R000 | 61 | all 16 | B000 B101 | 10 × 1 × 10 |  | **Special** — Dead end / cap | Straight: Width change (funnel) ×28 |
| R001 | 623 | all 16 | B000 B001 B100 B101 | 10 × 1 × 10 | (1,1,0.5), (1,1,5), (1,1,10) … | **Straight** — Flat | Structure: Stretched instance (non-uniform scale) ×205 |
| R002 | 2 | Taiga | B000 | 10 × 2 × 10 |  | **Slope** — gentle 8% linear |  |
| R003 | 105 | Ozone, Pizza pizza, Sand storm, Swing, Taiga, Umbrellas | B000 B001 B010 B021 B031 B101 B120 B130 | 10 × 3 × 10 |  | **Slope** — medium 18% linear | Bank/Wall-ride: Camber (cross-slope) ×25; Curve: R10 sloped 1m ×14 |
| R004 | 54 | Bridge, Core 7 meltdown, Nice Ice, Ozone, Sand storm, Snake, Taiga, Umbrellas | B000 B001 B100 B101 | 10 × 6 × 10 |  | **Slope** — steep 45% linear |  |
| R005 | 14 | Taiga, Umbrellas | B000 B101 | 10 × 2 × 10 |  | **Straight** — Bump / crest |  |
| R007 | 44 | Core 7 meltdown, Danibugne, Ribambelle, Snake, Taiga | B000 B001 B100 B101 | 10 × 3 × 10 |  | **Slope** — medium 20% eased |  |
| R008 | 4 | Pizza pizza | B000 B101 | 10 × 1 × 10 |  | **Straight** — Flat |  |
| R009 | 14 | Aqueduc, Bobsleigh, Bridge, Core 7 meltdown, Nice Ice, Ribambelle | B000 B001 B100 B101 | 20 × 5 × 10 |  | **Slope** — medium 20% linear |  |
| R011 | 6 | Aqueduc, Pizza pizza, Umbrellas | B101 | 20 × 3 × 10 |  | **Slope** — gentle 10% eased |  |
| R012 | 13 | Aqueduc, Dermz city, Pizza pizza, Sand storm, Snake, Taiga, Umbrellas | B000 B001 B100 B101 | 20 × 6 × 10 |  | **Slope** — medium 24% eased | Tunnel/Pipe: Pipe outer (convex) straight ×1 |
| R013 | 18 | Aqueduc, Bobsleigh, Dermz city, Pizza pizza, Sand storm, Snake, Swing, Taiga, Umbrellas | B000 B001 B100 B101 | 20 × 6 × 10 |  | **Slope** — medium 24% eased |  |
| R014 | 3 | Pizza pizza, Sand storm | B101 | 10 × 3 × 10 |  | **Slope** — medium 20% eased |  |
| R015 | 1 | Aqueduc | B000 | 10 × 5 × 10 |  | **Slope** — steep 40% eased |  |
| R016 | 139 | Aqueduc, Bobsleigh, Dermz city, Nice Ice, Snake, Umbrellas | B000 B010 B020 B101 | 10 × 10 × 10 |  | **Bank/Wall-ride** — Banked straight | Bank/Wall-ride: Quarter-pipe / wall climb ×31 |
| R017 | 72 | Aqueduc, Danibugne, Nice Ice, Ozone, Pizza pizza, Ribambelle, Sand storm, Taiga, Umbrellas | B000 B001 B100 B101 | 10 × 1 × 10 | (1,1,10), (1,1,12), (1,1,20) … | **Curve** — R10 flat | Structure: Stretched instance (non-uniform scale) ×7; Curve: R20 flat ×4 |
| R018 | 53 | Aqueduc, Bobsleigh, Danibugne, Dermz city, Pizza pizza, Ribambelle, Sand storm, Snake, Taiga, Umbrellas | B000 B001 B100 B101 | 20 × 1 × 20 |  | **Curve** — R20 flat | Curve: R20 flat ×2 |
| R019 | 4 | Sand storm, Taiga | B000 B101 | 20 × 5 × 20 |  | **Curve** — R20 sloped 4m |  |
| R020 | 33 | Aqueduc, Danibugne, Drazgon, Ribambelle | B100 B101 | 20 × 3 × 20 |  | **Curve** — R20 sloped 2m |  |
| R021 | 10 | Aqueduc, Bobsleigh, Core 7 meltdown, Danibugne, Pizza pizza, Snake | B000 B100 B101 | 30 × 1 × 30 | (1,1,26), (1,1,30) | **Curve** — R30 flat | Structure: Stretched instance (non-uniform scale) ×2 |
| R022 | 1 | Core 7 meltdown | B101 | 30 × 5 × 30 |  | **Curve** — R30 sloped 4m |  |
| R023 | 5 | Aqueduc, Bobsleigh, Danibugne, Ribambelle | B001 B101 | 30 × 3 × 30 |  | **Curve** — R30 sloped 2m | Curve: R30 sloped 2m ×2 |
| R024 | 3 | Core 7 meltdown, Snake | B101 | 40 × 1 × 40 |  | **Curve** — R40 flat |  |
| R026 | 3 | Danibugne, Dermz city, Ribambelle | B101 | 40 × 3 × 40 |  | **Curve** — R40 sloped 2m |  |
| R027 | 2 | Sand storm | B101 | 20 × 1 × 20 |  | **Straight** — Width change (funnel) |  |
| R035 | 2 | Core 7 meltdown, Pizza pizza | B101 | 20 × 1 × 20 |  | **Curve** — S-bend / lane shift |  |
| R036 | 1 | Ribambelle | B101 | 20 × 1 × 20 |  | **Curve** — S-bend / lane shift |  |
| R037 | 1 | Pizza pizza | B101 | 40 × 1 × 30 |  | **Curve** — S-bend / lane shift |  |
| R038 | 2 | Pizza pizza | B101 | 40 × 1 × 30 |  | **Curve** — S-bend / lane shift |  |
| R043 | 2 | Danibugne | B111 | 20 × 1 × 30 |  | **Junction** — 3-way split/merge |  |
| R045 | 1 | Taiga | B001 | 20 × 1 × 30 |  | **Straight** — Width change (funnel) |  |
| R052 | 5 | Aqueduc, Pizza pizza, Sand storm | B101 | 20 × 5 × 20 |  | **Curve** — R20 sloped 4m |  |
| R053 | 5 | Aqueduc | B101 | 20 × 3 × 20 |  | **Curve** — R20 sloped 2m |  |
| R056 | 1 | Aqueduc | B101 | 40 × 5 × 40 |  | **Curve** — R40 sloped 4m |  |
| R060 | 40 | Sand storm | B000 B001 | 10 × 10 × 10 |  | **Bank/Wall-ride** — Banked curve R10 | Bank/Wall-ride: Banked curve R10 ×16 |
| R062 | 6 | Dermz city, Umbrellas | B000 B001 | 10 × 10 × 10 |  | **Bank/Wall-ride** — Banked curve R10 | Special: Terrain / rock (irregular) ×2 |
| R063 | 17 | Bobsleigh, Danibugne, Dermz city, Nice Ice, Ribambelle, Snake, Swing | B001 B101 | 20 × 10 × 10 |  | **Bank/Wall-ride** — Bank transition (camber changes along) |  |
| R064 | 17 | Bobsleigh, Danibugne, Dermz city, Nice Ice, Ribambelle, Snake, Swing | B100 B101 | 20 × 10 × 10 |  | **Bank/Wall-ride** — Bank transition (camber changes along) |  |
| R065 | 3 | Ribambelle | B101 | 20 × 10 × 20 |  | **Bank/Wall-ride** — Banked curve R20 |  |
| R066 | 8 | Pizza pizza | B000 | 20 × 10 × 20 |  | **Bank/Wall-ride** — Banked curve R20 |  |
| R067 | 28 | Core 7 meltdown, Dermz city, Snake | B001 B101 | 30 × 10 × 30 |  | **Bank/Wall-ride** — Banked curve R30 | Bank/Wall-ride: Banked curve R30 ×3 |
| R068 | 13 | Core 7 meltdown, Danibugne | B000 B101 | 30 × 10 × 30 |  | **Bank/Wall-ride** — Banked curve R30 |  |
| R069 | 3 | Danibugne, Snake | B001 B101 | 40 × 10 × 40 |  | **Tunnel/Pipe** — Pipe outer bend R40 |  |
| R071 | 2 | Danibugne, Umbrellas | B000 B111 | 20 × 1 × 30 |  | **Junction** — 3-way split/merge |  |
| R073 | 13 | Core 7 meltdown, Sand storm | B101 | 20 × 1 × 30 |  | **Straight** — Width change (funnel) |  |
| R078 | 4 | Danibugne, Nice Ice, Umbrellas | B101 B111 | 40 × 1 × 50 |  | **Junction** — 3-way split/merge |  |
| R080 | 1 | Umbrellas | B111 | 40 × 1 × 50 |  | **Junction** — 4-way split/merge |  |
| R081 | 13 | Swing, Umbrellas | B000 B100 | 10 × 15 × 10 |  | **Bank/Wall-ride** — Banked straight | Bank/Wall-ride: Quarter-pipe / wall climb ×5 |
| R085 | 3 | Core 7 meltdown | B111 | 40 × 1 × 40 |  | **Junction** — 3-way split/merge |  |
| R086 | 112 | Aqueduc | B000 | (stretched only) | (0.5,1,10), (1,1,10) | **Structure** — Stretched instance (non-uniform scale) |  |
| R089 | 1 | Taiga | B101 | 20 × 1 × 30 |  | **Straight** — Width change (funnel) |  |
| R099 | 13 | Swing, Umbrellas | B000 B001 | 10 × 15 × 10 |  | **Bank/Wall-ride** — Banked straight | Bank/Wall-ride: Quarter-pipe / wall climb ×5 |
| R100 | 4 | Core 7 meltdown | B000 | 20 × 1 × 20 |  | **Curve** — R20 flat |  |
| R104 | 56 | Aqueduc, Pizza pizza, Sand storm, Taiga | B000 | 10 × 1 × 10 | (1,1,10), (1,1,11), (1,1,20) … | **Curve** — R10 flat | Structure: Stretched instance (non-uniform scale) ×7 |
| R105 | 34 | Aqueduc, Pizza pizza, Taiga | B000 | 20 × 1 × 20 | (1,1,10), (1,1,21) | **Curve** — R20 flat | Structure: Stretched instance (non-uniform scale) ×10 |
| R106 | 24 | Pizza pizza | B000 | 30 × 1 × 30 |  | **Curve** — R30 flat |  |
| R107 | 3 | Dermz city, Ribambelle, Swing | B001 B101 | (stretched only) | (0.5,1,1) | **Structure** — Stretched instance (non-uniform scale) |  |
| R108 | 3 | Dermz city, Ribambelle, Swing | B100 B101 | 10 × 10 × 10 |  | **Bank/Wall-ride** — Bank transition (camber changes along) |  |
| R109 | 291 | Bridge, Danibugne, Nice Ice, Ozone | B000 | 5 × 5 × 10 |  | **Obstacle** — Wedge / pyramid face |  |
| R110 | 228 | Bridge, Danibugne, Dermz city, Ozone | B000 | 5 × 5 × 10 |  | **Obstacle** — Wedge / pyramid face |  |
| R111 | 4 | Bobsleigh, Pizza pizza, Swing | B101 | 10 × 1 × 20 |  | **Straight** — Width change (funnel) |  |
| R112 | 9 | Bridge, Snake, Swing | B101 | 20 × 1 × 20 |  | **Straight** — Width change (funnel) |  |
| R114 | 2 | Danibugne | B101 | 20 × 1 × 20 |  | **Straight** — Width change (funnel) |  |
| R115 | 1 | Pizza pizza | B101 | 40 × 5 × 40 |  | **Curve** — R40 sloped 2m |  |
| R116 | 3 | Ozone | B101 | 40 × 5 × 40 |  | **Curve** — R40 sloped 2m |  |
| R119 | 7 | Core 7 meltdown, Ozone, Sand storm | B101 | 40 × 5 × 40 |  | **Curve** — R40 sloped 2m |  |
| R121 | 9 | Core 7 meltdown, Ozone, Pizza pizza, Sand storm, Swing | B000 B001 B101 | 20 × 3 × 10 |  | **Bank/Wall-ride** — Camber (cross-slope) |  |
| R122 | 12 | Core 7 meltdown, Ozone, Pizza pizza, Sand storm, Swing, Taiga | B000 B101 | 20 × 3 × 10 |  | **Bank/Wall-ride** — Camber (cross-slope) |  |
| R123 | 2 | Dermz city | B000 | 20 × 5 × 30 |  | **Junction** — 3-way split/merge |  |
| R124 | 3 | Core 7 meltdown, Drazgon | B000 | 1 × 4 × 8 |  | **Structure** — Thin wall / plate |  |
| R125 | 1 | Aqueduc | B000 | (stretched only) | (1,1,30) | **Structure** — Stretched instance (non-uniform scale) |  |
| R126 | 1 | Umbrellas | B101 | 50 × 5 × 50 |  | **Curve** — R50 sloped 4m |  |
| R139 | 1 | Umbrellas | B101 | 70 × 3 × 70 |  | **Curve** — R70 sloped 2m |  |
| R140 | 6 | Nice Ice, Swing | B001 B101 | 20 × 14 × 10 |  | **Bank/Wall-ride** — Banked straight |  |
| R142 | 1 | Nice Ice | B101 | 20 × 12 × 10 |  | **Bank/Wall-ride** — Banked straight |  |
| R143 | 5 | Dermz city, Swing | B001 | 20 × 15 × 10 |  | **Bank/Wall-ride** — Banked straight |  |
| R144 | 5 | Dermz city, Swing | B001 | 20 × 15 × 10 |  | **Bank/Wall-ride** — Banked straight |  |
| R145 | 5 | Swing | B100 | 20 × 14 × 10 |  | **Bank/Wall-ride** — Banked straight |  |
| R146 | 1 | Nice Ice | B101 | 20 × 12 × 10 |  | **Bank/Wall-ride** — Banked straight |  |
| R148 | 5 | Dermz city, Swing | B100 | 20 × 15 × 10 |  | **Bank/Wall-ride** — Banked straight |  |
| R149 | 5 | Dermz city, Swing | B100 | 20 × 15 × 10 |  | **Bank/Wall-ride** — Banked straight |  |
| R151 | 2 | Aqueduc | B000 | 20 × 14 × 20 |  | **Special** — Terrain / rock (irregular) |  |
| R152 | 5 | Nice Ice | B101 | 30 × 14 × 30 |  | **Bank/Wall-ride** — Banked curve R30 |  |
| R153 | 3 | Nice Ice | B101 | 30 × 14 × 30 |  | **Bank/Wall-ride** — Banked curve R30 |  |
| R154 | 3 | Swing | B001 | 40 × 14 × 40 |  | **Tunnel/Pipe** — Pipe outer bend R40 |  |
| R155 | 3 | Swing | B001 | 40 × 14 × 40 |  | **Tunnel/Pipe** — Pipe outer bend R40 |  |
| R158 | 3 | Swing | B100 | 30 × 14 × 30 |  | **Curve** — R30 sloped 4m |  |
| R159 | 3 | Swing | B100 | 30 × 14 × 30 |  | **Curve** — R30 sloped 4m |  |
| R162 | 39 | Dermz city, Drazgon, Pizza pizza, Umbrellas | B000 B101 | 10 × 5 × 10 |  | **Tunnel/Pipe** — Pipe outer (convex) straight |  |
| R163 | 316 | Bridge, Core 7 meltdown, Dermz city, Drazgon, Pizza pizza, Swing, Umbrellas | B000 B101 | 10 × 5 × 10 | (2,2,2) | **Tunnel/Pipe** — Pipe outer (convex) straight |  |
| R164 | 36 | Bridge, Core 7 meltdown, Dermz city, Drazgon, Umbrellas | B000 B101 | 10 × 10 × 10 |  | **Tunnel/Pipe** — Pipe outer (convex) straight |  |
| R165 | 17 | Bridge, Core 7 meltdown, Pizza pizza, Umbrellas | B000 B101 | 20 × 10 × 10 |  | **Tunnel/Pipe** — Pipe outer (convex) straight |  |
| R166 | 26 | Bridge, Core 7 meltdown, Drazgon, Pizza pizza, Umbrellas | B000 B101 | 20 × 10 × 10 |  | **Tunnel/Pipe** — Pipe outer (convex) straight |  |
| R167 | 72 | Core 7 meltdown, Umbrellas | B000 | 10 × 5 × 10 | (2,2,2) | **Tunnel/Pipe** — Pipe outer bend R20 | Tunnel/Pipe: Pipe outer bend R10 ×28 |
| R168 | 6 | Bridge, Core 7 meltdown | B000 B101 | 20 × 5 × 20 |  | **Tunnel/Pipe** — Pipe outer bend R20 |  |
| R169 | 6 | Dermz city, Pizza pizza | B000 B101 | 30 × 5 × 30 |  | **Tunnel/Pipe** — Pipe outer bend R30 |  |
| R170 | 2 | Drazgon | B101 | 40 × 5 × 40 |  | **Curve** — R40 flat |  |
| R171 | 4 | Dermz city, Drazgon | B000 B101 | 10 × 5 × 10 |  | **Tunnel/Pipe** — Pipe end cap |  |
| R172 | 295 | Bridge, Core 7 meltdown, Dermz city, Drazgon, Taiga, Umbrellas | B000 B101 | 10 × 3 × 3 | (0.4,1,1), (0.7,1,1) | **Special** — Rail / bar | Structure: Stretched instance (non-uniform scale) ×1 |
| R173 | 73 | Bridge, Core 7 meltdown, Dermz city, Umbrellas | B000 | 6 × 3 × 6 |  | **Curve** — R6 flat |  |
| R174 | 13 | Core 7 meltdown, Dermz city, Drazgon | B000 | 16 × 3 × 16 |  | **Special** — Rail / bar (curved) |  |
| R176 | 86 | Taiga | B000 | 10 × 14 × 10 |  | **Bank/Wall-ride** — Banked curve R10 |  |
| R177 | 90 | Drazgon, Taiga | B000 | 10 × 14 × 10 |  | **Bank/Wall-ride** — Banked curve R10 |  |

- **Curve** (29): R017, R018, R019, R020, R021, R022, R023, R024, R026, R035, R036, R037, R038, R052, R053, R056, R100, R104, R105, R106, R115, R116, R119, R126, R139, R158, R159, R170, R173
- **Bank/Wall-ride** (26): R016, R060, R062, R063, R064, R065, R066, R067, R068, R081, R099, R108, R121, R122, R140, R142, R143, R144, R145, R146, R148, R149, R152, R153, R176, R177
- **Structure** (12): Border001, Border004, Border016, Border017, Border018, Border021, Border067, Border099, R086, R107, R124, R125
- **Tunnel/Pipe** (12): R069, R154, R155, R162, R163, R164, R165, R166, R167, R168, R169, R171
- **Straight** (10): R001, R005, R008, R027, R045, R073, R089, R111, R112, R114
- **Slope** (10): R002, R003, R004, R007, R009, R011, R012, R013, R014, R015
- **Junction** (6): R043, R071, R078, R080, R085, R123
- **Special** (4): R000, R151, R172, R174
- **Obstacle** (2): R109, R110

Root tiles per family (each instance classified by its own variant): Structure 608, Bank/Wall-ride 561, Tunnel/Pipe 532, Obstacle 519, Straight 496, Curve 401, Special 344, Slope 220, Junction 14

## (c) Shape classification

### Families and results

Each code gets the **instance-weighted majority** over its variants. The prototype script below classifies every (mesh, scale) profile; the families are those in the brief, with Structure, Special and Obstacle added for non-road use.

| Family | Codes | Codes in it |
|---|---|---|
| Curve (incl. S-bends) | 29 | R017–R026 (radius 10/20/30/40 m, flat or rising 1–4 m), R035–R038 (S-bend / lane shift), R052, R053, R056, R100, R104–R106 (borderless quarter discs), R115–R119, R126 (R50), R139 (R70), R158, R159, R170, R173 |
| Bank / Wall-ride | 26 | R016 (10 m quarter-pipe / wall), R060, R062, R065–R068, R152, R153, R176, R177 (banked curves); R063/R064 and R107/R108 (bank transitions, mirror pairs); R081/R099, R140–R149 (banked straights and climbs, 10–15 m tall); R121/R122 (cambered straights) |
| Structure | 12 | the 8 standalone `Border` codes, R086, R107 (stretched instances), R124 (1 m plate), R125 (stretched ring wall) |
| Tunnel / Pipe | 12 | R163–R166 (convex half-cylinder straights), R162, R167–R169, R069, R154, R155 (pipe bends), R171 (end cap) |
| Straight | 10 | R001 (flat, 623 tiles), R008, R005 (bump/crest); R027, R045, R073, R089, R111, R112, R114 (width change / funnel / merge without divider) |
| Slope / Ramp | 10 | R002, R003 (18 %), R004 (45 %), R007 (eased), R009, R011–R015 (5–40 %, eased) |
| Junction / Split | 6 | R043 (Y-split, centre divider), R071, R078, R080 (4-way), R085, R123 |
| Special | 4 | R000 (dead end / rounded cap, all 16 levels), R151 (irregular 20 m bowl), R172 (2.9 m bar/rail, 295 tiles), R174 (curved bar) |
| Obstacle | 2 | R109, R110 (pyramid faces / wedges, 519 tiles) |
| Jump / Gap, Bridge | 0 | No tile has a gap or a stacked surface. Jumps in the stock levels are layouts (slopes ending at a drop). "Bridges" are layouts of road tiles on vertical R163/R001 supports. Offer those as Structure usage variants (see (d)), not as a family. |

Instance-weighted root tiles per family (each instance classified by its own variant): Structure 608, Bank/Wall-ride 561, Tunnel/Pipe 532, Obstacle 519, Straight 496, Curve 401, Special 344, Slope 220, Junction 14.

### Deterministic rule set (implementable at harvest time)

Inputs per (mesh, scale): the canonical profile as produced by `SceneDumper.Profile`. That is a collider-only copy at `Euler(270,0,0)` and the instance's `lossyScale`, combined collider bounds `b` (size `sx, sy, sz`), and an `nx × nz` grid of cells. Cells are about 1 m, at most 20 per axis, and divide `b` exactly. For each cell `H[z][x]` is the height of the road (root) collider's top hit above `b.min.y`, `#` = only a Border collider is hit, `.` = nothing. "Run" = a maximal sequence of road cells along one bounding edge that is ≥ 3 m long.

1. Name starts with `Border` → **Structure / border wall-post**.
2. `max(scale)/min(scale) > 1.5` → **Structure / stretched instance**.
3. No road cell → **Structure**. `min(sx,sz) ≤ 1.5` → **Structure / thin plate**.
4. `max(sy, min(sx,sz)) ≤ 3.5 and max(sx,sz) ≥ 6` → **Special / rail-bar**. `2 ≤ sy ≤ 3.5`, road fill < 35 % and no `#` → **Special / curved rail**.
5. **Openings.** Collect the runs on all 4 edges.
   - **Slab case:** if ≥ 3 edges have a run covering ≥ 80 % of the edge, choose the travel axis:
     - if there are border cells: the axis parallel to the edges that carry more `#` cells (in the outer two rows/columns);
     - else if one axis profile is convex or concave (middle minus ends ≥ 1.5 m) and the other axis rises < 0.5 m: travel along the flat axis;
     - else the axis with the larger end-to-end height difference (≥ 0.5 m);
     - else the longer side.

     The openings are then the two edges perpendicular to the travel axis.
   - **Otherwise:** every run is an opening, except where two runs meet at a corner. Then a run that covers ≥ 80 % of its edge wins. Failing that, keep the run with the larger mean *inward depth* (road cells counted perpendicular to the edge from each run cell) and drop the other. This removes the tangent strip where a curve's outer arc grazes an edge.
6. Roughness = mean |4·h − Σ4 neighbours| / cell over full interior cells. No `#` and roughness > 1.0 → **Special / terrain-rock**.
7. 0 openings → **Obstacle / block** if the height range ≥ 3 m, else **Special / plate**.
8. 1 opening:
   - cross profile convex ≥ 1.5 m and along-rise < 2 m → **Tunnel/Pipe / end cap**;
   - else height range ≥ 3 m → **Obstacle / wedge**;
   - else **Special / dead end**.
9. ≥ 3 openings, or 2 openings on the same edge → **Junction / split-merge** (n-way).
10. 2 openings on **opposite** edges (along axis length L):
    - width ratio ≥ 1.5 → **Straight / width change**.
    - Centre offset ≥ 25 % of the wider opening → **Curve / S-bend**.
    - Cross profile at mid-length convex ≥ 1.5 m → **Tunnel/Pipe / straight**.
    - Cross range (max over all along positions) ≥ 3 m and differing by ≥ 2 m between the two ends → **Bank / transition**.
    - Cross range ≥ 1 m and greater than the end height difference `dh` → **Bank / banked straight** (≥ 3 m) or **camber** (1–3 m).
    - `dh ≥ 0.5 m`: grade `= dh/L`. Grade ≥ 60 % → **Bank / quarter-pipe / wall climb**. Otherwise **Slope**, labelled gentle (< 15 %), medium (15–30 %) or steep (≥ 30 %). Shape is "linear" if the mid-length height is within 15 % of `dh` of the straight line, otherwise "eased". Direction (up/down) depends on which end you enter from, so do not store it; store `dh` and grade.
    - Interior rises above both ends ≥ 0.5 m → **Straight / bump**; dips ≥ 0.5 m → **Straight / dip**; otherwise **Straight / flat**.
11. 2 openings on **adjacent** edges → curve around the shared corner, radius `R = round(max(sx,sz)/10)·10`. Sample heights along the diagonal from that corner:
    - convex ≥ 1.5 m → **Tunnel/Pipe / bend R**;
    - range ≥ 1.5 m and > `dh` + 1 → **Bank / banked curve R**;
    - else **Curve R**, flat or "rising `dh` m".

Left/right is **not intrinsic**: a curve entered from the other end turns the other way, and the editor rotates pieces freely. True mirror pairs are separate meshes. To detect them, compare a profile, ignoring `#`, with the mirrored profile (X or Z, also combined with a 90° rotation for curves) of another code of the same size.
- Exact matches on the dumped profiles: R035/R036, R037/R038 (mirror X); R063/R064, R081/R099, R144/R149 (mirror Z).
- Mirrors by eye that the exact test missed (different border variant, or a rotation is needed): R107/R108, R121/R122, R143/R148, R152/R153, R154/R155, R158/R159.

Show mirror pairs side by side. Do not split families by hand.

**Placement-derived usage**, computed from the instances, not the shape:
- `road` if native rot.x = 270 and rot.z = 0;
- `inverted` if rot.x = 90 and rot.z = 0;
- otherwise `vertical`.

The family describes the shape; the usage decides whether the tree shows the piece under *Road pieces* or *Structures*.

### Known misclassifications / limits (need a small override table)

The rules are deterministic, but these come out wrong or debatable. Keep an override table keyed by mesh name:
- `R000B000` → funnel/junction: rule 5 sees its rounded end as a second opening. It is a dead-end cap.
- `R123` → Junction: it is a winding convex ridge.
- `R162` (most variants) → Junction: it is a pipe section with side cut-outs.
- `R170` → flat curve: it is a convex pipe bend at R40.
- `R173` → curve R6: it is a short curved bar like R174.
- `R060` → banked curve: correct as a shape, but in Sand storm it is used as **pyramid/mound quarters** (4 rotations + an inverted copy). Tag it as an obstacle assembly as well.
- `R016` → quarter-pipe or banked straight, depending on variant (both Bank).
- `R003` splits across slope, camber and corner by border variant. That is real: the variant changes the travel axis.
- Large curves (R ≥ 50 m) and pieces > 20 m use cells > 1 m, so their tangent strips are coarse. R126 and R139 are still correct.

The prototype classifier, run on the dump files, was a throwaway Python script; the same steps port to C# directly. Wherever a piece is ambiguous, the editor can fall back to code + bounds.

## (d) Non-road pieces worth offering, and stable ids

### What to offer

1. **Tile-based structures and obstacles (most important).** These are what the user calls bridges, arches, pillars and pyramids. They already have MeshColliders and SurfaceInfo, so they block and carry the car like road (layer-16 duplicates as today). Offer them as **usage variants of the tile type**: every distinct (mesh, scale, usage) seen in the stock levels gets its own catalog entry, prebuilt in that usage rotation. Examples: `R163B000` vertical (bridge support), `R086B000` ×10 vertical (aqueduct plate), `R016B101` inverted (arch), `R001B100` vertical (wall/pillar), `R109B000`/`R110B000` (pyramid faces), `R060B001` road + inverted (sand mound quarter).
   - Tree: *Structures → family → code*.
   - Optional assemblies: the 4×R060 mound and the 4×R109/R110 pyramid can be offered later. Detect them by clustering same-code tiles whose bounds touch.
2. **Biome scenery** (Obstacles/Scenery). These have **no colliders**, so the car drives through them. A map can still use them as decoration. To make them block, the builder would have to add a `BoxCollider` sized to the bounds, because `MeshCollider.sharedMesh` is stripped. Selection rule, from each biome prefab root, recursively:
   - Take a node as **one piece** if its subtree has ≥ 1 MeshRenderer with a mesh, no ParticleSystem / Light / Camera / AudioSource / SkinnedMeshRenderer / `SplitScreenObject` / `CinemachineDollyCart` in the subtree, and subtree bounds ≤ 150 m on every axis.
   - Otherwise recurse into its children. Leaf MeshRenderers over the limit are dropped.
   - Exclude skyboxes and backdrops: anything over 150 m (Mountain*, City*, Track_crashed, Landscape, the large SandStone_010–013, Iceberg backdrops), particle holders (`*Particles`, `Planes`), and invisible helpers (objects with no renderer, or a renderer with no mesh).
   - Keep the animated ones (`AnimateRotation`/`AnimatePosition` on 28 objects: windmill-like props, flames) but strip those scripts when cloning.
   - This yields pieces like Cactus_*, the small SandStone_*, SandArch, each `Pyramid_small` group, individual trees, moais, sheep, cows, horses, Dandelion, Tank and Missile accessories, Bullets, small Icebergs, and `TrackPillar`.
   - Today's 500 m per-mesh cut (`MaxPropSize`) keeps backdrop chunks such as 476 m cranes and 400 m mountains. Lower it.
   - Also harvest `RushModeEnvironmentBiomeVisuals` once (tornadoes; `OtherBiomes` duplicates the other prefabs, so deduplicate by mesh + materials).
3. **Not offered:** race infrastructure (start/finish gates, spawn points, forbidden zones, cameras, probes, lights, `CollisionMesh`, `FogPlane`, `GravityPlane`) and `EndGamePlatform` podium copies (static-batched, no mesh). Party-mode `ObstacleDescription` prefabs are networked gameplay objects. They are a separate feature: spawn them through `LevelDefinition.inSceneObstacles` on the host.

### Stable ids (no dependence on `lm.levels` order)

- **Tile types:** `tile/<meshName>/<sx>x<sy>x<sz>/<usage>`, e.g. `tile/R001B101/1x1x1/road`, `tile/R086B000/1x1x10/vertical`. The scale is `lossyScale/100` rounded to 0.01 and printed with `G`. The usage is road, inverted or vertical. For `vertical`, store the most common canonical-relative rotation among the instances, rounded to 90°. Break ties by the smallest Euler triple in lexical order, so the result is the same whatever order the levels load in.
  - The prototype is the instance with the lexicographically smallest tile GUID among instances of that type. It is cloned once.
  - `SourceLevels` = the sorted set of levels containing the type. This drives the tree's second level, *shape → source track*.
  - Deduplication shrinks 3695 tile entries to about 260 types.
- **Instance ids (keep for existing maps):** the current `<level>/tile/<guid>` ids are already order-independent (GUIDs). Keep them resolvable as aliases that map to the type plus that instance's native rotation, so saved maps keep working.
- **Biome props:** `biome/<prefabName>/<path under the prefab root>`, e.g. `biome/SandEnvironmentBiomeVisuals/Pyramid_small_003`.
  - Duplicate sibling names (e.g. two `Mountain_001`) get `~<siblingIndex>` instead of today's harvest-order `#n`, e.g. `.../Mountain_001~4`.
  - The prefab asset is identical in every level, so the id does not depend on which level referenced it first.
  - Today's `Snake/prop/...` ids (all 319 props are attributed to Snake, the first level) need an alias table: strip `<level>/prop/` and map to `biome/...`.
- Never put harvest order or level order in an id. When two candidates collide, resolve by a property of the asset (GUID, sibling index), not by encounter order.

## Reproducing

1. Set `[Debug] DumpScenes = true` in `slipskid.mapeditor.cfg`.
2. Start the game and wait for "Harvested … pieces" in the log (~3 s after the main menu).
3. Files appear in `BepInEx/config/MapEditor/scenes/`. With the flag on, the harvest takes 2–3 s instead of ~1.3 s.
