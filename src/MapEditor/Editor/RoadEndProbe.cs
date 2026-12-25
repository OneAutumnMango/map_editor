using System;
using System.Collections.Generic;
using MapEditor.Catalog;
using MapEditor.Format.Editing;
using UnityEngine;
using UObject = UnityEngine.Object;

namespace MapEditor.Editor
{
    /// <summary>
    /// Road ends of a piece type at a scale (E8 feedback, slopes chain): <see cref="RoadEnds.Detect"/> run on the
    /// piece's own colliders. A probe copy of the prototype is made far below the level (all scripts disabled, as the
    /// ghost does), posed with the map rotation identity and the map scale, and its colliders are ray-cast straight down
    /// with <see cref="Collider.Raycast"/> (that piece's colliders only, any layer). The copy is deactivated and
    /// destroyed in the same frame, before any physics step. Results are cached per piece id and scale; a piece with no
    /// clear ends (or no colliders) gets an empty list, and the anchor snap falls back to the box fit for it.
    /// </summary>
    internal static class RoadEndProbe
    {
        private static readonly Vector3 ProbeOrigin = new Vector3(0f, -20000f, 0f);
        private static readonly Dictionary<(string, Vector3), List<RoadConnector>> Cache = new Dictionary<(string, Vector3), List<RoadConnector>>();
        private static readonly HashSet<string> Logged = new HashSet<string>();

        public static IReadOnlyList<RoadConnector> Get(IPieceCatalog cat, string pieceId, Vector3 scale)
        {
            if (cat == null || string.IsNullOrEmpty(pieceId)) return Array.Empty<RoadConnector>();
            var key = (pieceId, scale);
            if (Cache.TryGetValue(key, out var list)) return list;
            list = Detect(cat, pieceId, scale);
            if (Cache.Count > 2048) Cache.Clear();
            Cache[key] = list;
            return list;
        }

        private static List<RoadConnector> Detect(IPieceCatalog cat, string pieceId, Vector3 scale)
        {
            var empty = new List<RoadConnector>();
            if (!cat.TryGet(pieceId, out var t) || t?.Info == null || !t.Prototype) return empty;
            var box = CentrePivot.LocalBox(cat, pieceId, scale);
            if (!box.HasValue) return empty;
            GameObject go = null;
            try
            {
                go = UObject.Instantiate(t.Prototype); // inactive like the prototype
                go.name = "MapEditorRoadEndProbe";
                foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true)) mb.enabled = false;
                go.transform.SetPositionAndRotation(ProbeOrigin, t.Info.NativeRotation);
                go.transform.localScale = Vector3.Scale(scale, t.Info.NativeScale);
                go.SetActive(true); // posed before activation: the colliders register at this pose
                var cols = new List<Collider>();
                foreach (var c in go.GetComponentsInChildren<Collider>(true))
                    if (c && c.enabled && !c.isTrigger) cols.Add(c);
                if (cols.Count == 0) { LogOnce("nocol:" + pieceId, $"[Editor] road ends: '{pieceId}' has no colliders; anchor snap uses its box"); return empty; }

                (Vec3, Vec3)? CastDown(Vec3 o, float len)
                {
                    var ray = new Ray(ProbeOrigin + new Vector3(o.X, o.Y, o.Z), Vector3.down);
                    float best = float.MaxValue;
                    RaycastHit bestHit = default;
                    foreach (var c in cols)
                        if (c.Raycast(ray, out var h, len) && h.distance < best) { best = h.distance; bestHit = h; }
                    if (best == float.MaxValue) return null;
                    var p = bestHit.point - ProbeOrigin;
                    var n = bestHit.normal;
                    return (new Vec3(p.x, p.y, p.z), new Vec3(n.x, n.y, n.z));
                }

                var b = box.Value;
                var list = RoadEnds.Detect(new Vec3(b.min.x, b.min.y, b.min.z), new Vec3(b.max.x, b.max.y, b.max.z), CastDown);
                LogOnce("ends:" + pieceId + scale, $"[Editor] road ends: '{pieceId}' scale {scale}: {list.Count} end(s)" +
                    (list.Count > 0 ? " " + string.Join(", ", list.ConvertAll(c => $"[{c.Pos} out {c.Out}]")) : " (box snap)"));
                return list;
            }
            catch (Exception e)
            {
                LogOnce("fail:" + pieceId, $"[Editor] road ends: probing '{pieceId}' failed (logged once): {e.Message}");
                return empty;
            }
            finally
            {
                if (go) { go.SetActive(false); UObject.Destroy(go); }
            }
        }

        private static void LogOnce(string key, string msg)
        {
            if (Logged.Add(key)) Plugin.Log.LogInfo(msg);
        }
    }
}
