using System;
using System.Collections.Generic;
using MapMaker.Format.Editing;
using Xunit;

namespace MapMaker.Format.Tests.Editing
{
    /// <summary>E8 anchor snap by faces (<see cref="FaceSnap"/>): planar faces from a mesh, lowest corners joined.</summary>
    public class FaceSnapTests
    {
        private static readonly Vec3 X = new Vec3(1, 0, 0), Y = new Vec3(0, 1, 0), Z = new Vec3(0, 0, 1);

        private static void Near(Vec3 e, Vec3 a, float tol = 2e-3f) =>
            Assert.True(Math.Abs(e.X - a.X) <= tol && Math.Abs(e.Y - a.Y) <= tol && Math.Abs(e.Z - a.Z) <= tol, $"expected {e}, got {a}");

        // A box mesh (8 corners, 12 triangles wound outward), each vertex mapped by f (pose-frame transform).
        private static (List<Vec3> v, List<int> t) BoxMesh(Vec3 min, Vec3 max, Func<Vec3, Vec3> f = null, int split = 1)
        {
            f ??= p => p;
            var v = new List<Vec3>();
            var t = new List<int>();
            var c = new Vec3((min.X + max.X) / 2, (min.Y + max.Y) / 2, (min.Z + max.Z) / 2);
            Vec3 P(float a, float b, int axis, float k)
            {
                float[] q = new float[3];
                int u = (axis + 1) % 3, w = (axis + 2) % 3;
                q[axis] = k;
                q[u] = Lerp(Get(min, u), Get(max, u), a);
                q[w] = Lerp(Get(min, w), Get(max, w), b);
                return new Vec3(q[0], q[1], q[2]);
            }
            for (int axis = 0; axis < 3; axis++)
                foreach (float k in new[] { Get(min, axis), Get(max, axis) })
                    for (int i = 0; i < split; i++)
                        for (int j = 0; j < split; j++)
                        {
                            float a0 = (float)i / split, a1 = (float)(i + 1) / split, b0 = (float)j / split, b1 = (float)(j + 1) / split;
                            var quad = new[] { P(a0, b0, axis, k), P(a1, b0, axis, k), P(a1, b1, axis, k), P(a0, b1, axis, k) };
                            var outward = Set(default, axis, k > Get(c, axis) ? 1 : -1);
                            AddTri(v, t, quad[0], quad[1], quad[2], outward, f);
                            AddTri(v, t, quad[0], quad[2], quad[3], outward, f);
                        }
            return (v, t);
        }

        private static void AddTri(List<Vec3> v, List<int> t, Vec3 a, Vec3 b, Vec3 c, Vec3 outward, Func<Vec3, Vec3> f)
        {
            if (V3.Dot(V3.Cross(b - a, c - a), outward) < 0) (b, c) = (c, b);
            int n = v.Count;
            v.Add(f(a)); v.Add(f(b)); v.Add(f(c));
            t.Add(n); t.Add(n + 1); t.Add(n + 2);
        }

        private static float Lerp(float a, float b, float k) => a + (b - a) * k;
        private static float Get(Vec3 v, int i) => i == 0 ? v.X : i == 1 ? v.Y : v.Z;
        private static Vec3 Set(Vec3 v, int i, float x) => i == 0 ? new Vec3(x, v.Y, v.Z) : i == 1 ? new Vec3(v.X, x, v.Z) : new Vec3(v.X, v.Y, x);

        private static List<FacePatch> Faces((List<Vec3> v, List<int> t) m) => FaceSnap.FromMesh(m.v, m.t);

        private static AnchorFit JoinOne(Vec3 pos, Quat rot, List<FacePatch> moving, FacedPiece target)
        {
            var fit = FaceSnap.Join(pos, rot, moving, new[] { target });
            Assert.True(fit.HasValue, "expected a fit");
            return fit.Value;
        }

        [Fact]
        public void Box_mesh_gives_six_merged_faces_and_drops_tiny_ones()
        {
            var m = BoxMesh(new Vec3(0, 0, 0), new Vec3(2, 1, 4), split: 3); // each side split into 18 triangles
            var faces = Faces(m);
            Assert.Equal(6, faces.Count);
            var top = faces.Find(f => V3.Dot(f.Normal, Y) > 0.99f);
            Near(new Vec3(1, 1, 2), top.Centre);
            Assert.True(Math.Abs(top.Area - 8f) < 1e-3f);
            Assert.True(Math.Abs(V3.Dot(top.Axis, Z)) > 0.99f, "dominant edge runs along the long side");
            Assert.True(Math.Abs(top.HalfLength - 2f) < 1e-3f && Math.Abs(top.HalfWidth - 1f) < 1e-3f);

            // A sliver box next to it: its faces are below the minimum area and are dropped.
            var sliver = BoxMesh(new Vec3(5, 0, 0), new Vec3(5.05f, 0.05f, 0.05f));
            m.t.AddRange(sliver.t.ConvertAll(i => i + m.v.Count));
            m.v.AddRange(sliver.v);
            Assert.Equal(6, Faces(m).Count);
        }

        [Fact]
        public void Lowest_corner_ties_break_on_the_horizontal_side()
        {
            var faces = Faces(BoxMesh(new Vec3(0, 0, 0), new Vec3(2, 1, 4)));
            var front = faces.Find(f => V3.Dot(f.Normal, Z) > 0.99f); // corners (0|2, 0|1, 4)
            var side = FaceSnap.SideOf(Z, front.Axis);
            Near(new Vec3(0, 0, 4), FaceSnap.LowestCorner(front, default, Quat.Identity, side));
            // Tilted a little about Z, the lowest corner is the one that dropped, whatever the side.
            var tilt = Quat.AngleAxis(-5f, Z); // the x = 2 end drops
            var low = FaceSnap.LowestCorner(front, default, tilt, side);
            Near(tilt * new Vec3(2, 0, 4), low);
        }

        [Fact]
        public void Closest_lowest_corners_win_and_different_sizes_align_at_the_base()
        {
            // A tall target (1 x 4 x 1) and a small cube (0.6) beside its +X face, gapped and raised.
            var target = new FacedPiece(default, Quat.Identity, Faces(BoxMesh(new Vec3(0, 0, 0), new Vec3(1, 4, 1))));
            var moving = Faces(BoxMesh(new Vec3(0, 0, 0), new Vec3(0.6f, 0.6f, 0.6f)));
            var fit = JoinOne(new Vec3(1.2f, 0.5f, 0.2f), Quat.Identity, moving, target);
            Assert.True(Quat.Angle(Quat.Identity, fit.Rot) < 0.1f, $"no turn needed, got {Quat.Angle(Quat.Identity, fit.Rot)}");
            // Flush against x = 1, bottom on y = 0, level edge tie on the same side as the target's (its z = 1 corner).
            Near(new Vec3(1f, 0f, 0.4f), fit.Pos);
            Near(X, fit.FaceNormal);
            Near(new Vec3(1f, 2f, 0.5f), fit.FaceCentre);
        }

        [Fact]
        public void Faces_turn_opposite_and_lowest_corners_coincide_for_yawed_pieces()
        {
            var mesh = Faces(BoxMesh(new Vec3(0, 0, 0), new Vec3(2, 1, 4)));
            var tRot = Quat.AngleAxis(30f, Y);
            var tPos = new Vec3(5, 1, -2);
            var target = new FacedPiece(tPos, tRot, mesh);
            // Behind its +Z face, yawed 12° off and lifted.
            var start = tPos + tRot * new Vec3(0.1f, 0.3f, 4.4f);
            var fit = JoinOne(start, Quat.AngleAxis(42f, Y), mesh, target);
            Assert.True(Quat.Angle(tRot, fit.Rot) < 0.1f, $"turned to the target's heading, off by {Quat.Angle(tRot, fit.Rot)}");
            Near(tPos + tRot * new Vec3(0, 0, 4), fit.Pos);
            Near(tRot * Z, fit.FaceNormal);
        }

        [Fact]
        public void Twist_is_the_smallest_that_lines_the_edges_up()
        {
            var mesh = Faces(BoxMesh(new Vec3(0, 0, 0), new Vec3(2, 1, 4)));
            var target = new FacedPiece(default, Quat.Identity, mesh);
            // Twisted 30° about the face normal: back to square (-30°), not over to 180° (+150°).
            var fit = JoinOne(new Vec3(0.2f, 0.1f, 4.3f), Quat.AngleAxis(30f, Z), mesh, target);
            Assert.True(Quat.Angle(Quat.Identity, fit.Rot) < 0.1f, $"got {Quat.Angle(Quat.Identity, fit.Rot)}");
            Near(new Vec3(0, 0, 4), fit.Pos);
            // Twisted 150°: on over to 180° (upside down, edges parallel), occupying the same footprint.
            fit = JoinOne(new Vec3(1.8f, 0.9f, 4.3f), Quat.AngleAxis(150f, Z), mesh, target);
            Assert.True(Quat.Angle(Quat.AngleAxis(180f, Z), fit.Rot) < 0.1f, $"got {Quat.Angle(Quat.AngleAxis(180f, Z), fit.Rot)}");
            Near(new Vec3(2, 1, 4), fit.Pos);
        }

        // A 45° slope slab (2 wide, 0.5 thick, 4 long) rising along +Z, with an offset pivot, at a scale.
        private static List<FacePatch> Slope(float widthScale = 1f)
        {
            var tilt = Quat.AngleAxis(-45f, X);
            var pivot = new Vec3(0.3f, 0.2f, -0.5f);
            return Faces(BoxMesh(new Vec3(-1, 0, 0), new Vec3(1, 0.5f, 4), p => tilt * new Vec3(p.X * widthScale, p.Y, p.Z) + pivot));
        }

        [Theory]
        [InlineData(1f)]
        [InlineData(1.5f)]
        public void Two_slopes_join_end_cap_to_end_cap_into_one_slope(float widthScale)
        {
            var faces = Slope(widthScale);
            var tRot = Quat.AngleAxis(-20f, Y);
            var tPos = new Vec3(3, 2, 1);
            var target = new FacedPiece(tPos, tRot, faces);
            var run = Quat.AngleAxis(-45f, X) * new Vec3(0, 0, 4); // one slab along the slope
            var start = tPos + tRot * (run + new Vec3(0.15f, 0.2f, 0.25f));
            var fit = JoinOne(start, Quat.AngleAxis(-28f, Y) * Quat.AngleAxis(4f, X), faces, target);
            Assert.True(Quat.Angle(tRot, fit.Rot) < 0.1f, $"same heading and pitch, off by {Quat.Angle(tRot, fit.Rot)}");
            Near(tPos + tRot * run, fit.Pos);
            // The face matched is the upper end cap, square to the slope.
            Near(V3.Norm(tRot * run), fit.FaceNormal);
        }

        [Fact]
        public void Slopes_of_different_widths_still_chain_along_the_slope()
        {
            var tRot = Quat.Identity;
            var target = new FacedPiece(default, tRot, Slope(1.5f));
            var moving = Slope(1f);
            var run = Quat.AngleAxis(-45f, X) * new Vec3(0, 0, 4);
            var fit = JoinOne(run + new Vec3(0.2f, 0.1f, 0.1f), Quat.Identity, moving, target);
            Assert.True(Quat.Angle(tRot, fit.Rot) < 0.1f);
            // Lowest corners together: the narrow slab sits on the target's low-x edge, continuing the slope.
            var shift = fit.Pos - run;
            Assert.True(Math.Abs(shift.Y) < 2e-3f && Math.Abs(shift.Z) < 2e-3f, $"along-slope offset {shift}");
            Assert.True(Math.Abs(shift.X + 0.5f) < 2e-3f, $"low-x edges together (-1.5 vs -1), got {shift.X}");
        }

        [Fact]
        public void Nothing_within_reach_or_facing_gives_no_fit()
        {
            var mesh = Faces(BoxMesh(new Vec3(0, 0, 0), new Vec3(1, 1, 1)));
            var target = new FacedPiece(default, Quat.Identity, mesh);
            Assert.False(FaceSnap.Join(new Vec3(20, 0, 0), Quat.Identity, mesh, new[] { target }).HasValue);
            Assert.False(FaceSnap.Join(default, Quat.Identity, new List<FacePatch>(), new[] { target }).HasValue);
        }

        [Fact]
        public void Box_faces_fallback_matches_the_mesh_faces()
        {
            var fromBox = FaceSnap.FromBox(new Vec3(0, 0, 0), new Vec3(2, 1, 4));
            var fromMesh = Faces(BoxMesh(new Vec3(0, 0, 0), new Vec3(2, 1, 4)));
            Assert.Equal(6, fromBox.Count);
            foreach (var b in fromBox)
            {
                var m = fromMesh.Find(f => V3.Dot(f.Normal, b.Normal) > 0.99f);
                Near(m.Centre, b.Centre);
                Assert.True(Math.Abs(m.Area - b.Area) < 1e-3f);
            }
        }

        // ---------------------------------------------------------------- joint faces

        [Fact]
        public void Joint_faces_keep_all_six_box_faces()
        {
            var faces = Faces(BoxMesh(new Vec3(0, 0, 0), new Vec3(2, 1, 4)));
            Assert.Equal(6, FaceSnap.JointFaces(faces).Count);
        }

        [Fact]
        public void Joint_faces_drop_inner_faces()
        {
            // A road with one border: the road's top beside the border is not on the piece's bounds.
            var m = BoxMesh(new Vec3(0, 0, 0), new Vec3(10, 1, 10));
            var border = BoxMesh(new Vec3(0, 1, 0), new Vec3(10, 2, 1));
            m.t.AddRange(border.t.ConvertAll(i => i + m.v.Count));
            m.v.AddRange(border.v);
            var joint = FaceSnap.JointFaces(Faces(m));
            Assert.DoesNotContain(joint, f => f.Normal.Y > 0.99f && Math.Abs(f.Centre.Y - 1f) < 1e-3f);
            Assert.Contains(joint, f => f.Normal.Y > 0.99f && Math.Abs(f.Centre.Y - 2f) < 1e-3f);
            Assert.Contains(joint, f => f.Normal.X > 0.99f && Math.Abs(f.Centre.X - 10f) < 1e-3f);
            Assert.Contains(joint, f => f.Normal.X < -0.99f && Math.Abs(f.Centre.X) < 1e-3f);
        }

        [Fact]
        public void Joint_faces_drop_angled_faces()
        {
            var joint = FaceSnap.JointFaces(Slope());
            Assert.DoesNotContain(joint, f => Math.Abs(Math.Abs(f.Normal.Y) - 0.707f) < 0.01f);
            Assert.Contains(joint, f => f.Normal.X > 0.99f);
            Assert.Contains(joint, f => f.Normal.X < -0.99f);
        }

        [Fact]
        public void No_joint_face_falls_back_to_the_largest_eight()
        {
            var turn = Quat.AngleAxis(30f, Y) * Quat.AngleAxis(30f, X);
            var joint = FaceSnap.JointFaces(Faces(BoxMesh(new Vec3(0, 0, 0), new Vec3(2, 1, 4), p => turn * p)));
            Assert.Equal(6, joint.Count);
            for (int i = 1; i < joint.Count; i++) Assert.True(joint[i - 1].Area >= joint[i].Area - 1e-4f, "largest first");
        }

        [Fact]
        public void Joint_faces_keep_both_end_caps_of_a_ray_faced_curve()
        {
            // A quarter ring (radii 12-20 m, 1 m thick) as nine convex 10° segments. The rectangle around its curved top
            // sticks out past both end caps, so the bounds must come from the surface itself.
            var segments = new List<(Vec3 n, float d)>[9];
            float half = (float)Math.Cos(5 * Math.PI / 180);
            for (int i = 0; i < segments.Length; i++)
            {
                double a0 = i * 10 * Math.PI / 180, a1 = (i + 1) * 10 * Math.PI / 180, m = (a0 + a1) / 2;
                var mid = new Vec3((float)Math.Cos(m), 0, (float)Math.Sin(m));
                segments[i] = new List<(Vec3, float)>
                {
                    (new Vec3((float)Math.Sin(a0), 0, -(float)Math.Cos(a0)), 0f), (new Vec3(-(float)Math.Sin(a1), 0, (float)Math.Cos(a1)), 0f),
                    (mid, 20 * half), (V3.Mul(mid, -1f), -12 * half), (Y, 1f), (V3.Mul(Y, -1f), 0f),
                };
            }
            var joint = FaceSnap.JointFaces(FaceSnap.FromRays(new Vec3(0, 0, 0), new Vec3(20, 1, 20), ConvexCaster(segments)));
            Assert.Contains(joint, f => f.Normal.Z < -0.99f && Math.Abs(f.Centre.Z) < 1e-2f);
            Assert.Contains(joint, f => f.Normal.X < -0.99f && Math.Abs(f.Centre.X) < 1e-2f);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Long_road_keeps_both_end_caps(bool rays)
        {
            // Each cap (10 m²) is under 1% of the top (2000 m²).
            Vec3 min = new Vec3(-5, 0, 0), max = new Vec3(5, 1, 200);
            var faces = rays ? FaceSnap.FromRays(min, max, BoxCaster((Quat.Identity, default, min, max))) : Faces(BoxMesh(min, max));
            var joint = FaceSnap.JointFaces(faces);
            Assert.Contains(joint, f => f.Normal.Z < -0.99f && Math.Abs(f.Centre.Z) < 1e-2f);
            Assert.Contains(joint, f => f.Normal.Z > 0.99f && Math.Abs(f.Centre.Z - 200f) < 1e-2f);
        }

        [Fact]
        public void Small_faces_inside_the_bounds_are_still_dropped()
        {
            // A 0.5 m cube on a 100 x 10 road, lower than the kerb beside it: over MinArea, under 1%, not on the bounds.
            var m = BoxMesh(new Vec3(0, 0, 0), new Vec3(10, 1, 100));
            foreach (var extra in new[] { BoxMesh(new Vec3(4, 1, 50), new Vec3(4.5f, 1.5f, 50.5f)), BoxMesh(new Vec3(0, 1, 0), new Vec3(1, 3, 100)) })
            {
                m.t.AddRange(extra.t.ConvertAll(i => i + m.v.Count));
                m.v.AddRange(extra.v);
            }
            Assert.DoesNotContain(Faces(m), f => Math.Abs(f.Area - 0.25f) < 1e-3f);
        }

        // ---------------------------------------------------------------- faces from ray hits (unreadable meshes)

        // An analytic ray cast against oriented boxes (world = rot * local + offset): the nearest entry hit and its normal.
        private static FaceSnap.SurfaceCast BoxCaster(params (Quat rot, Vec3 offset, Vec3 min, Vec3 max)[] boxes) => (o, d, len) =>
        {
            float bestT = float.MaxValue;
            Vec3 bestN = default;
            foreach (var b in boxes)
            {
                var inv = b.rot.Inverse();
                var lo = inv * (o - b.offset);
                var ld = inv * d;
                float t0 = float.MinValue, t1 = float.MaxValue;
                Vec3 n = default;
                bool miss = false;
                for (int a = 0; a < 3 && !miss; a++)
                {
                    float oa = Get(lo, a), da = Get(ld, a), mn = Get(b.min, a), mx = Get(b.max, a);
                    if (Math.Abs(da) < 1e-9f) { if (oa < mn || oa > mx) miss = true; continue; }
                    float ta = (mn - oa) / da, tb = (mx - oa) / da;
                    var na = Set(default, a, -1f);
                    if (ta > tb) { (ta, tb) = (tb, ta); na = Set(default, a, 1f); }
                    if (ta > t0) { t0 = ta; n = na; }
                    t1 = Math.Min(t1, tb);
                }
                if (miss || t0 > t1 || t0 < 0 || t0 > len) continue;
                if (t0 < bestT) { bestT = t0; bestN = b.rot * n; }
            }
            if (bestT == float.MaxValue) return null;
            return (o + V3.Mul(d, bestT), bestN);
        };

        private static (Vec3 min, Vec3 max) Bounds(Quat rot, Vec3 offset, Vec3 min, Vec3 max)
        {
            var lo = new Vec3(float.MaxValue, float.MaxValue, float.MaxValue);
            var hi = new Vec3(float.MinValue, float.MinValue, float.MinValue);
            for (int i = 0; i < 8; i++)
            {
                var c = rot * new Vec3((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z) + offset;
                lo = new Vec3(Math.Min(lo.X, c.X), Math.Min(lo.Y, c.Y), Math.Min(lo.Z, c.Z));
                hi = new Vec3(Math.Max(hi.X, c.X), Math.Max(hi.Y, c.Y), Math.Max(hi.Z, c.Z));
            }
            return (lo, hi);
        }

        // The slope slab of Slope(), as ray faces.
        private static List<FacePatch> RaySlope(float widthScale = 1f)
        {
            var tilt = Quat.AngleAxis(-45f, X);
            var pivot = new Vec3(0.3f, 0.2f, -0.5f);
            var min = new Vec3(-widthScale, 0, 0);
            var max = new Vec3(widthScale, 0.5f, 4);
            var bb = Bounds(tilt, pivot, min, max);
            return FaceSnap.FromRays(bb.min, bb.max, BoxCaster((tilt, pivot, min, max)));
        }

        [Fact]
        public void Ray_hits_on_a_box_cluster_into_its_six_faces()
        {
            var faces = FaceSnap.FromRays(new Vec3(0, 0, 0), new Vec3(2, 1, 4), BoxCaster((Quat.Identity, default, new Vec3(0, 0, 0), new Vec3(2, 1, 4))));
            var mesh = Faces(BoxMesh(new Vec3(0, 0, 0), new Vec3(2, 1, 4)));
            Assert.Equal(6, faces.Count);
            foreach (var m in mesh)
            {
                var r = faces.Find(f => V3.Dot(f.Normal, m.Normal) > 0.999f);
                Assert.NotNull(r);
                Near(m.Centre, r.Centre);
                Assert.True(Math.Abs(m.HalfLength - r.HalfLength) < 2e-3f && Math.Abs(m.HalfWidth - r.HalfWidth) < 2e-3f, $"extents {r.HalfLength}x{r.HalfWidth} vs {m.HalfLength}x{m.HalfWidth}");
                Assert.True(Math.Abs(m.Area - r.Area) / m.Area < 0.02f, $"area {r.Area} vs {m.Area}");
            }
        }

        [Fact]
        public void Ray_hits_on_a_slope_give_its_sloped_top_bottom_end_caps_and_sides()
        {
            var faces = RaySlope();
            var mesh = Slope();
            Assert.Equal(6, faces.Count);
            foreach (var m in mesh)
            {
                var r = faces.Find(f => V3.Dot(f.Normal, m.Normal) > 0.999f);
                Assert.NotNull(r);
                Near(m.Centre, r.Centre);
                Assert.True(Math.Abs(m.HalfLength - r.HalfLength) < 2e-3f && Math.Abs(m.HalfWidth - r.HalfWidth) < 2e-3f, $"extents {r.HalfLength}x{r.HalfWidth} vs {m.HalfLength}x{m.HalfWidth}");
            }
        }

        [Fact]
        public void Ray_faces_drop_tiny_clusters()
        {
            var cast = BoxCaster((Quat.Identity, default, new Vec3(0, 0, 0), new Vec3(4, 1, 4)), (Quat.Identity, default, new Vec3(1.9f, 1f, 1.9f), new Vec3(2.0f, 1.1f, 2.0f)));
            var faces = FaceSnap.FromRays(new Vec3(0, 0, 0), new Vec3(4, 1.1f, 4), cast);
            Assert.DoesNotContain(faces, f => f.Area < FaceSnap.MinArea);
        }

        [Theory]
        [InlineData(1f)]
        [InlineData(1.5f)]
        public void Ray_faced_slopes_chain_into_one_slope(float widthScale)
        {
            var faces = RaySlope(widthScale);
            var tRot = Quat.AngleAxis(35f, Y);
            var tPos = new Vec3(-4, 3, 7);
            var target = new FacedPiece(tPos, tRot, faces);
            var run = Quat.AngleAxis(-45f, X) * new Vec3(0, 0, 4);
            var start = tPos + tRot * (run + new Vec3(-0.2f, 0.3f, 0.2f));
            var fit = JoinOne(start, Quat.AngleAxis(27f, Y), faces, target);
            Assert.True(Quat.Angle(tRot, fit.Rot) < 0.1f, $"off by {Quat.Angle(tRot, fit.Rot)}");
            Near(tPos + tRot * run, fit.Pos, 3e-3f);
        }

        // ---------------------------------------------------------------- choosing: distance plus a turn cost

        private static readonly Vec3 Run = Quat.AngleAxis(-45f, X) * new Vec3(0, 0, 4);
        private static readonly Vec3 Up45 = V3.Norm(Quat.AngleAxis(-45f, X) * new Vec3(0, 0, 1));

        [Theory]
        [InlineData(false, 1.0f, 0.3f)]
        [InlineData(false, 2.5f, -0.4f)]
        [InlineData(true, 1.5f, 0.6f)]
        [InlineData(true, 3.0f, 0.0f)]
        public void Same_orientation_ghost_past_the_top_end_continues_the_slope(bool rays, float past, float lift)
        {
            var faces = rays ? RaySlope() : Slope();
            var tRot = Quat.AngleAxis(180f, Y); // as placed in the game test
            var target = new FacedPiece(default, tRot, faces);
            var start = tRot * (Run + V3.Mul(Up45, past) + new Vec3(0.2f, lift, 0));
            var fit = FaceSnap.Join(start, tRot, faces, new[] { target }, FaceSnap.MaxDistance, out var info);
            Assert.True(fit.HasValue);
            Assert.True(info.RotationDeg < 0.1f, $"turn {info.RotationDeg}");
            Near(tRot * Run, fit.Value.Pos, 3e-3f);
            Near(tRot * Up45, fit.Value.FaceNormal);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Same_orientation_ghost_before_the_low_end_leads_into_the_slope(bool rays)
        {
            var faces = rays ? RaySlope() : Slope();
            var tRot = Quat.AngleAxis(180f, Y);
            var target = new FacedPiece(default, tRot, faces);
            var start = tRot * (V3.Mul(Run, -1f) - V3.Mul(Up45, 1.5f) + new Vec3(-0.3f, 0.2f, 0));
            var fit = FaceSnap.Join(start, tRot, faces, new[] { target }, FaceSnap.MaxDistance, out var info);
            Assert.True(fit.HasValue);
            Assert.True(info.RotationDeg < 0.1f, $"turn {info.RotationDeg}");
            Near(tRot * V3.Mul(Run, -1f), fit.Value.Pos, 3e-3f);
        }

        [Fact]
        public void A_joint_needing_no_turn_beats_a_closer_one_at_45_degrees()
        {
            var faces = Slope();
            var target = new FacedPiece(default, Quat.Identity, faces);
            // The ghost lined up 1.5 m past the top end.
            var start = Run + V3.Mul(Up45, 1.5f);
            // A big plate whose top face's lowest corner touches the ghost's underside lowest corner: the closest pair,
            // but it needs a 45° turn, while the slope's end cap (over 1 m off) needs none.
            var under = faces.Find(f => V3.Dot(f.Normal, Quat.AngleAxis(-45f, X) * V3.Mul(Y, -1f)) > 0.99f);
            var uLow = FaceSnap.LowestCorner(under, start, Quat.Identity, FaceSnap.SideOf(under.Normal, under.Axis));
            var plateFaces = Faces(BoxMesh(new Vec3(-2, -0.5f, -2), new Vec3(2, 0, 2)));
            var plateTop = plateFaces.Find(f => f.Normal.Y > 0.99f);
            var pLow = FaceSnap.LowestCorner(plateTop, default, Quat.Identity, FaceSnap.SideOf(Y, plateTop.Axis));
            var plate = new FacedPiece(uLow - pLow, Quat.Identity, plateFaces);
            var fit = FaceSnap.Join(start, Quat.Identity, faces, new[] { plate, target }, FaceSnap.MaxDistance, out var info);
            Assert.True(fit.HasValue);
            Assert.Equal(1, fit.Value.Target); // the slope
            Assert.True(info.RotationDeg < 0.1f, $"turn {info.RotationDeg}");
        }

        // A 2 x 1 face looking +Z, and a single-face target looking back at it, yawed, its lowest corner `gap` m below.
        private static FacedPiece Facing(float yaw, float gap)
        {
            var moving = FaceSnap.FromBox(new Vec3(-1, 0, -1), new Vec3(1, 1, 0)).Find(f => f.Normal.Z > 0.99f);
            var face = FaceSnap.FromBox(new Vec3(-1, 0, 0), new Vec3(1, 1, 1)).Find(f => f.Normal.Z < -0.99f);
            var rot = Quat.AngleAxis(yaw, Y);
            var side = FaceSnap.SideOf(rot * face.Normal, rot * face.Axis);
            var meet = FaceSnap.LowestCorner(moving, default, Quat.Identity, side) - FaceSnap.LowestCorner(face, default, rot, side);
            return new FacedPiece(meet - new Vec3(0, gap, 0), rot, new[] { face });
        }

        private static (int target, JoinInfo info) JoinFacing(params FacedPiece[] targets)
        {
            var moving = new[] { FaceSnap.FromBox(new Vec3(-1, 0, -1), new Vec3(1, 1, 0)).Find(f => f.Normal.Z > 0.99f) };
            var fit = FaceSnap.Join(default, Quat.Identity, moving, targets, FaceSnap.MaxDistance, out var info);
            Assert.True(fit.HasValue);
            return (fit.Value.Target, info);
        }

        [Fact]
        public void A_smaller_turn_beats_a_slightly_closer_pair()
        {
            var (target, info) = JoinFacing(Facing(45f, 0.1f), Facing(0f, 0.4f));
            Assert.Equal(1, target);
            Assert.True(Math.Abs(info.Distance - 0.4f) < 1e-3f && info.RotationDeg < 0.1f, $"{info.Distance} m, {info.RotationDeg}°");
            Assert.True(Math.Abs(info.Nearest - 0.1f) < 1e-3f, $"nearest {info.Nearest}");
        }

        [Fact]
        public void Turns_that_differ_only_by_noise_tie_and_the_closer_pair_wins()
        {
            var (target, _) = JoinFacing(Facing(0f, 0.4f), Facing(0.2f, 0.1f));
            Assert.Equal(1, target);
        }

        [Fact]
        public void A_much_closer_pair_beats_a_smaller_turn()
        {
            var (target, info) = JoinFacing(Facing(0f, 3.0f), Facing(45f, 0.1f));
            Assert.Equal(1, target);
            Assert.True(Math.Abs(info.Distance - 0.1f) < 1e-3f && Math.Abs(info.RotationDeg - 45f) < 0.1f, $"{info.Distance} m, {info.RotationDeg}°");
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Reversed_ghost_can_reach_the_top_end_cap(bool rays)
        {
            var faces = rays ? RaySlope() : Slope();
            var target = new FacedPiece(default, Quat.Identity, faces);
            var ghostRot = Quat.AngleAxis(180f, Y);
            // Its high end a metre and a half past the target's high end (a peak, as dropped in the game).
            var start = new Vec3(0.6f, 0f, 6.2f);
            var choices = FaceSnap.Rank(start, ghostRot, faces, new[] { target }, FaceSnap.MaxDistance, float.PositiveInfinity, out var info);
            Assert.True(choices.Exists(c => V3.Len(c.Fit.FaceNormal - Up45) <= 2e-3f && c.RotationDeg <= FaceSnap.MaxRotation),
                $"no choice on the top end cap among {choices.Count}; pairs {info.Pairs} nearest {info.Nearest}");
        }

        // ---------------------------------------------------------------- R004-like: a sheared 10 m tile slope

        // A convex polyhedron given by its corner points (pose frame) and outward planes; analytic ray cast.
        private static FaceSnap.SurfaceCast ConvexCaster(params List<(Vec3 n, float d)>[] solids) => (o, dir, len) =>
        {
            float bestT = float.MaxValue;
            Vec3 bestN = default;
            foreach (var planes in solids)
            {
                float t0 = 0f, t1 = len;
                Vec3 n0 = default;
                bool miss = false;
                foreach (var (n, d) in planes)
                {
                    float denom = V3.Dot(n, dir), dist = d - V3.Dot(n, o);
                    if (Math.Abs(denom) < 1e-9f) { if (dist < 0) { miss = true; break; } continue; }
                    float t = dist / denom;
                    if (denom < 0) { if (t > t0) { t0 = t; n0 = n; } }
                    else t1 = Math.Min(t1, t);
                    if (t0 > t1) { miss = true; break; }
                }
                if (miss || n0.Equals(default(Vec3))) continue;
                if (t0 < bestT) { bestT = t0; bestN = n0; }
            }
            if (bestT == float.MaxValue) return null;
            return (o + V3.Mul(dir, bestT), bestN);
        };

        // Sheared slab: x in [-5, 5], z in [z0, z1], y from rise * (z - z0) / length to that + thickness; vertical end caps.
        private static List<(Vec3 n, float d)> ShearedSlab(float z0, float z1, float rise, float thick, float baseY = 0f, float riseAtZ0 = 0f)
        {
            float g = rise / 10f; // grade along z
            var up = V3.Norm(new Vec3(0, 1, -g));
            var down = V3.Mul(up, -1f);
            var top = new Vec3(0, baseY + riseAtZ0 + thick, z0);
            var bot = new Vec3(0, baseY + riseAtZ0, z0);
            return new List<(Vec3, float)>
            {
                (new Vec3(1, 0, 0), 5f), (new Vec3(-1, 0, 0), 5f),
                (new Vec3(0, 0, 1), z1), (new Vec3(0, 0, -1), -z0),
                (up, V3.Dot(up, top)), (down, V3.Dot(down, bot)),
            };
        }

        private static List<FacePatch> R004Faces(bool twoBoxes)
        {
            // 10 m footprint (pivot at the low end's centre), rising 5 m, 1 m thick, as a 50% grade.
            var cast = twoBoxes
                ? ConvexCaster(ShearedSlab(0, 5, 5, 1), ShearedSlab(5, 10, 5, 1, 0, 2.5f))
                : ConvexCaster(ShearedSlab(0, 10, 5, 1));
            return FaceSnap.FromRays(new Vec3(-5, 0, 0), new Vec3(5, 6, 10), cast);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void R004_ray_faces_are_top_bottom_two_vertical_caps_and_sides(bool twoBoxes)
        {
            var faces = R004Faces(twoBoxes);
            Assert.Equal(6, faces.Count);
            var lowCap = faces.Find(f => f.Normal.Z < -0.99f);
            var highCap = faces.Find(f => f.Normal.Z > 0.99f);
            Assert.NotNull(lowCap);
            Assert.NotNull(highCap);
            Near(new Vec3(0, 0.5f, 0), lowCap.Centre);
            Near(new Vec3(0, 5.5f, 10), highCap.Centre);
            Assert.True(Math.Abs(lowCap.HalfLength - 5f) < 2e-3f && Math.Abs(lowCap.HalfWidth - 0.5f) < 2e-3f, $"{lowCap.HalfLength}x{lowCap.HalfWidth}");
        }

        [Theory]
        [InlineData(false, 0f)]
        [InlineData(true, 0f)]
        [InlineData(false, 1f)]
        public void R004_ghost_ten_metres_past_the_low_end_takes_the_low_end_cap(bool twoBoxes, float lift)
        {
            // The game test: #27 at (-4, 31, 35) yawed 90°; the same piece 10 m further along the slope axis past the low
            // end, at the same height: its high end cap faces #27's low end cap, 5 m above it. #27's top face is a metre
            // closer to that cap but needs a 63° turn (not automatic), so the ghost joins the low end cap.
            var faces = R004Faces(twoBoxes);
            var rot = Quat.AngleAxis(90f, Y);
            var tPos = new Vec3(-4, 31, 35);
            var target = new FacedPiece(tPos, rot, faces);
            var start = tPos + rot * new Vec3(0, lift, -10f);
            var fit = FaceSnap.Join(start, rot, faces, new[] { target }, FaceSnap.MaxDistance, out var info);
            Assert.True(fit.HasValue, $"no fit: pairs {info.Pairs}, nearest {info.Nearest}");
            Assert.True(Math.Abs(info.Distance - (5f + lift)) < 1e-2f, $"distance {info.Distance}");
            Assert.True(info.RotationDeg < 0.1f, $"turn {info.RotationDeg}");
            Near(rot * new Vec3(0, 0, -1), fit.Value.FaceNormal);
        }

        [Fact]
        public void Pairs_over_the_turn_cap_never_snap()
        {
            // Only faces pointing the same way: every pair would need a 180° flip.
            var box = Faces(BoxMesh(new Vec3(0, 0, 0), new Vec3(2, 1, 4)));
            var front = new List<FacePatch> { box.Find(f => f.Normal.Z > 0.99f) };
            var target = new FacedPiece(default, Quat.Identity, front);
            var fit = FaceSnap.Join(new Vec3(0, 0, 2.5f), Quat.Identity, front, new[] { target }, FaceSnap.MaxDistance, out var info);
            Assert.False(fit.HasValue);
            Assert.True(info.Targets[0].OverCap == 1, info.Targets[0].ToString());
            Assert.Equal(0, info.Targets[0].Ok);
        }

        [Fact]
        public void Reach_grows_with_big_faces()
        {
            var small = Faces(BoxMesh(new Vec3(0, 0, 0), new Vec3(1, 1, 1)))[0];
            var cap = R004Faces(false).Find(f => f.Normal.Z < -0.99f); // 10 x 1
            Assert.Equal(FaceSnap.MaxDistance, FaceSnap.Reach(small, small));
            Assert.True(Math.Abs(FaceSnap.Reach(small, cap) - 1.2f * 2f * (float)Math.Sqrt(25 + 0.25)) < 1e-2f);
        }

        [Fact]
        public void Opposing_faces_measure_between_the_corners_that_meet()
        {
            // Two identical boxes 3 m apart along Z: the gap between the corners that meet is 3 m, not the 3.6 m diagonal.
            var box = Faces(BoxMesh(new Vec3(0, 0, 0), new Vec3(2, 1, 4)));
            var target = new FacedPiece(default, Quat.Identity, box);
            var fit = FaceSnap.Join(new Vec3(0, 0, 7f), Quat.Identity, box, new[] { target }, FaceSnap.MaxDistance, out var info);
            Assert.True(fit.HasValue);
            Assert.True(Math.Abs(info.Distance - 3f) < 1e-3f, $"distance {info.Distance}");
            Near(new Vec3(0, 0, 4), fit.Value.Pos);
        }

        // ---------------------------------------------------------------- ranked choices and cycling

        private static List<SnapChoice> RankFacing(float maxGap, params FacedPiece[] targets)
        {
            var moving = new[] { FaceSnap.FromBox(new Vec3(-1, 0, -1), new Vec3(1, 1, 0)).Find(f => f.Normal.Z > 0.99f) };
            return FaceSnap.Rank(default, Quat.Identity, moving, targets, FaceSnap.MaxDistance, maxGap, out _);
        }

        [Fact]
        public void Rank_orders_automatic_choices_by_distance_plus_turn()
        {
            var choices = RankFacing(float.PositiveInfinity, Facing(45f, 0.1f), Facing(0f, 1.0f));
            Assert.Equal(2, choices.Count);
            Assert.Equal(1, choices[0].Fit.Target);
            Assert.Equal(0, choices[1].Fit.Target);
            Assert.True(choices[0].Auto && choices[1].Auto);
            Assert.True(Math.Abs(choices[1].Score - 2.1f) < 0.01f, $"score {choices[1].Score}");
        }

        [Fact]
        public void Turns_over_45_degrees_are_listed_but_not_automatic()
        {
            var target = Facing(70f, 0.1f);
            var choices = RankFacing(float.PositiveInfinity, target);
            Assert.Single(choices);
            Assert.False(choices[0].Auto);
            var moving = new[] { FaceSnap.FromBox(new Vec3(-1, 0, -1), new Vec3(1, 1, 0)).Find(f => f.Normal.Z > 0.99f) };
            Assert.False(FaceSnap.Join(default, Quat.Identity, moving, new[] { target }).HasValue);
        }

        [Fact]
        public void Rank_drops_gaps_beyond_max_gap() => Assert.Empty(RankFacing(2f, Facing(0f, 3.0f)));

        [Fact]
        public void Max_gap_limits_the_gap_at_the_joint_not_how_far_the_pivot_moves()
        {
            // The end face is 25 m from the piece's pivot, so turning it 30° swings the pivot over 10 m for a 2 m gap.
            var end = FaceSnap.FromBox(new Vec3(-1, 0, -1), new Vec3(1, 1, 0)).Find(f => f.Normal.Z > 0.99f);
            var offset = new Vec3(0, 0, 25);
            var corners = new List<Vec3>();
            foreach (var c in end.Corners) corners.Add(c + offset);
            var moving = new[] { new FacePatch(end.Centre + offset, end.Normal, end.Axis, end.HalfLength, end.HalfWidth, end.Area, corners) };
            var start = new Vec3(0, 0, -25);
            var choices = FaceSnap.Rank(start, Quat.Identity, moving, new[] { Facing(30f, 2f) }, FaceSnap.MaxDistance, 10f, out _);
            var choice = Assert.Single(choices);
            Assert.True(Math.Abs(choice.Distance - 2f) < 1e-2f && Math.Abs(choice.RotationDeg - 30f) < 0.1f, $"{choice.Distance} m, {choice.RotationDeg}°");
            Assert.True(V3.Len(choice.Fit.Pos - start) > 10f, $"pivot moves {V3.Len(choice.Fit.Pos - start)} m");
        }

        [Fact]
        public void Rank_lists_automatic_choices_first_even_with_a_higher_score()
        {
            var choices = RankFacing(float.PositiveInfinity, Facing(70f, 0.1f), Facing(0f, 3.5f));
            Assert.Equal(2, choices.Count);
            Assert.Equal(1, choices[0].Fit.Target);
            Assert.True(choices[0].Auto && !choices[1].Auto);
            Assert.True(choices[1].Score < choices[0].Score, $"scores {choices[0].Score}, {choices[1].Score}");
        }

        [Fact]
        public void Rank_drops_duplicate_poses() => Assert.Single(RankFacing(float.PositiveInfinity, Facing(0f, 0.4f), Facing(0f, 0.4f)));

        [Fact]
        public void Rank_keeps_at_most_sixteen()
        {
            var targets = new FacedPiece[30];
            for (int i = 0; i < targets.Length; i++)
            {
                var f = Facing(0f, 0.1f);
                targets[i] = new FacedPiece(f.Pos - new Vec3(0, 0.05f * i, 0), f.Rot, f.Faces);
            }
            Assert.Equal(16, RankFacing(float.PositiveInfinity, targets).Count);
        }

        [Fact]
        public void Without_turning_the_rotation_is_kept_and_the_corners_meet()
        {
            var moving = FaceSnap.FromBox(new Vec3(-1, 0, -1), new Vec3(1, 1, 0)).Find(f => f.Normal.Z > 0.99f);
            var target = Facing(0f, 1f);
            var rot = Quat.AngleAxis(12f, Y);
            var choice = Assert.Single(FaceSnap.Rank(default, rot, new[] { moving }, new[] { target }, FaceSnap.MaxDistance, 10f, out _, turn: false));
            Assert.Equal(rot, choice.Fit.Rot);
            Assert.True(choice.Auto);
            Assert.Equal(0f, choice.RotationDeg);
            Assert.True(Math.Abs(choice.Score - (choice.Distance + FaceSnap.TurnCost * 12f / FaceSnap.AutoTurn)) < 0.01f, $"score {choice.Score}");
            var face = target.Faces[0];
            var side = FaceSnap.SideOf(target.Rot * face.Normal, target.Rot * face.Axis);
            Near(FaceSnap.LowestCorner(face, target.Pos, target.Rot, side), FaceSnap.LowestCorner(moving, choice.Fit.Pos, rot, side));
        }

        [Fact]
        public void Without_turning_a_joint_needing_70_degrees_is_not_listed()
        {
            var moving = new[] { FaceSnap.FromBox(new Vec3(-1, 0, -1), new Vec3(1, 1, 0)).Find(f => f.Normal.Z > 0.99f) };
            var targets = new[] { Facing(70f, 0.1f) };
            Assert.Single(FaceSnap.Rank(default, Quat.Identity, moving, targets, FaceSnap.MaxDistance, 10f, out _));
            Assert.Empty(FaceSnap.Rank(default, Quat.Identity, moving, targets, FaceSnap.MaxDistance, 10f, out _, turn: false));
        }

        [Fact]
        public void Without_turning_an_aligned_face_beats_an_equally_near_misaligned_one()
        {
            var moving = new[] { FaceSnap.FromBox(new Vec3(-1, 0, -1), new Vec3(1, 1, 0)).Find(f => f.Normal.Z > 0.99f) };
            var choices = FaceSnap.Rank(default, Quat.Identity, moving, new[] { Facing(30f, 1f), Facing(0f, 1f) }, FaceSnap.MaxDistance, 10f, out _, turn: false);
            Assert.Equal(1, choices[0].Fit.Target);
        }

        [Fact]
        public void Cycle_starts_on_the_automatic_choice_and_wraps()
        {
            var cycle = new SnapCycle();
            cycle.Reset(RankFacing(float.PositiveInfinity, Facing(0f, 0.1f), Facing(0f, 0.5f)));
            Assert.Equal(2, cycle.Choices.Count);
            Assert.Equal(0, cycle.Index);
            Assert.True(cycle.Next());
            Assert.Equal(1, cycle.Index);
            Assert.True(cycle.Next());
            Assert.Equal(0, cycle.Index);
        }

        [Fact]
        public void Cycle_without_automatic_choice_shows_nothing_until_next()
        {
            var cycle = new SnapCycle();
            cycle.Reset(RankFacing(float.PositiveInfinity, Facing(70f, 0.1f)));
            Assert.Null(cycle.Current);
            Assert.True(cycle.Next());
            Assert.NotNull(cycle.Current);
        }

        [Fact]
        public void Cycle_of_nothing_stays_empty()
        {
            var cycle = new SnapCycle();
            cycle.Reset(new List<SnapChoice>());
            Assert.False(cycle.Next());
            Assert.Null(cycle.Current);
        }
    }
}
