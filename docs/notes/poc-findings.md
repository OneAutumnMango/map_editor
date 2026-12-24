# Proof-of-concept findings

## Task 0: test profile (2026-12-24)
- r2modman profile: `C:\Users\david\AppData\Roaming\r2modmanPlus-local\SlipSkid\profiles\mapeditor-dev`
- Loader: **BepInEx 6.0.0-be.697 (Unity Mono)**. `BepInEx/core` contains `BepInEx.Unity.Mono.dll` and `BepInEx.Core.dll`.
  - Plugin base class: `BepInEx.Unity.Mono.BaseUnityPlugin`; `[BepInPlugin]` comes from `BepInEx.Core.dll` (namespace `BepInEx`).
- Unity runtime reported by preloader: 2022.3.62f2.
- r2modman installs doorstop `winhttp.dll` + `doorstop_config.ini` into the game folder and launches with the profile's preloader.
- Baseline log (vanilla, BepInEx only): 3 `NullReferenceException`s on quit from Steamworks shutdown (`SteamFriends.SetRichPresence`, `SteamTimeline.EndGamePhase`, `SteamRichPresenceManager`). These are the game's own and are NOT caused by our plugin. Baseline copy: `docs/notes/baseline-LogOutput.log`.

## Task 2: harvest probe (2026-12-24)

Probe code: `src/MapEditor/Probe/HarvestProbe.cs` (throwaway). F9 in main menu = harvest, F10 in a race = spawn clone.
Config `[Probe] AutoHarvest` (default false) runs the harvest ~3 s after `MainMenu` loads. It was used for the automated runs below and is currently `false` in the profile config (reset by the controller).

### Automated harvest result (3 launches, last one clean)
- `LevelManager.instance` **exists in the main menu**: it lives in the `DontDestroyOnLoad` scene (with GameManager). `levels.Length = 16`, `levelDefinition = null` in menu. All 16 `sceneName`s are loadable (= `Level.name`).
- Level scenes contain **no** `LevelManager` of their own. They do contain a `CameraManager` and a `SkidMarkGenerator` singleton (both `instance = this` in Awake) -> guarded.
- Additive load + guards + root deactivation in `sceneLoaded`: **no errors, warnings or exceptions** in `LogOutput.log` for all 16 levels (only the probe's own lines). No duplicate-singleton or NullReference output.
- Harvest timing: 41–122 ms load, 44–196 ms load+scan+unload per level; all 16 levels in ~1.3 s total.

### Per-level tile counts (`LevelTileObject`, incl. nested Border tiles)
| Level (scene) | tiles | static-batched | with nonBatchedMesh |
|---|---|---|---|
| Snake | 199 | 199 | 199 |
| Bridge | 578 | 578 | 578 |
| Bobsleigh | 168 | 167 | 168 |
| Aqueduc | 609 | 608 | 609 |
| Danibugne | 524 | 524 | 524 |
| Ribambelle | 181 | 181 | 181 |
| Core 7 meltdown | 770 | 770 | 770 |
| Umbrellas | 319 | 318 | 319 |
| Swing | 259 | 259 | 259 |
| Pizza pizza | 278 | 278 | 278 |
| Taiga | 518 | 517 | 518 |
| Sand storm | 263 | 263 | 263 |
| Nice Ice | 133 | 132 | 133 |
| Drazgon | 256 | 256 | 256 |
| Dermz city | 280 | 280 | 280 |
| Ozone | 467 | 467 | 467 |

### Tile structure (Snake, detailed)
- Road tile `R###B###` (85 in Snake) has one child Border tile `Border###B###I###` (114). **Border children are LevelTileObjects themselves**, each with its own `nonBatchedMesh`, MeshFilter, MeshRenderer, SurfaceInfo, MeshCollider.
- Layer `Default (0)`; `LevelManager.roadTileLayer` includes it. Scale 100 (FBX import scale), lightmapIndex -1 (not lightmapped).
- Materials are scene material instances (`Asphalt (Instance)`, `Concrete (Instance)`, shader `Shader Graphs/Surface`). They survive the scene unload because the clone references them (verified: template still has meshes and materials after all 16 unloads).
- Colliders: `MeshCollider` on every tile (non-trigger). The component census was run on **Snake only**; other levels may contain other component types. Snake census: 213 MeshCollider, 220 MeshFilter, 219 MeshRenderer, 212 SurfaceInfo.

### Mesh rule
- Virtually every tile renderer is **static-batched** (`isPartOfStaticBatch = true`); `MeshFilter.sharedMesh` is `Combined Mesh (root: scene) N` (thousands of verts), which is destroyed with the scene. `filterMesh == nonBatchedMesh` only for the ~1 unbatched tile in a few levels.
- Every LevelTileObject has a `nonBatchedMesh` (100%).
- **Rule:** after cloning, for *every* `LevelTileObject` in the clone hierarchy (root and Border children), set its own `MeshFilter.sharedMesh = nonBatchedMesh`. After the swap the clone renderers report `isPartOfStaticBatch = false`. The spec's MeshCollider fallback is not needed.

### Stripped Unity assemblies (important for later tasks)
- `Slip & Skid_Data/Managed/UnityEngine.CoreModule.dll` is code-stripped (no `Renderer.isPartOfStaticBatch`, `lightmapIndex`, `isVisible`, `Application.CanStreamedLevelBeLoaded`, ...). The BepInExPack ships an unstripped copy in `unstripped_corlib/` (doorstop `dll_search_path_override`), so at runtime the full API exists. **The plugin now compiles CoreModule against `$(ProfileDir)\unstripped_corlib\UnityEngine.CoreModule.dll`.**
- `UnityEngine.PhysicsModule.dll` is stripped and *not* replaced: `MeshCollider.sharedMesh` does not exist. We cannot read or assign collider meshes; clones must keep the serialized MeshCollider from the source (which cloning does). Check any other Physics API with a compile before relying on it.

### Guard list (final, for Task 7)
Harmony prefix returning `false` while `IsHarvesting` and `__instance.gameObject.scene.name == probeScene`, on the methods each type actually declares.
- The guard compares **scene names**. It is only safe while no other scene of the same name is loaded. Keep harvesting menu-only (as the probe does), or compare scene handles (`scene.handle`) instead of names.
- Timing: Unity runs `Awake`/`OnEnable` of active objects *during* the additive load, before `sceneLoaded` fires. `Start` runs later, on the next frame. So deactivating the roots in `sceneLoaded` prevents `Start` and every later callback, but it cannot prevent `Awake`/`OnEnable`. That is why those need the Harmony guards.
| Type | Patched methods | Why |
|---|---|---|
| `Game.Levels.LevelManager` | Awake, OnDestroy | singleton; Awake would `Destroy` the duplicate's GameObject (none found in level scenes, kept as safety) |
| `Game.StartLine` | Awake, OnDestroy | lights; harmless but cheap |
| `Game.FinishLine` | Awake, OnDestroy | writes to **shared** player-light materials (Awake/OnDestroy) |
| `Game.EndGamePlatform` | Awake | disables its camera; local |
| `Obstacles.Obstacle` | Awake, OnEnable, OnDisable | `ObstacleManager.Register/Unregister` |
| `World.GravityShape` (covers `GravityShapeInfinitePlane`) | OnEnable, OnDisable | `GravityShapesManager.Register/Unregister` — would affect car gravity |
| `UI.SplitScreenObject` | Awake | reads `GameManager.Players` |
| `CameraUtils.CameraManager` | Awake, OnDestroy | **singleton present in every level scene** |
| `Effects.SkidMarkGenerator` | Awake, OnEnable, OnDestroy | **singleton present in every level scene** |
| `Effects.TrailCameraShaderValuesAssigner` | OnEnable | sets global shader vectors/textures (present in level scenes) |
| `CameraUtils.CinemachineOrbitalInputBind` | Awake, OnEnable, OnDisable | `CameraManager.Register` (4 per level scene) |
| `Sounds.MusicManager` | Awake | singleton (not seen in Snake; safety) |
| `Obstacles.ObstacleManager`, `World.SurfaceManager`, `Game.TutorialDefinition` | Awake, OnDestroy | singletons (not seen in Snake; safety) |

`LevelDefinition`, `CheckPoint`, `ScorePointZone`, `SpeedCamera` declare **no** Awake/Start/OnEnable/OnDisable/OnDestroy — nothing to patch (they register only when called by game code). Patch only methods that exist (Harmony fails on missing methods). Guard OnDisable/OnDestroy too: deactivating roots and unloading the scene call them, and a skipped OnEnable must pair with a skipped OnDisable.
Also present in level scenes, judged harmless with roots deactivated in the same frame: Cinemachine brains/vcams (register/unregister paired in OnEnable/OnDisable), 11 Cameras, 3 Lights, 6 ReflectionProbes, 2 URP Volumes, DecalProjectors, CullingManager, LevelLighting, ObstacleLevelDefinition, RandomPositionPlayerSpawner, LevelTileObject (`[ExecuteAlways]`, only `Start` adds CullableObject — never runs because roots are inactive before Start).

### Step 4: host data a custom map must override
Read: `Player/PlayerNetworking.FixedUpdate`, `PlayerData.Die/ResetToSpawn/Reset`, `GameManager.PlacePlayerAtSpawn/Spawner`, `RandomPositionPlayerSpawner`, `SphereCarController.Revive`, `LevelDefinition`, `ObstacleLevelDefinition`, `AirRotationLockCameraExtension`.
- **Fall / death plane:** there is no `CheckForFallFromTrack` in the car controller; `PlayerNetworking.FixedUpdate` kills the owner when `sphereRigidbody.position.y <= levelDefinition.fogPlane.transform.position.y - 3.5` (then `UnlockableContentUtils.CheckForFallFromTrack` is just an achievement). So **death depth = `fogPlane` Y - 3.5** -> move `LevelDefinition.fogPlane` transform so its Y = `deathDepth + 3.5`. The same fogPlane Y also: clamps the air camera (`AirRotationLockCameraExtension`, `fogPlane.y + offset`) and invalidates obstacle placement below `fogPlane.y - 3.5` (`ObstacleLevelDefinition.ValidateObstaclePosition`).
- **Spawn and respawn:** both use the spawn points — there is no checkpoint respawn. `PlayerData.Die` with lives left -> `ResetToSpawn` -> `GameManager.PlacePlayerAtSpawn` -> `Spawner.GetSpawnPoint((playerIndex + roundIndex) % SpawnCount)` (or `timeTrialSpawn` in time trial). `Spawner` = the scene's `RandomPositionPlayerSpawner` (cached in static `GameManager._spawner`, found via `FindObjectOfType`). -> override its `spawnPositions` transforms (private serialized list; move the existing transforms) and `timeTrialSpawn`. Ghost replays also use `timeTrialSpawn`.
- **Spawn orientation:** the spawn transforms' rotation matters as well as their position. `PlacePlayerAtSpawn` calls `controller.Teleport(t.position, t.rotation, t.forward, 0, 0)`, which sets `sphereRigidbody.rotation` and `car.forward`. So override `position` and `rotation` of every `spawnPositions` entry and of `timeTrialSpawn`.
- **Race objects in `LevelDefinition`:** `startLine` (countdown lights; F10 places relative to it), `finishLine`, `checkpoints` (list order = index; `CheckPoint.index` + trigger), `endGamePlatform` (has `playerSpawnsInFinishOrder` and its own camera — can stay where it is), `scorePointZones`, `speedCameras`.
- **Tiles:** `LevelDefinition.tiles` + `_tileLookUp` (built in `Init()` from `tiles`; surface swaps over the network resolve tiles by `id` string). Custom tiles must be added before `Init()` (or the lookup rebuilt), and host tiles removed/disabled.
- **Environment:** `environmentVisualRoot` (biome prefab position), `fogPlane` (also visual), `reflectionProbes`, `levelLighting`; biome is chosen from the surface counts of `tiles`.
- **Obstacles:** `inSceneObstacles` (spawned on race start), `ObstacleLevelDefinition.forbiddenObstacleZones`.

### Step 3 / gate — PASS (controller drive test via screen control, 2026-12-24)
Results: visual **PASS** · collision **PASS** · errors **none** (0 exceptions across 5 race sessions).
- Visual: clones render in Snake time trial with the correct Asphalt/Concrete Shader Graph materials (no pink), `isVisible=True`, not culled by CullableObject.
- Collision: with the clone's MeshCollider duplicated onto layer 16 (`RoadCombined`), the car was physically blocked by the clone (stopped at the clone's near edge twice). With colliders only on layer 0 the car passed straight through — layer 0 does not collide with cars.
- Driving *on top* of a clone was not cleanly isolated: the host road's level-wide `CollisionMesh` overlaps the clone, so the car sat on host collision. Verify in Task 8 smoke (host CollisionMesh hidden, straight3 map) — the collider type and layer are the same ones that block the car, so the risk is low.
- Tile shapes vary a lot (e.g. R064B100 is a 10 m tall bank, R024B101 a flat 39×39 corner with border walls) — the editor palette needs previews/bounds.

**Rules for Tasks 7–8 (decided):**
1. Clone mesh rule: set `MeshFilter.sharedMesh = LevelTileObject.nonBatchedMesh` on every tile object in the clone hierarchy.
2. Drivable collision: for every tile MeshCollider in a clone, duplicate its GameObject (Instantiate — `MeshCollider.sharedMesh` setter is stripped) as a child on layer 16 `RoadCombined`.
3. Builder must deactivate the host level's root `CollisionMesh` (layer 16) along with host tiles, or the old track stays drivable-but-invisible.
4. Map `rot` is a world rotation applied on top of the piece's native rotation (identity = orientation in its source level).
5. Compile against BepInExPack `unstripped_corlib/UnityEngine.CoreModule.dll`; PhysicsModule is stripped (no `MeshCollider.sharedMesh`, no `Physics.SyncTransforms`).

### Collision layers (follow-up 3, matters for the map builder)
- Layer names: 0 Default, 3 SphereController, 6 Car, 8 Obstacle, 9 MapObstacle, 10 ObstacleForbidden, 11 CheckPoint, 13 FinishLine, **16 RoadCombined**, 17/18 (Map)ObstacleDuringPlacement, 20 GhostSphereController, 28-31 P1-P4.
- `LevelManager.roadTileLayer` = Default only. The tiles and their own MeshColliders are on Default (0).
- **The car does not collide with the tile colliders.** In the drive test the car drove straight through a clone that had only its Default-layer colliders.
- What the car does use (decompiled `SphereCarController`):
  - `floorLayerMask`, for the ground raycast.
  - `roadCombinedLayer`, for an anti-tunnelling `Linecast`.
  - The sphere collider's `excludeLayers`, which is only adjusted for the P1-P4 layers.
- **Each level scene has ONE level-wide collision object:** a root GameObject `CollisionMesh` (MeshCollider) on layer 16 `RoadCombined`. It is not under any LevelTileObject; Snake has exactly 1 collider on layer 16.
- Consequences for the map builder:
  - (a) Disable the host level's `CollisionMesh`, or the old track stays invisibly drivable.
  - (b) Every placed piece needs a collider on layer 16. `MeshCollider.sharedMesh` is stripped, so make it by duplicating the tile's own MeshCollider GameObject and setting its layer to 16. The probe does this as `RoadCombined_<tile>` children: Instantiate the tile, DestroyImmediate the children and every component except Transform + MeshCollider, parent it under the tile with an identity local transform, layer 16.
- Also stripped in PhysicsModule: `Collider.includeLayers`, `Physics.GetIgnoreLayerCollision`, `Physics.SyncTransforms`. The collision matrix cannot be read from code.
- `SphereCarController.car` does not follow the driving car; use `sphereRigidbody.position` for the car position.

### Car surface lookup and floor layers (from the drive-test log)
- Logged in the Snake race: `floorLayerMask = [0 Default, 1 TransparentFX, 2 Ignore Raycast, 8 Obstacle, 9 MapObstacle]`, `roadCombinedLayer = [16 RoadCombined]`, car sphere `Sphere` on layer 3 `SphereController`, `excludeLayers = []`.
- `SphereCarController.Simulate` (decompiled lines ~753-775) does this:
  - It raycasts down from `sphereRigidbody.position`, falling back to `-car.up`, with `floorLayerMask`. The result sets `OnGround`, `FloorNormal` and `FloorPos`.
  - It then calls `hitInfo.collider.TryGetComponent<SurfaceInfo>` on the hit collider. `CurrentSurface = SurfaceInfo.surface`, or `SurfaceManager.DefaultSurface` if the collider has no SurfaceInfo.
- So the two layers have different jobs:
  - **Ground detection and surface come from the Default-layer tile colliders.** Each of those has a SurfaceInfo on the same GameObject. Layer 16 is not in `floorLayerMask`.
  - **Physical blocking comes from layer 16.** The car drove through a clone that had only Default colliders, and was blocked once the layer-16 copies were added.
- **Rule:** keep the original Default-layer tile colliders (with their SurfaceInfo) on clones, and add the layer-16 duplicates as well. Because `floorLayerMask` does not include layer 16, the layer-16 duplicate does not need a SurfaceInfo. If a future game version adds 16 to `floorLayerMask`, copy SurfaceInfo onto the duplicate too.
- Whether Snake's `CollisionMesh` has a SurfaceInfo is **unknown**. The census shows 212 SurfaceInfo for 199 tiles, so 13 sit on non-tile objects, but they were not attributed. It does not matter for surfaces because layer 16 is not raycast by `floorLayerMask`.
- Probe raycast results: `onClone=true` was **never** observed. All ground hits were `CollisionMesh` (layer 16) plus a host `R00xB101` tile (layer 0), at the same distance, because the clone overlapped the host road.
- **Open:** with the flat `R024B101` template, F12's downward raycast restricted to layer 16 found **no clone surface** under the car. A possible cause is that physics had not yet picked up the moved layer-16 copies (`Physics.SyncTransforms` is stripped). Re-check in the Task 8 smoke test with the host `CollisionMesh` hidden.

### Hard constraints for the builder from `LevelDefinition.Init()` (decompiled)
1. **Unique tile ids.**
   - `Init()` rebuilds `_tileLookUp = new Dictionary<string, LevelTileObject>()` and calls `_tileLookUp.Add(tile.id.ToString(), tile)` for every entry of `tiles`. A duplicate id throws `ArgumentException`.
   - Clones copy the source's serialized `id`, so ids collide when a piece is placed twice or a host tile with the same id is still in `tiles`.
   - Every LevelTileObject that goes into `tiles` needs a unique id, and that includes nested Border tiles: Snake's 199 tiles are 85 roads + 114 borders. Re-assign ids on clones (deterministically, for network surface swaps).
2. **Start must have run first.**
   - `LevelTileObject.SurfaceInfo` (and `Renderers`) are only assigned in `LevelTileObject.Start()`.
   - `Init()` -> `RefreshScene()` -> `UpdateEnvironments()` -> `CountTilesSurfaces()` reads `tile.SurfaceInfo.surface` for every tile in `tiles`, and throws NullReferenceException if `Start` has not run.
   - So activate the clones and wait at least one frame for `Start` before `Init`, `RefreshScene` or anything else that counts surfaces. `Start` only runs on active, enabled objects.
3. **Final `tiles` before `Init()`.** `_tileLookUp` is built only in `Init()`, and network surface swaps resolve tiles through `GetTileFromId`. Call `Init()` (normally via `LevelManager.InitLevel()`) only after `tiles` holds exactly the custom pieces, with host tiles removed. Otherwise rebuild the lookup.

### Rotation (follow-up 4)
- Tiles are **root objects** in their level scene; Snake has no rotated parents. Their native world rotation comes from the FBX import: for example `R064B100` is (270, 270, 0) and `R024B101` is (270, 90, 0), both at scale 100. The probe already kept this rotation.
- The earlier "vertical wall" was the piece's real shape. `R064B100` has native world-mesh bounds of 9 x 10 x 20, so it is a 10 m tall bank/wall piece even at its native rotation. The probe now uses the flattest road tile as its template, chosen by the world AABB of `nonBatchedMesh.bounds`. In Snake that is `R024B101`: 39 x 1 x 39, a flat square.
- **Decided (map builder rule):** a map piece's `rot` is a world-space rotation applied ON TOP of the piece's native rotation: `world = Quaternion(rot) * nativeWorldRotation`. Identity means the piece's natural orientation as in its source level. The catalog stores `nativeWorldRotation` and `lossyScale` per piece.
- Place pieces by their world bounds, not their pivot: the pivot is at a mesh corner/end. The editor will need a bounds-based or snap-point-based anchor.
