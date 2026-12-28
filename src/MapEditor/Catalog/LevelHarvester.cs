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
using MapEditor.Format.Catalog;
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
        private const int MaxPropsPerSource = 2000;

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
        // Per run: shape classification cache (mesh|scaleKey|nested layout, in memory only) and counters.
        private readonly Dictionary<string, ShapeResult> _shapeCache = new Dictionary<string, ShapeResult>(StringComparer.Ordinal);
        private readonly HashSet<string> _groupKeys = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _propSignatures = new HashSet<string>(StringComparer.Ordinal);
        private long _classifyTicks;
        private int _mixedSurfaceGroups, _aliasRefused, _nestedSurfaceMismatches;

        internal static void Init(Plugin plugin)
        {
            _dumpCatalog = plugin.Config.Bind("Debug", "DumpCatalog", false,
                "After the harvest, write BepInEx/config/MapEditor/catalog-dump.txt (one line per piece) and catalog-tree.txt (palette tree with counts, plus the legacy id alias table).");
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
            if (!PieceCatalog.Instance.IsReady)
            {
                _started = false;
                MapEditor.Editor.UI.Toast.Show("MapEditor didn't finish loading its pieces: stay on the main menu for a few seconds before playing", 8);
            }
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
            _shapeCache.Clear();
            _groupKeys.Clear();
            _propSignatures.Clear();
            _classifyTicks = 0;
            _mixedSurfaceGroups = _aliasRefused = _nestedSurfaceMismatches = 0;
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
                    foreach (var level in Menu.CustomLevels.Stock())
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
            int families = into.All.Select(p => p.Family).Distinct().Count();
            Plugin.Log.LogInfo($"Harvest shapes: {_shapeCache.Count} (mesh, scale, layout) profiles measured and classified in {TimeSpan.FromTicks(_classifyTicks).TotalMilliseconds:F0} ms; " +
                               $"{_mixedSurfaceGroups} tile groups mix surfaces (the piece keeps its representative's, old ids keep their own); " +
                               $"{into.Aliases.Count} legacy id aliases ({_aliasRefused} refused, {into.Aliases.Conflicts.Count} conflicts); " +
                               $"{_nestedSurfaceMismatches} old-id instances have the representative's Border names but other Border surfaces");
            Plugin.Log.LogInfo($"Harvested {into.Count} pieces ({_groupKeys.Count} groups, {families} families) from {levelCount} levels in {sw.Elapsed.TotalSeconds:F1}s");
            if (_dumpCatalog != null && _dumpCatalog.Value) WriteDump(into);
            try { Completed?.Invoke(); }
            catch (Exception e) { Plugin.Log.LogError($"Harvest Completed handler threw: {e}"); }
            StartCoroutine(AddObstacles(into)); // its own coroutine: adds at once when ObstacleManager is already there
        }

        private static IEnumerator AddObstacles(PieceCatalog into)
        {
            while (into.IsReady && !ObstacleCatalog.TryAdd(into)) yield return new WaitForSecondsRealtime(1f);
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

        private sealed class TileInstance
        {
            public LevelTileObject Tile;
            public string Mesh, ScaleKey, Usage, NestedSig, NestedSurfaces, SortKey, LegacyId, RotKey, Surface;
            public Quaternion Rotation;
            public Vector3 Scale;
        }

        private void HarvestScene(string levelName, UScene scene, PieceCatalog into)
        {
            var roots = scene.GetRootGameObjects();
            LogCensus(levelName, roots);
            if (SceneDumper.Enabled) SceneDumper.DumpScene(levelName, scene, roots);
            var pending = new List<PieceTemplate>();
            var aliases = new List<(string alias, string target, Quaternion rot, Vector3 scale, string surface)>();

            // --- Tiles: top-level LevelTileObjects (nested Border tiles travel inside their parent's prototype),
            // grouped by (mesh, scale, usage); one prototype per group, cloned from a representative instance. ---
            var allTiles = roots.SelectMany(r => r.GetComponentsInChildren<LevelTileObject>(true)).ToList();
            var instances = new List<TileInstance>();
            var legacySeen = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var tile in allTiles)
            {
                var parent = tile.transform.parent;
                if (parent != null && parent.GetComponentInParent<LevelTileObject>(true) != null) continue;
                string guid = (object)tile.id != null ? tile.id.ToString() : null;
                string key = string.IsNullOrEmpty(guid) ? TransformPath(tile.transform) : guid;
                // Pre-0.2 id, reproduced exactly (incl. the harvest-order #n suffix) so old maps keep resolving.
                string legacyBase = $"{levelName}/tile/{key}";
                legacySeen.TryGetValue(legacyBase, out int n);
                legacySeen[legacyBase] = ++n;
                var tr = tile.transform;
                var rot = tr.rotation;
                var e = rot.eulerAngles;
                var scale = tr.lossyScale;
                instances.Add(new TileInstance
                {
                    Tile = tile,
                    Mesh = PieceIds.Segment(tile.nonBatchedMesh != null ? tile.nonBatchedMesh.name : tile.name),
                    ScaleKey = PieceIds.ScaleKey(scale.x, scale.y, scale.z),
                    Usage = PieceUsage.FromUpY((rot * Vector3.forward).y),
                    NestedSig = string.Join(",", tile.GetComponentsInChildren<LevelTileObject>(true).Where(t => t != tile).Select(t => t.name)),
                    NestedSurfaces = string.Join(",", tile.GetComponentsInChildren<LevelTileObject>(true).Where(t => t != tile)
                        .Select(t => t.GetComponent<SurfaceInfo>()?.surface?.name ?? "")),
                    SortKey = key,
                    LegacyId = PieceIds.LegacyDuplicate(legacyBase, n),
                    RotKey = $"{Mathf.RoundToInt(e.x) % 360:D3},{Mathf.RoundToInt(e.z) % 360:D3}",
                    Surface = tile.GetComponent<SurfaceInfo>()?.surface?.name ?? "",
                    Rotation = rot,
                    Scale = scale,
                });
            }

            int tileCount = 0, nestedTotal = 0;
            foreach (var g in instances.GroupBy(t => (t.Mesh, t.ScaleKey, t.Usage)).OrderBy(g => g.Key.Mesh + "|" + g.Key.ScaleKey + "|" + g.Key.Usage, StringComparer.Ordinal))
            {
                _groupKeys.Add(g.Key.Mesh + "|" + g.Key.ScaleKey + "|" + g.Key.Usage);
                if (g.Select(t => t.Surface).Distinct().Count() > 1) _mixedSurfaceGroups++;
                string baseId = PieceIds.Tile(g.Key.Mesh, g.Key.ScaleKey, g.Key.Usage, levelName);
                // Same mesh name but a different nested-tile layout (some stock instances lack border pieces): split, most common layout first.
                var bySig = g.GroupBy(t => t.NestedSig).OrderByDescending(s => s.Count()).ThenBy(s => s.Key, StringComparer.Ordinal).ToList();
                if (bySig.Count > 1) Plugin.Log.LogInfo($"Harvest: {baseId} has {bySig.Count} nested-tile layouts (some instances lack border pieces); extra ones get ~2, ~3 ...");
                for (int si = 0; si < bySig.Count; si++)
                {
                    var members = bySig[si].ToList();
                    string id = si == 0 ? baseId : baseId + "~" + (si + 1);
                    // Representative: the most common yaw-free rotation, then the smallest tile guid (never harvest order).
                    var rep = members.GroupBy(t => t.RotKey)
                        .OrderByDescending(r => r.Count()).ThenBy(r => r.Key, StringComparer.Ordinal).First()
                        .OrderBy(t => t.SortKey, StringComparer.Ordinal).First();
                    var info = new PieceInfo
                    {
                        Id = id, DisplayName = rep.Tile.name, SourceLevel = levelName, Kind = PieceKind.Tile,
                        NativeRotation = CanonicalRotation(rep), NativeScale = rep.Scale,
                        Usage = g.Key.Usage, ScaleKey = g.Key.ScaleKey, Mesh = g.Key.Mesh, ShapeCode = PieceIds.ShapeCode(g.Key.Mesh),
                        InstanceCount = members.Count,
                    };
                    var shape = Classify(rep, g.Key.Mesh, g.Key.ScaleKey, bySig[si].Key);
                    info.Family = shape.Family;
                    info.ShapeLabel = shape.Label;
                    var proto = Clone(rep.Tile.gameObject, info, into.Root);
                    proto.name = id;
                    FixTileMeshes(proto);
                    AddDrivableColliders(proto, into.Root);
                    info.Bounds = MeshBounds(proto);
                    info.NestedTileCount = proto.GetComponentsInChildren<LevelTileObject>(true).Length - 1;
                    nestedTotal += info.NestedTileCount;
                    pending.Add(new PieceTemplate { Info = info, Prototype = proto });
                    // An old id whose instance had another surface than the representative keeps it (applied at build).
                    // Known gap (deferred): an old id gets the representative's nested Border tiles; count those whose
                    // Border names match but whose Border surfaces differ.
                    foreach (var m in members)
                        if (m != rep && m.NestedSurfaces != rep.NestedSurfaces) _nestedSurfaceMismatches++;
                    foreach (var m in members) aliases.Add((m.LegacyId, id, m.Rotation, m.Scale, m.Surface == rep.Surface ? null : m.Surface));
                    tileCount++;
                }
            }

            // --- Props. Stock levels leave environmentVisualRoot empty (any content there is scene-specific and keeps
            // the <level>/prop/<path> id). Their scenery is LevelDefinition.environmentBiomes[].prefabToInstantiate
            // (plus the rush-mode biome), shared by every level: each distinct prefab is harvested once, with ids
            // biome/<prefab>/<path> that do not depend on which level referenced it first. ---
            int propCount = 0, newBiomes = 0;
            var stats = new PropStats();
            var def = roots.SelectMany(r => r.GetComponentsInChildren<LevelDefinition>(true)).FirstOrDefault();
            var envRoot = def != null ? def.environmentVisualRoot : null;
            if (envRoot != null)
                propCount += HarvestProps(envRoot, levelName, null, false, into, pending, aliases, stats);
            var biomeList = new List<(GameObject prefab, bool rush)>();
            if (def != null && def.environmentBiomes != null)
                foreach (var biome in def.environmentBiomes)
                    if (biome != null && biome.prefabToInstantiate != null) biomeList.Add((biome.prefabToInstantiate, false));
            // Rush last, so its duplicate copies of the other biomes (OtherBiomes) can be skipped.
            if (def != null && def.rushModeEnvironmentBiome != null && def.rushModeEnvironmentBiome.prefabToInstantiate != null)
                biomeList.Add((def.rushModeEnvironmentBiome.prefabToInstantiate, true));
            var newBiomeIds = new List<int>();
            foreach (var (prefab, rush) in biomeList)
            {
                int iid = prefab.GetInstanceID();
                if (_seenBiomePrefabs.Contains(iid) || newBiomeIds.Contains(iid)) continue;
                newBiomeIds.Add(iid);
                newBiomes++;
                propCount += HarvestProps(prefab.transform, levelName, prefab.name, rush, into, pending, aliases, stats);
            }

            foreach (var t in pending) into.Add(t);
            foreach (var a in aliases)
                if (!into.AddAlias(a.alias, a.target, a.rot, a.scale, a.surface)) _aliasRefused++;
            foreach (var id in newBiomeIds) _seenBiomePrefabs.Add(id);
            Plugin.Log.LogInfo($"Harvest: {levelName} ({scene.name}): tile types={tileCount} from {instances.Count} tiles (+{nestedTotal} nested in prototypes, {allTiles.Count} LevelTileObjects) props={propCount} " +
                               $"(env root {(envRoot ? envRoot.childCount + " children" : "missing")}, {newBiomes} new biome prefabs; skipped staticBatched={stats.Batched} huge/empty={stats.Huge} duplicate={stats.Duplicate} other={stats.Other})");
        }

        // Road / upside-down pieces are built exactly upright / inverted with no yaw; others keep the representative's
        // rotation minus its world yaw (Unity Euler = Ry * Rx * Rz, so dropping y removes the yaw).
        private static Quaternion CanonicalRotation(TileInstance rep)
        {
            if (rep.Usage == PieceUsage.Road) return Quaternion.Euler(270f, 0f, 0f);
            if (rep.Usage == PieceUsage.UpsideDown) return Quaternion.Euler(90f, 0f, 0f);
            var e = rep.Rotation.eulerAngles;
            return Quaternion.Euler(e.x, 0f, e.z);
        }

        // Shape per (mesh, scale), measured once across all levels (in memory only).
        // The nested-layout signature is part of the key: the probe measures Border colliders too, so a layout
        // without borders must not reuse a result measured on one with borders (level order would decide).
        private ShapeResult Classify(TileInstance rep, string mesh, string scaleKey, string nestedSig)
        {
            string key = mesh + "|" + scaleKey + "|" + nestedSig;
            if (_shapeCache.TryGetValue(key, out var r)) return r;
            var sw = Stopwatch.StartNew();
            try { r = ShapeClassifier.Classify(ShapeProbe.Measure(rep.Tile, mesh, rep.Scale)); }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Harvest: shape probe of {key} failed ({e.Message}); filed under {PieceFamilies.Special}");
                r = new ShapeResult(PieceFamilies.Special, "Unclassified");
            }
            _classifyTicks += sw.Elapsed.Ticks;
            _shapeCache[key] = r;
            return r;
        }

        private sealed class PropStats { public int Batched, Huge, Other, Duplicate; }

        /// <summary>
        /// One piece per plain MeshRenderer under <paramref name="source"/>. <paramref name="prefabName"/> null =
        /// scene content (legacy-style id). Returns the number of pieces added to <paramref name="pending"/>.
        /// </summary>
        private int HarvestProps(Transform source, string levelName, string prefabName, bool rush, PieceCatalog into,
                                 List<PieceTemplate> pending, List<(string, string, Quaternion, Vector3, string)> aliases, PropStats stats)
        {
            var candidates = new List<(string oldPath, MeshRenderer mr)>();
            foreach (var mr in source.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (mr.transform.parent == null && mr.name == "CollisionMesh") { stats.Other++; continue; }
                // Static-batched renderers point at the scene's combined mesh, which is not readable and
                // dies with the scene; props have no nonBatchedMesh to fall back on.
                if (mr.isPartOfStaticBatch) { stats.Batched++; continue; }
                var mf = mr.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null || mr.GetComponentInParent<LevelTileObject>(true) != null || !IsPlainVisual(mr.gameObject))
                { stats.Other++; continue; }
                candidates.Add((TransformPath(mr.transform), mr));
            }
            string biomeName = prefabName == null ? levelName : BiomeName(prefabName);
            var legacySeen = new Dictionary<string, int>(StringComparer.Ordinal);
            int added = 0;
            // Stable sort by the old path reproduces the old #n de-duplication order.
            foreach (var (oldPath, mr) in candidates.OrderBy(c => c.oldPath, StringComparer.Ordinal))
            {
                if (added >= MaxPropsPerSource) { stats.Other++; continue; }
                var mf = mr.GetComponent<MeshFilter>();
                if (rush && _propSignatures.Contains(PropSignature(mr, mf))) { stats.Duplicate++; continue; }
                var segments = RelativeSegments(source, mr.transform);
                string id = prefabName == null ? $"{levelName}/prop/{oldPath}" : PieceIds.Biome(prefabName, string.Join("/", segments));
                if (into.Contains(id) || pending.Any(p => p.Info.Id == id)) { stats.Duplicate++; continue; }
                var s = mr.transform.lossyScale;
                var info = new PieceInfo
                {
                    Id = id, DisplayName = mr.name, SourceLevel = prefabName ?? levelName, Kind = PieceKind.Prop,
                    NativeRotation = mr.transform.rotation, NativeScale = s,
                    Family = PieceFamilies.Scenery, ShapeCode = biomeName, ShapeLabel = segments.Count > 0 ? segments[0] : mr.name,
                    ScaleKey = PieceIds.ScaleKey(s.x, s.y, s.z),
                };
                var proto = Clone(mr.gameObject, info, into.Root);
                proto.name = id;
                StripBatchedRenderers(proto);
                info.Bounds = MeshBounds(proto);
                var size = info.Bounds.size;
                if (size.x > MaxPropSize || size.y > MaxPropSize || size.z > MaxPropSize || size == Vector3.zero)
                {
                    DestroyImmediate(proto);
                    stats.Huge++;
                    continue;
                }
                if (!rush) _propSignatures.Add(PropSignature(mr, mf));
                if (prefabName != null && !rush)
                {
                    // Pre-0.2 id "<firstLevel>/prop/<path>[#n]"; resolved for any level prefix (shared prefab).
                    legacySeen.TryGetValue(oldPath, out int n);
                    legacySeen[oldPath] = ++n;
                    aliases.Add((PieceAliasTable<PieceCatalog.AliasPose>.SharedPropKey(PieceIds.LegacyDuplicate(oldPath, n)), id, info.NativeRotation, s, null));
                }
                pending.Add(new PieceTemplate { Info = info, Prototype = proto });
                added++;
            }
            return added;
        }

        private static string BiomeName(string prefabName)
        {
            const string suffix = "EnvironmentBiomeVisuals";
            return prefabName.EndsWith(suffix, StringComparison.Ordinal) && prefabName.Length > suffix.Length
                ? prefabName.Substring(0, prefabName.Length - suffix.Length) : prefabName;
        }

        // Same mesh, scale and place in prefab space = the same object (the rush biome's OtherBiomes copies use
        // other materials, so materials are left out).
        private static string PropSignature(MeshRenderer mr, MeshFilter mf)
        {
            var t = mr.transform;
            var p = t.position;
            return $"{mf.sharedMesh.name}|{PieceIds.ScaleKey(t.lossyScale.x, t.lossyScale.y, t.lossyScale.z)}|{p.x:F1},{p.y:F1},{p.z:F1}";
        }

        // Path below the source root; a name shared by several siblings gets ~<siblingIndex>.
        private static List<string> RelativeSegments(Transform root, Transform t)
        {
            var parts = new List<string>();
            for (; t != null && t != root; t = t.parent)
            {
                bool dup = false;
                var p = t.parent;
                if (p != null)
                    for (int i = 0; i < p.childCount && !dup; i++)
                    {
                        var sib = p.GetChild(i);
                        dup = sib != t && sib.name == t.name;
                    }
                parts.Add(PieceIds.PathSegment(t.name, t.GetSiblingIndex(), dup));
            }
            parts.Reverse();
            return parts;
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

        // POC rule 2: the car only collides physically with layer 16. MeshCollider.sharedMesh is stripped, so copy
        // the tile GameObject and strip it to Transform + MeshCollider (+ SurfaceInfo). The car's floor raycast uses
        // floorLayerMask {0,1,2,8,9}: the surface comes from the root tile's original Default-layer collider, which
        // stays; the layer-16 copy provides physical collision only (its SurfaceInfo is kept for consistency).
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
                sb.Append("# id | kind | source | family | code | label | usage | scale | instances | size | aliases\n");
                foreach (var p in catalog.All)
                {
                    var s = p.Bounds.size;
                    sb.Append(p.Id).Append(" | ").Append(p.Kind).Append(" | ").Append(p.SourceLevel)
                      .Append(" | ").Append(p.Family).Append(" | ").Append(p.ShapeCode).Append(" | ").Append(p.ShapeLabel)
                      .Append(" | ").Append(p.Usage ?? "-").Append(" | ").Append(p.ScaleKey).Append(" | ").Append(p.InstanceCount)
                      .Append(" | ").Append($"{s.x:F2} x {s.y:F2} x {s.z:F2}").Append(" | ").Append(p.Aliases.Count).Append('\n');
                }
                File.WriteAllText(path, sb.ToString());

                var treePath = Path.Combine(dir, "catalog-tree.txt");
                var tb = new StringBuilder();
                tb.Append("# Piece tree (count = pieces in the subtree). Path separator: '").Append(PieceTreeNode.PathSeparator).Append("'\n\n");
                tb.Append(PieceTreeBuilder.Render(catalog.Tree));
                tb.Append("\n# Alias table: old id -> canonical id | rot (map 'rot' that reproduces the old placement under the canonical id)\n");
                var byId = catalog.All.ToDictionary(p => p.Id);
                foreach (var kv in catalog.Aliases.Sorted())
                {
                    var pose = kv.Value.Payload;
                    string rot = "?";
                    if (byId.TryGetValue(kv.Value.Target, out var target))
                    {
                        var q = pose.Rotation * Quaternion.Inverse(target.NativeRotation);
                        rot = $"[{q.x:F6},{q.y:F6},{q.z:F6},{q.w:F6}]";
                    }
                    tb.Append(kv.Key).Append(" -> ").Append(kv.Value.Target).Append(" | ").Append(rot).Append('\n');
                }
                foreach (var c in catalog.Aliases.Conflicts) tb.Append("# CONFLICT ").Append(c).Append('\n');
                // Self-check: every alias must resolve through TryGet to a template with a prototype.
                int ok = 0, bad = 0;
                foreach (var kv in catalog.Aliases.Sorted())
                {
                    string probe = kv.Key.StartsWith("prop:", StringComparison.Ordinal) ? "AnyLevel/prop/" + kv.Key.Substring(5) : kv.Key;
                    if (catalog.TryGet(probe, out var t) && t.Prototype != null && t.Info.Id == kv.Value.Target) ok++;
                    else { bad++; tb.Append("# UNRESOLVED ").Append(probe).Append('\n'); }
                }
                tb.Append($"# alias self-check: {ok} resolved, {bad} failed\n");
                Plugin.Log.LogInfo($"Catalog alias self-check: {ok} resolved, {bad} failed");
                File.WriteAllText(treePath, tb.ToString());
                Plugin.Log.LogInfo($"Catalog dump written: {path} ({catalog.Count} lines) and {treePath} ({catalog.Aliases.Count} aliases)");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Catalog dump failed: {e.Message}");
            }
        }
    }
}
