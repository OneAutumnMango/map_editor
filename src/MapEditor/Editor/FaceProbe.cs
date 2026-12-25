using System;
using System.Collections.Generic;
using MapEditor.Catalog;
using MapEditor.Format.Editing;
using UnityEngine;

namespace MapEditor.Editor
{
    /// <summary>
    /// Planar faces of a piece type at a scale, in the pose frame (E8 anchor snap, <see cref="FaceSnap"/>). The
    /// prototype's meshes are read in place (no copy): each readable <see cref="MeshFilter"/> mesh is taken into the root's local space and then into the pose frame
    /// (<c>NativeRotation * (scale ⊙ NativeScale ⊙ p)</c>), and <see cref="FaceSnap.FromMesh"/> merges coplanar
    /// triangles. A piece with no readable mesh (or more than <see cref="MaxVertices"/> vertices) gets its mesh box's
    /// six faces instead. Cached per piece id and scale.
    /// </summary>
    internal static class FaceProbe
    {
        public const int MaxVertices = 60000;
        private static readonly Dictionary<(string, Vector3), List<FacePatch>> Cache = new Dictionary<(string, Vector3), List<FacePatch>>();
        private static readonly HashSet<string> Logged = new HashSet<string>();

        public static IReadOnlyList<FacePatch> Get(IPieceCatalog cat, string pieceId, Vector3 scale)
        {
            if (cat == null || string.IsNullOrEmpty(pieceId)) return Array.Empty<FacePatch>();
            var key = (pieceId, scale);
            if (Cache.TryGetValue(key, out var list)) return list;
            try { list = Build(cat, pieceId, scale); }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"[Editor] faces: '{pieceId}' failed ({e.Message}); anchor snap uses its box");
                list = BoxFaces(cat, pieceId, scale);
            }
            if (Cache.Count > 2048) Cache.Clear();
            Cache[key] = list;
            return list;
        }

        private static List<FacePatch> Build(IPieceCatalog cat, string pieceId, Vector3 scale)
        {
            if (!cat.TryGet(pieceId, out var t) || t?.Info == null || !t.Prototype) return BoxFaces(cat, pieceId, scale);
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

            foreach (var mf in t.Prototype.GetComponentsInChildren<MeshFilter>(true)) Add(mf.sharedMesh, mf.transform);
            if (meshes == 0 || tris.Count == 0)
            {
                LogOnce(pieceId, $"[Editor] faces: '{pieceId}' has no readable mesh ({unreadable} unreadable); anchor snap uses its box");
                return BoxFaces(cat, pieceId, scale);
            }
            var faces = FaceSnap.FromMesh(verts, tris);
            if (faces.Count == 0) return BoxFaces(cat, pieceId, scale);
            LogOnce(pieceId, $"[Editor] faces: '{pieceId}' {faces.Count} planar faces from {meshes} mesh(es), {verts.Count} vertices");
            return faces;
        }

        private static List<FacePatch> BoxFaces(IPieceCatalog cat, string pieceId, Vector3 scale)
        {
            var b = CentrePivot.LocalBox(cat, pieceId, scale);
            if (!b.HasValue) return new List<FacePatch>();
            return FaceSnap.FromBox(new Vec3(b.Value.min.x, b.Value.min.y, b.Value.min.z), new Vec3(b.Value.max.x, b.Value.max.y, b.Value.max.z));
        }

        private static void LogOnce(string key, string msg)
        {
            if (Logged.Add(key)) Plugin.Log.LogInfo(msg);
        }
    }
}
