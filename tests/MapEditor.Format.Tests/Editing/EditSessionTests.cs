using System;
using System.Collections.Generic;
using System.Linq;
using MapEditor.Format.Editing;
using Xunit;

namespace MapEditor.Format.Tests.Editing
{
    public class EditSessionTests
    {
        private double _now;
        private readonly List<EditChange> _changes = new List<EditChange>();

        private static PieceRef Piece(string key, float x = 0f) =>
            new PieceRef { Piece = "L/tile/" + key, Pos = new[] { x, 0f, 0f } };

        private static Pose At(float x) => new Pose { Pos = new[] { x, 0f, 0f } };

        private static MapDocument Document() => new MapDocument
        {
            Id = "author.map",
            Name = "Map",
            Author = "Author",
            Version = "1.0.0",
            Host = "Level",
            Difficulty = 2,
            Pieces = new List<PieceRef> { Piece("a", 1), Piece("b", 2), Piece("c", 3) },
            Markers = new Markers { Start = At(0), Finish = At(10) },
        };

        private EditSession Session(MapDocument doc = null)
        {
            var s = new EditSession(doc ?? Document(), () => _now);
            s.Changed += _changes.Add;
            return s;
        }

        private static string Keys(EditSession s) => string.Join("", s.Doc.Pieces.Select(p => p.Piece.Split('/').Last()));
        private static float X(EditSession s, int i) => s.Doc.Pieces[i].Pos[0];

        private void AssertLast(EditChangeKind kind, params int[] indexes)
        {
            var c = _changes[_changes.Count - 1];
            Assert.Equal(kind, c.Kind);
            Assert.Equal(indexes, c.Indexes);
        }

        [Fact]
        public void MarkDirty_SetsDirty_NoChangedEvent()
        {
            var s = Session();
            s.MarkDirty();
            Assert.True(s.Dirty);
            Assert.Empty(_changes);
        }

        [Fact]
        public void New_IsCleanWithNothingToUndo()
        {
            var s = Session();
            Assert.False(s.Dirty);
            Assert.Null(s.Selection.Primary);
            Assert.Empty(s.Clipboard);
            Assert.False(s.Undo());
            Assert.False(s.Redo());
            Assert.Empty(_changes);
        }

        [Fact]
        public void AddPiece_AppendsAndUndoRedo()
        {
            var s = Session();
            s.Execute(new AddPiece(Piece("d"), null));
            Assert.Equal("abcd", Keys(s));
            Assert.True(s.Dirty);
            AssertLast(EditChangeKind.Added, 3);

            Assert.True(s.Undo());
            Assert.Equal("abc", Keys(s));
            AssertLast(EditChangeKind.Removed, 3);

            Assert.True(s.Redo());
            Assert.Equal("abcd", Keys(s));
            AssertLast(EditChangeKind.Added, 3);
        }

        [Fact]
        public void AddPiece_AtIndex_InsertsAndCopiesInput()
        {
            var s = Session();
            var p = Piece("d", 5);
            s.Execute(new AddPiece(p, 1));
            p.Pos[0] = 99;
            Assert.Equal("adbc", Keys(s));
            Assert.Equal(5f, X(s, 1));
            s.Undo();
            Assert.Equal("abc", Keys(s));
        }

        [Fact]
        public void AddPiece_BadIndex_ThrowsAndRecordsNothing()
        {
            var s = Session();
            Assert.Throws<ArgumentOutOfRangeException>(() => s.Execute(new AddPiece(Piece("d"), 7)));
            Assert.False(s.Dirty);
            Assert.False(s.Undo());
        }

        [Fact]
        public void RemovePiece_UndoRestoresSameIndexAndData()
        {
            var s = Session();
            s.Doc.Pieces[1].Surface = "Ice";
            s.Execute(new RemovePiece(1));
            Assert.Equal("ac", Keys(s));
            AssertLast(EditChangeKind.Removed, 1);

            s.Undo();
            Assert.Equal("abc", Keys(s));
            Assert.Equal("Ice", s.Doc.Pieces[1].Surface);
            Assert.Equal(2f, X(s, 1));
            AssertLast(EditChangeKind.Added, 1);

            s.Redo();
            Assert.Equal("ac", Keys(s));
        }

        [Fact]
        public void IndexedCommands_StayValidAcrossRemoveAndUndo()
        {
            var s = Session();
            s.Execute(new SetPose(2, At(3), At(30)));
            s.Execute(new RemovePiece(0));
            s.Execute(new SetPose(1, At(30), At(31)));
            Assert.Equal(31f, X(s, 1));

            s.Undo();
            s.Undo();
            s.Undo();
            Assert.Equal("abc", Keys(s));
            Assert.Equal(new[] { 1f, 2f, 3f }, s.Doc.Pieces.Select(p => p.Pos[0]));

            s.Redo();
            s.Redo();
            s.Redo();
            Assert.Equal("bc", Keys(s));
            Assert.Equal(31f, X(s, 1));
        }

        [Fact]
        public void SetPose_SetsPosAndRot_UndoRestores()
        {
            var s = Session();
            var after = new Pose { Pos = new[] { 7f, 8f, 9f }, Rot = new[] { 0f, 1f, 0f, 0f } };
            s.Execute(new SetPose(0, At(1), after));
            after.Pos[0] = 99;
            Assert.Equal(new[] { 7f, 8f, 9f }, s.Doc.Pieces[0].Pos);
            Assert.Equal(new[] { 0f, 1f, 0f, 0f }, s.Doc.Pieces[0].Rot);
            AssertLast(EditChangeKind.Updated, 0);

            s.Undo();
            Assert.Equal(new[] { 1f, 0f, 0f }, s.Doc.Pieces[0].Pos);
            Assert.Equal(new[] { 0f, 0f, 0f, 1f }, s.Doc.Pieces[0].Rot);
            AssertLast(EditChangeKind.Updated, 0);
        }

        [Fact]
        public void SetPose_ConsecutiveWithinHalfSecond_UndoAsOne()
        {
            var s = Session();
            s.Execute(new SetPose(0, At(1), At(2)));
            _now = 0.4;
            s.Execute(new SetPose(0, At(2), At(3)));
            _now = 0.8; // window slides: 0.4 s after the previous move
            s.Execute(new SetPose(0, At(3), At(4)));

            Assert.True(s.Undo());
            Assert.Equal(1f, X(s, 0));
            Assert.False(s.Undo());
            s.Redo();
            Assert.Equal(4f, X(s, 0));
        }

        [Fact]
        public void SetPose_AfterHalfSecond_IsSeparate()
        {
            var s = Session();
            s.Execute(new SetPose(0, At(1), At(2)));
            _now = 0.6;
            s.Execute(new SetPose(0, At(2), At(3)));
            s.Undo();
            Assert.Equal(2f, X(s, 0));
        }

        [Fact]
        public void SetPose_OtherIndexOrInterveningCommand_IsSeparate()
        {
            var s = Session();
            s.Execute(new SetPose(0, At(1), At(5)));
            s.Execute(new SetPose(1, At(2), At(6)));
            s.Execute(new SetPose(0, At(5), At(7)));
            s.Undo();
            Assert.Equal(5f, X(s, 0));
            Assert.Equal(6f, X(s, 1));

            s.Execute(new SetSurface(0, null, "Ice"));
            s.Execute(new SetPose(0, At(5), At(8)));
            s.Undo();
            Assert.Equal(5f, X(s, 0));
            Assert.Equal("Ice", s.Doc.Pieces[0].Surface);
        }

        [Fact]
        public void SetPose_AfterUndoOrSave_DoesNotMerge()
        {
            var s = Session();
            s.Execute(new SetPose(0, At(1), At(2)));
            s.Undo();
            s.Redo();
            s.Execute(new SetPose(0, At(2), At(3)));
            s.Undo();
            Assert.Equal(2f, X(s, 0));

            s.Redo();
            s.Execute(new SetPose(0, At(3), At(4)));
            s.MarkSaved();
            Assert.False(s.Dirty);
            s.Execute(new SetPose(0, At(4), At(5)));
            s.Undo();
            Assert.Equal(4f, X(s, 0));
            Assert.True(s.Dirty);
        }

        [Fact]
        public void SetSurface_DoUndo()
        {
            var s = Session();
            s.Execute(new SetSurface(2, null, "Ice"));
            Assert.Equal("Ice", s.Doc.Pieces[2].Surface);
            AssertLast(EditChangeKind.Updated, 2);
            s.Undo();
            Assert.Null(s.Doc.Pieces[2].Surface);
        }

        [Fact]
        public void SetScale_DoUndo_Copies()
        {
            var s = Session();
            var after = new[] { 2f, 1f, 0.5f };
            s.Execute(new SetScale(1, s.Doc.Pieces[1].Scale, after));
            after[0] = 99f; // the command keeps its own copy
            Assert.Equal(new[] { 2f, 1f, 0.5f }, s.Doc.Pieces[1].Scale);
            AssertLast(EditChangeKind.Updated, 1);
            Assert.True(s.Dirty);
            s.Undo();
            Assert.Equal(new[] { 1f, 1f, 1f }, s.Doc.Pieces[1].Scale);
            s.Redo();
            Assert.Equal(2f, s.Doc.Pieces[1].Scale[0]);
        }

        [Fact]
        public void SetTransform_PoseAndScale_OneUndoStep()
        {
            var s = Session();
            var p = s.Doc.Pieces[1];
            var beforePose = new Pose { Pos = p.Pos, Rot = p.Rot };
            var beforeScale = p.Scale;
            var afterPose = new Pose { Pos = new[] { 7f, 8f, 9f }, Rot = new[] { 0f, 0f, 0f, 1f } };
            s.Execute(new SetTransform(1, beforePose, beforeScale, afterPose, new[] { 2f, 1f, 1f }));
            Assert.Equal(new[] { 7f, 8f, 9f }, s.Doc.Pieces[1].Pos);
            Assert.Equal(new[] { 2f, 1f, 1f }, s.Doc.Pieces[1].Scale);
            AssertLast(EditChangeKind.Updated, 1);
            s.Undo();
            Assert.Equal(new[] { 1f, 1f, 1f }, s.Doc.Pieces[1].Scale);
            Assert.Equal(beforePose.Pos, s.Doc.Pieces[1].Pos);
            s.Redo(); // one step: redo restores both pose and scale
            Assert.Equal(new[] { 7f, 8f, 9f }, s.Doc.Pieces[1].Pos);
            Assert.Equal(new[] { 2f, 1f, 1f }, s.Doc.Pieces[1].Scale);
        }

        [Fact]
        public void SetMarkers_DoUndo_DeepCopies()
        {
            var s = Session();
            var after = new Markers { Start = At(4), Finish = At(5), Podium = At(6), Checkpoints = { At(7) } };
            s.Execute(new SetMarkers(s.Doc.Markers, after));
            after.Start.Pos[0] = 99;
            after.Checkpoints.Clear();
            Assert.Equal(4f, s.Doc.Markers.Start.Pos[0]);
            Assert.Single(s.Doc.Markers.Checkpoints);
            AssertLast(EditChangeKind.MarkersChanged);

            s.Doc.Markers.Start.Pos[0] = 50; // live edits must not reach history
            s.Undo();
            Assert.Equal(0f, s.Doc.Markers.Start.Pos[0]);
            Assert.Equal(10f, s.Doc.Markers.Finish.Pos[0]);
            Assert.Null(s.Doc.Markers.Podium);
            Assert.Empty(s.Doc.Markers.Checkpoints);

            s.Redo();
            Assert.Equal(4f, s.Doc.Markers.Start.Pos[0]);
            Assert.Single(s.Doc.Markers.Checkpoints);
        }

        [Fact]
        public void SetMeta_DoUndo()
        {
            var s = Session();
            var before = MapMeta.From(s.Doc);
            var after = MapMeta.From(s.Doc);
            after.Name = "New";
            after.Id = "me.new";
            after.Author = "Me";
            after.Version = "2.0.0";
            after.DeathDepth = -20f;
            after.Description = "d";
            after.Laps = 3;
            s.Execute(new SetMeta(before, after));
            Assert.Equal(("New", "me.new", "Me", "2.0.0", -20f),
                (s.Doc.Name, s.Doc.Id, s.Doc.Author, s.Doc.Version, s.Doc.DeathDepth));
            Assert.Equal(("d", 3), (s.Doc.Description, s.Doc.Laps));
            AssertLast(EditChangeKind.MetaChanged);

            s.Undo();
            Assert.Equal(("Map", "author.map", "Author", "1.0.0", -50f),
                (s.Doc.Name, s.Doc.Id, s.Doc.Author, s.Doc.Version, s.Doc.DeathDepth));
            Assert.Equal(("", 1), (s.Doc.Description, s.Doc.Laps));
        }

        [Fact]
        public void CopyPaste_AppendsOffsetCopies()
        {
            var s = Session();
            Assert.False(s.Copy());
            s.Selection.Set(1);
            Assert.True(s.Copy());
            s.Doc.Pieces[1].Pos[0] = 100; // clipboard is a snapshot

            s.Execute(new Paste(s.Clipboard.ToList(), new Vec3(1, 2, 3)));
            Assert.Equal("abcb", Keys(s));
            Assert.Equal(new[] { 3f, 2f, 3f }, s.Doc.Pieces[3].Pos);
            Assert.Equal(new[] { 2f, 0f, 0f }, s.Clipboard[0].Pos);
            AssertLast(EditChangeKind.Added, 3);
        }

        [Fact]
        public void Paste_ManyPieces_UndoRedo()
        {
            var s = Session();
            var source = new List<PieceRef> { Piece("x", 1), Piece("y", 2) };
            s.Execute(new Paste(source, new Vec3(10, 0, 0)));
            source.Clear();
            AssertLast(EditChangeKind.Added, 3, 4);
            Assert.Equal(12f, X(s, 4));

            s.Undo();
            Assert.Equal("abc", Keys(s));
            AssertLast(EditChangeKind.Removed, 3, 4);

            s.Redo();
            Assert.Equal("abcxy", Keys(s));
            Assert.Equal(11f, X(s, 3));
        }

        [Fact]
        public void Paste_Empty_RecordsNothing()
        {
            var s = Session();
            s.Execute(new Paste(new List<PieceRef>(), new Vec3(1, 0, 0)));
            Assert.False(s.Dirty);
            Assert.False(s.Undo());
            Assert.Empty(_changes);
        }

        [Fact]
        public void AddAndPaste_BeyondMaxPieces_AreIgnored()
        {
            var doc = Document();
            while (doc.Pieces.Count < MapSerializer.MaxPieces - 1) doc.Pieces.Add(Piece("z"));
            var s = Session(doc);
            s.Execute(new Paste(new[] { Piece("x"), Piece("y") }, default));
            Assert.Equal(MapSerializer.MaxPieces - 1, s.Doc.Pieces.Count);
            s.Execute(new AddPiece(Piece("x"), null));
            s.Execute(new AddPiece(Piece("y"), null));
            Assert.Equal(MapSerializer.MaxPieces, s.Doc.Pieces.Count);
            s.Undo();
            Assert.False(s.Undo());
        }

        [Fact]
        public void Selection_FollowsInsertAndRemove()
        {
            var s = Session();
            s.Selection.Set(1);
            s.Execute(new AddPiece(Piece("d"), 0));
            Assert.Equal(2, s.Selection.Primary);
            s.Execute(new RemovePiece(0));
            Assert.Equal(1, s.Selection.Primary);
            s.Execute(new RemovePiece(2));
            Assert.Equal(1, s.Selection.Primary);
            s.Execute(new RemovePiece(1));
            Assert.Null(s.Selection.Primary);
            s.Selection.Set(5);
            Assert.Null(s.Selection.Primary);
        }

        [Fact]
        public void Copy_CopiesAllSelected_InIndexOrder()
        {
            var s = Session();
            s.Selection.Set(2);
            s.Selection.Toggle(0);
            Assert.True(s.Copy());
            Assert.Equal(new[] { "L/tile/a", "L/tile/c" }, s.Clipboard.Select(p => p.Piece));
        }

        [Fact]
        public void Batch_DoUndoRedo()
        {
            var s = Session();
            s.Execute(new Batch(new IEditCommand[] { new SetPose(0, At(1), At(5)), new SetPose(1, At(2), At(6)) }));
            Assert.Equal(new[] { 5f, 6f, 3f }, s.Doc.Pieces.Select(p => p.Pos[0]));
            Assert.True(s.Undo());
            Assert.Equal(new[] { 1f, 2f, 3f }, s.Doc.Pieces.Select(p => p.Pos[0]));
            Assert.False(s.Undo());
            Assert.True(s.Redo());
            Assert.Equal(new[] { 5f, 6f, 3f }, s.Doc.Pieces.Select(p => p.Pos[0]));
        }

        [Fact]
        public void Batch_ChangesCombined()
        {
            var s = Session();
            s.Execute(new Batch(new IEditCommand[] { new SetPose(2, At(3), At(5)), new SetPose(0, At(1), At(6)) }));
            Assert.Single(_changes);
            AssertLast(EditChangeKind.Updated, 0, 2);
        }

        [Fact]
        public void Batch_Removes_CombinedAsPreRemovalPositions()
        {
            var s = Session();
            s.Selection.Set(2);
            s.Execute(new Batch(new IEditCommand[] { new RemovePiece(0), new RemovePiece(0) }));
            Assert.Equal("c", Keys(s));
            Assert.Single(_changes);
            AssertLast(EditChangeKind.Removed, 0, 1);
            Assert.Equal(0, s.Selection.Primary);

            s.Undo();
            Assert.Equal("abc", Keys(s));
            Assert.Equal(2, _changes.Count);
            AssertLast(EditChangeKind.Added, 0, 1);
            Assert.Equal(2, s.Selection.Primary);
        }

        [Fact]
        public void Batch_UndoSkipsCommandsThatDidNothing()
        {
            var doc = Document();
            while (doc.Pieces.Count < MapSerializer.MaxPieces - 1) doc.Pieces.Add(Piece("z"));
            var s = Session(doc);
            s.Execute(new Batch(new IEditCommand[] { new AddPiece(Piece("x"), null), new AddPiece(Piece("y"), null) }));
            s.Undo();
            Assert.Equal(MapSerializer.MaxPieces - 1, s.Doc.Pieces.Count);
            Assert.Equal("L/tile/a", s.Doc.Pieces[0].Piece);
        }

        // Changes nothing in the document; reports a change, and throws on Undo.
        private sealed class ThrowsOnUndo : IEditCommand
        {
            public void Do(MapDocument d, List<EditChange> ch) => ch.Add(new EditChange(EditChangeKind.MetaChanged));
            public void Undo(MapDocument d, List<EditChange> ch) => throw new InvalidOperationException("undo");
        }

        [Fact]
        public void Batch_ChildThrowsInDo_DocumentUnchanged_NoUndoEntry()
        {
            var s = Session();
            var batch = new Batch(new IEditCommand[] { new RemovePiece(0), new SetPose(0, At(2), At(9)), new RemovePiece(9) });
            Assert.Throws<ArgumentOutOfRangeException>(() => s.Execute(batch));
            Assert.Equal("abc", Keys(s));
            Assert.Equal(new[] { 1f, 2f, 3f }, s.Doc.Pieces.Select(p => p.Pos[0]));
            Assert.False(s.Dirty);
            Assert.False(s.Undo());
            Assert.Empty(_changes);
        }

        [Fact]
        public void Batch_ChildThrowsInUndo_DocumentUnchanged()
        {
            var doc = Document();
            var batch = new Batch(new IEditCommand[] { new ThrowsOnUndo(), new RemovePiece(0), new SetPose(0, At(2), At(9)) });
            var changes = new List<EditChange>();
            batch.Do(doc, changes);
            changes.Clear();

            Assert.Throws<InvalidOperationException>(() => batch.Undo(doc, changes));
            Assert.Equal(new[] { 9f, 3f }, doc.Pieces.Select(p => p.Pos[0]));
            Assert.Empty(changes);
        }

        [Fact]
        public void Batch_PoseOnlySameIndexes_MergesWithinWindow()
        {
            var s = Session();
            s.Execute(new Batch(new IEditCommand[] { new SetPose(0, At(1), At(2)), new SetPose(1, At(2), At(3)) }));
            _now = 0.4;
            s.Execute(new Batch(new IEditCommand[] { new SetPose(1, At(3), At(4)), new SetPose(0, At(2), At(5)) }));
            Assert.True(s.Undo());
            Assert.Equal(new[] { 1f, 2f }, new[] { X(s, 0), X(s, 1) });
            Assert.False(s.Undo());
            s.Redo();
            Assert.Equal(new[] { 5f, 4f }, new[] { X(s, 0), X(s, 1) });
        }

        [Fact]
        public void Batch_OtherIndexesOrLate_IsSeparate()
        {
            var s = Session();
            s.Execute(new Batch(new IEditCommand[] { new SetPose(0, At(1), At(2)), new SetPose(1, At(2), At(3)) }));
            s.Execute(new Batch(new IEditCommand[] { new SetPose(0, At(2), At(4)), new SetPose(2, At(3), At(4)) }));
            _now = 0.6;
            s.Execute(new Batch(new IEditCommand[] { new SetPose(0, At(4), At(5)), new SetPose(2, At(4), At(5)) }));
            int steps = 0;
            while (s.Undo()) steps++;
            Assert.Equal(3, steps);
        }

        [Fact]
        public void Execute_AfterUndo_ClearsRedo()
        {
            var s = Session();
            s.Execute(new AddPiece(Piece("d"), null));
            s.Undo();
            s.Execute(new AddPiece(Piece("e"), null));
            Assert.False(s.Redo());
            Assert.Equal("abce", Keys(s));
        }

        [Fact]
        public void History_KeepsNewest500()
        {
            var s = Session();
            for (int i = 0; i < 501; i++) s.Execute(new AddPiece(Piece("d"), null));
            int undone = 0;
            while (s.Undo()) undone++;
            Assert.Equal(500, undone);
            Assert.Equal(4, s.Doc.Pieces.Count);
        }

        [Fact]
        public void UndoStack_DropsOldest()
        {
            var stack = new UndoStack(2);
            var a = new RemovePiece(0);
            var b = new RemovePiece(1);
            var c = new RemovePiece(2);
            stack.Push(a);
            stack.Push(b);
            stack.Push(c);
            Assert.Equal(2, stack.UndoCount);
            Assert.Same(c, stack.Undo());
            Assert.Same(b, stack.Undo());
            Assert.Null(stack.Undo());
            Assert.Equal(2, stack.RedoCount);
            Assert.Same(b, stack.Redo());
            Assert.Equal(500, UndoStack.DefaultCapacity);
        }

        [Fact]
        public void EditedDocument_RoundTripsThroughSerializer()
        {
            var s = Session();
            s.Execute(new AddPiece(Piece("d", 4), 0));
            s.Execute(new SetPose(1, At(1), new Pose { Pos = new[] { 1.5f, 2f, -3f }, Rot = new[] { 0f, 0.7071068f, 0f, 0.7071068f } }));
            s.Execute(new SetSurface(2, null, "Ice"));
            s.Execute(new RemovePiece(3));
            s.Selection.Set(0);
            s.Copy();
            s.Execute(new Paste(s.Clipboard.ToList(), new Vec3(0, 5, 0)));

            var loaded = MapSerializer.Load(MapSerializer.Save(s.Doc));

            Assert.True(MapValidator.Validate(loaded).IsValid);
            Assert.Equal(4, loaded.Pieces.Count);
            for (int i = 0; i < loaded.Pieces.Count; i++)
            {
                var a = s.Doc.Pieces[i];
                var b = loaded.Pieces[i];
                Assert.Equal(a.Piece, b.Piece);
                Assert.Equal(a.Pos, b.Pos);
                Assert.Equal(a.Rot, b.Rot);
                Assert.Equal(a.Scale, b.Scale);
                Assert.Equal(a.Surface, b.Surface);
            }
        }
    }
}
