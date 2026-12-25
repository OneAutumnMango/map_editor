using System;
using System.Collections.Generic;

namespace MapEditor.Format.Editing
{
    /// <summary>Small vector helpers for <see cref="Vec3"/> (a plain value type).</summary>
    public static class V3
    {
        public static Vec3 Mul(Vec3 v, float k) => new Vec3(v.X * k, v.Y * k, v.Z * k);
        public static float Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static Vec3 Cross(Vec3 a, Vec3 b) => new Vec3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        public static float Len(Vec3 v) => (float)Math.Sqrt(Dot(v, v));
        public static Vec3 Norm(Vec3 v)
        {
            float l = Len(v);
            return l > 1e-9f ? Mul(v, 1f / l) : new Vec3(0f, 1f, 0f);
        }
    }

    /// <summary>
    /// A planar face of a piece (coplanar triangles merged), in the piece's pose frame: area-weighted centre, outward
    /// normal, dominant in-plane direction (<see cref="Axis"/>, the major axis of its outline), half extents along it
    /// and across it, area, and its outline points (<see cref="Corners"/>, the patch's vertices).
    /// </summary>
    public sealed class FacePatch
    {
        public Vec3 Centre { get; }
        public Vec3 Normal { get; }
        public Vec3 Axis { get; }
        public float HalfLength { get; }
        public float HalfWidth { get; }
        public float Area { get; }
        public IReadOnlyList<Vec3> Corners { get; }

        public FacePatch(Vec3 centre, Vec3 normal, Vec3 axis, float halfLength, float halfWidth, float area, IReadOnlyList<Vec3> corners)
        {
            Centre = centre;
            Normal = normal;
            Axis = axis;
            HalfLength = halfLength;
            HalfWidth = halfWidth;
            Area = area;
            Corners = corners;
        }

        /// <summary>Nearly square: the edges may line up at any multiple of 90°.</summary>
        public bool Squareish => HalfLength > 0f && HalfWidth / HalfLength > 0.85f;
    }

    /// <summary>A placed piece and its faces (pose frame).</summary>
    public readonly struct FacedPiece
    {
        public Vec3 Pos { get; }
        public Quat Rot { get; }
        public IReadOnlyList<FacePatch> Faces { get; }

        public FacedPiece(Vec3 pos, Quat rot, IReadOnlyList<FacePatch> faces)
        {
            Pos = pos;
            Rot = rot;
            Faces = faces ?? Array.Empty<FacePatch>();
        }
    }

    /// <summary>
    /// Anchor snap by faces (E8 user feedback: "snap the closest surfaces together", then "by the lowest corner of
    /// each"). Each face's anchor is its lowest corner in the world (ties within <see cref="TieY"/>: the end with the
    /// smallest coordinate along the target face's horizontal edge direction, so both faces use the same side). Of all
    /// pairs (moving face, target face) that face each other (normals opposed, each in front of the other's plane), the one whose anchors are closest wins. The moving piece
    /// turns so the normals are exactly opposite, twists about the normal by the least amount that lines the faces'
    /// dominant edges up (parallel either way; any 90° for square faces), and moves so the anchors coincide. Two
    /// identical slopes joined end cap to end cap form one continuous slope.
    /// </summary>
    public static class FaceSnap
    {
        public const float MaxDistance = 4f;
        /// <summary>Faces count as facing each other when normal · normal ≤ this (they need less than ~107° of turn).</summary>
        public const float FacingDot = -0.3f;
        /// <summary>The moving face must not sit deeper than this behind the target face's plane (no snapping through a piece).</summary>
        public const float FrontMargin = 0.25f;
        public const float TieY = 0.01f;
        public const float MinArea = 0.02f, RelMinArea = 0.01f;
        private static readonly Vec3 Up = new Vec3(0, 1, 0);

        // ------------------------------------------------------------ extraction

        /// <summary>
        /// Planar faces of a triangle mesh (vertices already in the pose frame; triangles wound as Unity, so
        /// cross(b - a, c - a) points out). Triangles sharing a vertex (welded at 1 mm) whose planes agree (normals within
        /// <paramref name="angleTolDeg"/>, offsets within <paramref name="planeTol"/>) merge into one face. Faces smaller
        /// than <see cref="MinArea"/> m² or <see cref="RelMinArea"/> of the largest face are dropped.
        /// </summary>
        public static List<FacePatch> FromMesh(IReadOnlyList<Vec3> vertices, IReadOnlyList<int> triangles, float angleTolDeg = 2f, float planeTol = 0.02f)
        {
            var result = new List<FacePatch>();
            if (vertices == null || triangles == null) return result;
            int triCount = triangles.Count / 3;
            // Weld vertices.
            var weld = new Dictionary<(long, long, long), int>();
            var wid = new int[vertices.Count];
            var wpos = new List<Vec3>();
            for (int i = 0; i < vertices.Count; i++)
            {
                var v = vertices[i];
                var key = ((long)Math.Round(v.X * 1000.0), (long)Math.Round(v.Y * 1000.0), (long)Math.Round(v.Z * 1000.0));
                if (!weld.TryGetValue(key, out int id)) { id = wpos.Count; weld[key] = id; wpos.Add(v); }
                wid[i] = id;
            }
            var normal = new Vec3[triCount];
            var area = new float[triCount];
            var offset = new float[triCount];
            for (int t = 0; t < triCount; t++)
            {
                var a = vertices[triangles[3 * t]];
                var b = vertices[triangles[3 * t + 1]];
                var c = vertices[triangles[3 * t + 2]];
                var cr = V3.Cross(b - a, c - a);
                float l = V3.Len(cr);
                area[t] = l / 2f;
                normal[t] = l > 1e-9f ? V3.Mul(cr, 1f / l) : default;
                offset[t] = V3.Dot(normal[t], a);
            }
            // Union coplanar neighbours.
            var parent = new int[triCount];
            for (int t = 0; t < triCount; t++) parent[t] = t;
            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
            float cosTol = (float)Math.Cos(angleTolDeg * Math.PI / 180.0);
            var byVertex = new Dictionary<int, List<int>>();
            for (int t = 0; t < triCount; t++)
            {
                if (area[t] <= 1e-7f) continue;
                for (int k = 0; k < 3; k++)
                {
                    int w = wid[triangles[3 * t + k]];
                    if (!byVertex.TryGetValue(w, out var list)) byVertex[w] = list = new List<int>();
                    foreach (int o in list)
                        if (V3.Dot(normal[o], normal[t]) >= cosTol && Math.Abs(offset[o] - offset[t]) <= planeTol)
                        {
                            int ra = Find(o), rb = Find(t);
                            if (ra != rb) parent[ra] = rb;
                        }
                    list.Add(t);
                }
            }
            var groups = new Dictionary<int, List<int>>();
            for (int t = 0; t < triCount; t++)
            {
                if (area[t] <= 1e-7f) continue;
                int r = Find(t);
                if (!groups.TryGetValue(r, out var g)) groups[r] = g = new List<int>();
                g.Add(t);
            }
            float maxArea = 0f;
            var patches = new List<FacePatch>();
            foreach (var g in groups.Values)
            {
                float A = 0f;
                double cx = 0, cy = 0, cz = 0;
                Vec3 nsum = default;
                var ids = new HashSet<int>();
                foreach (int t in g)
                {
                    var a = vertices[triangles[3 * t]];
                    var b = vertices[triangles[3 * t + 1]];
                    var c = vertices[triangles[3 * t + 2]];
                    A += area[t];
                    cx += (a.X + b.X + c.X) / 3.0 * area[t];
                    cy += (a.Y + b.Y + c.Y) / 3.0 * area[t];
                    cz += (a.Z + b.Z + c.Z) / 3.0 * area[t];
                    nsum = nsum + V3.Mul(normal[t], area[t]);
                    for (int k = 0; k < 3; k++) ids.Add(wid[triangles[3 * t + k]]);
                }
                if (A <= 0f) continue;
                var centre = new Vec3((float)(cx / A), (float)(cy / A), (float)(cz / A));
                var corners = new List<Vec3>();
                foreach (int id in ids) corners.Add(wpos[id]);
                patches.Add(Make(centre, V3.Norm(nsum), A, corners));
                maxArea = Math.Max(maxArea, A);
            }
            float min = Math.Max(MinArea, RelMinArea * maxArea);
            foreach (var p in patches) if (p.Area >= min) result.Add(p);
            return result;
        }

        /// <summary>The six faces of a pose-frame box (fallback for pieces without a usable mesh).</summary>
        public static List<FacePatch> FromBox(Vec3 min, Vec3 max)
        {
            var list = new List<FacePatch>();
            var c = new Vec3((min.X + max.X) / 2, (min.Y + max.Y) / 2, (min.Z + max.Z) / 2);
            for (int axis = 0; axis < 3; axis++)
                for (int s = -1; s <= 1; s += 2)
                {
                    var corners = new List<Vec3>();
                    for (int i = 0; i < 4; i++)
                    {
                        float[] p = { 0, 0, 0 };
                        int u = (axis + 1) % 3, v = (axis + 2) % 3;
                        p[axis] = s > 0 ? Get(max, axis) : Get(min, axis);
                        p[u] = (i & 1) == 0 ? Get(min, u) : Get(max, u);
                        p[v] = (i & 2) == 0 ? Get(min, v) : Get(max, v);
                        corners.Add(new Vec3(p[0], p[1], p[2]));
                    }
                    var n = Set(default, axis, s);
                    var fc = Set(c, axis, s > 0 ? Get(max, axis) : Get(min, axis));
                    float du = Get(max, (axis + 1) % 3) - Get(min, (axis + 1) % 3), dv = Get(max, (axis + 2) % 3) - Get(min, (axis + 2) % 3);
                    list.Add(Make(fc, n, du * dv, corners));
                }
            return list;
        }

        // Major axis of the outline in the face plane, and half extents.
        private static FacePatch Make(Vec3 centre, Vec3 n, float area, List<Vec3> corners)
        {
            var e1 = V3.Norm(V3.Cross(n, Math.Abs(n.Y) < 0.9f ? Up : new Vec3(1, 0, 0)));
            var e2 = V3.Cross(n, e1);
            double sxx = 0, syy = 0, sxy = 0;
            foreach (var p in corners)
            {
                var d = p - centre;
                double x = V3.Dot(d, e1), y = V3.Dot(d, e2);
                sxx += x * x; syy += y * y; sxy += x * y;
            }
            double theta = 0.5 * Math.Atan2(2 * sxy, sxx - syy);
            var axis = V3.Norm(V3.Mul(e1, (float)Math.Cos(theta)) + V3.Mul(e2, (float)Math.Sin(theta)));
            var across = V3.Cross(n, axis);
            float minA = float.MaxValue, maxA = float.MinValue, minB = float.MaxValue, maxB = float.MinValue;
            foreach (var p in corners)
            {
                var d = p - centre;
                float a = V3.Dot(d, axis), b = V3.Dot(d, across);
                minA = Math.Min(minA, a); maxA = Math.Max(maxA, a); minB = Math.Min(minB, b); maxB = Math.Max(maxB, b);
            }
            float hl = (maxA - minA) / 2f, hw = (maxB - minB) / 2f;
            if (hw > hl) { (hl, hw) = (hw, hl); axis = across; }
            return new FacePatch(centre, n, axis, hl, hw, area, corners);
        }

        // ------------------------------------------------------------ snapping

        /// <summary>
        /// The lowest corner of a face placed at (<paramref name="pos"/>, <paramref name="rot"/>), in the world. Corners
        /// within <see cref="TieY"/> of the lowest are tied; the one with the smallest coordinate along
        /// <paramref name="side"/> wins (then along up × side, so the choice is deterministic).
        /// </summary>
        public static Vec3 LowestCorner(FacePatch f, Vec3 pos, Quat rot, Vec3 side)
        {
            float minY = float.MaxValue;
            foreach (var c in f.Corners) minY = Math.Min(minY, (pos + rot * c).Y);
            var side2 = V3.Cross(Up, side);
            Vec3 best = default;
            float bestS = float.MaxValue, bestS2 = float.MaxValue;
            foreach (var c in f.Corners)
            {
                var w = pos + rot * c;
                if (w.Y > minY + TieY) continue;
                float s = V3.Dot(w, side), s2 = V3.Dot(w, side2);
                if (s < bestS - 1e-4f || (Math.Abs(s - bestS) <= 1e-4f && s2 < bestS2)) { bestS = s; bestS2 = s2; best = w; }
            }
            return best;
        }

        /// <summary>The horizontal direction along a face with world normal <paramref name="n"/> (its dominant axis if the face is level).</summary>
        public static Vec3 SideOf(Vec3 n, Vec3 worldAxis)
        {
            var s = V3.Cross(Up, n);
            return V3.Len(s) > 0.1f ? V3.Norm(s) : V3.Norm(worldAxis);
        }

        /// <summary>
        /// The pose joining the moving piece (at <paramref name="pos"/>, <paramref name="rot"/>, faces in its pose frame)
        /// to the target face whose lowest corner is closest to one of its faces' lowest corners (facing faces only,
        /// within <paramref name="maxDistance"/>). The fit's face is the matched target face (centre, normal, half
        /// extents along its axis and across) for the preview. Null when no pair qualifies.
        /// </summary>
        public static AnchorFit? Join(Vec3 pos, Quat rot, IReadOnlyList<FacePatch> moving, IReadOnlyList<FacedPiece> targets, float maxDistance = MaxDistance)
        {
            if (moving == null || moving.Count == 0 || targets == null) return null;
            int bestT = -1;
            FacePatch bestTf = null, bestMf = null;
            float bestD = maxDistance;
            Vec3 bestLt = default;
            // Lowest corners of the moving faces at the current pose (each with its own side direction).
            var mLow = new Vec3[moving.Count];
            var mN = new Vec3[moving.Count];
            var mC = new Vec3[moving.Count];
            for (int i = 0; i < moving.Count; i++)
            {
                mN[i] = V3.Norm(rot * moving[i].Normal);
                mC[i] = pos + rot * moving[i].Centre;
                mLow[i] = LowestCorner(moving[i], pos, rot, SideOf(mN[i], rot * moving[i].Axis));
            }
            for (int ti = 0; ti < targets.Count; ti++)
            {
                var t = targets[ti];
                foreach (var tf in t.Faces)
                {
                    var nt = V3.Norm(t.Rot * tf.Normal);
                    var lt = LowestCorner(tf, t.Pos, t.Rot, SideOf(nt, t.Rot * tf.Axis));
                    var ct = t.Pos + t.Rot * tf.Centre;
                    for (int i = 0; i < moving.Count; i++)
                    {
                        if (V3.Dot(mN[i], nt) > FacingDot) continue;
                        if (V3.Dot(mC[i] - ct, nt) < -FrontMargin || V3.Dot(ct - mC[i], mN[i]) < -FrontMargin) continue;
                        float d = V3.Len(mLow[i] - lt);
                        if (d > bestD) continue;
                        if (d == bestD && bestMf != null) continue;
                        bestD = d; bestT = ti; bestTf = tf; bestMf = moving[i]; bestLt = lt;
                    }
                }
            }
            if (bestTf == null) return null;

            var target = targets[bestT];
            var Nt = V3.Norm(target.Rot * bestTf.Normal);
            var At = V3.Norm(target.Rot * bestTf.Axis);
            var Nm = V3.Norm(rot * bestMf.Normal);
            var align = Quat.FromTo(Nm, V3.Mul(Nt, -1f));
            var am = V3.Norm(align * (rot * bestMf.Axis));
            var twistAxis = V3.Mul(Nt, -1f);
            float theta = (float)(Math.Atan2(V3.Dot(V3.Cross(am, At), twistAxis), V3.Dot(am, At)) * 180.0 / Math.PI);
            float step = bestTf.Squareish || bestMf.Squareish ? 90f : 180f;
            float twist = theta - step * (float)Math.Round(theta / step);
            var newRot = Quat.AngleAxis(twist, twistAxis) * align * rot;
            // The moving face's lowest corner after the turn, on the same side as the target's.
            var side = SideOf(Nt, At);
            var lm = LowestCorner(bestMf, default, newRot, side);
            var newPos = bestLt - lm;
            var across = V3.Cross(Nt, At);
            return new AnchorFit(newPos, newRot, bestT, target.Pos + target.Rot * bestTf.Centre, Nt,
                V3.Mul(At, bestTf.HalfLength), V3.Mul(across, bestTf.HalfWidth), bestD);
        }

        private static float Get(Vec3 v, int i) => i == 0 ? v.X : i == 1 ? v.Y : v.Z;
        private static Vec3 Set(Vec3 v, int i, float x) => i == 0 ? new Vec3(x, v.Y, v.Z) : i == 1 ? new Vec3(v.X, x, v.Z) : new Vec3(v.X, v.Y, x);
    }
}
