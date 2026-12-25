using System.Collections.Generic;
using MapEditor.Format.Editing;
using Xunit;

namespace MapEditor.Format.Tests.Editing
{
    /// <summary>E8: cube rotations and scale about the centre (<see cref="PoseMath.ScaleAbout"/>).</summary>
    public class AnchorAndScaleTests
    {
        private static readonly Vec3 X = new Vec3(1, 0, 0), Y = new Vec3(0, 1, 0), Z = new Vec3(0, 0, 1);

        private static Quat Euler(float x, float y, float z) =>
            Quat.AngleAxis(y, Y) * Quat.AngleAxis(x, X) * Quat.AngleAxis(z, Z);

        private static void Near(Vec3 e, Vec3 a, float tol = 1e-3f) =>
            Assert.True(System.Math.Abs(e.X - a.X) <= tol && System.Math.Abs(e.Y - a.Y) <= tol && System.Math.Abs(e.Z - a.Z) <= tol, $"expected {e}, got {a}");

        private static void Near(float e, float a, float tol = 1e-3f) => Assert.True(System.Math.Abs(e - a) <= tol, $"expected {e}, got {a}");

        private static void SameRot(Quat e, Quat a) => Assert.True(Quat.Angle(e, a) < 0.05f, $"expected {e}, got {a}");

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
