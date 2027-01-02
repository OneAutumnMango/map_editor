using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Logging;
using Game.Levels;
using HarmonyLib;
using MapMaker.Catalog;
using MapMaker.Format;
using UnityEngine;
using Utils;
using World;
using UObject = UnityEngine.Object;
using USceneManager = UnityEngine.SceneManagement.SceneManager;

namespace MapMaker.Building
{
    /// <summary>Builds a <see cref="MapDocument"/> on top of the loaded host level.</summary>
    public static class MapBuilder
    {
        /// <summary>
        /// Nested tile ids: the root LevelTileObject of piece i gets <c>TileIdHasher.For(id, version, i)</c> with
        /// i in [0, MaxPieces). Nested tile k (1-based, GetComponentsInChildren order, root excluded) gets index
        /// <c>MaxPieces + i * NestedStride + (k - 1)</c>, which is always &gt;= MaxPieces, so it can never equal a
        /// root index, and distinct (i, k) pairs never collide while k &lt;= NestedStride. Max index
        /// 20000 + 19999 * 1000 + 999 = 20,019,999 fits in an int.
        /// </summary>
        public const int NestedStride = 1000;

        /// <summary>Spawn lines are logged at Info for this many pieces, then at Debug.</summary>
        private const int InfoSpawnLogs = 20;

        private static readonly MethodInfo TileStart = AccessTools.Method(typeof(LevelTileObject), "Start");
        private static readonly FieldInfo TileLookUp = AccessTools.Field(typeof(LevelDefinition), "_tileLookUp");

        /// <summary>Root GameObject (in the level scene) of the last successful build; null otherwise.</summary>
        public static GameObject LastRoot { get; private set; }

        /// <summary>Adapter of the last successful build, so a caller can <see cref="HostLevelAdapter.Restore"/> it.</summary>
        public static HostLevelAdapter LastAdapter { get; private set; }

        /// <summary>
        /// Undoes the last successful build: restores the host level and destroys the map root. No-op when there
        /// is none. Call before <c>LevelDefinition.Init()</c> (or rebuild) when the map for this level changes.
        /// </summary>
        public static void UndoLast()
        {
            ObstacleSpawner.DespawnAll();
            var adapter = LastAdapter;
            var root = LastRoot;
            LastAdapter = null;
            LastRoot = null;
            try { adapter?.Restore(); }
            catch (Exception e) { Plugin.Log.LogError($"Restoring host level failed: {e}"); }
            if (root) { root.SetActive(false); UObject.Destroy(root); }
            SurfaceRegistry.Clear();
        }

        /// <summary>
        /// Drops the references to the last build without restoring anything. For when its level instance is gone
        /// (the scene unloaded together with the map root and the adapter's host objects).
        /// </summary>
        public static void Forget()
        {
            LastAdapter = null;
            LastRoot = null;
            SurfaceRegistry.Clear();
        }

        /// <summary>Builds on an already initialised level: also rebuilds the tile id lookup and calls RefreshScene.</summary>
        public static BuildReport Build(MapDocument doc, LevelDefinition def, IPieceCatalog catalog) =>
            Build(doc, def, catalog, beforeInit: false);

        /// <summary>
        /// <paramref name="beforeInit"/> = true when <c>LevelDefinition.Init()</c> runs right after (the InitLevel
        /// prefix): Init then builds the tile lookup and refreshes the scene itself, from exactly our tiles.
        /// <paramref name="allowIncomplete"/> (editor builds) lets the start and finish markers be missing, see
        /// <see cref="HostLevelAdapter.ApplyMarkers"/>.
        /// </summary>
        public static BuildReport Build(MapDocument doc, LevelDefinition def, IPieceCatalog catalog, bool beforeInit,
                                        bool allowIncomplete = false)
        {
            var report = new BuildReport();
            ObstacleSpawner.DespawnAll();
            LastRoot = null;
            LastAdapter = null;
            if (doc == null || def == null || catalog == null)
            {
                report.Warnings.Add("Build called with a null document, level definition or catalog.");
                Plugin.Log.LogError(report.Warnings[0]);
                return report;
            }

            var adapter = new HostLevelAdapter(def);
            GameObject root = null;
            try
            {
                if (doc.Pieces.Count > MapSerializer.MaxPieces)
                    throw new InvalidOperationException($"Map has {doc.Pieces.Count} pieces; the limit is {MapSerializer.MaxPieces}.");

                CheckGameBuild(doc, report);
                SurfaceRegistry.Sync(doc.Surfaces);

                adapter.Capture();
                adapter.HideHostTiles();

                root = new GameObject("MapMakerMap_" + doc.Id);
                USceneManager.MoveGameObjectToScene(root, def.gameObject.scene); // unloads with the level
                float? lowest = null;

                for (int i = 0; i < doc.Pieces.Count; i++)
                {
                    var piece = doc.Pieces[i];
                    if (!catalog.TryGet(piece.Piece, out var template) || template?.Prototype == null)
                    {
                        report.MissingPieces.Add(piece.Piece);
                        Plugin.Log.LogWarning($"Missing piece [{i}] '{piece.Piece}': not in the catalog, skipped");
                        continue;
                    }
                    var info = template.Info;
                    var go = UObject.Instantiate(template.Prototype, root.transform, false); // inactive like the prototype
                    go.name = $"{i}:{info.Id}";
                    var t = go.transform;
                    t.localPosition = HostLevelAdapter.ToVec(piece.Pos);
                    t.localRotation = HostLevelAdapter.ToQuat(piece.Rot) * info.NativeRotation;
                    t.localScale = Vector3.Scale(HostLevelAdapter.ToVec(piece.Scale), info.NativeScale);

                    var tiles = go.GetComponentsInChildren<LevelTileObject>(true);
                    var rootTile = go.GetComponent<LevelTileObject>();
                    int k = 0;
                    foreach (var tile in tiles)
                    {
                        int index;
                        if (tile == rootTile) index = i;
                        else
                        {
                            k++;
                            if (k > NestedStride) throw new InvalidOperationException($"Piece '{info.Id}' has more than {NestedStride} nested tiles.");
                            index = MapSerializer.MaxPieces + i * NestedStride + (k - 1);
                        }
                        tile.id = new SerializableGuid(TileIdHasher.For(doc.Id, doc.Version ?? "", index));
                        def.AddTile(tile);
                    }

                    go.SetActive(true);
                    AssetStyle.Apply(go, piece);
                    // LevelTileObject.Start assigns SurfaceInfo/Renderers; Unity runs it next frame, but
                    // Init/RefreshScene (CountTilesSurfaces) read tile.SurfaceInfo now. Start is idempotent.
                    foreach (var tile in tiles) TileStart.Invoke(tile, null);
                    // Defensive: Start leaves SurfaceInfo null when the tile has no SurfaceInfo component, and
                    // LevelDefinition.CountTilesSurfaces would then NRE inside Init, after the prefix reported
                    // success. Throwing here (rather than skipping the tile) fails the whole build, so the existing
                    // failure path restores the stock level and the problem is loud, not a half-built map.
                    foreach (var tile in tiles)
                        if (tile.SurfaceInfo == null)
                            throw new InvalidOperationException($"Piece [{i}] '{info.Id}': tile '{tile.name}' has no SurfaceInfo after Start.");

                    string surface = !string.IsNullOrEmpty(piece.Surface) ? piece.Surface : info.DefaultSurface;
                    // An obstacle proxy has no tile: ObstacleSpawner applies its surface to the real obstacle.
                    if (!string.IsNullOrEmpty(surface) && !ObstacleCatalog.TryGetDescription(info.Id, out _))
                        ApplySurface(rootTile, surface, !string.IsNullOrEmpty(piece.Surface), i, report);
                    if (!string.IsNullOrEmpty(piece.EdgeSurface) && !ObstacleCatalog.TryGetDescription(info.Id, out _))
                        ApplyEdgeSurface(rootTile, piece.EdgeSurface, i, report); // after the road's, which may cover them

                    var b = WorldBounds(go);
                    if (b.HasValue) lowest = lowest.HasValue ? Mathf.Min(lowest.Value, b.Value.min.y) : b.Value.min.y;
                    report.Spawned++;
                    var spawnLog = report.Spawned <= InfoSpawnLogs ? LogLevel.Info : LogLevel.Debug;
                    Plugin.Log.Log(spawnLog, $"Spawned [{i}] {info.Id} pos={HostLevelAdapter.V(t.position)} rot={HostLevelAdapter.V(t.rotation.eulerAngles)} " +
                                       $"tiles={tiles.Length} (nested {tiles.Length - (rootTile ? 1 : 0)}) " +
                                       $"bounds={(b.HasValue ? HostLevelAdapter.V(b.Value.min) + ".." + HostLevelAdapter.V(b.Value.max) : "none")}" +
                                       (string.IsNullOrEmpty(surface) ? "" : $" surface={surface}"));
                }

                if (report.Spawned == 0 && doc.Pieces.Count > 0)
                    throw new InvalidOperationException($"None of the {doc.Pieces.Count} pieces could be spawned.");

                // Flat items lie on the road, so all of it has to be there first.
                foreach (Transform child in root.transform) Drape.Apply(child.gameObject);

                Plugin.Log.LogInfo($"Spawned {report.Spawned} of {doc.Pieces.Count} pieces ({report.MissingPieces.Count} missing)" +
                                   (report.Spawned > InfoSpawnLogs ? $"; only the first {InfoSpawnLogs} per-piece lines are at Info, the rest at Debug" : ""));

                adapter.LowestPieceY = lowest;
                adapter.ApplyMarkers(doc.Markers, doc.DeathDepth, allowIncomplete);

                if (!beforeInit)
                {
                    // Init() is past: rebuild its id lookup (network surface swaps use it), then refresh.
                    var lookup = new Dictionary<string, LevelTileObject>();
                    foreach (var tile in def.tiles) lookup.Add(tile.id.ToString(), tile);
                    TileLookUp.SetValue(def, lookup);
                    def.RefreshScene();
                }

                report.Warnings.AddRange(adapter.Warnings);
                report.Succeeded = true;
                LastRoot = root;
                LastAdapter = adapter;
                Plugin.Log.LogInfo($"Map tiles registered: {def.tiles.Count} LevelTileObjects from {report.Spawned} pieces");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Build of '{doc.Id}' failed, restoring host level: {e}");
                report.Warnings.AddRange(adapter.Warnings);
                report.Warnings.Add("Build failed: " + e.Message);
                report.Succeeded = false;
                if (root != null) { root.SetActive(false); UObject.Destroy(root); }
                SurfaceRegistry.Clear();
                try
                {
                    adapter.Restore();
                    if (!beforeInit) def.Init();
                }
                catch (Exception e2) { Plugin.Log.LogError($"Restoring host level failed: {e2}"); }
            }
            return report;
        }

        /// <summary>
        /// Warns (never fails) when the map was made for another game build. The spec's running build is the
        /// <c>Application.buildGUID</c> (the same 32-hex form as the <c>gameBuild</c> field).
        /// </summary>
        private static void CheckGameBuild(MapDocument doc, BuildReport report)
        {
            if (string.IsNullOrEmpty(doc.GameBuild)) return;
            string running = Application.buildGUID;
            if (string.Equals(doc.GameBuild, running, StringComparison.OrdinalIgnoreCase)) return;
            string w = $"Map '{doc.Id}' was made for game build {doc.GameBuild}, running {running}";
            report.Warnings.Add(w);
            Plugin.Log.LogWarning(w);
        }

        // Same steps as LevelManager.SwapSurfaceLocal (private), applied to the piece's root tile.
        private static void ApplySurface(LevelTileObject tile, string surfaceName, bool borders, int index, BuildReport report)
        {
            var surface = FindSurface(surfaceName);
            if (tile == null || surface == null || surface.effects?.material == null)
            {
                string w = $"Piece [{index}]: surface '{surfaceName}' " + (tile == null ? "ignored (piece has no tile)" : "not found; keeping the piece's own");
                report.Warnings.Add(w);
                Plugin.Log.LogWarning(w);
                return;
            }
            var material = UObject.Instantiate(surface.effects.material);
            // A surface the map chose covers the piece's borders too; a piece's own default leaves them as they are.
            if (borders)
                foreach (var border in tile.GetComponentsInChildren<LevelTileObject>(true))
                    if (border != tile) Paint(border, surface, material);
            foreach (var info in tile.GetComponents<SurfaceInfo>())
            {
                info.surface = surface;
                foreach (var mr in info.GetComponents<MeshRenderer>())
                {
                    var mats = mr.materials;
                    for (int m = 0; m < mats.Length; m++)
                        if (mats[m] != null && SurfaceManager.IsSwappableMaterial(mats[m])) mats[m] = material;
                    mr.materials = mats;
                }
            }
            SetRoadCombinedSurface(tile, surface);
            tile.FreeMaterialInstances();
            tile.AddToMaterialInstances(material);
        }

        private static void ApplyEdgeSurface(LevelTileObject tile, string surfaceName, int index, BuildReport report)
        {
            var surface = FindSurface(surfaceName);
            if (tile == null || surface == null || surface.effects?.material == null)
            {
                string w = $"Piece [{index}]: edge surface '{surfaceName}' " + (tile == null ? "ignored (piece has no tile)" : "not found; keeping the edges as they are");
                report.Warnings.Add(w);
                Plugin.Log.LogWarning(w);
                return;
            }
            var material = UObject.Instantiate(surface.effects.material);
            foreach (var border in tile.GetComponentsInChildren<LevelTileObject>(true))
                if (border != tile) Paint(border, surface, material);
            tile.AddToMaterialInstances(material);
        }

        private static void Paint(LevelTileObject tile, Surface surface, Material material)
        {
            foreach (var info in tile.GetComponents<SurfaceInfo>())
            {
                info.surface = surface;
                foreach (var mr in info.GetComponents<MeshRenderer>())
                {
                    var mats = mr.sharedMaterials;
                    for (int m = 0; m < mats.Length; m++)
                        if (mats[m] != null && SurfaceManager.IsSwappableMaterial(mats[m])) mats[m] = material;
                    mr.sharedMaterials = mats;
                }
            }
            SetRoadCombinedSurface(tile, surface);
        }

        // Keep the root tile's own layer-16 copy (RoadCombined_<tile>, a direct child) consistent. The car reads the
        // surface from the tile's Default-layer collider, not from this copy; nested Border tiles have their own, see Paint.
        internal static void SetRoadCombinedSurface(LevelTileObject tile, Surface surface)
        {
            foreach (Transform child in tile.transform)
                if (child.name.StartsWith("RoadCombined_", StringComparison.Ordinal))
                    foreach (var copyInfo in child.GetComponents<SurfaceInfo>()) copyInfo.surface = surface;
        }

        internal static Surface FindSurface(string name) =>
            FindSurface(name, SurfaceManager.instance != null ? SurfaceManager.instance.surfaces : null);

        /// <summary>The surface called <paramref name="name"/>, else the one called that plus "Surface", else null.</summary>
        internal static Surface FindSurface(string name, IReadOnlyList<Surface> surfaces)
        {
            if (surfaces == null) return null;
            // Exact names first: a map may have both a "Road" and a "RoadSurface" preset.
            foreach (string wanted in new[] { name, name + "Surface" })
                foreach (var s in surfaces)
                    if (s && string.Equals(s.name, wanted, StringComparison.OrdinalIgnoreCase)) return s;
            return null;
        }

        internal static Bounds? WorldBounds(GameObject go)
        {
            Bounds? b = null;
            foreach (var r in go.GetComponentsInChildren<Renderer>())
            {
                if (!(r is MeshRenderer || r is SkinnedMeshRenderer)) continue; // particle and trail bounds are not the piece's
                if (b.HasValue) { var x = b.Value; x.Encapsulate(r.bounds); b = x; }
                else b = r.bounds;
            }
            return b;
        }
    }
}
