using System;
using System.Collections.Generic;
using MapMaker.Building;
using MapMaker.Catalog;
using MapMaker.Format.Editing;
using UnityEngine;
using UObject = UnityEngine.Object;

namespace MapMaker.Editor
{
    /// <summary>
    /// Planar faces of a piece type at a scale, in the pose frame (E8 anchor snap, <see cref="FaceSnap"/>), from the
    /// best source available, logged once per piece as "mesh", "rays" or "box":
    /// mesh - every MeshFilter mesh is readable: read in place, taken into the pose frame
    /// (<c>NativeRotation * (scale ⊙ NativeScale ⊙ p)</c>), coplanar triangles merged (<see cref="FaceSnap.FromMesh"/>);
    /// rays - otherwise (stock meshes are not readable): a probe copy's own colliders are ray-cast in a grid from the six
    /// sides of its box and the hits clustered into planes (<see cref="FaceSnap.FromRays"/>);
    /// box - no colliders either: the mesh box's six faces. Cached per piece id and scale.
    /// </summary>
    internal static class FaceProbe
    {
        public const int MaxVertices = 60000;
        private static readonly Vector3 ProbeOrigin = new Vector3(0f, -20000f, 0f);
        private static readonly Dictionary<(string, Vector3), List<FacePatch>> Cache = new Dictionary<(string, Vector3), List<FacePatch>>();
        private static readonly HashSet<(string, Vector3)> Logged = new HashSet<(string, Vector3)>();
        private static IPieceCatalog _catalog;

        /// <summary>Forgets every piece's faces (the editor closed, or the catalog was rebuilt: prototypes change).</summary>
        public static void Clear()
        {
            Cache.Clear();
            Logged.Clear();
            _catalog = null;
        }

        public static IReadOnlyList<FacePatch> Get(IPieceCatalog cat, string pieceId, Vector3 scale)
        {
            if (cat == null || string.IsNullOrEmpty(pieceId)) return Array.Empty<FacePatch>();
            if (!ReferenceEquals(cat, _catalog)) { Clear(); _catalog = cat; }
            var key = (pieceId, scale);
            if (Cache.TryGetValue(key, out var list)) return list;
            try { list = Build(cat, pieceId, scale); }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"[Editor] faces: '{pieceId}' failed ({e.Message}); anchor snap uses its box");
                list = BoxFaces(cat, pieceId, scale);
            }
            int all = list.Count;
            list = FaceSnap.JointFaces(list);
            if (Plugin.DebugSnapLog != null && Plugin.DebugSnapLog.Value) Plugin.Log.LogInfo($"[Editor] faces: '{pieceId}' {list.Count} joint faces of {all}");
            if (Cache.Count > 2048) Cache.Clear();
            Cache[key] = list;
            if (Plugin.DebugSnapLog != null && Plugin.DebugSnapLog.Value) Dump(pieceId, scale, list);
            return list;
        }

        private static List<FacePatch> Build(IPieceCatalog cat, string pieceId, Vector3 scale)
        {
            if (!cat.TryGet(pieceId, out var t) || t?.Info == null || !t.Prototype)
            {
                LogOnce(pieceId, scale, $"[Editor] faces: '{pieceId}' at scale {scale}: 6 faces (box: no prototype)");
                return BoxFaces(cat, pieceId, scale);
            }
            var root = t.Prototype.transform;
            var toRoot = root.worldToLocalMatrix;
            var nr = t.Info.NativeRotation;
            var s = Vector3.Scale(scale, t.Info.NativeScale);
            var verts = new List<Vec3>();
            var tris = new List<int>();
            int meshes = 0, unreadable = 0;
            var buf = new List<Vector3>();
            var tbuf = new List<int>();

            void Add(Mesh m, Transform tr)
            {
                if (!m) return;
                if (!m.isReadable) { unreadable++; return; }
                if (verts.Count + m.vertexCount > MaxVertices) return;
                var mat = toRoot * tr.localToWorldMatrix;
                // A mirrored transform flips the winding; keep normals pointing out.
                bool flip = mat.determinant < 0f ^ (s.x * s.y * s.z < 0f);
                int b = verts.Count;
                m.GetVertices(buf);
                foreach (var v in buf)
                {
                    var p = nr * Vector3.Scale(s, mat.MultiplyPoint3x4(v));
                    verts.Add(new Vec3(p.x, p.y, p.z));
                }
                for (int sm = 0; sm < m.subMeshCount; sm++)
                {
                    if (m.GetTopology(sm) != MeshTopology.Triangles) continue;
                    m.GetTriangles(tbuf, sm);
                    for (int i = 0; i + 2 < tbuf.Count; i += 3)
                    {
                        tris.Add(b + tbuf[i]);
                        tris.Add(b + (flip ? tbuf[i + 2] : tbuf[i + 1]));
                        tris.Add(b + (flip ? tbuf[i + 1] : tbuf[i + 2]));
                    }
                }
                meshes++;
            }

            foreach (var mf in t.Prototype.GetComponentsInChildren<MeshFilter>(true))
                if (mf.name != AssetMeshes.ColliderName) Add(mf.sharedMesh, mf.transform); // an asset's collider repeats its part
            if (unreadable > 0 || meshes == 0 || tris.Count == 0)
                return RayFaces(cat, pieceId, scale, t, $"{unreadable} unreadable mesh(es)");
            var faces = FaceSnap.FromMesh(verts, tris);
            if (faces.Count == 0) return RayFaces(cat, pieceId, scale, t, "no planar mesh faces");
            LogOnce(pieceId, scale, $"[Editor] faces: '{pieceId}' at scale {scale}: {faces.Count} planar faces (mesh: {meshes} mesh(es), {verts.Count} vertices)");
            return faces;
        }

        // Faces from the piece's own colliders: a probe copy far below the level (scripts disabled, posed with the map
        // rotation identity and the map scale before activation), ray-cast with Collider.Raycast (its colliders only),
        // deactivated and destroyed in the same frame.
        private static List<FacePatch> RayFaces(IPieceCatalog cat, string pieceId, Vector3 scale, PieceTemplate t, string why)
        {
            var box = CentrePivot.LocalBox(cat, pieceId, scale);
            if (!box.HasValue) return new List<FacePatch>();
            GameObject go = null;
            try
            {
                go = UObject.Instantiate(t.Prototype); // inactive like the prototype
                go.name = "MapMakerFaceProbe";
                foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true)) mb.enabled = false;
                go.transform.SetPositionAndRotation(ProbeOrigin, t.Info.NativeRotation);
                go.transform.localScale = Vector3.Scale(scale, t.Info.NativeScale);
                go.SetActive(true); // posed before activation: the colliders register at this pose
                var cols = new List<Collider>();
                foreach (var c in go.GetComponentsInChildren<Collider>(true))
                    if (c && c.enabled && !c.isTrigger) cols.Add(c);
                if (cols.Count == 0)
                {
                    LogOnce(pieceId, scale, $"[Editor] faces: '{pieceId}' at scale {scale}: {6} faces (box: {why}, no colliders)");
                    return BoxFaces(cat, pieceId, scale);
                }
                int rays = 0;
                (Vec3, Vec3)? Cast(Vec3 o, Vec3 d, float len)
                {
                    rays++;
                    var ray = new Ray(ProbeOrigin + new Vector3(o.X, o.Y, o.Z), new Vector3(d.X, d.Y, d.Z));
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
                var faces = FaceSnap.FromRays(new Vec3(b.min.x, b.min.y, b.min.z), new Vec3(b.max.x, b.max.y, b.max.z), Cast);
                if (faces.Count == 0)
                {
                    LogOnce(pieceId, scale, $"[Editor] faces: '{pieceId}' at scale {scale}: 6 faces (box: {why}, rays found no faces in {rays} casts)");
                    return BoxFaces(cat, pieceId, scale);
                }
                LogOnce(pieceId, scale, $"[Editor] faces: '{pieceId}' at scale {scale}: {faces.Count} planar faces (rays: {why}, {cols.Count} collider(s), {rays} casts)");
                return faces;
            }
            finally
            {
                if (go) { go.SetActive(false); UObject.Destroy(go); }
            }
        }

        private static List<FacePatch> BoxFaces(IPieceCatalog cat, string pieceId, Vector3 scale)
        {
            var b = CentrePivot.LocalBox(cat, pieceId, scale);
            if (!b.HasValue) return new List<FacePatch>();
            return FaceSnap.FromBox(new Vec3(b.Value.min.x, b.Value.min.y, b.Value.min.z), new Vec3(b.Value.max.x, b.Value.max.y, b.Value.max.z));
        }

        // One line per face, once per piece and scale, in the pose frame ([Editor] DebugSnapLog only).
        private static void Dump(string pieceId, Vector3 scale, List<FacePatch> faces)
        {
            var sb = new System.Text.StringBuilder($"[Editor] faces of '{pieceId}' at scale {scale} (pose frame):");
            for (int i = 0; i < faces.Count; i++)
            {
                var f = faces[i];
                sb.Append($"\n    {i}: centre ({f.Centre.X:0.00}, {f.Centre.Y:0.00}, {f.Centre.Z:0.00}) normal ({f.Normal.X:0.00}, {f.Normal.Y:0.00}, {f.Normal.Z:0.00}) " +
                          $"half {f.HalfLength:0.00} x {f.HalfWidth:0.00} along ({f.Axis.X:0.00}, {f.Axis.Y:0.00}, {f.Axis.Z:0.00}) area {f.Area:0.00}");
            }
            Plugin.Log.LogInfo(sb.ToString());
        }

        private static void LogOnce(string pieceId, Vector3 scale, string msg)
        {
            if (Logged.Add((pieceId, scale))) Plugin.Log.LogInfo(msg);
        }
    }
}
