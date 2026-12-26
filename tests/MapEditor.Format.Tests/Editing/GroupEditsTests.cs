using System;
using System.Collections.Generic;
using System.Linq;
using MapEditor.Format.Editing;
using Xunit;

namespace MapEditor.Format.Tests.Editing
{
    public class GroupEditsTests
    {
        private static PieceRef Piece(string id, float x) => new PieceRef
        {
            Piece = id, Pos = new[] { x, 0f, 0f }, Rot = new[] { 0f, 0f, 0f, 1f }, Scale = new[] { 1f, 1f, 1f },
        };

        private static EditSession Session(Func<double> clock = null) => new EditSession(new MapDocument
        {
            Pieces = Enumerable.Range(0, 6).Select(i => Piece("p" + i, i)).ToList(),
        }, clock);

        private static Pose At(float x, float y = 0f) => new Pose { Pos = new[] { x, y, 0f }, Rot = new[] { 0f, 0f, 0f, 1f } };

        private static void Near(Vec3 e, Vec3 a)
        {
            Assert.True(Math.Abs(e.X - a.X) < 1e-4f && Math.Abs(e.Y - a.Y) < 1e-4f && Math.Abs(e.Z - a.Z) < 1e-4f, $"expected {e} got {a}");
        }

        [Fact]
        public void RemoveAll_RemovesHighestFirst_OneUndoStep()
        {
            var s = Session();
            var changes = new List<EditChange>();
            s.Changed += changes.Add;
            var cmd = GroupEdits.RemoveAll(new[] { 1, 4, 2 });
            var batch = Assert.IsType<Batch>(cmd);
            Assert.Equal(new[] { 4, 2, 1 }, batch.Commands.Cast<RemovePiece>().Select(Index).ToArray());

            s.Execute(cmd);
            Assert.Equal(new[] { "p0", "p3", "p5" }, s.Doc.Pieces.Select(p => p.Piece).ToArray());
            var ch = Assert.Single(changes);
            Assert.Equal(EditChangeKind.Removed, ch.Kind);
            Assert.Equal(new[] { 1, 2, 4 }, ch.Indexes);

            Assert.True(s.Undo());
            Assert.Equal(Enumerable.Range(0, 6).Select(i => "p" + i).ToArray(), s.Doc.Pieces.Select(p => p.Piece).ToArray());
            Assert.False(s.Undo());
        }

        [Fact]
        public void RemoveAll_KeepsTheRestOfTheSelectionOnItsPieces()
        {
            var s = Session();
            s.Selection.Toggle(0);
            s.Selection.Toggle(5);
            s.Selection.Toggle(3);
            s.Execute(GroupEdits.RemoveAll(new[] { 1, 3 }));
            Assert.Equal(new[] { 0, 3 }, s.Selection.Indexes); // p0 and p5 (now at 3)
            Assert.Equal("p5", s.Doc.Pieces[3].Piece);
        }

        [Fact]
        public void RemoveAll_OnePieceIsAPlainRemove_EmptyIsNull()
        {
            Assert.IsType<RemovePiece>(GroupEdits.RemoveAll(new[] { 2 }));
            Assert.Null(GroupEdits.RemoveAll(Array.Empty<int>()));
        }

        [Fact]
        public void SetPoses_OnePieceIsSetPose_SeveralABatch_ThatMergeWithTheirOwnKind()
        {
            double t = 0;
            var s = Session(() => t);
            Assert.IsType<SetPose>(GroupEdits.SetPoses(new[] { 1 }, new[] { At(1) }, new[] { At(1, 1) }));

            s.Execute(GroupEdits.SetPoses(new[] { 1, 2 }, new[] { At(1), At(2) }, new[] { At(1, 1), At(2, 1) }));
            t = 0.1;
            s.Execute(GroupEdits.SetPoses(new[] { 1, 2 }, new[] { At(1, 1), At(2, 1) }, new[] { At(1, 2), At(2, 2) }));
            Assert.Equal(2f, s.Doc.Pieces[1].Pos[1]);
            Assert.Equal(2f, s.Doc.Pieces[2].Pos[1]);
            Assert.True(s.Undo()); // one step restores both
            Assert.Equal(0f, s.Doc.Pieces[1].Pos[1]);
            Assert.Equal(0f, s.Doc.Pieces[2].Pos[1]);
            Assert.False(s.Undo());
        }

        [Fact]
        public void SetPoses_RejectsMismatchedLists()
        {
            Assert.Throws<ArgumentException>(() => GroupEdits.SetPoses(new[] { 1, 2 }, new[] { At(1) }, new[] { At(1), At(2) }));
        }

        [Fact]
        public void SetSurfaces_ChangesOnlyDifferingPieces_OneUndoStep()
        {
            var s = Session();
            s.Doc.Pieces[2].Surface = "Ice";
            Assert.Null(GroupEdits.SetSurfaces(s.Doc, new[] { 2 }, "Ice"));
            var cmd = GroupEdits.SetSurfaces(s.Doc, new[] { 0, 2, 4 }, "Ice");
            Assert.Equal(2, Assert.IsType<Batch>(cmd).Commands.Count);
            s.Execute(cmd);
            Assert.All(new[] { 0, 2, 4 }, i => Assert.Equal("Ice", s.Doc.Pieces[i].Surface));
            Assert.True(s.Undo());
            Assert.Null(s.Doc.Pieces[0].Surface);
            Assert.Equal("Ice", s.Doc.Pieces[2].Surface);
            Assert.Null(s.Doc.Pieces[4].Surface);
        }

        [Fact]
        public void Follow_TurnsAboutThePivot_ThenMovesWithIt()
        {
            var turn = Quat.AngleAxis(90f, new Vec3(0, 1, 0)); // +Z towards +X
            var pivot0 = new Vec3(1, 0, 0);
            var pivot = new Vec3(1, 2, 0);
            var (pos, rot) = GroupEdits.Follow(new Vec3(1, 0, 1), Quat.Identity, pivot0, pivot, turn);
            Near(new Vec3(2, 2, 0), pos); // the offset (0,0,1) turned to (1,0,0), then up 2
            Assert.True(Quat.Angle(turn, rot) < 0.1f);

            // No turn: a pure translation keeps every offset.
            var (p2, r2) = GroupEdits.Follow(new Vec3(5, 1, -3), turn, pivot0, pivot, Quat.Identity);
            Near(new Vec3(5, 3, -3), p2);
            Assert.True(Quat.Angle(turn, r2) < 0.1f);
        }

        [Fact]
        public void Follow_KeepsTheOffsetsBetweenMembers()
        {
            var turn = Quat.AngleAxis(37f, new Vec3(0.3f, 1f, -0.2f));
            var pivot0 = new Vec3(3, 1, 2);
            var pivot = new Vec3(-4, 6, 9);
            var a = GroupEdits.Follow(new Vec3(0, 0, 0), Quat.Identity, pivot0, pivot, turn).pos;
            var b = GroupEdits.Follow(new Vec3(2, 1, -1), Quat.Identity, pivot0, pivot, turn).pos;
            Near(turn * new Vec3(2, 1, -1), b - a);
        }

        private static int Index(RemovePiece r) =>
            (int)typeof(RemovePiece).GetField("_index", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(r);
    }
}
