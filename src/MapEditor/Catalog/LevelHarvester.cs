using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using Game.Levels;
using MapEditor.Patches;
using UnityEngine;
using World;
using LoadSceneMode = UnityEngine.SceneManagement.LoadSceneMode;
using UScene = UnityEngine.SceneManagement.Scene;
using USceneManager = UnityEngine.SceneManagement.SceneManager;

namespace MapEditor.Catalog
{
    /// <summary>
    /// Loads every stock level additively (lifecycle guards on, roots deactivated on load), clones its
    /// road tiles and static props into <see cref="PieceCatalog"/>, and unloads it.
    /// Runs automatically once, ~2 s after the MainMenu scene first loads.
    /// </summary>
    public class LevelHarvester : MonoBehaviour
    {
        public static bool IsHarvesting;
        /// <summary>Name of the scene being harvested (informational; guards compare <see cref="HarvestingSceneHandle"/>).</summary>
        public static string HarvestingScene;
        /// <summary>Handle of the scene being harvested; 0 until known.</summary>
        public static int HarvestingSceneHandle;

        public static LevelHarvester Instance { get; private set; }

        public event Action Completed;

        private const string MainMenuScene = "MainMenu";
        private const float StartDelaySeconds = 2f;
        private const int RoadCombinedLayer = 16;
        private const float MaxPropSize = 500f;
        private const int MaxPropsPerLevel = 2000;

        private static readonly HashSet<string> NonPropComponentNames = new HashSet<string>
        {
            "ParticleSystem", "ParticleSystemRenderer", "Light", "Camera", "AudioSource", "AudioListener",
            "ReflectionProbe", "LevelTileObject", "NetworkObject", "SkinnedMeshRenderer",
        };

        // Census (base-type names, matched against the type and its base types).
        private static readonly string[] CensusTypes =
            { "Obstacle", "GravityShape", "CheckPoint", "AudioSource", "Camera", "NetworkObject" };

        private static ConfigEntry<bool> _dumpCatalog;
        private static List<Type> _guardTypes;

        private bool _started;
        private bool _running;
        private UScene _loadedScene;
        private readonly HashSet<int> _seenBiomePrefabs = new HashSet<int>();
        private int _dupCount, _dupWithSurface, _dupWithRenderer;

        internal static void Init(Plugin plugin)
        {
            _dumpCatalog = plugin.Config.Bind("Debug", "DumpCatalog", false,
                "After the harvest, write BepInEx/config/MapEditor/catalog-dump.txt (one line per piece).");
            SceneDumper.Init(plugin.Config);
            HarvestGuardPatches.Apply(Plugin.Harmony);
            var asm = typeof(LevelManager).Assembly;
            _guardTypes = HarvestGuardPatches.GuardTypes.Select(n => asm.GetType(n)).Where(t => t != null).ToList();
            plugin.gameObject.AddComponent<LevelHarvester>();
        }

        private void Awake() => Instance = this;

        private void OnEnable() => USceneManager.sceneLoaded += OnSceneLoaded;
        private void OnDisable() => USceneManager.sceneLoaded -= OnSceneLoaded;

        private void Start()
        {
            if (USceneManager.GetSceneByName(MainMenuScene).isLoaded) TriggerOnce();
        }

        private void OnSceneLoaded(UScene scene, LoadSceneMode mode)
        {
            if (IsHarvesting && !_loadedScene.IsValid() && IsHarvestScene(scene))
            {
                // Deactivate before the next frame so nothing in the scene reaches Start/Update.
                _loadedScene = scene;
                HarvestingSceneHandle = scene.handle;
                foreach (var go in scene.GetRootGameObjects()) go.SetActive(false);
                return;
            }
            if (scene.name == MainMenuScene) TriggerOnce();
        }

        private static bool IsHarvestScene(UScene scene) =>
            HarvestingSceneHandle != 0 ? scene.handle == HarvestingSceneHandle : scene.name == HarvestingScene;

        private void TriggerOnce()
        {
            if (_started) return;
            _started = true;
            StartCoroutine(DelayedHarvest());
        }

        private IEnumerator DelayedHarvest()
        {
            yield return new WaitForSecondsRealtime(StartDelaySeconds);
            yield return HarvestAll(PieceCatalog.Instance);
            // Not ready after the run (aborted): allow a retry on the next MainMenu load.
            if (!PieceCatalog.Instance.IsReady) _started = false;
        }

        private static bool MainMenuLoaded => USceneManager.GetSceneByName(MainMenuScene).isLoaded;

        /// <summary>
        /// Harvests every stock level into <paramref name="into"/>. Marks it ready and fires
        /// <see cref="Completed"/> only after a full run; an aborted run (no LevelManager, main menu left)
        /// discards everything it added. Returns immediately if the catalog is ready or a run is active.
        /// </summary>
        public IEnumerator HarvestAll(PieceCatalog into)
        {
            if (into.IsReady || _running) yield break;
            _running = true;
            _dupCount = _dupWithSurface = _dupWithRenderer = 0;
            _seenBiomePrefabs.Clear();
            var sw = Stopwatch.StartNew();
            int levelCount = 0;
            string abortReason = null;
            try
            {
                var lm = LevelManager.instance;
                if (lm == null || lm.levels == null) abortReason = "LevelManager.instance or its levels are null";
                else if (!MainMenuLoaded) abortReason = "main menu is not loaded";
                else
                {
                    var seenScenes = new HashSet<string>();
                    foreach (var level in lm.levels)
                    {
                        if (level == null || string.IsNullOrEmpty(level.sceneName) || !seenScenes.Add(level.sceneName)) continue;
                        if (!MainMenuLoaded) { abortReason = "main menu was left"; break; }
                        bool ok = false;
                        yield return HarvestLevel(level, into, r => ok = r);
                        if (ok) levelCount++;
                        yield return null;
                    }
                    if (abortReason == null && !MainMenuLoaded) abortReason = "main menu was left";
                }
            }
            finally
            {
                ClearHarvestState();
                _running = false;
                if (abortReason != null)
                {
                    into.Clear();
                    Plugin.Log.LogWarning($"Harvest aborted ({abortReason}); catalog discarded, will retry on the next main menu load");
                }
                else into.MarkReady();
            }
            if (abortReason != null) yield break;
            Plugin.Log.LogInfo($"Harvest: {_dupCount} layer-16 collider copies, {_dupWithSurface} with SurfaceInfo, {_dupWithRenderer} with a MeshRenderer (expected 0)");
            LogIntegrity(into);
            Plugin.Log.LogInfo($"Harvested {into.Count} pieces from {levelCount} levels in {sw.Elapsed.TotalSeconds:F1}s");
            if (_dumpCatalog != null && _dumpCatalog.Value) WriteDump(into);
            try { Completed?.Invoke(); }
            catch (Exception e) { Plugin.Log.LogError($"Harvest Completed handler threw: {e}"); }
        }

        private static void ClearHarvestState()
        {
            IsHarvesting = false;
            HarvestingScene = null;
            HarvestingSceneHandle = 0;
        }

        private IEnumerator HarvestLevel(Level level, PieceCatalog into, Action<bool> done)
        {
            string sceneName = Path.GetFileNameWithoutExtension(level.sceneName);
            bool ok = false;
            bool unloadStarted = false;
            _loadedScene = default;
            try
            {
                var before = new HashSet<int>();
                for (int i = 0; i < USceneManager.sceneCount; i++) before.Add(USceneManager.GetSceneAt(i).handle);

                HarvestingScene = sceneName;
                HarvestingSceneHandle = 0;
                IsHarvesting = true;
                AsyncOperation op = null;
                try { op = USceneManager.LoadSceneAsync(level.sceneName, LoadSceneMode.Additive); }
                catch (Exception e) { Plugin.Log.LogError($"Harvest: failed to start loading '{level.sceneName}': {e.Message}"); }
                if (op == null) yield break;

                // The loading scene is listed immediately; take its handle so guards never match another
                // scene with the same name (Awake runs during load, before sceneLoaded fires).
                for (int i = 0; i < USceneManager.sceneCount; i++)
                {
                    var s = USceneManager.GetSceneAt(i);
                    if (!before.Contains(s.handle) && s.name == sceneName) { HarvestingSceneHandle = s.handle; break; }
                }
                if (HarvestingSceneHandle == 0)
                    Plugin.Log.LogWarning($"Harvest: could not find the handle of loading scene '{sceneName}'; guards fall back to the scene name");

                while (!op.isDone) yield return null;

                var scene = _loadedScene;
                if (!scene.IsValid() || !scene.isLoaded)
                {
                    Plugin.Log.LogError($"Harvest: scene '{sceneName}' of level '{level.name}' did not load; skipped");
                    yield break;
                }
                int rootChildrenBefore = into.Root.childCount;
                try
                {
                    HarvestScene(level.name, scene, into);
                    ok = true;
                }
                catch (Exception e)
                {
                    Plugin.Log.LogError($"Harvest: level '{level.name}' failed and was skipped: {e}");
                    // Pieces are only registered at the end of HarvestScene, so drop this level's partial clones.
                    for (int i = into.Root.childCount - 1; i >= rootChildrenBefore; i--)
                        DestroyImmediate(into.Root.GetChild(i).gameObject);
                }
                unloadStarted = true;
                var unload = USceneManager.UnloadSceneAsync(scene);
                while (unload != null && !unload.isDone) yield return null;
            }
            finally
            {
                // Also runs if this iterator throws or is disposed: never leave the guards on or the scene loaded.
                if (!unloadStarted && _loadedScene.IsValid() && _loadedScene.isLoaded)
                    USceneManager.UnloadSceneAsync(_loadedScene);
                ClearHarvestState();
                _loadedScene = default;
            }
            done(ok);
        }

        private void HarvestScene(string levelName, UScene scene, PieceCatalog into)
        {
            var roots = scene.GetRootGameObjects();
            LogCensus(levelName, roots);
            if (SceneDumper.Enabled) SceneDumper.DumpScene(levelName, scene, roots);
            var pending = new List<PieceTemplate>();
            var ids = new HashSet<string>();

            // --- Tiles: top-level LevelTileObjects; nested (Border) tiles travel inside their parent's prototype ---
            var allTiles = roots.SelectMany(r => r.GetComponentsInChildren<LevelTileObject>(true)).ToList();
            int tileCount = 0, nestedTotal = 0;
            foreach (var tile in allTiles)
            {
                var parent = tile.transform.parent;
                if (parent != null && parent.GetComponentInParent<LevelTileObject>(true) != null) continue;
                string guid = (object)tile.id != null ? tile.id.ToString() : null;
                string key = string.IsNullOrEmpty(guid) ? TransformPath(tile.transform) : guid;
                var info = NewInfo(levelName, PieceKind.Tile, $"{levelName}/tile/{key}", tile.name, tile.transform);
                var proto = Clone(tile.gameObject, info, into.Root);
                FixTileMeshes(proto);
                AddDrivableColliders(proto, into.Root);
                info.Bounds = MeshBounds(proto);
                info.NestedTileCount = proto.GetComponentsInChildren<LevelTileObject>(true).Length - 1;
                nestedTotal += info.NestedTileCount;
                AssignUniqueId(info, proto, into, ids);
                pending.Add(new PieceTemplate { Info = info, Prototype = proto });
                tileCount++;
            }

            // --- Props: non-tile, non-batched MeshRenderers under environmentVisualRoot. Stock levels leave that
            // root empty: their scenery is LevelDefinition.environmentBiomes[].prefabToInstantiate, instantiated
            // there at runtime. Those prefab assets are shared by levels, so each distinct one is harvested once,
            // under the first level that references it. ---
            int propCount = 0, skippedBatched = 0, skippedOther = 0, skippedHuge = 0, capped = 0, newBiomes = 0;
            var def = roots.SelectMany(r => r.GetComponentsInChildren<LevelDefinition>(true)).FirstOrDefault();
            var envRoot = def != null ? def.environmentVisualRoot : null;
            var sources = new List<Transform>();
            var newBiomeIds = new List<int>();
            if (envRoot != null) sources.Add(envRoot);
            if (def != null && def.environmentBiomes != null)
                foreach (var biome in def.environmentBiomes)
                {
                    var prefab = biome != null ? biome.prefabToInstantiate : null;
                    if (prefab != null && !_seenBiomePrefabs.Contains(prefab.GetInstanceID()) && !newBiomeIds.Contains(prefab.GetInstanceID()))
                    { newBiomeIds.Add(prefab.GetInstanceID()); sources.Add(prefab.transform); newBiomes++; }
                }

            var candidates = new List<(string path, MeshRenderer mr)>();
            foreach (var source in sources)
                foreach (var mr in source.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (mr.transform.parent == null && mr.name == "CollisionMesh") { skippedOther++; continue; }
                    // Static-batched renderers point at the scene's combined mesh, which is not readable and
                    // dies with the scene; props have no nonBatchedMesh to fall back on.
                    if (mr.isPartOfStaticBatch) { skippedBatched++; continue; }
                    var mf = mr.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null || mr.GetComponentInParent<LevelTileObject>(true) != null || !IsPlainVisual(mr.gameObject))
                    { skippedOther++; continue; }
                    candidates.Add((TransformPath(mr.transform), mr));
                }
            foreach (var (path, mr) in candidates.OrderBy(c => c.path, StringComparer.Ordinal))
            {
                if (propCount >= MaxPropsPerLevel) { capped++; continue; }
                var info = NewInfo(levelName, PieceKind.Prop, $"{levelName}/prop/{path}", mr.name, mr.transform);
                var proto = Clone(mr.gameObject, info, into.Root);
                StripBatchedRenderers(proto);
                info.Bounds = MeshBounds(proto);
                var size = info.Bounds.size;
                if (size.x > MaxPropSize || size.y > MaxPropSize || size.z > MaxPropSize || size == Vector3.zero)
                {
                    DestroyImmediate(proto);
                    skippedHuge++;
                    continue;
                }
                AssignUniqueId(info, proto, into, ids);
                pending.Add(new PieceTemplate { Info = info, Prototype = proto });
                propCount++;
            }
            if (capped > 0)
                Plugin.Log.LogWarning($"Harvest: level '{levelName}' has more than {MaxPropsPerLevel} props; dropped {capped} (kept the first {MaxPropsPerLevel} in transform-path order)");

            foreach (var t in pending) into.Add(t);
            foreach (var id in newBiomeIds) _seenBiomePrefabs.Add(id);
            Plugin.Log.LogInfo($"Harvest: {levelName} ({scene.name}): tiles={tileCount} (+{nestedTotal} nested, {allTiles.Count} LevelTileObjects) props={propCount} " +
                               $"(env root {(envRoot ? envRoot.childCount + " children" : "missing")}, {newBiomes} new biome prefabs; skipped staticBatched={skippedBatched} huge/empty={skippedHuge} other={skippedOther})");
        }

        // After every source scene is unloaded, check that prototypes still own their meshes and materials.
        private static void LogIntegrity(PieceCatalog catalog)
        {
            int filters = 0, missingMesh = 0, renderers = 0, missingMat = 0;
            foreach (var mf in catalog.Root.GetComponentsInChildren<MeshFilter>(true)) { filters++; if (mf.sharedMesh == null) missingMesh++; }
            foreach (var mr in catalog.Root.GetComponentsInChildren<MeshRenderer>(true))
            {
                renderers++;
                if (mr.sharedMaterials.Length == 0 || mr.sharedMaterials.Any(m => m == null)) missingMat++;
            }
            var msg = $"Harvest integrity: {filters} mesh filters ({missingMesh} without mesh), {renderers} renderers ({missingMat} with missing materials)";
            if (missingMesh + missingMat > 0) Plugin.Log.LogWarning(msg); else Plugin.Log.LogInfo(msg);
        }

        private static void LogCensus(string levelName, GameObject[] roots)
        {
            var counts = CensusTypes.ToDictionary(n => n, n => 0);
            foreach (var root in roots)
                foreach (var c in root.GetComponentsInChildren<Component>(true))
                {
                    if (c == null) continue;
                    for (var t = c.GetType(); t != null && t != typeof(Component); t = t.BaseType)
                        if (counts.ContainsKey(t.Name)) { counts[t.Name]++; break; }
                }
            Plugin.Log.LogInfo($"Harvest census {levelName}: " + string.Join(" ", counts.Select(kv => $"{kv.Key}={kv.Value}")));
        }

        private static PieceInfo NewInfo(string level, PieceKind kind, string baseId, string displayName, Transform src) =>
            new PieceInfo
            {
                Id = baseId, DisplayName = displayName, SourceLevel = level, Kind = kind,
                NativeRotation = src.rotation, NativeScale = src.lossyScale,
            };

        // Ids must be unique: on a collision append #2, #3, ... in harvest order (deterministic).
        private static void AssignUniqueId(PieceInfo info, GameObject proto, PieceCatalog into, HashSet<string> levelIds)
        {
            string baseId = info.Id, id = baseId;
            for (int n = 2; levelIds.Contains(id) || into.Contains(id); n++) id = $"{baseId}#{n}";
            if (id != baseId) Plugin.Log.LogWarning($"Harvest: duplicate piece id '{baseId}', using '{id}'");
            levelIds.Add(id);
            info.Id = id;
            proto.name = id;
        }

        // Clone under the inactive catalog root (nothing wakes), pivot at origin, native rotation/scale.
        private static GameObject Clone(GameObject src, PieceInfo info, Transform root)
        {
            var proto = Instantiate(src, root, false);
            proto.SetActive(false);
            var t = proto.transform;
            t.localPosition = Vector3.zero;
            t.localRotation = info.NativeRotation;
            t.localScale = info.NativeScale;
            return proto;
        }

        // POC mesh rule: static batching replaced each tile's filter mesh with the scene's combined mesh.
        private static void FixTileMeshes(GameObject proto)
        {
            foreach (var t in proto.GetComponentsInChildren<LevelTileObject>(true))
            {
                var mf = t.GetComponent<MeshFilter>();
                if (mf != null && t.nonBatchedMesh != null) mf.sharedMesh = t.nonBatchedMesh;
            }
            StripBatchedRenderers(proto);
        }

        // A filter still pointing at a combined static-batch mesh would render the wrong geometry
        // (and nothing once the scene unloads); drop its renderer and filter.
        private static void StripBatchedRenderers(GameObject proto)
        {
            foreach (var mf in proto.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh != null && !mf.sharedMesh.name.StartsWith("Combined Mesh", StringComparison.Ordinal)) continue;
                Plugin.Log.LogDebug($"Harvest: dropped batched/empty renderer '{mf.name}' in '{proto.name}'");
                var mr = mf.GetComponent<MeshRenderer>();
                if (mr != null) DestroyImmediate(mr);
                DestroyImmediate(mf);
            }
        }

        // POC rule 2: the car only collides with layer 16. MeshCollider.sharedMesh is stripped, so copy the
        // tile GameObject and strip it to Transform + MeshCollider (+ SurfaceInfo, which the car's floor
        // raycast reads from the collider it hits). The original Default-layer collider stays.
        private void AddDrivableColliders(GameObject proto, Transform scratchParent)
        {
            foreach (var tile in proto.GetComponentsInChildren<LevelTileObject>(true).ToList())
            {
                if (tile.GetComponent<MeshCollider>() == null) continue;
                var copy = Instantiate(tile.gameObject, scratchParent, false);
                foreach (Transform child in copy.transform.Cast<Transform>().ToList()) DestroyImmediate(child.gameObject);
                // MonoBehaviours first, then renderers/filters, so no component is removed while another needs it.
                foreach (var comp in copy.GetComponents<Component>().OrderBy(c => c is MonoBehaviour ? 0 : c is Renderer ? 1 : 2))
                    if (!(comp is Transform) && !(comp is MeshCollider) && !(comp is SurfaceInfo)) DestroyImmediate(comp);
                copy.name = "RoadCombined_" + tile.name;
                copy.layer = RoadCombinedLayer;
                copy.transform.SetParent(tile.transform, false);
                copy.transform.localPosition = Vector3.zero;
                copy.transform.localRotation = Quaternion.identity;
                copy.transform.localScale = Vector3.one;
                copy.SetActive(true);
                _dupCount++;
                if (copy.GetComponent<SurfaceInfo>() != null) _dupWithSurface++;
                if (copy.GetComponent<MeshRenderer>() != null) _dupWithRenderer++;
            }
        }

        // Renderer.bounds is empty while inactive, so transform each mesh's local bounds.
        private static Bounds MeshBounds(GameObject proto)
        {
            bool any = false;
            var min = Vector3.positiveInfinity;
            var max = Vector3.negativeInfinity;
            foreach (var mf in proto.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                var mb = mf.sharedMesh.bounds;
                var m = mf.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    var c = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var w = m.MultiplyPoint3x4(c);
                    min = Vector3.Min(min, w);
                    max = Vector3.Max(max, w);
                }
                any = true;
            }
            if (!any) return new Bounds(Vector3.zero, Vector3.zero);
            var b = new Bounds();
            b.SetMinMax(min, max);
            return b;
        }

        private static bool IsPlainVisual(GameObject go)
        {
            foreach (var c in go.GetComponentsInChildren<Component>(true))
            {
                if (c == null) continue; // missing script
                var type = c.GetType();
                if (NonPropComponentNames.Contains(type.Name)) return false;
                foreach (var g in _guardTypes) if (g.IsAssignableFrom(type)) return false;
            }
            return true;
        }

        private static string TransformPath(Transform t)
        {
            var parts = new List<string>();
            for (; t != null; t = t.parent) parts.Add(t.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        private static void WriteDump(PieceCatalog catalog)
        {
            try
            {
                var dir = Path.Combine(Paths.ConfigPath, "MapEditor");
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, "catalog-dump.txt");
                var sb = new StringBuilder();
                foreach (var p in catalog.All)
                {
                    var s = p.Bounds.size;
                    sb.Append(p.Id).Append(" | ").Append(p.Kind).Append(" | ").Append(p.SourceLevel)
                      .Append(" | ").Append($"{s.x:F2} x {s.y:F2} x {s.z:F2}").Append('\n');
                }
                File.WriteAllText(path, sb.ToString());
                Plugin.Log.LogInfo($"Catalog dump written: {path} ({catalog.Count} lines)");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Catalog dump failed: {e.Message}");
            }
        }
    }
}
