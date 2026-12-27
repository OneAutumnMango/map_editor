using System.Collections.Generic;
using System.Linq;
using MapEditor.Format.Editing;
using Xunit;

namespace MapEditor.Format.Tests.Editing
{
    public class PodiumSelectionTests
    {
        private static Pose At(float x, float y = 0f) => new Pose { Pos = new[] { x, y, 0f }, Rot = new[] { 0f, 0f, 0f, 1f } };

        private static EditSession Session() => new EditSession(new MapDocument
        {
            Pieces = new List<PieceRef>
            {
                new PieceRef { Piece = "p0", Pos = new[] { 0f, 0f, 0f }, Rot = new[] { 0f, 0f, 0f, 1f }, Scale = new[] { 1f, 1f, 1f } },
            },
            Markers = new Markers { Start = At(-5), Finish = At(10), Podium = At(20) },
        });

        [Fact]
        public void Podium_IsSelected_AndDroppedWhenRemoved()
        {
            var s = Session();
            s.Selection.Set(MarkerKind.Podium);
            Assert.True(s.Selection.Contains(MarkerKind.Podium));
            Assert.Equal(new[] { MarkerKind.Podium }, s.Selection.Markers);
            Assert.Equal(MarkerKind.Podium, s.Selection.LastMarker);
            Assert.Equal(1, s.Selection.Total);
            Assert.Null(s.Selection.Primary);

            s.Execute(new SetMarkers(s.Doc.Markers, new Markers { Start = At(-5), Finish = At(10) }));
            Assert.Equal(0, s.Selection.Total);
        }

        [Fact]
        public void Podium_MovesInOneUndoStep()
        {
            var s = Session();
            var m0 = s.Doc.Markers;
            var m1 = GroupEdits.WithMarker(m0, MarkerKind.Podium, At(20, 3));
            s.Execute(GroupEdits.Move(new[] { 0 }, new[] { At(0) }, new[] { At(0, 3) }, m0, m1));
            Assert.Equal(3f, GroupEdits.MarkerPose(s.Doc.Markers, MarkerKind.Podium).Pos[1]);
            Assert.Equal(0f, s.Doc.Markers.Finish.Pos[1]);

            Assert.True(s.Undo());
            Assert.Equal(0f, s.Doc.Markers.Podium.Pos[1]);
            Assert.Equal(0f, s.Doc.Pieces[0].Pos[1]);
            Assert.False(s.Undo());
        }

        [Fact]
        public void Podium_SurvivesSelectAll()
        {
            var s = Session();
            s.Selection.Set(MarkerKind.Podium);
            s.Selection.SelectAll();
            Assert.Equal(new[] { MarkerKind.Start, MarkerKind.Finish, MarkerKind.Podium }, s.Selection.Markers);
            Assert.Equal(new[] { 0 }, s.Selection.Indexes);
            Assert.Equal(4, s.Selection.Total);
        }
    }
}
