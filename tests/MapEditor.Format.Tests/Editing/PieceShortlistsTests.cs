using MapEditor.Format.Editing;
using Xunit;

namespace MapEditor.Format.Tests.Editing
{
    public class PieceShortlistsTests
    {
        [Fact]
        public void PushRecentPutsNewestFirst()
        {
            var csv = PieceShortlists.PushRecent(PieceShortlists.PushRecent("", "tile/a"), "tile/b");
            Assert.Equal(new[] { "tile/b", "tile/a" }, PieceShortlists.Parse(csv));
        }

        [Fact]
        public void PushRecentMovesARepeatToTheFront()
        {
            Assert.Equal("a|c|b", PieceShortlists.PushRecent("c|b|a", "a"));
        }

        [Fact]
        public void PushRecentKeepsTwelve()
        {
            var csv = "";
            for (int i = 1; i <= 13; i++) csv = PieceShortlists.PushRecent(csv, "p" + i);
            var ids = PieceShortlists.Parse(csv);
            Assert.Equal(12, ids.Count);
            Assert.Equal("p13", ids[0]);
            Assert.Equal("p2", ids[11]);
        }

        [Fact]
        public void ToggleAddsThenRemoves()
        {
            var on = PieceShortlists.Toggle("a|b", "c");
            Assert.Equal("a|b|c", on);
            Assert.Equal("a|b", PieceShortlists.Toggle(on, "c"));
            Assert.Equal("b", PieceShortlists.Toggle("a|b", "a"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("|| ")]
        public void EmptyInputIsAnEmptyList(string csv)
        {
            Assert.Empty(PieceShortlists.Parse(csv));
            Assert.Equal("a", PieceShortlists.PushRecent(csv, "a"));
            Assert.Equal("a", PieceShortlists.Toggle(csv, "a"));
        }

        [Fact]
        public void BranchKeepsTheListOrderAndHidesUnknownIds()
        {
            var node = PieceShortlists.Branch("Recent", "b|gone|a", id => id != "gone");
            Assert.Equal("Recent", node.Name);
            Assert.Equal(new[] { "b", "a" }, node.PieceIds);
            Assert.Equal(2, node.Count);
            Assert.Empty(node.Children);
        }
    }
}
