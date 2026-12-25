using MapEditor.Format.Editing;
using Xunit;

namespace MapEditor.Format.Tests.Editing
{
    public class PoseMathTests
    {
        private static readonly Vec3 Up = new Vec3(0, 1, 0);

        private static void Near(Vec3 expected, Vec3 actual, float tol = 1e-4f)
        {
            Assert.True(System.Math.Abs(expected.X - actual.X) <= tol &&
                        System.Math.Abs(expected.Y - actual.Y) <= tol &&
                        System.Math.Abs(expected.Z - actual.Z) <= tol,
                        $"expected {expected}, got {actual}");
        }

        private static void Near(Quat expected, Quat actual, float tol = 1e-5f)
        {
            // q and -q are the same rotation.
            float dot = expected.X * actual.X + expected.Y * actual.Y + expected.Z * actual.Z + expected.W * actual.W;
            Assert.True(System.Math.Abs(System.Math.Abs(dot) - 1f) <= tol, $"expected {expected}, got {actual}");
        }

        [Fact]
        public void Quat_Yaw90_TurnsForwardToRight()
        {
            // Unity: Quaternion.Euler(0, 90, 0) * Vector3.forward == Vector3.right.
            Near(new Vec3(1, 0, 0), Quat.AngleAxis(90, Up) * new Vec3(0, 0, 1));
            Near(new Vec3(0, 0, -1), Quat.AngleAxis(90, Up) * new Vec3(1, 0, 0));
        }

        [Fact]
        public void Quat_ProductAppliesRightOperandFirst()
        {
            var a = Quat.AngleAxis(90, Up);
            var b = Quat.AngleAxis(90, new Vec3(1, 0, 0));
            var v = new Vec3(0.3f, -1.2f, 2.5f);
            Near(a * (b * v), (a * b) * v);
        }

        [Fact]
        public void Quat_InverseUndoes()
        {
            var q = Quat.AngleAxis(37, new Vec3(1, 2, 3));
            var v = new Vec3(4, -5, 6);
            Near(v, q.Inverse() * (q * v));
            Near(Quat.Identity, q * q.Inverse());
        }

        [Fact]
        public void RotateAbout_Yaw90_KeepsCentreOfCornerPivotedTile()
        {
            // A 10 x 10 tile whose pivot is a corner: centre (5, 0, 5).
            var (pos, rot) = PoseMath.RotateAbout(new Vec3(0, 0, 0), Quat.Identity, new Vec3(5, 0, 5), Quat.AngleAxis(90, Up));
            Near(new Vec3(0, 0, 10), pos);
            Near(Quat.AngleAxis(90, Up), rot);
            Near(new Vec3(5, 0, 5), PoseMath.WorldCentre(pos, rot, new Vec3(5, 0, 5)));
        }

        [Fact]
        public void RotateAbout_ZeroCentre_IsPivotRotation()
        {
            var pos = new Vec3(3, 4, 5);
            var (p, r) = PoseMath.RotateAbout(pos, Quat.AngleAxis(20, Up), new Vec3(0, 0, 0), Quat.AngleAxis(45, new Vec3(1, 0, 0)));
            Near(pos, p);
            Near(Quat.AngleAxis(45, new Vec3(1, 0, 0)) * Quat.AngleAxis(20, Up), r);
        }

        [Fact]
        public void RotateAbout_IdentityDelta_LeavesPose()
        {
            var pos = new Vec3(-7, 2, 9);
            var rot = Quat.AngleAxis(123, new Vec3(0.2f, 1, -0.4f));
            var (p, r) = PoseMath.RotateAbout(pos, rot, new Vec3(1, 2, 3), Quat.Identity);
            Near(pos, p);
            Near(rot, r);
        }

        [Theory]
        [InlineData(10f, 0f, 1f, 0f)]
        [InlineData(-75f, 1f, 0f, 0f)]
        [InlineData(181f, 0.3f, -0.7f, 0.2f)]
        public void RotateAbout_AnyPose_CentreStaysFixed(float deg, float ax, float ay, float az)
        {
            var pos = new Vec3(12.5f, -3f, 40f);
            var rot = Quat.AngleAxis(-33, new Vec3(1, 1, 0));
            var native = Quat.AngleAxis(270, new Vec3(1, 0, 0)); // road pieces: Euler(270, 0, 0)
            var scale = new Vec3(2, 1, 0.5f);
            var boundsCentre = new Vec3(4, 0.5f, -6);
            var c = PoseMath.LocalCentre(boundsCentre, native, scale);
            var before = PoseMath.WorldCentre(pos, rot, c);
            var (p, r) = PoseMath.RotateAbout(pos, rot, boundsCentre, native, scale, Quat.AngleAxis(deg, new Vec3(ax, ay, az)));
            Near(before, PoseMath.WorldCentre(p, r, c));
        }

        [Fact]
        public void RotateAbout_Repeated_DoesNotDrift()
        {
            var pos = new Vec3(0, 0, 0);
            var rot = Quat.Identity;
            var c = new Vec3(5, 1, 5);
            var step = Quat.AngleAxis(1, new Vec3(0.3f, 1, 0.1f));
            for (int i = 0; i < 360; i++) (pos, rot) = PoseMath.RotateAbout(pos, rot, c, step);
            Near(new Vec3(5, 1, 5), PoseMath.WorldCentre(pos, rot, c), 1e-3f);
        }

        [Fact]
        public void LocalCentre_UnitScale_IsBoundsCentre()
        {
            var b = new Vec3(1, 2, 3);
            Assert.Equal(b, PoseMath.LocalCentre(b, Quat.AngleAxis(90, Up), new Vec3(1, 1, 1)));
        }

        [Fact]
        public void LocalCentre_IdentityNative_ScalesPerAxis()
        {
            Near(new Vec3(2, 3, 4), PoseMath.LocalCentre(new Vec3(1, 1, 1), Quat.Identity, new Vec3(2, 3, 4)));
        }

        [Fact]
        public void LocalCentre_ScaleIsAppliedInTheNativeFrame()
        {
            // Native yaw 90: the pose-frame +X is the object's local +Z, so a local-Z scale stretches pose X.
            var native = Quat.AngleAxis(90, Up);
            Near(new Vec3(1, 0, 0), PoseMath.LocalCentre(new Vec3(1, 0, 0), native, new Vec3(2, 1, 1)));
            Near(new Vec3(3, 0, 0), PoseMath.LocalCentre(new Vec3(1, 0, 0), native, new Vec3(1, 1, 3)));
        }

        [Fact]
        public void WithRotation_MatchesRotateAbout()
        {
            var pos = new Vec3(1, 2, 3);
            var rot = Quat.AngleAxis(30, Up);
            var c = new Vec3(-2, 0, 4);
            var delta = Quat.AngleAxis(50, new Vec3(1, 0, 1));
            var (p, r) = PoseMath.RotateAbout(pos, rot, c, delta);
            Near(p, PoseMath.WithRotation(pos, rot, c, r));
            Near(pos, PoseMath.PositionFor(PoseMath.WorldCentre(pos, rot, c), rot, c));
        }
    }
}
