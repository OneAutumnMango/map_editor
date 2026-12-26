using System;
using MapEditor.Format.Editing;
using Xunit;

namespace MapEditor.Format.Tests.Editing
{
    public class MirrorTests
    {
        private static Vec3 Axis(int i, float s = 1f) => new Vec3(i == 0 ? s : 0f, i == 1 ? s : 0f, i == 2 ? s : 0f);

        private static float Get(Vec3 v, int i) => i == 0 ? v.X : i == 1 ? v.Y : v.Z;

        private static Quat Euler(float x, float y, float z) =>
            Quat.AngleAxis(y, Axis(1)) * Quat.AngleAxis(x, Axis(0)) * Quat.AngleAxis(z, Axis(2));

        // Column j of R·S.
        private static Vec3 Column(Quat rot, float[] scale, int j) => rot * Axis(j, scale[j]);

        private static Vec3 Reflect(Vec3 v, int axis) =>
            new Vec3(axis == 0 ? -v.X : v.X, axis == 1 ? -v.Y : v.Y, axis == 2 ? -v.Z : v.Z);

        private static void Near(Vec3 expected, Vec3 actual)
        {
            for (int i = 0; i < 3; i++)
                Assert.True(Math.Abs(Get(expected, i) - Get(actual, i)) < 1e-4f, "expected " + expected + " got " + actual);
        }

        private static void AssertMirrored(Quat r0, float[] s0, Quat r, float[] s, int axis)
        {
            Assert.True(Math.Abs(Quat.Dot(r, r) - 1f) < 1e-4f, "not unit: " + r);
            for (int j = 0; j < 3; j++) Near(Reflect(Column(r0, s0, j), axis), Column(r, s, j));
        }

        [Fact]
        public void MirrorScale_NegatesAxis()
        {
            var original = new float[] { 1, 1, 1 };
            var once = PoseOps.MirrorScale(original, 0);
            Assert.Equal(new float[] { -1, 1, 1 }, once);
            Assert.Equal(new float[] { 1, 1, 1 }, original);
            Assert.Equal(original, PoseOps.MirrorScale(once, 0));
        }

        [Fact]
        public void MirrorAbout_Identity_X()
        {
            var (pos, rot, scale) = PoseOps.MirrorAbout(new Vec3(3, 0, 0), Quat.Identity, new float[] { 1, 1, 1 }, 0, new Vec3(0, 0, 0));
            Near(new Vec3(-3, 0, 0), pos);
            Assert.True(Quat.Angle(Quat.Identity, rot) < 0.1f, rot.ToString());
            Assert.Equal(new float[] { -1, 1, 1 }, scale);
        }

        [Fact]
        public void MirrorAbout_Yaw90_X()
        {
            var r0 = Euler(0, 90, 0);
            var s0 = new float[] { 1, 2, 3 };
            var (_, rot, scale) = PoseOps.MirrorAbout(new Vec3(0, 0, 0), r0, s0, 0, new Vec3(0, 0, 0));
            Assert.Single(scale, v => v < 0f);
            // yaw 90 points local Z along world X
            Assert.Equal(new float[] { 1, 2, -3 }, scale);
            AssertMirrored(r0, s0, rot, scale, 0);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void MirrorAbout_ArbitraryRotation_WorldMatrixReflected(int axis)
        {
            var r0 = Euler(17, 33, 71);
            var s0 = new float[] { 1.5f, 2f, 0.5f };
            var (_, rot, scale) = PoseOps.MirrorAbout(new Vec3(1, 2, 3), r0, s0, axis, new Vec3(0, 0, 0));
            AssertMirrored(r0, s0, rot, scale, axis);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void MirrorAbout_Twice_Identity(int axis)
        {
            var p0 = new Vec3(1, 2, 3);
            var r0 = Euler(17, 33, 71);
            var s0 = new float[] { 1.5f, 2f, 0.5f };
            var centre = new Vec3(-4, 5, 6);
            var a = PoseOps.MirrorAbout(p0, r0, s0, axis, centre);
            var b = PoseOps.MirrorAbout(a.pos, a.rot, a.scale, axis, centre);
            Near(p0, b.pos);
            for (int j = 0; j < 3; j++) Near(Column(r0, s0, j), Column(b.rot, b.scale, j));
        }

        [Fact]
        public void MirrorAbout_UsesCentre()
        {
            var r = PoseOps.MirrorAbout(new Vec3(12, 0, 0), Quat.Identity, new float[] { 1, 1, 1 }, 0, new Vec3(10, 0, 0));
            Near(new Vec3(8, 0, 0), r.pos);
        }

        [Fact]
        public void RotateAbout_90Yaw()
        {
            var turn = Euler(0, 90, 0);
            var (pos, rot) = PoseOps.RotateAbout(new Vec3(1, 0, 0), Quat.Identity, new Vec3(0, 0, 0), turn);
            Near(new Vec3(0, 0, -1), pos);
            Assert.True(Quat.Angle(turn, rot) < 0.1f, rot.ToString());
        }
    }
}
