// Throwaway spike for plan Task 2 (harvest proof of concept). Deleted in a later task.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using BepInEx.Configuration;
using Game.Levels;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;
using World;
using UScene = UnityEngine.SceneManagement.Scene;
using USceneManager = UnityEngine.SceneManagement.SceneManager;
using LoadSceneMode = UnityEngine.SceneManagement.LoadSceneMode;

namespace MapEditor.Probe
{
    internal class HarvestProbe : MonoBehaviour
    {
        public static bool IsHarvesting;
        public static string ProbeScene;

        private static ConfigEntry<bool> _autoHarvest;

        // Types whose lifecycle methods are skipped for objects in the probe scene.
        // Only methods the type actually declares get patched; the rest are logged as absent.
        private static readonly string[] GuardTypes =
        {
            "Game.Levels.LevelManager", "Game.Levels.LevelDefinition", "Game.CheckPoint",
            "Game.StartLine", "Game.FinishLine", "Game.EndGamePlatform",
            "Obstacles.Obstacle", "Obstacles.ScorePointZone", "Obstacles.SpeedCamera",
            "World.GravityShape", "UI.SplitScreenObject",
            "Sounds.MusicManager", "CameraUtils.CameraManager", "Obstacles.ObstacleManager",
            "World.SurfaceManager", "Effects.SkidMarkGenerator", "Game.TutorialDefinition",
            "CameraUtils.CinemachineOrbitalInputBind", "Effects.TrailCameraShaderValuesAssigner",
        };

        private static readonly string[] GuardMethods = { "Awake", "Start", "OnEnable", "OnDisable", "OnDestroy" };

        private GameObject _root;
        private GameObject _template;
        private Quaternion _origRot = Quaternion.identity;
        private Vector3 _origPos, _origScale = Vector3.one;
        private bool _busy;
        private bool _autoDone;

        public static void Init(Plugin plugin)
        {
            _autoHarvest = plugin.Config.Bind("Probe", "AutoHarvest", false,
                "Spike only: run the harvest probe automatically ~3 s after the main menu loads.");
            ApplyGuards();
            plugin.gameObject.AddComponent<HarvestProbe>();
        }

        private static void ApplyGuards()
        {
            var prefix = new HarmonyMethod(typeof(HarvestProbe), nameof(GuardPrefix));
            var asm = typeof(LevelManager).Assembly;
            foreach (var typeName in GuardTypes)
            {
                var type = asm.GetType(typeName);
                if (type == null) { Plugin.Log.LogWarning($"[Probe] guard type not found: {typeName}"); continue; }
                var patched = new List<string>();
                foreach (var m in GuardMethods)
                {
                    var mi = AccessTools.GetDeclaredMethods(type).FirstOrDefault(x => x.Name == m && x.GetParameters().Length == 0);
                    if (mi == null) continue;
                    Plugin.Harmony.Patch(mi, prefix: prefix);
                    patched.Add(m);
                }
                Plugin.Log.LogInfo($"[Probe] guard {typeName}: {(patched.Count == 0 ? "(no lifecycle methods)" : string.Join(",", patched))}");
            }
        }

        private static bool GuardPrefix(Component __instance)
        {
            if (!IsHarvesting || __instance == null) return true;
            return __instance.gameObject.scene.name != ProbeScene;
        }

        private void OnEnable() => USceneManager.sceneLoaded += OnSceneLoaded;
        private void OnDisable() => USceneManager.sceneLoaded -= OnSceneLoaded;

        private void OnSceneLoaded(UScene scene, LoadSceneMode mode)
        {
            if (IsHarvesting && scene.name == ProbeScene)
            {
                foreach (var go in scene.GetRootGameObjects()) go.SetActive(false);
                Plugin.Log.LogInfo($"[Probe] sceneLoaded {scene.name}: deactivated {scene.rootCount} roots");
                return;
            }
            if (scene.name == "MainMenu" && _autoHarvest.Value && !_autoDone)
            {
                _autoDone = true;
                StartCoroutine(AutoHarvestRoutine());
            }
        }

        private IEnumerator AutoHarvestRoutine()
        {
            yield return new WaitForSecondsRealtime(3f);
            Plugin.Log.LogInfo("[Probe] AutoHarvest triggered");
            TryStartHarvest();
        }

        private void Update()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb.f9Key.wasPressedThisFrame) TryStartHarvest();
            if (kb.f10Key.wasPressedThisFrame) SpawnClone(false);
            if (kb.f12Key.wasPressedThisFrame) SpawnClone(true);
            if (kb.f11Key.wasPressedThisFrame) DestroyClone();
        }

        private void TryStartHarvest()
        {
            if (_busy) { Plugin.Log.LogWarning("[Probe] harvest already running"); return; }
            if (!USceneManager.GetSceneByName("MainMenu").isLoaded) { Plugin.Log.LogWarning("[Probe] F9 only works in the main menu"); return; }
            if (LevelManager.instance == null) { Plugin.Log.LogError("[Probe] LevelManager.instance is null in main menu"); return; }
            StartCoroutine(HarvestAll());
        }

        private IEnumerator HarvestAll()
        {
            _busy = true;
            var levels = LevelManager.instance.levels;
            Plugin.Log.LogInfo($"[Probe] LevelManager.instance found (scene '{LevelManager.instance.gameObject.scene.name}'), levels={levels.Length}, levelDefinition={(LevelManager.instance.levelDefinition ? "set" : "null")}");
            bool first = true;
            var summary = new StringBuilder();
            foreach (var level in levels)
            {
                if (level == null) continue;
                bool loadable = Application.CanStreamedLevelBeLoaded(level.sceneName);
                Plugin.Log.LogInfo($"[Probe] level '{level.name}' scene='{level.sceneName}' loadable={loadable}");
                if (!loadable) continue;
                var result = new List<string>();
                yield return HarvestLevel(level, first, result);
                if (result.Count > 0) { summary.AppendLine(result[0]); first = false; }
            }
            Plugin.Log.LogInfo("[Probe] per-level summary:\n" + summary);
            if (_template) Plugin.Log.LogInfo("[Probe] template after all unloads: " + Describe(_template));
            Plugin.Log.LogInfo($"[Probe] harvest done. template={(_template ? _template.name : "none")}");
            _busy = false;
        }

        private IEnumerator HarvestLevel(Level level, bool detailed, List<string> result)
        {
            var sw = Stopwatch.StartNew();
            ProbeScene = Path.GetFileNameWithoutExtension(level.sceneName);
            IsHarvesting = true;
            var op = USceneManager.LoadSceneAsync(level.sceneName, LoadSceneMode.Additive);
            while (!op.isDone) yield return null;
            var scene = USceneManager.GetSceneByName(ProbeScene);
            long loadMs = sw.ElapsedMilliseconds;
            if (!scene.IsValid() || !scene.isLoaded)
            {
                Plugin.Log.LogError($"[Probe] scene {ProbeScene} did not load");
                IsHarvesting = false;
                yield break;
            }

            var tiles = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<LevelTileObject>(true)).ToList();
            int batched = 0, withNonBatched = 0, filterMatchesNonBatched = 0;
            foreach (var t in tiles)
            {
                var mr = t.GetComponent<MeshRenderer>();
                var mf = t.GetComponent<MeshFilter>();
                if (mr && mr.isPartOfStaticBatch) batched++;
                if (t.nonBatchedMesh) withNonBatched++;
                if (mf && mf.sharedMesh == t.nonBatchedMesh) filterMatchesNonBatched++;
            }
            string line = $"{level.name} ({ProbeScene}): tiles={tiles.Count} staticBatched={batched} withNonBatchedMesh={withNonBatched} filterMesh==nonBatched={filterMatchesNonBatched} load={loadMs}ms";
            result.Add(line);
            Plugin.Log.LogInfo("[Probe] " + line);

            if (detailed)
            {
                LogCensus(scene);
                LogLayerInfo(FindLocalPlayer());
                LogLayerObjects("harvested " + scene.name, scene.GetRootGameObjects());
                foreach (var t in tiles) Plugin.Log.LogInfo("[Probe] tile " + Describe(t.gameObject));
                if (tiles.Count > 0) MakeTemplate(PickFlattestRoadTile(tiles));
            }

            var unload = USceneManager.UnloadSceneAsync(scene);
            while (unload != null && !unload.isDone) yield return null;
            IsHarvesting = false;
            Plugin.Log.LogInfo($"[Probe] unloaded {ProbeScene}, total {sw.ElapsedMilliseconds}ms");
        }

        private static void LogCensus(UScene scene)
        {
            var counts = new SortedDictionary<string, int>();
            foreach (var root in scene.GetRootGameObjects())
                foreach (var c in root.GetComponentsInChildren<Component>(true))
                {
                    if (c == null) continue;
                    var n = c.GetType().FullName;
                    counts[n] = counts.TryGetValue(n, out var v) ? v + 1 : 1;
                }
            Plugin.Log.LogInfo("[Probe] component census of " + scene.name + ":\n" +
                string.Join("\n", counts.Select(kv => $"  {kv.Key} x{kv.Value}")));
        }

        private static string Describe(GameObject go)
        {
            var sb = new StringBuilder();
            var t = go.GetComponent<LevelTileObject>();
            sb.Append($"'{go.name}' layer={LayerMask.LayerToName(go.layer)}({go.layer})");
            if (LevelManager.instance) sb.Append($" inRoadLayer={(LevelManager.instance.roadTileLayer.value & (1 << go.layer)) != 0}");
            sb.Append($" active={go.activeSelf}/{go.activeInHierarchy} pos={go.transform.position} scale={go.transform.lossyScale}");
            if (t) sb.Append($" nonBatchedMesh={(t.nonBatchedMesh ? $"{t.nonBatchedMesh.name}[{t.nonBatchedMesh.vertexCount}v]" : "null")}");
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
                sb.Append($" | MF '{mf.name}' mesh={(mf.sharedMesh ? $"{mf.sharedMesh.name}[{mf.sharedMesh.vertexCount}v,readable={mf.sharedMesh.isReadable}]" : "null")}");
            foreach (var mr in go.GetComponentsInChildren<MeshRenderer>(true))
                sb.Append($" | MR '{mr.name}' enabled={mr.enabled} staticBatch={mr.isPartOfStaticBatch} lightmap={mr.lightmapIndex} mats=[{string.Join(",", mr.sharedMaterials.Select(m => m ? $"{m.name}<{m.shader.name}>" : "null"))}]");
            foreach (var col in go.GetComponentsInChildren<Collider>(true))
            {
                sb.Append($" | COL '{col.name}' {col.GetType().Name} enabled={col.enabled} trigger={col.isTrigger} layer={col.gameObject.layer}");
                sb.Append($" bounds={col.bounds.size}"); // MeshCollider.sharedMesh is stripped from the game's PhysicsModule
            }
            sb.Append($" | children={go.transform.childCount}");
            return sb.ToString();
        }

        // Height of the tile's world AABB relative to its footprint, from nonBatchedMesh bounds (renderer bounds are 0 while inactive).
        private static Vector3 WorldMeshSize(LevelTileObject t)
        {
            var mb = t.nonBatchedMesh ? t.nonBatchedMesh.bounds : new Bounds();
            var m = t.transform.localToWorldMatrix;
            var min = Vector3.positiveInfinity; var max = Vector3.negativeInfinity;
            for (int i = 0; i < 8; i++)
            {
                var c = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var w = m.MultiplyPoint3x4(c);
                min = Vector3.Min(min, w); max = Vector3.Max(max, w);
            }
            return max - min;
        }

        private static LevelTileObject PickFlattestRoadTile(List<LevelTileObject> tiles)
        {
            var roads = tiles.Where(t => t.name.StartsWith("R") && t.nonBatchedMesh).ToList();
            if (roads.Count == 0) return tiles[0];
            var scored = roads.Select(t => { var sz = WorldMeshSize(t); return (t, sz, ratio: sz.y / Mathf.Max(0.01f, Mathf.Max(sz.x, sz.z))); })
                              .OrderBy(x => x.ratio).ThenByDescending(x => x.sz.x * x.sz.z).ToList();
            foreach (var x in scored.Take(5).Concat(scored.Where(x => x.t == tiles[0])))
                Plugin.Log.LogInfo($"[Probe] flatness '{x.t.name}' worldSize={x.sz} heightRatio={x.ratio:F3}");
            Plugin.Log.LogInfo($"[Probe] template choice: flattest road tile '{scored[0].t.name}' (first tile was '{tiles[0].name}')");
            return scored[0].t;
        }

        private void MakeTemplate(LevelTileObject source)
        {
            if (_root == null)
            {
                _root = new GameObject("MapEditorProbeRoot");
                DontDestroyOnLoad(_root);
                _root.SetActive(false);
            }
            if (_template) Destroy(_template);
            // Keep the source's WORLD transform: tiles sit under rotated/scaled parents in their level.
            var st = source.transform;
            _origRot = st.rotation; _origPos = st.position; _origScale = st.lossyScale;
            var chain = new List<string>();
            for (var t = st; t; t = t.parent) chain.Add($"'{t.name}' localRot={t.localRotation.eulerAngles} localScale={t.localScale}");
            Plugin.Log.LogInfo($"[Probe] template source world rot={_origRot.eulerAngles} (quat {_origRot}) pos={_origPos} lossyScale={_origScale}; chain: {string.Join(" <- ", chain)}");
            _template = Instantiate(source.gameObject, _root.transform, true);
            _template.name = "ProbeTemplate_" + source.name;

            // Tiles nest (road tile with Border child tiles); every LevelTileObject carries its own
            // nonBatchedMesh. Static batching replaced the filter meshes with the scene's
            // combined mesh, which dies with the scene, so swap each one for its per-piece mesh.
            var srcTiles = source.GetComponentsInChildren<LevelTileObject>(true);
            var dstTiles = _template.GetComponentsInChildren<LevelTileObject>(true);
            for (int i = 0; i < dstTiles.Length; i++)
            {
                var mf = dstTiles[i].GetComponent<MeshFilter>();
                var srcMr = i < srcTiles.Length ? srcTiles[i].GetComponent<MeshRenderer>() : null;
                bool wasBatched = srcMr && srcMr.isPartOfStaticBatch;
                if (mf && dstTiles[i].nonBatchedMesh)
                {
                    mf.sharedMesh = dstTiles[i].nonBatchedMesh;
                    Plugin.Log.LogInfo($"[Probe] template '{mf.name}': wasStaticBatched={wasBatched} -> mesh {mf.sharedMesh.name}");
                }
                else Plugin.Log.LogWarning($"[Probe] template tile '{dstTiles[i].name}' has no MeshFilter or nonBatchedMesh");
            }
            foreach (var mf in _template.GetComponentsInChildren<MeshFilter>(true))
                if (!mf.GetComponent<LevelTileObject>())
                    Plugin.Log.LogWarning($"[Probe] template MeshFilter '{mf.name}' is not a tile; mesh={(mf.sharedMesh ? mf.sharedMesh.name : "null")}");
            Plugin.Log.LogInfo($"[Probe] template after clone: " + Describe(_template));
        }

        private GameObject _clone;

        private static Player.PlayerData FindLocalPlayer()
        {
            var players = Game.GameManager.Players;
            if (players == null) return null;
            // Local players are owned by this client; LocalIndex 0 is the first split-screen player.
            return players.Where(p => p && p.type == Player.PlayerData.PlayerType.Local && p.controller && p.controller.car)
                          .OrderBy(p => p.LocalIndex).FirstOrDefault();
        }

        // underCar=false (F10): bounds near edge 8 m ahead, centred on the car line. underCar=true (F12): bounds centre under the car.
        private void SpawnClone(bool underCar)
        {
            if (_template == null) { Plugin.Log.LogWarning("[Probe] F10: no template (press F9 in the main menu first)"); return; }
            var player = FindLocalPlayer();
            if (player == null) { Plugin.Log.LogWarning("[Probe] F10: no local player car found (start a race first)"); return; }
            if (_clone) Destroy(_clone);

            var car = player.controller.car;
            var fwd = Vector3.ProjectOnPlane(car.forward, Vector3.up);
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            var carPos = CarPos(player);
            var pos = carPos + fwd * 25f;
            float carYaw = Quaternion.LookRotation(fwd, Vector3.up).eulerAngles.y;
            // Proposed map rule: a world-space yaw on top of the piece's native (source-level) rotation.
            var rot = Quaternion.AngleAxis(carYaw, Vector3.up) * _origRot;

            int layer = _template.layer;
            string layerWhy = "template layer";
            var ld = LevelManager.instance ? LevelManager.instance.levelDefinition : null;
            var hostTile = ld ? ld.tiles.FirstOrDefault(t => t) : null;
            if (hostTile)
            {
                var hostCol = hostTile.GetComponentInChildren<Collider>(true);
                layer = hostCol ? hostCol.gameObject.layer : hostTile.gameObject.layer;
                layerWhy = $"host tile '{hostTile.name}' collider layer";
            }
            int roadMask = LevelManager.instance ? LevelManager.instance.roadTileLayer.value : 0;

            _clone = Instantiate(_template, pos, rot);
            _clone.transform.localScale = _origScale;
            _clone.name = "ProbeClone";
            foreach (var tr in _clone.GetComponentsInChildren<Transform>(true)) tr.gameObject.layer = layer;
            _clone.SetActive(true);
            LogLayerInfo(player);
            LogLayerObjects("host " + USceneManager.GetActiveScene().name, USceneManager.GetActiveScene().GetRootGameObjects());
            AddDrivableColliders(_clone, player);

            // Pivot is at the mesh's far corner, so place by world bounds instead of by pivot.
            var b0 = WorldBounds(_clone);
            var right = Vector3.Cross(Vector3.up, fwd);
            Vector3 delta;
            if (underCar)
            {
                delta = new Vector3(carPos.x - b0.center.x, 0f, carPos.z - b0.center.z);
            }
            else
            {
                float nearAlong = Vector3.Dot(b0.center, fwd) - (Mathf.Abs(fwd.x) * b0.extents.x + Mathf.Abs(fwd.z) * b0.extents.z);
                float wantNear = Vector3.Dot(carPos, fwd) + 8f;
                float lateral = Vector3.Dot(carPos - b0.center, right);
                delta = fwd * (wantNear - nearAlong) + right * lateral;
                delta.y = 0f;
            }
            delta.y = (carPos.y - 0.6f) - b0.min.y;
            _clone.transform.position += delta;
            pos = _clone.transform.position;
            var b1 = WorldBounds(_clone);
            Plugin.Log.LogInfo($"[Probe] {(underCar ? "F12" : "F10")} carYaw={carYaw:F1} rot={rot.eulerAngles} scale={_clone.transform.lossyScale}");
            if (underCar) StartCoroutine(SnapTopToCar(_clone, player));
            Plugin.Log.LogInfo($"[Probe] F10 local player '{player.gameObject.name}' LocalIndex={player.LocalIndex} carPos={carPos} fwd={fwd}");
            Plugin.Log.LogInfo($"[Probe] F10 layer={LayerMask.LayerToName(layer)}({layer}) from {layerWhy}; roadTileLayer mask=0x{roadMask:X} includesLayer={(roadMask & (1 << layer)) != 0}");
            Plugin.Log.LogInfo($"[Probe] {(underCar ? "F12" : "F10")} final bounds center={b1.center} size={b1.size} min={b1.min} max={b1.max} (carY-0.6={carPos.y - 0.6f:F2})");
            Plugin.Log.LogInfo($"[Probe] {(underCar ? "F12" : "F10")} spawned clone at {pos} yaw={rot.eulerAngles.y:F1} in scene '{_clone.scene.name}': " + Describe(_clone));
            StartCoroutine(LogStateLoop(_clone));
            StartCoroutine(GroundRaycastLoop(_clone, player));
        }

        // The car transform does not move with the car; the physics sphere does.
        private static Vector3 CarPos(Player.PlayerData player)
        {
            var c = player.controller;
            return c.sphereRigidbody ? c.sphereRigidbody.position : c.car.position;
        }

        private static bool IsCarCollider(Collider col, Player.PlayerData player)
        {
            var t = col.transform;
            return t.IsChildOf(player.transform.root) || t.IsChildOf(player.controller.transform.root)
                   || (player.controller.sphereCollider && col == player.controller.sphereCollider);
        }

        private static string Mask(int m) => m == -1 ? "ALL" : string.Join(",", Enumerable.Range(0, 32).Where(i => (m & (1 << i)) != 0).Select(i => $"{i}:{LayerMask.LayerToName(i)}"));

        private static void LogLayerInfo(Player.PlayerData player)
        {
            Plugin.Log.LogInfo("[Probe] layers: " + string.Join(" ", Enumerable.Range(0, 32).Select(i => $"{i}='{LayerMask.LayerToName(i)}'")));
            if (LevelManager.instance) Plugin.Log.LogInfo($"[Probe] LevelManager.roadTileLayer = [{Mask(LevelManager.instance.roadTileLayer.value)}]");
            if (player == null || !player.controller) { Plugin.Log.LogInfo("[Probe] (no local player for car layer info)"); return; }
            var c = player.controller;
            var sc = c.sphereCollider;
            Plugin.Log.LogInfo($"[Probe] car floorLayerMask=[{Mask(c.floorLayerMask.value)}] roadCombinedLayer=[{Mask(c.roadCombinedLayer.value)}]");
            if (!sc) return;
            int L = sc.gameObject.layer;
            Plugin.Log.LogInfo($"[Probe] car sphere '{sc.name}' layer={L}:{LayerMask.LayerToName(L)} excludeLayers=[{Mask(sc.excludeLayers.value)}] (includeLayers and Physics.GetIgnoreLayerCollision are stripped from the game's PhysicsModule)");
        }

        private static void LogLayerObjects(string label, GameObject[] roots)
        {
            var byLayer = roots.SelectMany(r => r.GetComponentsInChildren<Collider>(true))
                .Where(c => c && c.gameObject.layer != 0).GroupBy(c => c.gameObject.layer).OrderBy(g => g.Key);
            foreach (var g in byLayer)
            {
                var list = g.ToList();
                int underTile = list.Count(c => c.GetComponentInParent<LevelTileObject>(true));
                var samples = list.Take(6).Select(c =>
                {
                    var tile = c.GetComponentInParent<LevelTileObject>(true);
                    return $"'{c.name}'<{c.GetType().Name}> parent='{(c.transform.parent ? c.transform.parent.name : "-")}' tile='{(tile ? tile.name : "-")}' tileIsSelf={(tile && tile.gameObject == c.gameObject)} bounds={c.bounds.size}";
                });
                Plugin.Log.LogInfo($"[Probe] {label}: layer {g.Key}:{LayerMask.LayerToName(g.Key)} colliders={list.Count} underTile={underTile} | " + string.Join(" | ", samples));
            }
        }

        // Copy each tile's own MeshCollider onto the car's drivable layer (MeshCollider.sharedMesh is stripped,
        // so we duplicate the tile GameObject and strip everything but Transform + MeshCollider).
        private static void AddDrivableColliders(GameObject clone, Player.PlayerData player)
        {
            int mask = player.controller.roadCombinedLayer.value;
            int layer = mask != 0 ? Enumerable.Range(0, 32).First(i => (mask & (1 << i)) != 0) : 16;
            int made = 0;
            foreach (var tile in clone.GetComponentsInChildren<LevelTileObject>(true).ToList())
            {
                if (!tile.GetComponent<MeshCollider>()) continue;
                var copy = Instantiate(tile.gameObject);
                copy.SetActive(false);
                foreach (Transform child in copy.transform.Cast<Transform>().ToList()) DestroyImmediate(child.gameObject);
                foreach (var comp in copy.GetComponents<Component>())
                    if (!(comp is Transform) && !(comp is MeshCollider)) DestroyImmediate(comp);
                copy.name = "RoadCombined_" + tile.name;
                copy.layer = layer;
                copy.transform.SetParent(tile.transform, false);
                copy.transform.localPosition = Vector3.zero;
                copy.transform.localRotation = Quaternion.identity;
                copy.transform.localScale = Vector3.one;
                copy.SetActive(true);
                made++;
            }
            _driveLayerStatic = layer;
            Plugin.Log.LogInfo($"[Probe] added {made} drivable collider copies on layer {layer}:{LayerMask.LayerToName(layer)} (from car roadCombinedLayer=[{Mask(mask)}])");
        }

        private static int _driveLayerStatic = 16;

        // F12: after physics has picked up the new colliders, raycast down onto the clone's drivable collider
        // under the car and move the clone so that surface is at car Y - 0.6.
        private IEnumerator SnapTopToCar(GameObject clone, Player.PlayerData player)
        {
            yield return new WaitForFixedUpdate();
            if (!clone || !player) yield break;
            var carPos = CarPos(player);
            var b = WorldBounds(clone);
            var origin = new Vector3(carPos.x, b.max.y + 5f, carPos.z);
            var hit = Physics.RaycastAll(origin, Vector3.down, b.size.y + 20f, 1 << _driveLayerStatic, QueryTriggerInteraction.Ignore)
                .Where(h => h.transform.IsChildOf(clone.transform)).OrderBy(h => h.distance).FirstOrDefault();
            if (hit.collider == null) { Plugin.Log.LogWarning($"[Probe] F12: no clone surface under car (layer {_driveLayerStatic}); kept bounds placement"); yield break; }
            float dy = (carPos.y - 0.6f) - hit.point.y;
            clone.transform.position += Vector3.up * dy;
            Plugin.Log.LogInfo($"[Probe] F12 surface hit '{hit.collider.name}' at y={hit.point.y:F2} normal={hit.normal}; moved clone by {dy:F2} -> surface at {carPos.y - 0.6f:F2}");
        }

        private static Bounds WorldBounds(GameObject go)
        {
            var rs = go.GetComponentsInChildren<MeshRenderer>(true);
            if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.zero);
            var b = rs[0].bounds;
            for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
            return b;
        }

        private IEnumerator GroundRaycastLoop(GameObject clone, Player.PlayerData player)
        {
            float end = Time.time + 60f;
            while (clone && clone == _clone && Time.time < end)
            {
                if (player && player.controller)
                {
                    var carPos = CarPos(player);
                    var hits = Physics.RaycastAll(carPos + Vector3.up * 2f, Vector3.down, 10f, ~0, QueryTriggerInteraction.Ignore)
                        .Where(h => !IsCarCollider(h.collider, player)).OrderBy(h => h.distance).ToArray();
                    string hitInfo = hits.Length == 0 ? "hit=none onClone=false" : string.Join(" ; ", hits.Take(3).Select(h =>
                        $"hit='{h.collider.name}' layer={h.collider.gameObject.layer} root='{h.transform.root.name}' dist={h.distance:F2} onClone={h.transform == clone.transform || h.transform.IsChildOf(clone.transform)}"));
                    Plugin.Log.LogInfo($"[Probe] ground car={carPos} {hitInfo}");
                }
                yield return new WaitForSeconds(0.5f);
            }
            Plugin.Log.LogInfo("[Probe] ground raycast logging stopped");
        }

        private void DestroyClone()
        {
            if (_clone) { Destroy(_clone); Plugin.Log.LogInfo("[Probe] F11 destroyed clone"); }
            else Plugin.Log.LogInfo("[Probe] F11: no clone to destroy");
            _clone = null;
        }

        private static readonly int CullingAlphaId = Shader.PropertyToID("_CullingAlpha");

        private IEnumerator LogStateLoop(GameObject clone)
        {
            for (int s = 1; s <= 5; s++)
            {
                yield return new WaitForSeconds(1f);
                if (!clone) yield break;
                var cam = Camera.main;
                var sb = new StringBuilder($"[Probe] clone t={s}s camDist={(cam ? Vector3.Distance(cam.transform.position, clone.transform.position).ToString("F1") : "no Camera.main")}");
                foreach (var mr in clone.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var mat = mr.sharedMaterial;
                    string alpha = mat && mat.HasProperty(CullingAlphaId) ? mat.GetFloat(CullingAlphaId).ToString("F2") : "n/a";
                    sb.Append($" | MR '{mr.name}' visible={mr.isVisible} enabled={mr.enabled} forceRenderingOff={mr.forceRenderingOff} active={mr.gameObject.activeInHierarchy} bounds={mr.bounds.center}/{mr.bounds.size} _CullingAlpha={alpha}");
                    var co = mr.GetComponent<Effects.Culling.CullableObject>();
                    if (co) sb.Append($" cullable(Culled={co.Culled} currentAlpha={Traverse.Create(co).Field("_currentAlpha").GetValue<float>():F2})");
                    else sb.Append(" cullable=none");
                }
                foreach (var col in clone.GetComponentsInChildren<Collider>(true))
                    sb.Append($" | COL '{col.name}' enabled={col.enabled} layer={col.gameObject.layer} bounds={col.bounds.size}");
                Plugin.Log.LogInfo(sb.ToString());
            }
        }
    }
}
