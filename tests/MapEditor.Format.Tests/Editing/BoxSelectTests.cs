using System.Collections.Generic;
using System.Linq;
using MapEditor.Format.Editing;
using Xunit;

namespace MapEditor.Format.Tests.Editing
{
    public class BoxSelectTests
    {
        [Theory]
        [InlineData(5.9f, 0f, false)]
        [InlineData(0f, -5.9f, false)]
        [InlineData(6f, 0f, true)]
        [InlineData(0f, -6f, true)]
        [InlineData(4.5f, 4.5f, true)] // 6.36 px diagonally
        public void IsDrag_FromSixPixels(float dx, float dy, bool drag) =>
            Assert.Equal(drag, BoxSelect.IsDrag(100f, 200f, 100f + dx, 200f + dy));

        [Theory]
        [InlineData(10f, 20f, 30f, 40f)]
        [InlineData(30f, 40f, 10f, 20f)]
        [InlineData(10f, 40f, 30f, 20f)]
        [InlineData(30f, 20f, 10f, 40f)]
        public void Contains_CornersInAnyOrder(float ax, float ay, float bx, float by)
        {
            Assert.True(BoxSelect.Contains(ax, ay, bx, by, 20f, 30f));
            Assert.True(BoxSelect.Contains(ax, ay, bx, by, 10f, 40f)); // the edge counts
            Assert.False(BoxSelect.Contains(ax, ay, bx, by, 9f, 30f));
            Assert.False(BoxSelect.Contains(ax, ay, bx, by, 31f, 30f));
            Assert.False(BoxSelect.Contains(ax, ay, bx, by, 20f, 19f));
            Assert.False(BoxSelect.Contains(ax, ay, bx, by, 20f, 41f));
        }

        private static EditSession Session(bool markers = true)
        {
            Pose At(float x) => new Pose { Pos = new[] { x, 0f, 0f }, Rot = new[] { 0f, 0f, 0f, 1f } };
            return new EditSession(new MapDocument
            {
                Pieces = Enumerable.Range(0, 4).Select(i => new PieceRef
                {
                    Piece = "p" + i, Pos = new[] { (float)i, 0f, 0f }, Rot = new[] { 0f, 0f, 0f, 1f }, Scale = new[] { 1f, 1f, 1f },
                }).ToList(),
                Markers = markers ? new Markers { Start = At(-5), Finish = At(10) } : new Markers(),
            });
        }

        private static readonly MarkerKind[] NoMarkers = new MarkerKind[0];

        private static List<int> Count(EditSession s)
        {
            var events = new List<int>();
            s.Selection.Changed += () => events.Add(s.Selection.Total);
            return events;
        }

        [Fact]
        public void SetMany_Replaces_FiringChangedOnce()
        {
            var s = Session();
            s.Selection.Set(0);
            var events = Count(s);
            s.Selection.SetMany(new[] { 1, 3 }, new[] { MarkerKind.Finish }, add: false);
            Assert.Equal(new[] { 1, 3 }, s.Selection.Indexes);
            Assert.Equal(new[] { MarkerKind.Finish }, s.Selection.Markers);
            Assert.Equal(3, s.Selection.Primary);
            Assert.Equal(new[] { 3 }, events);
        }

        [Fact]
        public void SetMany_Adds_KeepingTheRest_WithoutDuplicates()
        {
            var s = Session();
            s.Selection.Set(2);
            s.Selection.Toggle(MarkerKind.Start);
            var events = Count(s);
            s.Selection.SetMany(new[] { 0, 2, 0 }, new[] { MarkerKind.Start, MarkerKind.Finish }, add: true);
            Assert.Equal(new[] { 0, 2 }, s.Selection.Indexes);
            Assert.Equal(new[] { MarkerKind.Start, MarkerKind.Finish }, s.Selection.Markers);
            Assert.Equal(4, s.Selection.Total);
            Assert.Single(events);
        }

        [Fact]
        public void SetMany_NothingNew_DoesNotFireChanged()
        {
            var s = Session();
            s.Selection.SetMany(new[] { 1, 2 }, NoMarkers, add: false);
            var events = Count(s);
            s.Selection.SetMany(new[] { 1, 2 }, NoMarkers, add: false);
            s.Selection.SetMany(new[] { 2 }, NoMarkers, add: true);
            s.Selection.SetMany(new int[0], NoMarkers, add: true);
            Assert.Empty(events);
        }

        [Fact]
        public void SetMany_EmptyReplace_Clears()
        {
            var s = Session();
            s.Selection.Set(1);
            var events = Count(s);
            s.Selection.SetMany(new int[0], NoMarkers, add: false);
            Assert.Equal(0, s.Selection.Total);
            Assert.Single(events);
        }

        [Fact]
        public void SetMany_IgnoresOutOfRangeAndMissingMarkers()
        {
            var s = Session(markers: false);
            s.Selection.SetMany(new[] { -1, 1, 4 }, new[] { MarkerKind.Start }, add: false);
            Assert.Equal(new[] { 1 }, s.Selection.Indexes);
            Assert.Empty(s.Selection.Markers);
        }
    }
}
