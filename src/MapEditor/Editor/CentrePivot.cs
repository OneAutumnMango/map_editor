using System.Collections.Generic;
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
        private static readonly Dictionary<GameObject, Vector3> LocalCache = new Dictionary<GameObject, Vector3>();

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

        private static Vector3 ObjectLocalCentre(GameObject proto)
        {
            if (LocalCache.TryGetValue(proto, out var c)) return c;
            var toLocal = proto.transform.worldToLocalMatrix;
            var min = Vector3.positiveInfinity;
            var max = Vector3.negativeInfinity;
            bool any = false;
            foreach (var mf in proto.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                var mb = mf.sharedMesh.bounds;
                var m = toLocal * mf.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    var corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = m.MultiplyPoint3x4(corner);
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }
                any = true;
            }
            c = any ? (min + max) * 0.5f : Vector3.zero;
            LocalCache[proto] = c;
            return c;
        }

        private static Vec3 ToF(Vector3 v) => new Vec3(v.x, v.y, v.z);
        private static Quat ToF(Quaternion q) => new Quat(q.x, q.y, q.z, q.w);
        private static Vector3 ToU(Vec3 v) => new Vector3(v.X, v.Y, v.Z);
    }
}
