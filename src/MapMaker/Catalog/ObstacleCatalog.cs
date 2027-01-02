using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MapMaker.Editor;
using MapMaker.Format.Catalog;
using Obstacles;
using Obstacles.ObstacleGameModifiers;
using UnityEngine;
using UObject = UnityEngine.Object;

namespace MapMaker.Catalog
{
    /// <summary>
    /// The game's obstacles (checkpoints and traps) as catalog pieces <c>obstacle/&lt;description asset&gt;</c>. Each
    /// template is a proxy: the prefab's transforms, meshes and colliders only, with the prefab root's rotation and
    /// scale as the native ones (as <see cref="ObstacleDescription.Spawn(Player.PlayerData, Vector3, Quaternion, Vector3, bool, int)"/>
    /// takes them: it wants the world rotation and the map scale).
    /// </summary>
    public static class ObstacleCatalog
    {
        private static readonly Dictionary<string, ObstacleDescription> ById = new Dictionary<string, ObstacleDescription>();

        /// <summary>The description behind an <c>obstacle/</c> piece id in the catalog.</summary>
        public static bool TryGetDescription(string pieceId, out ObstacleDescription d)
        {
            d = null;
            return pieceId != null && ById.TryGetValue(pieceId, out d);
        }

        internal static void Clear() => ById.Clear();

        /// <summary>
        /// Adds every allowed obstacle to <paramref name="into"/> and rebuilds its tree. False while
        /// <see cref="ObstacleManager.instance"/> does not exist yet (call again later).
        /// </summary>
        internal static bool TryAdd(PieceCatalog into)
        {
            var manager = ObstacleManager.instance;
            if (!manager) return false;
            var names = new List<string>();
            var all = (manager.allowedObstacleDescriptions ?? Array.Empty<ObstacleDescription>())
                .Concat(manager.hiddenObstacleDescriptions ?? Array.Empty<ObstacleDescription>());
            foreach (var d in all.Distinct())
            {
                if (!d || !d.prefab || !Allowed(d.prefab)) continue;
                string id = ObstacleIds.For(d.name);
                if (into.Contains(id))
                {
                    Plugin.Log.LogWarning($"Obstacles: two descriptions named '{d.name}', the second is skipped");
                    continue;
                }
                try
                {
                    into.Add(Proxy(d, id, into.Root));
                    ById[id] = d;
                    names.Add(d.name);
                    if (d.prefab is ObstacleCheckpoint && !ObstacleIds.IsCheckpoint(id))
                        Plugin.Log.LogError($"Obstacles: the checkpoint asset '{d.name}' is not recognised by its id '{id}'; laps and checkpoint rules will not see it");
                }
                catch (Exception e) { Plugin.Log.LogError($"Obstacles: '{d.name}' failed and was skipped: {e}"); }
            }
            AssetCatalog.Add(into);
            into.MarkReady();
            Plugin.Log.LogInfo($"Obstacles: {names.Count} pieces added: {string.Join(", ", names)}");
            return true;
        }

        // These delete themselves, randomise, or change rules.
        private static bool Allowed(Obstacle prefab) =>
            !(prefab is ObstacleSurfaceSwap || prefab is ObstacleDelete || prefab is ObstacleScatter ||
              prefab is ObstacleControlledScatter || prefab is ObstacleGameModifier);

        // Instantiated under the inactive catalog root, so no Awake or OnEnable of the prefab ever runs.
        private static PieceTemplate Proxy(ObstacleDescription d, string id, Transform holder)
        {
            var go = UObject.Instantiate(d.prefab.gameObject, holder, false);
            try
            {
                go.name = id;
                RemoveAnchorHelpers(go);
                HideLowerLods(go);
                Strip(go);
                go.SetActive(false);
                var t = go.transform;
                t.localPosition = Vector3.zero;

                var info = new PieceInfo
                {
                    Id = id,
                    DisplayName = DisplayName(d),
                    Kind = PieceKind.Prop,
                    NativeRotation = t.localRotation,
                    NativeScale = t.localScale,
                    Family = PieceFamilies.Traps,
                    ShapeCode = d.type.ToString(),
                    ShapeLabel = d.type.ToString(),
                    ScaleKey = "",
                };
                var local = CentrePivot.ObjectLocalBounds(go);
                var bounds = new Bounds();
                for (int i = 0; i < 8; i++)
                {
                    var corner = local.center + Vector3.Scale(local.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = info.NativeRotation * Vector3.Scale(info.NativeScale, corner);
                    if (i == 0) bounds = new Bounds(p, Vector3.zero);
                    else bounds.Encapsulate(p);
                }
                info.Bounds = bounds;
                return new PieceTemplate { Info = info, Prototype = go };
            }
            catch
            {
                UObject.DestroyImmediate(go);
                throw;
            }
        }

        private static string DisplayName(ObstacleDescription d)
        {
            try
            {
                var s = d.displayName?.GetLocalizedString();
                if (!string.IsNullOrEmpty(s)) return s;
            }
            catch (Exception e) { Plugin.Log.LogDebug($"Obstacles: no localised name for '{d.name}': {e.Message}"); }
            return d.name;
        }

        // The game destroys the anchor markers' parent when it initialises an obstacle (Obstacle.ObstacleAnchors.Init).
        private static void RemoveAnchorHelpers(GameObject go)
        {
            var anchors = go.TryGetComponent<Obstacle>(out var o) ? o.anchors?.anchorsTransforms : null;
            if (anchors == null || anchors.Length == 0 || !anchors[0]) return;
            var helper = anchors[0].parent;
            if (helper && helper != go.transform && helper.IsChildOf(go.transform)) UObject.DestroyImmediate(helper.gameObject);
        }

        // Without its LODGroup (removed below) every level of detail would draw at once.
        private static void HideLowerLods(GameObject go)
        {
            foreach (var group in go.GetComponentsInChildren<LODGroup>(true))
            {
                var lods = group.GetLODs();
                if (lods.Length < 2) continue;
                var keep = new HashSet<Renderer>(lods[0].renderers);
                for (int i = 1; i < lods.Length; i++)
                    foreach (var r in lods[i].renderers)
                        if (r && !keep.Contains(r)) r.enabled = false;
            }
        }

        // Everything but transforms, meshes and colliders. A component another one requires (RequireComponent) can
        // only go after that one, so passes repeat until nothing more goes.
        private static void Strip(GameObject go)
        {
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
            {
                bool removed = true;
                while (removed)
                {
                    removed = false;
                    var extra = t.GetComponents<Component>()
                        .Where(c => c && !(c is Transform || c is MeshFilter || c is MeshRenderer || c is SkinnedMeshRenderer || c is Collider))
                        .ToList();
                    foreach (var c in extra)
                    {
                        if (!c || extra.Any(o => o && o != c && Requires(o.GetType(), c.GetType()))) continue;
                        UObject.DestroyImmediate(c);
                        if (!c) removed = true; // Unity refuses (and logs) some removals: don't retry forever
                    }
                }
            }
            // A script left behind would run on the proxy (register checkpoints, move, make sound).
            var left = go.GetComponentsInChildren<MonoBehaviour>(true).Where(m => m).Select(m => m.GetType().Name).Distinct().ToList();
            if (left.Count > 0) throw new InvalidOperationException("scripts could not be stripped: " + string.Join(", ", left));
        }

        private static bool Requires(Type by, Type component) =>
            by.GetCustomAttributes<RequireComponent>(true).Any(a =>
                new[] { a.m_Type0, a.m_Type1, a.m_Type2 }.Any(r => r != null && r.IsAssignableFrom(component)));
    }
}
