using System;
using System.Collections.Generic;
using MapEditor.Format;
using MapEditor.Format.Editing;
using Xunit;

namespace MapEditor.Format.Tests.Editing
{
    public class RepeatStepTests
    {
        private static Pose At(float x, float y, float z, float yaw = 0f)
        {
            var q = Quat.AngleAxis(yaw, new Vec3(0, 1, 0));
            return new Pose { Pos = new[] { x, y, z }, Rot = new[] { q.X, q.Y, q.Z, q.W } };
        }

        private static void Same(Pose expected, Pose actual)
        {
            for (int i = 0; i < 3; i++) Assert.InRange(actual.Pos[i] - expected.Pos[i], -0.001f, 0.001f);
            var a = new Quat(actual.Rot[0], actual.Rot[1], actual.Rot[2], actual.Rot[3]);
            var e = new Quat(expected.Rot[0], expected.Rot[1], expected.Rot[2], expected.Rot[3]);
            Assert.InRange(Math.Abs(Quat.Dot(a, e)), 0.99999f, 1.00001f);
        }

        [Fact]
        public void Straight_step_continues_the_line() =>
            Same(At(20, 0, 0), RepeatStep.Next(At(0, 0, 0), At(10, 0, 0)));

        // Unity yaw 90 turns +Z to +X, so a right-hand bend goes on towards +X and back down.
        [Fact]
        public void Turning_step_is_taken_in_the_last_pieces_frame() =>
            Same(At(20, 0, 0, 180), RepeatStep.Next(At(0, 0, 0), At(10, 0, 10, 90)));

        [Fact]
        public void Four_quarter_circle_steps_return_to_the_start()
        {
            Pose previous = At(0, 0, 0), last = At(10, 0, 10, 90);
            for (int i = 0; i < 4; i++) (previous, last) = (last, RepeatStep.Next(previous, last));
            Same(At(0, 0, 0), previous);
            Same(At(10, 0, 10, 90), last);
        }

        private static PieceRef Piece(float x = 0) =>
            new PieceRef { Piece = "a", Pos = new[] { x, 0f, 0f }, Rot = new[] { 0f, 0f, 0f, 1f }, Scale = new[] { 1f, 1f, 1f } };

        [Fact]
        public void Trail_needs_two_copies()
        {
            var trail = new RepeatTrail();
            var doc = new List<PieceRef> { Piece() };
            Assert.False(trail.TryStep(doc, out _, out _));
            trail.Add(doc[0], doc);
            Assert.False(trail.TryStep(doc, out _, out _));
        }

        [Fact]
        public void Trail_pairs_placed_copies_and_a_duplicate_with_its_source()
        {
            var trail = new RepeatTrail();
            var doc = new List<PieceRef> { Piece(0), Piece(1) };
            trail.Add(doc[0], doc);
            trail.Add(doc[1], doc);
            Assert.True(trail.TryStep(doc, out var previous, out var last));
            Assert.Same(doc[0], previous);
            Assert.Same(doc[1], last);

            doc.Add(Piece(2));
            trail.Add(doc[2], doc, doc[0]);
            Assert.True(trail.TryStep(doc, out previous, out last));
            Assert.Same(doc[0], previous);
            Assert.Same(doc[2], last);
        }

        [Fact]
        public void Trail_falls_back_when_the_last_copy_is_gone_and_refuses_when_its_source_is()
        {
            var trail = new RepeatTrail();
            var doc = new List<PieceRef> { Piece(0), Piece(1), Piece(2) };
            foreach (var p in doc) trail.Add(p, doc);
            doc.RemoveAt(2);
            Assert.True(trail.TryStep(doc, out _, out var last));
            Assert.Same(doc[1], last);
            doc.RemoveAt(0);
            Assert.False(trail.TryStep(doc, out _, out _));
        }

        [Fact]
        public void Trail_refuses_two_different_pieces()
        {
            var trail = new RepeatTrail();
            var doc = new List<PieceRef> { Piece(), Piece() };
            doc[1].Piece = "b";
            foreach (var p in doc) trail.Add(p, doc);
            Assert.False(trail.TryStep(doc, out _, out _));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Trail_survives_undo_and_redo(bool paste)
        {
            var session = new EditSession(new MapDocument(), () => 0);
            session.Execute(new AddPiece(Piece(0), null));
            session.Repeats.Add(session.Doc.Pieces[0], session.Doc.Pieces);
            session.Execute(paste ? (IEditCommand)new Paste(new[] { Piece(0) }, new Vec3(1, 0, 0)) : new AddPiece(Piece(1), null));
            session.Repeats.Add(session.Doc.Pieces[1], session.Doc.Pieces);
            session.Undo();
            session.Redo();
            Assert.True(session.Repeats.TryStep(session.Doc.Pieces, out var previous, out var last));
            Assert.Same(session.Doc.Pieces[0], previous);
            Assert.Same(session.Doc.Pieces[1], last);
        }
    }
}
