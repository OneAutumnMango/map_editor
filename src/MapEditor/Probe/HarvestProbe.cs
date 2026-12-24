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
                foreach (var t in tiles) Plugin.Log.LogInfo("[Probe] tile " + Describe(t.gameObject));
                if (tiles.Count > 0) MakeTemplate(tiles[0]);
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

        private void MakeTemplate(LevelTileObject source)
        {
            if (_root == null)
            {
                _root = new GameObject("MapEditorProbeRoot");
                DontDestroyOnLoad(_root);
                _root.SetActive(false);
            }
            if (_template) Destroy(_template);
            _template = Instantiate(source.gameObject, _root.transform);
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
            var carPos = car.position;
            var pos = carPos + fwd * 25f;
            var rot = Quaternion.LookRotation(fwd, Vector3.up);
            // Keep the template's own tilt (FBX import rotation) and add the car's yaw.
            rot = Quaternion.Euler(0f, rot.eulerAngles.y, 0f) * _template.transform.rotation;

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
            _clone.name = "ProbeClone";
            foreach (var tr in _clone.GetComponentsInChildren<Transform>(true)) tr.gameObject.layer = layer;
            _clone.SetActive(true);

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
            Plugin.Log.LogInfo($"[Probe] F10 local player '{player.gameObject.name}' LocalIndex={player.LocalIndex} carPos={carPos} fwd={fwd}");
            Plugin.Log.LogInfo($"[Probe] F10 layer={LayerMask.LayerToName(layer)}({layer}) from {layerWhy}; roadTileLayer mask=0x{roadMask:X} includesLayer={(roadMask & (1 << layer)) != 0}");
            Plugin.Log.LogInfo($"[Probe] {(underCar ? "F12" : "F10")} final bounds center={b1.center} size={b1.size} min={b1.min} max={b1.max} (carY-0.6={carPos.y - 0.6f:F2})");
            Plugin.Log.LogInfo($"[Probe] {(underCar ? "F12" : "F10")} spawned clone at {pos} yaw={rot.eulerAngles.y:F1} in scene '{_clone.scene.name}': " + Describe(_clone));
            StartCoroutine(LogStateLoop(_clone));
            StartCoroutine(GroundRaycastLoop(_clone, player));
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
                if (player && player.controller && player.controller.car)
                {
                    var carPos = player.controller.car.position;
                    string hitInfo;
                    if (Physics.Raycast(carPos + Vector3.up * 2f, Vector3.down, out var hit, 10f, ~0, QueryTriggerInteraction.Ignore))
                    {
                        bool onClone = hit.transform == clone.transform || hit.transform.IsChildOf(clone.transform);
                        hitInfo = $"hit='{hit.collider.name}' root='{hit.transform.root.name}' dist={hit.distance:F2} onClone={onClone}";
                    }
                    else hitInfo = "hit=none onClone=false";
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
