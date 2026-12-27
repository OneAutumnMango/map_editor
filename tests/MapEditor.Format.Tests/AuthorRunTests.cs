using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MapEditor.Format.Editing;
using MapEditor.Format.Records;
using Xunit;

namespace MapEditor.Format.Tests
{
    public sealed class AuthorRunTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "author-run-" + Guid.NewGuid().ToString("N"));
        private string File_ => Path.Combine(_dir, "a.b.ssmap.json");

        public AuthorRunTests() => Directory.CreateDirectory(_dir);
        public void Dispose() => Directory.Delete(_dir, true);

        private static MapDocument Doc(int ms = 0)
        {
            var d = new MapDocument
            {
                Id = "a.b", Name = "n", Author = "a", Version = "1.0.0", Host = "level",
                Pieces = new List<PieceRef> { new PieceRef { Piece = "tile/a", Pos = new[] { 1f, 2f, 3f } } },
                Markers = new Markers { Start = new Pose(), Finish = new Pose { Pos = new[] { 5f, 0f, 0f } } },
            };
            if (ms > 0) { d.AuthorTimeMs = ms; d.AuthorLayout = LayoutHash.Of(d); }
            return d;
        }

        [Theory]
        [InlineData(0, 5000, true)]     // no author time yet
        [InlineData(6000, 5000, true)]
        [InlineData(5000, 5000, false)]
        [InlineData(4000, 5000, false)]
        [InlineData(0, 0, false)]
        public void Beats_OnlyAFasterRun(int author, int run, bool expected) => Assert.Equal(expected, AuthorRun.Beats(Doc(author), run));

        [Fact]
        public void Beats_ATimeOfAnotherLayout()
        {
            var d = Doc(4000);
            d.AuthorLayout = "00000000";
            Assert.True(AuthorRun.Beats(d, 9000));
        }

        [Fact]
        public void DeleteAuthorGhosts_RemovesEveryLayoutOfThisMapOnly()
        {
            var mine = new[] { "a.b-01234567.author.ghost", "a.b-89abcdef.author.ghost" };
            var others = new[] { "a.b-copy-01234567.author.ghost", "a.b.ssmap.json" };
            foreach (var n in mine.Concat(others)) File.WriteAllText(Path.Combine(_dir, n), "x");
            MapFileRules.DeleteAuthorGhosts(File_);
            Assert.Equal(others.OrderBy(n => n), Directory.GetFiles(_dir).Select(Path.GetFileName).OrderBy(n => n));
        }
    }
}
