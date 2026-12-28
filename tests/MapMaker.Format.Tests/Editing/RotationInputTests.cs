using System.Collections.Generic;
using MapMaker.Format.Editing;
using Xunit;

namespace MapMaker.Format.Tests.Editing
{
    public class RotationInputTests
    {
        private static readonly Vec3 XAxis = new Vec3(1, 0, 0), YAxis = new Vec3(0, 1, 0);

        private double _now;

        private EditSession Session() => new EditSession(new MapDocument
        {
            Pieces = new List<PieceRef> { new PieceRef { Piece = "L/tile/a", Pos = new[] { 1f, 0f, 0f } } },
        }, () => _now);

        private static Pose At(float x) => new Pose { Pos = new[] { x, 0f, 0f } };

        private static void Move(EditSession s, float x) => s.Execute(new SetPose(0, At(X(s)), At(x)));

        private static float X(EditSession s) => s.Doc.Pieces[0].Pos[0];

        [Theory]
        [InlineData(0f, 20f, 0f, 10f)]
        [InlineData(0f, 26f, 15f, 15f)]
        [InlineData(175f, 20f, 0f, -175f)]
        [InlineData(0f, 360f, 0f, 180f)]
        [InlineData(0f, -360f, 0f, 180f)]
        public void Scrub_HalfADegreePerPixel_SnappedAndWrapped(float start, float pixels, float snap, float expected) =>
            Assert.Equal(expected, RotationInput.Scrub(start, pixels, snap), 3);

        [Theory]
        [InlineData(0f)]
        [InlineData(0.005f)]
        [InlineData(0.05f)]
        [InlineData(0.15f)]
        [InlineData(90f)]
        public void PreciseAngle_ResolvesSmallTurns(float deg)
        {
            var a = Quat.AngleAxis(37f, XAxis);
            var b = Quat.AngleAxis(deg, YAxis) * a;
            Assert.Equal(deg, Quat.PreciseAngle(a, b), 3);
            // q and -q are the same rotation, and the length of a stored quaternion does not matter.
            Assert.Equal(deg, Quat.PreciseAngle(a, new Quat(-b.X * 1.001f, -b.Y * 1.001f, -b.Z * 1.001f, -b.W * 1.001f)), 3);
        }

        [Fact]
        public void TwistAbout_KeepsOnlyTheRotationAboutTheAxis()
        {
            var yaw = Quat.AngleAxis(90f, YAxis);
            Assert.True(Quat.Angle(RotationInput.TwistAbout(yaw, YAxis), yaw) < 0.1f);
            Assert.True(Quat.Angle(RotationInput.TwistAbout(Quat.AngleAxis(90f, XAxis), YAxis), Quat.Identity) < 0.1f);
            // A half turn about a perpendicular axis has no twist at all.
            Assert.True(Quat.Angle(RotationInput.TwistAbout(Quat.AngleAxis(180f, XAxis), YAxis), Quat.Identity) < 0.1f);
        }

        [Fact]
        public void TwistDegrees_IsSigned_AndLockedRotationSnapsTheTurnOnly()
        {
            Assert.Equal(-30f, RotationInput.TwistDegrees(Quat.AngleAxis(-30f, YAxis), YAxis), 3);
            Assert.Equal(20f, RotationInput.TwistDegrees(Quat.AngleAxis(340f, XAxis), XAxis) * -1f, 3);

            var start = Quat.AngleAxis(10f, XAxis); // off the step: it stays so
            var got = RotationInput.LockedRotation(start, YAxis, 50f, 45f);
            Assert.True(Quat.Angle(got, Quat.AngleAxis(45f, YAxis) * start) < 0.1f);
            Assert.True(Quat.Angle(RotationInput.LockedRotation(start, YAxis, 20f, 45f), start) < 0.1f);
        }

        [Fact]
        public void Gesture_merges_across_pauses()
        {
            var s = Session();
            s.BeginGesture();
            Move(s, 2f);
            _now += 5;
            Move(s, 3f);
            s.EndGesture();
            Assert.True(s.Undo());
            Assert.Equal(1f, X(s));
            Assert.False(s.Undo());
        }

        [Fact]
        public void Gesture_does_not_swallow_the_previous_move()
        {
            var s = Session();
            Move(s, 2f);
            s.BeginGesture();
            Move(s, 3f);
            s.EndGesture();
            Assert.True(s.Undo());
            Assert.Equal(2f, X(s));
            Assert.True(s.Undo());
            Assert.Equal(1f, X(s));
        }

        [Fact]
        public void After_EndGesture_the_window_applies_again()
        {
            var s = Session();
            s.BeginGesture();
            s.EndGesture();
            Move(s, 2f);
            _now += 1;
            Move(s, 3f);
            Assert.True(s.Undo());
            Assert.Equal(2f, X(s));
            Assert.True(s.Undo());
            Assert.Equal(1f, X(s));
        }

        [Fact]
        public void Marker_gesture_through_its_start_value_is_one_undo()
        {
            var s = Session();
            void MoveStart(float x) => s.Execute(new SetMarkers(s.Doc.Markers,
                GroupEdits.WithMarker(s.Doc.Markers, MarkerKind.Start, new Pose { Pos = new[] { x, 0f, 0f } })));
            MoveStart(1f);
            _now += 5;
            s.BeginGesture();
            MoveStart(2f);
            MoveStart(1f);
            MoveStart(3f);
            s.EndGesture();
            Assert.True(s.Undo());
            Assert.Equal(1f, s.Doc.Markers.Start.Pos[0]);
            Assert.True(s.Undo()); // the move that made the marker
            Assert.False(s.Undo());
        }

        [Fact]
        public void EndGesture_ClearsTheMergeTarget()
        {
            var s = Session();
            s.BeginGesture();
            Move(s, 2f);
            s.EndGesture();
            Move(s, 3f);
            Assert.True(s.Undo());
            Assert.Equal(2f, X(s));
        }
    }
}
