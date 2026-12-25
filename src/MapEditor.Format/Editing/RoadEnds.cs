using System;
using System.Collections.Generic;

namespace MapEditor.Format.Editing
{
    /// <summary>
    /// An open road end of a piece, in the piece's pose frame (relative to the pivot, before the map rotation):
    /// the middle of the road surface at that edge, the travel direction leaving the piece there (including its pitch),
    /// the surface normal, and half the road width across the edge.
    /// </summary>
    public readonly struct RoadConnector
    {
        public Vec3 Pos { get; }
        public Vec3 Out { get; }
        public Vec3 Up { get; }
        public float HalfWidth { get; }

        public RoadConnector(Vec3 pos, Vec3 outDir, Vec3 up, float halfWidth)
        {
            Pos = pos;
            Out = outDir;
            Up = up;
            HalfWidth = halfWidth;
        }

        public override string ToString() => $"pos {Pos} out {Out} up {Up}";
    }

    /// <summary>A piece placed in the world with its connectors (pose frame).</summary>
    public readonly struct ConnectedPiece
    {
        public Vec3 Pos { get; }
        public Quat Rot { get; }
        public IReadOnlyList<RoadConnector> Connectors { get; }

        public ConnectedPiece(Vec3 pos, Quat rot, IReadOnlyList<RoadConnector> connectors)
        {
            Pos = pos;
            Rot = rot;
            Connectors = connectors ?? Array.Empty<RoadConnector>();
        }
    }

    /// <summary>
    /// Road-end anchor snap (E8 feedback: "45° slopes can't be snapped into one uniform slope"). Pieces join at their
    /// road ends: the edges coincide, the moving piece's travel direction continues the target's (heading and pitch)
    /// and the surfaces are flush. Nothing is squared or levelled beyond what the joint implies.
    /// </summary>
    public static class RoadEnds
    {
        /// <summary>Extra cost per degree of rotation when choosing a joint (so the nearer orientation, forwards or reversed, wins).</summary>
        public const float DegreeCost = 0.03f;
        /// <summary>|normal · across| above this means the surface leans sideways at that edge: not a road end.</summary>
        public const float MaxCrossSlope = 0.25f;
        public const float MinUp = 0.2f;

        /// <summary>
        /// Finds the road ends of a piece from its geometry. For each of the four side edges of the pose-frame box
        /// (±X, ±Z; pose Y is up), the top surface is sampled at the middle of the edge, at two points just inside it,
        /// with <paramref name="castDown"/> (origin, length) → the highest hit point and its normal, or null. The edge
        /// point and the travel direction come from those two samples (extrapolated to the edge), so a slope gives a
        /// pitched direction. An edge is a road end when both samples hit an upward-facing surface that does not lean
        /// sideways across the edge (|normal · across| ≤ <see cref="MaxCrossSlope"/>): a 45° slope has two ends (top
        /// and bottom), a flat tile four.
        /// </summary>
        public static List<RoadConnector> Detect(Vec3 min, Vec3 max, Func<Vec3, float, (Vec3 point, Vec3 normal)?> castDown)
        {
            var list = new List<RoadConnector>();
            if (castDown == null) return list;
            float top = max.Y + 1f, length = (max.Y - min.Y) + 2f;
            for (int a = 0; a <= 2; a += 2)
            {
                int b = 2 - a;
                float lenA = Get(max, a) - Get(min, a);
                float halfB = (Get(max, b) - Get(min, b)) / 2f;
                if (lenA <= 0.05f || halfB <= 0.025f) continue;
                float inset1 = Math.Max(0.05f, 0.03f * lenA), inset2 = Math.Max(0.3f, 0.15f * lenA);
                if (inset2 >= lenA / 2f) inset2 = lenA / 2f;
                if (inset1 >= inset2) inset1 = inset2 / 3f;
                float midB = (Get(max, b) + Get(min, b)) / 2f;
                for (int s = -1; s <= 1; s += 2)
                {
                    float edge = s > 0 ? Get(max, a) : Get(min, a);
                    var o1 = Set(Set(new Vec3(0f, top, 0f), a, edge - s * inset1), b, midB);
                    var o2 = Set(Set(new Vec3(0f, top, 0f), a, edge - s * inset2), b, midB);
                    var h1 = castDown(o1, length);
                    var h2 = castDown(o2, length);
                    if (!h1.HasValue || !h2.HasValue) continue;
                    var n = Norm(h1.Value.normal);
                    if (n.Y < MinUp) continue;
                    if (Math.Abs(Get(n, b)) > MaxCrossSlope) continue; // leans sideways: a side, not an end
                    var p1 = h1.Value.point;
                    var p2 = h2.Value.point;
                    var d = p1 - p2; // outward along the surface
                    float da = Get(d, a);
                    if (Math.Abs(da) < 1e-4f) continue;
                    var outDir = Norm(new Vec3(a == 0 ? da : 0f, d.Y, a == 2 ? da : 0f));
                    // Extrapolate the surface from p1 to the edge.
                    float k = (edge - Get(p1, a)) / da;
                    var pos = Set(p1 + Mul(new Vec3(a == 0 ? da : 0f, d.Y, a == 2 ? da : 0f), k), b, midB);
                    // The normal at the edge: perpendicular to the travel direction, in the plane of travel and up.
                    var across = Set(default, b, 1f);
                    var up = Norm(Cross(outDir, across));
                    if (Dot(up, n) < 0f) up = Mul(up, -1f);
                    list.Add(new RoadConnector(pos, outDir, up, halfB));
                }
            }
            return list;
        }

        /// <summary>
        /// The pose that joins the moving piece to the nearest target road end: one of its connectors lands on the
        /// target connector, its outward direction points back into the target (continuing the road), its surface
        /// normal matches. Candidates: every moving connector against every target connector within
        /// <paramref name="reach"/> (connector points, current pose); the cost is the distance plus
        /// <see cref="DegreeCost"/> per degree of rotation, so forwards or reversed is whichever turns less.
        /// The returned fit's face is the target edge (centre, travel direction, half width across, a thin height).
        /// </summary>
        public static AnchorFit? Connect(Vec3 pos, Quat rot, IReadOnlyList<RoadConnector> moving, IReadOnlyList<ConnectedPiece> targets, float reach = Snap.AnchorReach)
        {
            if (moving == null || moving.Count == 0 || targets == null) return null;
            AnchorFit? best = null;
            float bestCost = float.MaxValue;
            for (int ti = 0; ti < targets.Count; ti++)
            {
                var t = targets[ti];
                foreach (var tc in t.Connectors)
                {
                    var P = t.Pos + t.Rot * tc.Pos;
                    var T = Norm(t.Rot * tc.Out);
                    var N = Norm(t.Rot * tc.Up);
                    foreach (var mc in moving)
                    {
                        var cur = pos + rot * mc.Pos;
                        float dist = Len(cur - P);
                        if (dist > reach) continue;
                        // newRot * mc.Out = -T, newRot * mc.Up = N.
                        var newRot = Quat.LookRotation(Mul(T, -1f), N) * Quat.LookRotation(mc.Out, mc.Up).Inverse();
                        float cost = dist + DegreeCost * Quat.Angle(rot, newRot);
                        if (cost >= bestCost) continue;
                        bestCost = cost;
                        var newPos = P - newRot * mc.Pos;
                        var across = Norm(Cross(N, T));
                        best = new AnchorFit(newPos, newRot, ti, P, T, Mul(across, tc.HalfWidth), Mul(N, 0.06f), dist);
                    }
                }
            }
            return best;
        }

        // ---- small vector helpers (Vec3 is a plain value type)
        private static float Get(Vec3 v, int i) => i == 0 ? v.X : i == 1 ? v.Y : v.Z;
        private static Vec3 Set(Vec3 v, int i, float x) => i == 0 ? new Vec3(x, v.Y, v.Z) : i == 1 ? new Vec3(v.X, x, v.Z) : new Vec3(v.X, v.Y, x);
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
}
