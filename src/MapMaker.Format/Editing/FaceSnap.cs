using System;
using System.Collections.Generic;
using System.Linq;

namespace MapMaker.Format.Editing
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
        /// <summary>Points on the surface: <see cref="Corners"/> unless given (a ray face's rectangle can overshoot the piece).</summary>
        public IReadOnlyList<Vec3> Points { get; }

        public FacePatch(Vec3 centre, Vec3 normal, Vec3 axis, float halfLength, float halfWidth, float area, IReadOnlyList<Vec3> corners, IReadOnlyList<Vec3> points = null)
        {
            Points = points ?? corners;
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

    /// <summary>How <see cref="FaceSnap.Join(Vec3, Quat, IReadOnlyList{FacePatch}, IReadOnlyList{FacedPiece}, float, out JoinInfo)"/> chose (for the log).</summary>
    public struct JoinInfo
    {
        public int Pairs;
        public float Nearest, Distance, RotationDeg;
        /// <summary>Per target piece: why its pairs were rejected.</summary>
        public TargetStats[] Targets;
    }

    /// <summary>One target piece's face pairs: tried, behind the target face, beyond reach, over the turn cap, usable; and the closest lowest-corner distance among those in front.</summary>
    public struct TargetStats
    {
        public int Pairs, Behind, Beyond, OverCap, Ok;
        public float Nearest;
        public override string ToString() => $"{Pairs} pairs: {Behind} behind, {Beyond} beyond reach, {OverCap} over {FaceSnap.MaxRotation:0}° turn, {Ok} ok; closest corners {(float.IsPositiveInfinity(Nearest) ? "-" : Nearest.ToString("0.00"))} m";
    }

    /// <summary>One ranked way to join (<see cref="FaceSnap.Rank"/>).</summary>
    public readonly struct SnapChoice
    {
        public AnchorFit Fit { get; }
        public float Distance { get; }
        public float RotationDeg { get; }
        public float Score { get; }
        /// <summary>Turns little enough to snap without being asked for.</summary>
        public bool Auto { get; }

        public SnapChoice(AnchorFit fit, float distance, float rotationDeg, float score, bool auto)
        {
            Fit = fit;
            Distance = distance;
            RotationDeg = rotationDeg;
            Score = score;
            Auto = auto;
        }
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
    /// smallest coordinate along the target face's horizontal edge direction, so both faces use the same side). Every
    /// pair (moving face, target face in front of which the moving face lies) within reach of the anchors is placed:
    /// the moving piece turns so the normals are exactly opposite, twists about the normal to line the dominant edges
    /// up (parallel either way; any 90° for square faces) choosing the twist that turns it least overall, and moves so
    /// the anchors coincide. Pairs are ranked by anchor distance plus <see cref="TurnCost"/> per <see cref="AutoTurn"/>
    /// of turn; those turning more than <see cref="AutoTurn"/> are never chosen automatically, and those turning more
    /// than <see cref="MaxRotation"/> never snap; reach grows with the faces (<see cref="Reach"/>).
    /// </summary>
    public static class FaceSnap
    {
        public const float MaxDistance = 4f;
        /// <summary>The most an automatic choice turns the piece.</summary>
        public const float AutoTurn = 45f;
        /// <summary>Metres a turn of <see cref="AutoTurn"/> counts as when ranking.</summary>
        public const float TurnCost = 2f;
        public const int MaxChoices = 16;
        /// <summary>Float noise allowed over <see cref="AutoTurn"/>.</summary>
        private const float TieRotation = 0.5f;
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
        /// than <see cref="MinArea"/> m² are dropped, as are those under <see cref="RelMinArea"/> of the largest face unless
        /// they are on the piece's bounds (<see cref="DropSmall"/>).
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
            }
            return DropSmall(patches);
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

        // ------------------------------------------------------------ faces from ray hits

        /// <summary>A ray cast at a piece's own surfaces: origin and unit direction in, hit point and surface normal out (null: no hit).</summary>
        public delegate (Vec3 point, Vec3 normal)? SurfaceCast(Vec3 origin, Vec3 dir, float length);

        private struct RayHit
        {
            public Vec3 P, N, O, D, Su, Sv;
            public int Dir;
        }

        /// <summary>
        /// Planar faces of a piece from rays (for meshes that can't be read): from each of the six sides of its
        /// pose-frame box, a <paramref name="grid"/> × <paramref name="grid"/> grid of rays is cast inward. Hits whose
        /// normals agree within <paramref name="angleTolDeg"/> and whose planes agree within <paramref name="planeTol"/>
        /// form one face. Each face is the smallest rectangle (edges along the box axes or square to them in the face
        /// plane) around its hits, and each side of it is found exactly by bisecting rays between the outermost hit and
        /// the next ray out. Small faces are dropped (<see cref="DropSmall"/>).
        /// </summary>
        public static List<FacePatch> FromRays(Vec3 min, Vec3 max, SurfaceCast cast, int grid = 24, float angleTolDeg = 3f, float planeTol = 0.02f)
        {
            var result = new List<FacePatch>();
            if (cast == null) return result;
            var size = max - min;
            float margin = 0.1f + 0.05f * V3.Len(size);
            var hits = new List<RayHit>();
            int dirIndex = 0;
            for (int axis = 0; axis < 3; axis++)
                for (int sgn = -1; sgn <= 1; sgn += 2, dirIndex++)
                {
                    int u = (axis + 1) % 3, v = (axis + 2) % 3;
                    var d = Set(default, axis, -sgn);
                    float start = (sgn > 0 ? Get(max, axis) : Get(min, axis)) + sgn * margin;
                    float len = Get(size, axis) + 2 * margin;
                    float du = Get(size, u) / grid, dv = Get(size, v) / grid;
                    var su = Set(default, u, du);
                    var sv = Set(default, v, dv);
                    for (int i = 0; i < grid; i++)
                        for (int j = 0; j < grid; j++)
                        {
                            var o = Set(Set(Set(default, axis, start), u, Get(min, u) + (i + 0.5f) * du), v, Get(min, v) + (j + 0.5f) * dv);
                            var h = cast(o, d, len);
                            if (!h.HasValue) continue;
                            var n = V3.Norm(h.Value.normal);
                            if (V3.Dot(n, d) > -0.02f) continue; // grazing or back face
                            hits.Add(new RayHit { P = h.Value.point, N = n, O = o, D = d, Su = su, Sv = sv, Dir = dirIndex });
                        }
                }

            // Cluster by plane.
            float cosTol = (float)Math.Cos(angleTolDeg * Math.PI / 180.0);
            var clusters = new List<(Vec3 n, float off, List<RayHit> hits)>();
            foreach (var h in hits)
            {
                int found = -1;
                for (int c = 0; c < clusters.Count; c++)
                    if (V3.Dot(clusters[c].n, h.N) >= cosTol && Math.Abs(V3.Dot(clusters[c].n, h.P) - clusters[c].off) <= planeTol) { found = c; break; }
                if (found < 0) clusters.Add((h.N, V3.Dot(h.N, h.P), new List<RayHit> { h }));
                else clusters[found].hits.Add(h);
            }

            var patches = new List<FacePatch>();
            // Face edges run where face planes meet: the candidate edge directions of a face are its normal crossed
            // with the other faces' normals (and the box axes in its plane).
            var normals = new List<Vec3>();
            foreach (var cl in clusters) if (cl.hits.Count >= 3) normals.Add(cl.n);
            foreach (var cl in clusters)
            {
                if (cl.hits.Count < 3) continue;
                Vec3 nsum = default;
                foreach (var h in cl.hits) nsum = nsum + h.N;
                var n = V3.Norm(nsum);
                float off = 0f;
                foreach (var h in cl.hits) off += V3.Dot(n, h.P);
                off /= cl.hits.Count;
                // Area: from the side that saw it best (cell area over the cosine), so faces seen twice don't double.
                var areaByDir = new float[6];
                var countByDir = new int[6];
                foreach (var h in cl.hits)
                {
                    areaByDir[h.Dir] += V3.Len(V3.Cross(h.Su, h.Sv)) / Math.Abs(V3.Dot(h.D, n));
                    countByDir[h.Dir]++;
                }
                float area = 0f;
                int best = 0;
                for (int k = 0; k < 6; k++) { area = Math.Max(area, areaByDir[k]); if (countByDir[k] > countByDir[best]) best = k; }

                bool OnPlane((Vec3 point, Vec3 normal)? h) =>
                    h.HasValue && V3.Dot(V3.Norm(h.Value.normal), n) >= cosTol && Math.Abs(V3.Dot(n, h.Value.point) - off) <= planeTol;

                // Rectangle orientation: along a candidate edge direction or square to it; the smallest rectangle wins.
                Vec3 e = default;
                float bestRect = float.MaxValue;
                var dirs = new List<Vec3>();
                foreach (var a in new[] { new Vec3(1, 0, 0), new Vec3(0, 1, 0), new Vec3(0, 0, 1) })
                {
                    var inPlane = a - V3.Mul(n, V3.Dot(a, n));
                    if (V3.Len(inPlane) >= 0.1f) dirs.Add(inPlane);
                }
                foreach (var other in normals)
                {
                    var edge = V3.Cross(n, other);
                    if (V3.Len(edge) >= 0.1f) dirs.Add(edge);
                }
                foreach (var dd in dirs)
                {
                    foreach (var cand in new[] { V3.Norm(dd), V3.Norm(V3.Cross(n, dd)) })
                    {
                        var acr = V3.Cross(n, cand);
                        float a0 = float.MaxValue, a1 = float.MinValue, b0 = float.MaxValue, b1 = float.MinValue;
                        foreach (var h in cl.hits)
                        {
                            float x = V3.Dot(h.P, cand), y = V3.Dot(h.P, acr);
                            a0 = Math.Min(a0, x); a1 = Math.Max(a1, x); b0 = Math.Min(b0, y); b1 = Math.Max(b1, y);
                        }
                        float r = (a1 - a0) * (b1 - b0);
                        if (r < bestRect - 1e-6f) { bestRect = r; e = cand; }
                    }
                }
                var across = V3.Cross(n, e);
                // Each side: the outermost hit, then bisect towards the next ray out until the face ends.
                float Side(Vec3 dir)
                {
                    RayHit ext = cl.hits[0];
                    float m = float.MinValue;
                    foreach (var h in cl.hits)
                    {
                        float x = V3.Dot(h.P, dir);
                        if (x > m + 1e-5f || (Math.Abs(x - m) <= 1e-5f && h.Dir == best)) { m = x; ext = h; }
                    }
                    // Moving the ray origin by w * t (w = dir without its part along the ray) moves the hit by dir * t
                    // in the plane, so bisect t between the outermost hit and where the face has ended.
                    var w = dir - V3.Mul(ext.D, V3.Dot(dir, ext.D));
                    float hi = 2f * Math.Max(V3.Len(ext.Su), V3.Len(ext.Sv)) / Math.Max(Math.Abs(V3.Dot(ext.D, n)), 0.2f);
                    float lo = 0f;
                    const float lenRay = 1e4f;
                    for (int grow = 0; grow < 4; grow++)
                    {
                        var far = cast(ext.O + V3.Mul(w, hi), ext.D, lenRay);
                        if (!OnPlane(far)) break;
                        lo = hi; m = Math.Max(m, V3.Dot(far.Value.point, dir)); hi *= 2f;
                    }
                    for (int it = 0; it < 16; it++)
                    {
                        float mid = (lo + hi) / 2;
                        var hm = cast(ext.O + V3.Mul(w, mid), ext.D, lenRay);
                        if (OnPlane(hm)) { lo = mid; m = Math.Max(m, V3.Dot(hm.Value.point, dir)); }
                        else hi = mid;
                    }
                    return m;
                }
                float aMax = Side(e), aMin = -Side(V3.Mul(e, -1f)), bMax = Side(across), bMin = -Side(V3.Mul(across, -1f));
                var centre = V3.Mul(n, off) + V3.Mul(e, (aMax + aMin) / 2) + V3.Mul(across, (bMax + bMin) / 2);
                float hl = (aMax - aMin) / 2, hw = (bMax - bMin) / 2;
                var axisDir = e;
                if (hw > hl) { (hl, hw) = (hw, hl); axisDir = across; }
                var crossDir = V3.Cross(n, axisDir);
                var corners = new List<Vec3>
                {
                    centre + V3.Mul(axisDir, hl) + V3.Mul(crossDir, hw), centre + V3.Mul(axisDir, hl) - V3.Mul(crossDir, hw),
                    centre - V3.Mul(axisDir, hl) + V3.Mul(crossDir, hw), centre - V3.Mul(axisDir, hl) - V3.Mul(crossDir, hw),
                };
                patches.Add(new FacePatch(centre, n, axisDir, hl, hw, area, corners, cl.hits.ConvertAll(h => h.P)));
            }
            return DropSmall(patches);
        }

        // ------------------------------------------------------------ joint faces

        public const float JointAngleDeg = 5f, JointPlaneTol = 0.05f;
        public const int JointFallback = 8;

        /// <summary>
        /// The faces pieces join by: square to a piece axis (within <see cref="JointAngleDeg"/>) and on the piece's
        /// bounds on that side (within <see cref="JointPlaneTol"/>). If none qualifies, the <see cref="JointFallback"/>
        /// largest faces, largest first.
        /// </summary>
        public static List<FacePatch> JointFaces(IReadOnlyList<FacePatch> faces)
        {
            var result = new List<FacePatch>();
            if (faces == null) return result;
            var bounds = PieceBounds(faces);
            foreach (var f in faces) if (OnBounds(f, bounds)) result.Add(f);
            if (result.Count > 0) return result;
            result.AddRange(faces);
            result.Sort((a, b) => b.Area.CompareTo(a.Area));
            if (result.Count > JointFallback) result.RemoveRange(JointFallback, result.Count - JointFallback);
            return result;
        }

        /// <summary>
        /// Without the faces under <see cref="MinArea"/> m², and without those under <see cref="RelMinArea"/> of the
        /// largest unless they are square to an axis and on the bounds: a long road's end cap is far smaller than its top.
        /// </summary>
        private static List<FacePatch> DropSmall(List<FacePatch> faces)
        {
            var kept = faces.FindAll(f => f.Area >= MinArea);
            float maxArea = 0f;
            foreach (var f in kept) maxArea = Math.Max(maxArea, f.Area);
            var bounds = PieceBounds(kept);
            return kept.FindAll(f => f.Area >= RelMinArea * maxArea || OnBounds(f, bounds));
        }

        // The faces' bounds towards +x, +y, +z, -x, -y, -z.
        private static float[] PieceBounds(IReadOnlyList<FacePatch> faces)
        {
            var bounds = new float[6];
            for (int k = 0; k < 6; k++) bounds[k] = float.MinValue;
            foreach (var f in faces)
                foreach (var p in f.Points)
                    for (int axis = 0; axis < 3; axis++)
                    {
                        bounds[axis] = Math.Max(bounds[axis], Get(p, axis));
                        bounds[axis + 3] = Math.Max(bounds[axis + 3], -Get(p, axis));
                    }
            return bounds;
        }

        // Square to an axis (JointAngleDeg) and on the bounds on that side (JointPlaneTol).
        private static bool OnBounds(FacePatch f, float[] bounds)
        {
            float cosTol = (float)Math.Cos(JointAngleDeg * Math.PI / 180.0);
            for (int axis = 0; axis < 3; axis++)
            {
                float c = Get(f.Normal, axis);
                if (Math.Abs(c) < cosTol) continue;
                float at = Math.Sign(c) * Get(f.Centre, axis);
                if (bounds[c > 0 ? axis : axis + 3] - at <= JointPlaneTol) return true;
            }
            return false;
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
        /// to a target face, lowest corners together: the best automatic choice of <see cref="Rank"/> (facing faces
        /// only, within <paramref name="maxDistance"/>). The fit's face is the matched target face (centre, normal, half
        /// extents along its axis and across) for the preview. Null when no pair qualifies.
        /// </summary>
        public static AnchorFit? Join(Vec3 pos, Quat rot, IReadOnlyList<FacePatch> moving, IReadOnlyList<FacedPiece> targets, float maxDistance = MaxDistance) =>
            Join(pos, rot, moving, targets, maxDistance, out _);

        /// <summary>
        /// As <see cref="Join(Vec3, Quat, IReadOnlyList{FacePatch}, IReadOnlyList{FacedPiece}, float)"/>, also giving
        /// the chosen pair's distance and turn and, when nothing qualifies, how many pairs were tried and the closest
        /// lowest-corner distance (any distance) for the log.
        /// </summary>
        public static AnchorFit? Join(Vec3 pos, Quat rot, IReadOnlyList<FacePatch> moving, IReadOnlyList<FacedPiece> targets, float maxDistance, out JoinInfo info)
        {
            foreach (var c in Rank(pos, rot, moving, targets, maxDistance, float.PositiveInfinity, out info))
                if (c.Auto)
                {
                    info.Distance = c.Distance;
                    info.RotationDeg = c.RotationDeg;
                    return c.Fit;
                }
            return null;
        }

        /// <summary>
        /// Every way to join, best first: the automatic choices (turning <see cref="AutoTurn"/> or less) by score, then
        /// the rest by score. Score is the lowest-corner distance plus <see cref="TurnCost"/> per <see cref="AutoTurn"/>
        /// of turn. Choices whose distance is over <paramref name="maxGap"/> are left out, as are repeats of a pose
        /// (within 0.01 m and 1°); at most <see cref="MaxChoices"/>.
        /// With <paramref name="turn"/> false the piece keeps <paramref name="rot"/> and only moves: just the pairs that
        /// would turn it <see cref="AutoTurn"/> or less are listed (their would-be turn still counts in the score).
        /// </summary>
        public static List<SnapChoice> Rank(Vec3 pos, Quat rot, IReadOnlyList<FacePatch> moving, IReadOnlyList<FacedPiece> targets, float maxDistance, float maxGap, out JoinInfo info, bool turn = true)
        {
            info = new JoinInfo { Nearest = float.PositiveInfinity, Targets = new TargetStats[targets?.Count ?? 0] };
            var result = new List<SnapChoice>();
            if (moving == null || moving.Count == 0 || targets == null) return result;
            var found = new List<SnapChoice>();
            var mC = new Vec3[moving.Count];
            for (int i = 0; i < moving.Count; i++) mC[i] = pos + rot * moving[i].Centre;
            for (int ti = 0; ti < targets.Count; ti++)
            {
                var t = targets[ti];
                var st = new TargetStats { Nearest = float.PositiveInfinity };
                foreach (var tf in t.Faces)
                {
                    var nt = V3.Norm(t.Rot * tf.Normal);
                    // Both faces' lowest corners use the target's side for level-edge ties, so opposing faces pick the
                    // corners that meet (each face's own side would pick diagonally opposite corners).
                    var side = SideOf(nt, t.Rot * tf.Axis);
                    var lt = LowestCorner(tf, t.Pos, t.Rot, side);
                    var ct = t.Pos + t.Rot * tf.Centre;
                    for (int i = 0; i < moving.Count; i++)
                    {
                        st.Pairs++;
                        if (V3.Dot(mC[i] - ct, nt) < -FrontMargin) { st.Behind++; continue; } // behind the target face
                        var mf = moving[i];
                        float d = V3.Len(LowestCorner(mf, pos, rot, side) - lt);
                        st.Nearest = Math.Min(st.Nearest, d);
                        if (d > Reach(mf, tf, maxDistance)) { st.Beyond++; continue; }
                        var c = Place(pos, rot, mf, t, tf, lt, turn);
                        if (c.RotationDeg > MaxRotation) { st.OverCap++; continue; }
                        st.Ok++;
                        if (d > maxGap) continue;
                        bool auto = c.RotationDeg <= AutoTurn + TieRotation;
                        if (!turn && !auto) continue;
                        var f = c.Fit;
                        found.Add(new SnapChoice(new AnchorFit(f.Pos, f.Rot, ti, f.FaceCentre, f.FaceNormal, f.FaceU, f.FaceV, d),
                            d, turn ? c.RotationDeg : 0f, d + TurnCost * c.RotationDeg / AutoTurn, auto));
                    }
                }
                info.Targets[ti] = st;
                info.Pairs += st.Pairs;
                info.Nearest = Math.Min(info.Nearest, st.Nearest);
            }
            foreach (var c in found.OrderByDescending(c => c.Auto).ThenBy(c => c.Score))
            {
                if (result.Exists(o => V3.Len(o.Fit.Pos - c.Fit.Pos) <= 0.01f && Quat.Angle(o.Fit.Rot, c.Fit.Rot) <= 1f)) continue;
                result.Add(c);
                if (result.Count == MaxChoices) break;
            }
            return result;
        }

        /// <summary>How far apart two faces' lowest corners may be: <paramref name="minReach"/>, or 1.2 × the larger face's diagonal for big faces.</summary>
        public static float Reach(FacePatch a, FacePatch b, float minReach = MaxDistance)
        {
            float da = 2f * (float)Math.Sqrt(a.HalfLength * a.HalfLength + a.HalfWidth * a.HalfWidth);
            float db = 2f * (float)Math.Sqrt(b.HalfLength * b.HalfLength + b.HalfWidth * b.HalfWidth);
            return Math.Max(minReach, ReachPerDiagonal * Math.Max(da, db));
        }

        public const float ReachPerDiagonal = 1.2f;

        /// <summary>Pairs needing more turn than this never snap (a flip is never what the user wants).</summary>
        public const float MaxRotation = 100f;

        private struct Candidate
        {
            public AnchorFit Fit;
            public float RotationDeg;
        }

        // The pose putting moving face mf flat against target face tf (normals opposite, the twist about the normal that
        // turns the piece least from its current pose while lining the edges up), lowest corners together. With turn false the
        // piece keeps rot and only moves; RotationDeg is still the turn it would have needed.
        private static Candidate Place(Vec3 pos, Quat rot, FacePatch mf, FacedPiece target, FacePatch tf, Vec3 lt, bool turn)
        {
            var Nt = V3.Norm(target.Rot * tf.Normal);
            var At = V3.Norm(target.Rot * tf.Axis);
            var Nm = V3.Norm(rot * mf.Normal);
            var align = Quat.FromTo(Nm, V3.Mul(Nt, -1f));
            var am = V3.Norm(align * (rot * mf.Axis));
            var twistAxis = V3.Mul(Nt, -1f);
            float theta = (float)(Math.Atan2(V3.Dot(V3.Cross(am, At), twistAxis), V3.Dot(am, At)) * 180.0 / Math.PI);
            float step = tf.Squareish || mf.Squareish ? 90f : 180f;
            float twist0 = theta - step * (float)Math.Round(theta / step);
            Quat newRot = default;
            float bestAngle = float.MaxValue;
            for (int k = -2; k <= 2; k++)
            {
                var q = Quat.AngleAxis(twist0 + k * step, twistAxis) * align * rot;
                float ang = Quat.Angle(rot, q);
                if (ang < bestAngle - 1e-3f) { bestAngle = ang; newRot = q; }
            }
            if (!turn) newRot = rot;
            // The moving face's lowest corner after the turn, on the same side as the target's.
            var lm = LowestCorner(mf, default, newRot, SideOf(Nt, At));
            var across = V3.Cross(Nt, At);
            return new Candidate
            {
                RotationDeg = bestAngle,
                Fit = new AnchorFit(lt - lm, newRot, -1, target.Pos + target.Rot * tf.Centre, Nt,
                    V3.Mul(At, tf.HalfLength), V3.Mul(across, tf.HalfWidth), 0f),
            };
        }

        private static float Get(Vec3 v, int i) => i == 0 ? v.X : i == 1 ? v.Y : v.Z;
        private static Vec3 Set(Vec3 v, int i, float x) => i == 0 ? new Vec3(x, v.Y, v.Z) : i == 1 ? new Vec3(v.X, x, v.Z) : new Vec3(v.X, v.Y, x);
    }
}
