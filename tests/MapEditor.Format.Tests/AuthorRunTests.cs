using System;
using System.Collections.Generic;
using System.IO;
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

        private MapDocument OnDisk() => MapSerializer.Load(File.ReadAllText(File_));
        private void Put(MapDocument d) => File.WriteAllText(File_, MapSerializer.Save(d));
        private string Ghost() => File.ReadAllText(RecordPaths.Author(File_, Doc()));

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
        public void Promote_WritesTimeAndGhost()
        {
            Put(Doc(6000));
            Assert.True(AuthorRun.Promote(File_, Doc(), 5000, "ghost"));
            Assert.Equal(5000, OnDisk().AuthorTimeMs);
            Assert.Equal(LayoutHash.Of(Doc()), OnDisk().AuthorLayout);
            Assert.Equal("ghost", Ghost());
        }

        [Fact]
        public void Promote_KeepsAFasterAuthorRun()
        {
            Put(Doc(4000));
            Assert.False(AuthorRun.Promote(File_, Doc(), 5000, "ghost"));
            Assert.Equal(4000, OnDisk().AuthorTimeMs);
            Assert.False(File.Exists(RecordPaths.Author(File_, Doc())));
        }

        [Fact]
        public void Promote_IgnoresARunOfAnotherLayout()
        {
            Put(Doc());
            var driven = Doc();
            driven.Pieces[0].Pos[0] = 9f;
            Assert.False(AuthorRun.Promote(File_, driven, 5000, "ghost"));
            Assert.Equal(0, OnDisk().AuthorTimeMs);
        }

        [Fact]
        public void KeepBest_TakesTheFasterTimeFromTheFile()
        {
            Put(Doc(4000));
            var session = Doc(6000);
            AuthorRun.KeepBest(session, File_);
            Assert.Equal(4000, session.AuthorTimeMs);
        }

        [Fact]
        public void KeepBest_LeavesAFasterDocumentAndAnEditedLayoutAlone()
        {
            Put(Doc(6000));
            var faster = Doc(4000);
            AuthorRun.KeepBest(faster, File_);
            Assert.Equal(4000, faster.AuthorTimeMs);

            var edited = Doc();
            edited.Pieces[0].Pos[0] = 9f;
            AuthorRun.KeepBest(edited, File_);
            Assert.Equal(0, edited.AuthorTimeMs);
        }

        [Fact]
        public void KeepBest_WithoutAFileDoesNothing()
        {
            var d = Doc(4000);
            AuthorRun.KeepBest(d, null);
            AuthorRun.KeepBest(d, File_);
            Assert.Equal(4000, d.AuthorTimeMs);
        }
    }
}
