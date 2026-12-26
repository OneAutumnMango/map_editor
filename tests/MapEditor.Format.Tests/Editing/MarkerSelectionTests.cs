using System;
using System.Collections.Generic;
using System.Linq;
using MapEditor.Format.Editing;
using Xunit;

namespace MapEditor.Format.Tests.Editing
{
    public class MarkerSelectionTests
    {
        private static PieceRef Piece(string id, float x) => new PieceRef
        {
            Piece = id, Pos = new[] { x, 0f, 0f }, Rot = new[] { 0f, 0f, 0f, 1f }, Scale = new[] { 1f, 1f, 1f },
        };

        private static Pose At(float x, float y = 0f) => new Pose { Pos = new[] { x, y, 0f }, Rot = new[] { 0f, 0f, 0f, 1f } };

        private static EditSession Session(Func<double> clock = null, bool markers = true) => new EditSession(new MapDocument
        {
            Pieces = Enumerable.Range(0, 4).Select(i => Piece("p" + i, i)).ToList(),
            Markers = markers ? new Markers { Start = At(-5), Finish = At(10) } : new Markers(),
        }, clock);

        [Fact]
        public void SelectAll_IncludesBothMarkers_PrimaryStaysTheLastPiece()
        {
            var s = Session();
            s.Selection.SelectAll();
            Assert.Equal(new[] { 0, 1, 2, 3 }, s.Selection.Indexes);
            Assert.Equal(new[] { MarkerKind.Start, MarkerKind.Finish }, s.Selection.Markers);
            Assert.Equal(4, s.Selection.Count);
            Assert.Equal(6, s.Selection.Total);
            Assert.Equal(3, s.Selection.Primary);
            Assert.True(s.Selection.Contains(MarkerKind.Start));
            Assert.True(s.Selection.Contains(MarkerKind.Finish));
        }

        [Fact]
        public void SelectAll_WithoutMarkers_SelectsOnlyPieces()
        {
            var s = Session(markers: false);
            s.Selection.SelectAll();
            Assert.Empty(s.Selection.Markers);
            Assert.Equal(4, s.Selection.Total);
        }

        [Fact]
        public void Markers_SetAndToggle_KeepPieceIndexesApart()
        {
            var s = Session();
            int events = 0;
            s.Selection.Changed += () => events++;
            s.Selection.Set(MarkerKind.Start);
            Assert.Equal(MarkerKind.Start, s.Selection.LastMarker);
            Assert.Null(s.Selection.Primary);
            Assert.Equal(0, s.Selection.Count);
            Assert.Equal(1, s.Selection.Total);
            Assert.Empty(s.Selection.Indexes);
            s.Selection.Toggle(2);
            s.Selection.Toggle(MarkerKind.Finish);
            Assert.Equal(2, s.Selection.Primary); // markers are never the primary
            Assert.Equal(MarkerKind.Finish, s.Selection.LastMarker);
            Assert.Equal(new[] { 2 }, s.Selection.Indexes);
            s.Selection.Toggle(MarkerKind.Start);
            Assert.Equal(new[] { MarkerKind.Finish }, s.Selection.Markers);
            s.Selection.Set(1); // a piece alone drops the markers
            Assert.Empty(s.Selection.Markers);
            Assert.Equal(5, events);
        }

        [Fact]
        public void Markers_TheMapDoesNotHave_AreIgnored_AndDroppedWhenRemoved()
        {
            var s = Session(markers: false);
            s.Selection.Set(MarkerKind.Start);
            s.Selection.Toggle(MarkerKind.Finish);
            Assert.Equal(0, s.Selection.Total);

            var t = Session();
            t.Selection.Toggle(MarkerKind.Start);
            t.Selection.Toggle(1);
            var before = t.Doc.Markers;
            t.Execute(new SetMarkers(before, new Markers { Finish = At(10) }));
            Assert.Empty(t.Selection.Markers);
            Assert.Equal(new[] { 1 }, t.Selection.Indexes);
        }

        [Fact]
        public void IndexShifting_LeavesMarkersSelected()
        {
            var s = Session();
            s.Selection.Toggle(MarkerKind.Start);
            s.Selection.Toggle(2);
            s.Execute(new AddPiece(Piece("x", 9), 0));
            Assert.Equal(new[] { 3 }, s.Selection.Indexes);
            s.Execute(new RemovePiece(0));
            Assert.Equal(new[] { 2 }, s.Selection.Indexes);
            Assert.Equal(new[] { MarkerKind.Start }, s.Selection.Markers);
        }

        [Fact]
        public void GroupMove_IsOneBatchOfPosesAndMarkers_UndoneInOneStep()
        {
            double t = 0;
            var s = Session(() => t);
            var m0 = s.Doc.Markers;
            var m1 = GroupEdits.WithMarker(GroupEdits.WithMarker(m0, MarkerKind.Start, At(-5, 1)), MarkerKind.Finish, At(10, 1));
            var cmd = GroupEdits.Move(new[] { 1, 2 }, new[] { At(1), At(2) }, new[] { At(1, 1), At(2, 1) }, m0, m1);
            var batch = Assert.IsType<Batch>(cmd);
            Assert.Equal(3, batch.Commands.Count);
            Assert.IsType<SetMarkers>(batch.Commands[2]);
            s.Execute(cmd);

            // A second quick move of the same group merges into the first.
            t = 0.1;
            var m2 = GroupEdits.WithMarker(GroupEdits.WithMarker(m1, MarkerKind.Start, At(-5, 2)), MarkerKind.Finish, At(10, 2));
            s.Execute(GroupEdits.Move(new[] { 1, 2 }, new[] { At(1, 1), At(2, 1) }, new[] { At(1, 2), At(2, 2) }, m1, m2));
            Assert.Equal(2f, s.Doc.Pieces[1].Pos[1]);
            Assert.Equal(2f, s.Doc.Pieces[2].Pos[1]);
            Assert.Equal(2f, s.Doc.Markers.Start.Pos[1]);
            Assert.Equal(2f, s.Doc.Markers.Finish.Pos[1]);

            Assert.True(s.Undo()); // one step restores pieces and markers
            Assert.Equal(0f, s.Doc.Pieces[1].Pos[1]);
            Assert.Equal(0f, s.Doc.Pieces[2].Pos[1]);
            Assert.Equal(0f, s.Doc.Markers.Start.Pos[1]);
            Assert.Equal(0f, s.Doc.Markers.Finish.Pos[1]);
            Assert.False(s.Undo());
        }

        [Fact]
        public void Move_WithoutMarkers_IsThePlainSetPoses_MarkersAloneAPlainSetMarkers()
        {
            Assert.IsType<SetPose>(GroupEdits.Move(new[] { 1 }, new[] { At(1) }, new[] { At(1, 1) }, null, null));
            var m0 = new Markers { Start = At(0) };
            Assert.IsType<SetMarkers>(GroupEdits.Move(Array.Empty<int>(), Array.Empty<Pose>(), Array.Empty<Pose>(),
                                                      m0, GroupEdits.WithMarker(m0, MarkerKind.Start, At(1))));
        }

        [Fact]
        public void MarkerMoves_Merge_OnlyWhenTheyMoveTheSameMarkers()
        {
            double t = 0;
            var s = Session(() => t);
            var m0 = s.Doc.Markers;
            var m1 = GroupEdits.WithMarker(m0, MarkerKind.Start, At(-4));
            s.Execute(new SetMarkers(m0, m1));
            t = 0.1;
            var m2 = GroupEdits.WithMarker(m1, MarkerKind.Start, At(-3));
            s.Execute(new SetMarkers(m1, m2));
            t = 0.2;
            var m3 = GroupEdits.WithMarker(m2, MarkerKind.Finish, At(11));
            s.Execute(new SetMarkers(m2, m3)); // another marker: its own step

            Assert.True(s.Undo());
            Assert.Equal(10f, s.Doc.Markers.Finish.Pos[0]);
            Assert.Equal(-3f, s.Doc.Markers.Start.Pos[0]);
            Assert.True(s.Undo());
            Assert.Equal(-5f, s.Doc.Markers.Start.Pos[0]);
            Assert.False(s.Undo());
        }

        [Fact]
        public void DeletingASelectionWithMarkers_DeletesOnlyThePieces()
        {
            var s = Session();
            s.Selection.SelectAll();
            s.Execute(GroupEdits.RemoveAll(s.Selection.Indexes));
            Assert.Empty(s.Doc.Pieces);
            Assert.NotNull(s.Doc.Markers.Start);
            Assert.NotNull(s.Doc.Markers.Finish);
            Assert.Equal(new[] { MarkerKind.Start, MarkerKind.Finish }, s.Selection.Markers);
            Assert.Null(GroupEdits.RemoveAll(s.Selection.Indexes)); // markers alone: nothing to delete
        }

        [Fact]
        public void CopyingASelectionWithMarkers_CopiesOnlyThePieces()
        {
            var s = Session();
            s.Selection.Toggle(MarkerKind.Start);
            s.Selection.Toggle(1);
            s.Selection.Toggle(MarkerKind.Finish);
            Assert.True(s.Copy());
            Assert.Equal(new[] { "p1" }, s.Clipboard.Select(p => p.Piece).ToArray());

            var markersOnly = Session();
            markersOnly.Selection.Set(MarkerKind.Finish);
            Assert.False(markersOnly.Copy());
            Assert.Empty(markersOnly.Clipboard);
        }
    }
}
