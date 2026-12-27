using System.Collections.Generic;
using System.Linq;
using MapEditor.Catalog;
using MapEditor.Format.Editing;
using UnityEngine;

namespace MapEditor.Editor
{
    /// <summary>
    /// Centre pivot (E7): every editor rotation turns a piece about its visual centre instead of its pivot (often a
    /// corner), moving the stored position so the centre stays put. The centre is the middle of the prototype's mesh
    /// bounds in the object's own local space (stable under any rotation), then taken into the pose frame the way
    /// LiveScene / MapBuilder build the object (<c>rotation = rot * NativeRotation</c>,
    /// <c>localScale = scale ⊙ NativeScale</c>). The math is <see cref="PoseMath"/> (unit-tested).
    /// </summary>
    internal static class CentrePivot
    {
        // Prototype -> mesh-bounds centre in its root's local space. Alias templates share a prototype.
        private static readonly Dictionary<GameObject, Bounds> LocalCache = new Dictionary<GameObject, Bounds>();

        /// <summary>The centre relative to the pivot, in the pose frame (before the map rotation). Zero if unknown.</summary>
        public static Vector3 LocalCentre(IPieceCatalog cat, string pieceId, Vector3 scale)
        {
            if (cat == null || string.IsNullOrEmpty(pieceId) || !cat.TryGet(pieceId, out var t) || t?.Info == null) return Vector3.zero;
            var info = t.Info;
            Vector3 native; // the centre with map scale 1, pose frame
            if (t.Prototype) native = info.NativeRotation * Vector3.Scale(info.NativeScale, ObjectLocalCentre(t.Prototype));
            else native = info.Bounds.center;
            return ToU(PoseMath.LocalCentre(ToF(native), ToF(info.NativeRotation), ToF(scale)));
        }

        /// <summary>The pivot position for <paramref name="newRot"/> that keeps the centre where it is at (<paramref name="pos"/>, <paramref name="rot"/>).</summary>
        public static Vector3 WithRotation(Vector3 pos, Quaternion rot, Vector3 localCentre, Quaternion newRot)
        {
            if (localCentre == Vector3.zero) return pos;
            return ToU(PoseMath.WithRotation(ToF(pos), ToF(rot), ToF(localCentre), ToF(newRot)));
        }

        public static Vector3 WorldCentre(Vector3 pos, Quaternion rot, Vector3 localCentre) => pos + rot * localCentre;

        /// <summary>The centre at map scale 1, pose frame (what <see cref="PoseMath.ScaleAbout"/> takes). Zero if unknown.</summary>
        public static Vector3 NativeCentre(IPieceCatalog cat, string pieceId) => LocalCentre(cat, pieceId, Vector3.one);

        /// <summary>
        /// The piece's mesh box relative to its pivot in the pose frame (native rotation, native scale and map
        /// <paramref name="scale"/> applied, before the map rotation): the AABB of the object-local mesh box, exact for
        /// the axis-permuting native rotations of road tiles (E8 anchor snap). Null if unknown.
        /// </summary>
        public static Bounds? LocalBox(IPieceCatalog cat, string pieceId, Vector3 scale)
        {
            if (cat == null || string.IsNullOrEmpty(pieceId) || !cat.TryGet(pieceId, out var t) || t?.Info == null) return null;
            var info = t.Info;
            if (!t.Prototype)
            {
                var b = info.Bounds; // fallback: catalog bounds (already in the pose frame, scale 1)
                b.SetMinMax(info.NativeRotation * Vector3.Scale(scale, Quaternion.Inverse(info.NativeRotation) * b.min),
                            info.NativeRotation * Vector3.Scale(scale, Quaternion.Inverse(info.NativeRotation) * b.max));
                var fixedB = new Bounds(b.center, Vector3.zero);
                fixedB.Encapsulate(b.min);
                fixedB.Encapsulate(b.max);
                return fixedB;
            }
            var ob = ObjectLocalBounds(t.Prototype);
            if (ob.size == Vector3.zero) return null;
            var s = Vector3.Scale(scale, info.NativeScale);
            var min = Vector3.positiveInfinity;
            var max = Vector3.negativeInfinity;
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3((i & 1) == 0 ? ob.min.x : ob.max.x, (i & 2) == 0 ? ob.min.y : ob.max.y, (i & 4) == 0 ? ob.min.z : ob.max.z);
                var p = info.NativeRotation * Vector3.Scale(s, corner);
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
            var r = new Bounds();
            r.SetMinMax(min, max);
            return r;
        }

        /// <summary>The prototype's mesh bounds in its own local space (no scale, no rotation).</summary>
        public static Bounds ObjectLocalBounds(GameObject proto)
        {
            if (LocalCache.TryGetValue(proto, out var c)) return c;
            var toLocal = proto.transform.worldToLocalMatrix;
            var min = Vector3.positiveInfinity;
            var max = Vector3.negativeInfinity;
            bool any = false;
            var meshes = proto.GetComponentsInChildren<MeshFilter>(true).Select(f => (t: f.transform, mesh: f.sharedMesh))
                .Concat(proto.GetComponentsInChildren<SkinnedMeshRenderer>(true).Select(s => (t: s.transform, mesh: s.sharedMesh)));
            foreach (var (t, mesh) in meshes)
            {
                if (mesh == null) continue;
                var mb = mesh.bounds;
                var m = toLocal * t.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    var corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = m.MultiplyPoint3x4(corner);
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }
                any = true;
            }
            c = new Bounds();
            if (any) c.SetMinMax(min, max);
            LocalCache[proto] = c;
            return c;
        }

        /// <summary>The mesh a mesh or skinned mesh renderer draws, or null.</summary>
        public static Mesh MeshOf(Renderer r) =>
            r is SkinnedMeshRenderer s ? s.sharedMesh :
            r is MeshRenderer && r.TryGetComponent<MeshFilter>(out var f) ? f.sharedMesh : null;

        private static Vector3 ObjectLocalCentre(GameObject proto) => ObjectLocalBounds(proto).center;

        private static Vec3 ToF(Vector3 v) => new Vec3(v.x, v.y, v.z);
        private static Quat ToF(Quaternion q) => new Quat(q.x, q.y, q.z, q.w);
        private static Vector3 ToU(Vec3 v) => new Vector3(v.X, v.Y, v.Z);
    }
}
