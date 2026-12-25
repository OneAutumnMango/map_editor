using System.Collections.Generic;
using MapEditor.Format.Editing;
using Xunit;

namespace MapEditor.Format.Tests.Editing
{
    /// <summary>E8: flush anchor snap (<see cref="Snap.AnchorFlush"/>) and scale about the centre (<see cref="PoseMath.ScaleAbout"/>).</summary>
    public class AnchorAndScaleTests
    {
        private static readonly Vec3 X = new Vec3(1, 0, 0), Y = new Vec3(0, 1, 0), Z = new Vec3(0, 0, 1);
        // A 10 x 1 x 10 road tile pivoted on a top corner (as the stock R001B101 tiles: bounds (-10,-1,-10)..(0,0,0)).
        private static readonly Vec3 TileMin = new Vec3(-10, -1, -10), TileMax = new Vec3(0, 0, 0);

        private static Quat Euler(float x, float y, float z) =>
            Quat.AngleAxis(y, Y) * Quat.AngleAxis(x, X) * Quat.AngleAxis(z, Z);

        private static void Near(Vec3 e, Vec3 a, float tol = 1e-3f) =>
            Assert.True(System.Math.Abs(e.X - a.X) <= tol && System.Math.Abs(e.Y - a.Y) <= tol && System.Math.Abs(e.Z - a.Z) <= tol, $"expected {e}, got {a}");

        private static void Near(float e, float a, float tol = 1e-3f) => Assert.True(System.Math.Abs(e - a) <= tol, $"expected {e}, got {a}");

        private static void SameRot(Quat e, Quat a) => Assert.True(Quat.Angle(e, a) < 0.05f, $"expected {e}, got {a}");

        // AABB of a piece box expressed in another piece's frame.
        private static (Vec3 min, Vec3 max) BoxIn(PieceBox frame, PieceBox b)
        {
            var inv = frame.Rot.Inverse();
            var min = new Vec3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vec3(float.MinValue, float.MinValue, float.MinValue);
            for (int c = 0; c < 8; c++)
            {
                var corner = new Vec3((c & 1) == 0 ? b.Min.X : b.Max.X, (c & 2) == 0 ? b.Min.Y : b.Max.Y, (c & 4) == 0 ? b.Min.Z : b.Max.Z);
                var p = inv * (b.Pos + b.Rot * corner - frame.Pos);
                min = new Vec3(System.Math.Min(min.X, p.X), System.Math.Min(min.Y, p.Y), System.Math.Min(min.Z, p.Z));
                max = new Vec3(System.Math.Max(max.X, p.X), System.Math.Max(max.Y, p.Y), System.Math.Max(max.Z, p.Z));
            }
            return (min, max);
        }

        [Fact]
        public void TwoTiles_SnapFlushEndToEnd_FromAGapAnOffsetAndATwist()
        {
            var target = new PieceBox(new Vec3(0, 0, 0), Quat.Identity, TileMin, TileMax);
            // Near the target's +X end: 1.5 m gap, 0.7 m sideways, 0.3 m high, turned 5°.
            var moving = new PieceBox(new Vec3(11.5f, 0.3f, 0.7f), Quat.AngleAxis(5, Y), TileMin, TileMax);
            var fit = Snap.AnchorFlush(moving, new[] { target });
            Assert.True(fit.HasValue);
            Near(new Vec3(10, 0, 0), fit.Value.Pos);
            SameRot(Quat.Identity, fit.Value.Rot);
            Near(new Vec3(0, -0.5f, -5), fit.Value.FaceCentre);
            Near(X, fit.Value.FaceNormal);
        }

        [Theory]
        [InlineData(0f, 0f, 0f, 3f)]
        [InlineData(0f, 90f, 0f, 93f)]
        [InlineData(0f, 37f, 0f, 200f)]    // reversed heading
        [InlineData(0f, 145f, 0f, -50f)]   // side by side (moving turned 90° relative)
        [InlineData(10f, 20f, 0f, 25f)]    // slightly pitched target
        [InlineData(90f, 0f, 0f, 0f)]      // target pitched 90°: its local Z is the vertical axis
        public void AnyTargetRotation_TouchesWithoutGapAndTopsLevel(float tx, float ty, float tz, float movingYaw)
        {
            var tRot = Euler(tx, ty, tz);
            var target = new PieceBox(new Vec3(50, 5, 20), tRot, TileMin, TileMax);
            // Start near the target's local +X face (centre 1 m out), a bit off.
            var tCentre = target.WorldCentre;
            var start = tCentre + tRot * new Vec3(11f, 0.4f, -0.8f);
            var mRot = Quat.AngleAxis(movingYaw - ty, tRot * new Vec3(0, 1, 0)) * tRot;
            var mLocalCentre = new PieceBox(default, Quat.Identity, TileMin, TileMax).LocalCentre;
            var moving = new PieceBox(start - mRot * mLocalCentre, mRot, TileMin, TileMax);

            var fit = Snap.AnchorFlush(moving, new[] { target });
            Assert.True(fit.HasValue);
            var placed = moving.At(fit.Value.Pos, fit.Value.Rot);
            var (min, max) = BoxIn(target, placed);
            // The fitted rotation is axis-aligned with the target: its box in the target frame is exact.
            Near(TileMax.X, min.X);                  // touches the +X face: no gap, no overlap
            Near(-5f, (min.Z + max.Z) / 2);          // centred across the face
            int v = System.Math.Abs((tRot * Z).Y) > System.Math.Abs((tRot * Y).Y) ? 2 : 1;
            if (v == 1) Near(TileMax.Y, max.Y);      // tops level
            else
            {
                bool up = (tRot * Z).Y > 0;
                if (up) Near(TileMax.Z, max.Z); else Near(TileMin.Z, min.Z);
            }
            var r = target.Rot.Inverse() * fit.Value.Rot;
            SameRot(Quat.NearestCube(r), r);
        }

        [Fact]
        public void ReversedHeading_KeepsReversedAndStaysFlush()
        {
            var target = new PieceBox(new Vec3(0, 0, 0), Quat.Identity, TileMin, TileMax);
            var moving = new PieceBox(new Vec3(1, 0, -10), Quat.AngleAxis(178, Y), TileMin, TileMax); // box spans x 1..11, z -10..0 roughly
            var fit = Snap.AnchorFlush(moving, new[] { target }).Value;
            SameRot(Quat.AngleAxis(180, Y), fit.Rot);
            var (min, max) = BoxIn(target, moving.At(fit.Pos, fit.Rot));
            Near(0f, min.X);
            Near(10f, max.X);
            Near(0f, max.Y);
            Near(-5f, (min.Z + max.Z) / 2);
        }

        [Fact]
        public void ScaledMovingPiece_UsesItsScaledBox()
        {
            var target = new PieceBox(new Vec3(0, 0, 0), Quat.Identity, TileMin, TileMax);
            // Scale 2 along X: box (-20,-1,-10)..(0,0,0).
            var moving = new PieceBox(new Vec3(21, 0, 0.5f), Quat.Identity, new Vec3(-20, -1, -10), TileMax);
            var fit = Snap.AnchorFlush(moving, new[] { target }).Value;
            Near(new Vec3(20, 0, 0), fit.Pos);
        }

        [Fact]
        public void ThickerPiece_AlignsTheTopSurface()
        {
            var target = new PieceBox(new Vec3(0, 0, 0), Quat.Identity, TileMin, TileMax);
            var moving = new PieceBox(new Vec3(11, -1, 0), Quat.Identity, new Vec3(-10, -3, -10), new Vec3(0, 0, 0));
            var fit = Snap.AnchorFlush(moving, new[] { target }).Value;
            Near(0f, fit.Pos.Y);
        }

        [Fact]
        public void PivotFarFromCentre_StillFlush()
        {
            var min = new Vec3(2, 3, 4);
            var max = new Vec3(12, 4, 14); // 10 x 1 x 10, pivot outside the box
            var tRot = Quat.AngleAxis(37, Y);
            var target = new PieceBox(new Vec3(-7, 2, 9), tRot, min, max);
            var start = target.WorldCentre + tRot * new Vec3(0.5f, -0.2f, -11.5f); // near the -Z face
            var moving = new PieceBox(start - tRot * new PieceBox(default, Quat.Identity, min, max).LocalCentre, tRot, min, max);
            var fit = Snap.AnchorFlush(moving, new[] { target }).Value;
            var (bmin, bmax) = BoxIn(target, moving.At(fit.Pos, fit.Rot));
            Near(min.Z, bmax.Z);
            Near(max.Y, bmax.Y);
            Near((min.X + max.X) / 2, (bmin.X + bmax.X) / 2);
        }

        [Fact]
        public void NearestOfSeveralTargets_Wins()
        {
            var a = new PieceBox(new Vec3(0, 0, 0), Quat.Identity, TileMin, TileMax);
            var b = new PieceBox(new Vec3(0, 0, 30), Quat.Identity, TileMin, TileMax);
            var moving = new PieceBox(new Vec3(0, 0, 41.5f), Quat.Identity, TileMin, TileMax); // 1.5 m past b's +Z end
            var fit = Snap.AnchorFlush(moving, new List<PieceBox> { a, b }).Value;
            Assert.Equal(1, fit.Target);
            Near(new Vec3(0, 0, 40), fit.Pos);
        }

        [Fact]
        public void OutOfReach_ReturnsNull()
        {
            var target = new PieceBox(new Vec3(0, 0, 0), Quat.Identity, TileMin, TileMax);
            var moving = new PieceBox(new Vec3(16, 0, 0), Quat.Identity, TileMin, TileMax); // 6 m gap
            Assert.False(Snap.AnchorFlush(moving, new[] { target }).HasValue);
            Assert.False(Snap.AnchorFlush(moving, new PieceBox[0]).HasValue);
        }

        [Fact]
        public void CubeRotations_Are24Distinct()
        {
            Assert.Equal(24, Quat.CubeRotations.Length);
            SameRot(Quat.AngleAxis(90, Y), Quat.NearestCube(Quat.AngleAxis(80, Y)));
            SameRot(Quat.Identity, Quat.NearestCube(Euler(10, -20, 15)));
        }

        // ---- scale about the centre

        [Theory]
        [InlineData(1f, 1f, 1f, 2f, 1f, 1f)]
        [InlineData(1f, 1f, 1f, 1f, 0.5f, 3f)]
        [InlineData(2f, 2f, 2f, 0.25f, 4f, 1f)]
        [InlineData(1f, -1f, 1f, 1f, -2f, 1f)]
        public void ScaleAbout_KeepsTheVisualCentre(float ox, float oy, float oz, float nx, float ny, float nz)
        {
            var native = Euler(270, 0, 0);
            var boundsCentre = new Vec3(-5, -0.5f, -5); // corner-pivoted tile, pose frame, scale 1
            var pos = new Vec3(12, 30, -4);
            var rot = Euler(10, 63, -5);
            var oldS = new Vec3(ox, oy, oz);
            var newS = new Vec3(nx, ny, nz);
            var before = PoseMath.WorldCentre(pos, rot, PoseMath.LocalCentre(boundsCentre, native, oldS));
            var p = PoseMath.ScaleAbout(pos, rot, boundsCentre, native, oldS, newS);
            Near(before, PoseMath.WorldCentre(p, rot, PoseMath.LocalCentre(boundsCentre, native, newS)));
        }

        [Fact]
        public void ScaleAbout_SameScale_DoesNotMove()
        {
            var pos = new Vec3(1, 2, 3);
            Near(pos, PoseMath.ScaleAbout(pos, Euler(0, 30, 0), new Vec3(4, 5, 6), Euler(270, 0, 0), new Vec3(2, 2, 2), new Vec3(2, 2, 2)));
        }

        [Fact]
        public void ClampAndSnapScale()
        {
            Near(PoseMath.MinScale, PoseMath.ClampScale(0f));
            Near(-PoseMath.MinScale, PoseMath.ClampScale(-0.001f));
            Near(PoseMath.MaxScale, PoseMath.ClampScale(1e6f));
            Near(1.25f, PoseMath.SnapScale(1.2f, 0.25f));
            Near(0.25f, PoseMath.SnapScale(0.05f, 0.25f)); // never snaps to 0
            Near(-1.5f, PoseMath.SnapScale(-1.4f, 0.25f));
        }
    }
}
