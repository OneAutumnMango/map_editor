using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using MapEditor.Format.Records;
using Xunit;

namespace MapEditor.Format.Tests
{
    public class RecordsTests
    {
        private static MapDocument Doc() => new MapDocument
        {
            Id = "a.b", Name = "n", Author = "a", Version = "1", Host = "level",
            Pieces = new List<PieceRef>
            {
                new PieceRef { Piece = "tile/a", Pos = new[] { 1f, 2f, 3f } },
                new PieceRef { Piece = "tile/b" },
            },
            Markers = new Markers { Start = new Pose(), Finish = new Pose { Pos = new[] { 5f, 0f, 0f } } },
        };

        [Fact]
        public void Hash_IsEightLowercaseHex() => Assert.Matches("^[0-9a-f]{8}$", LayoutHash.Of(Doc()));

        // Records and author times on players' disks are named by this: a change to the hash orphans them.
        [Fact]
        public void Hash_IsPinned() => Assert.Equal("c1597d92", LayoutHash.Of(Doc()));

        [Fact]
        public void Hash_IgnoresMetadata()
        {
            var d = Doc();
            d.Name = "x"; d.Author = "y"; d.Description = "z"; d.Version = "9";
            d.AuthorTimeMs = 5; d.AuthorLayout = "abc";
            Assert.Equal(LayoutHash.Of(Doc()), LayoutHash.Of(d));
        }

        [Fact]
        public void Hash_IgnoresTinyMovesAndNegativeZero()
        {
            var d = Doc();
            d.Pieces[0].Pos[0] += 0.00001f;
            d.Pieces[1].Pos[0] = -0.00001f;
            Assert.Equal(LayoutHash.Of(Doc()), LayoutHash.Of(d));
        }

        [Fact]
        public void Hash_IsCultureInvariant()
        {
            var expected = LayoutHash.Of(Doc());
            var old = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal(expected, LayoutHash.Of(Doc()));
            }
            finally { CultureInfo.CurrentCulture = old; }
        }

        public static IEnumerable<object[]> Changes()
        {
            Action<MapDocument>[] changes =
            {
                d => d.Pieces[0].Pos[0] += 0.01f,
                d => d.Pieces[0].Piece = "tile/c",
                d => d.Pieces[0].Rot[1] = 0.5f,
                d => d.Pieces[0].Scale[2] = 2f,
                d => d.Pieces[0].Surface = "Ice",
                d => d.Pieces.Reverse(),
                d => d.Markers.Start.Pos[1] = 1f,
                d => d.Markers.Finish.Rot[0] = 1f,
                d => d.Markers.Finish = null,
                d => d.Laps = 2,
                d => d.Host = "other",
            };
            foreach (var c in changes) yield return new object[] { c };
        }

        [Theory]
        [MemberData(nameof(Changes))]
        public void Hash_ChangesWithLayout(Action<MapDocument> change)
        {
            var d = Doc();
            change(d);
            Assert.NotEqual(LayoutHash.Of(Doc()), LayoutHash.Of(d));
        }

        [Fact]
        public void For_UsesTrackmaniaRule() => Assert.Equal((64000, 73000, 91000), Medals.For(60000));

        [Theory]
        [InlineData(60000, Medal.Author)]
        [InlineData(60001, Medal.Gold)]
        [InlineData(64000, Medal.Gold)]
        [InlineData(64001, Medal.Silver)]
        [InlineData(73000, Medal.Silver)]
        [InlineData(91000, Medal.Bronze)]
        [InlineData(91001, Medal.None)]
        public void Earned_AtThresholds(int runMs, Medal expected) => Assert.Equal(expected, Medals.Earned(runMs, 60000));

        [Fact]
        public void Earned_WithoutAuthorTime_IsNone() => Assert.Equal(Medal.None, Medals.Earned(1000, 0));

        [Theory]
        [InlineData(60000, "Author medal (1:00.000)")]
        [InlineData(64000, "Gold medal (1:04.000)")]
        [InlineData(70000, "Silver medal (1:13.000)")]
        [InlineData(80000, "Bronze medal (1:31.000)")]
        [InlineData(91001, null)]
        public void Describe_NamesTheMedalAndItsTime(int runMs, string expected) => Assert.Equal(expected, Medals.Describe(runMs, 60000));

        [Fact]
        public void HasAuthorTime_NeedsTimeAndMatchingLayout()
        {
            var d = Doc();
            d.AuthorLayout = LayoutHash.Of(d);
            Assert.False(Medals.HasAuthorTime(d));
            d.AuthorTimeMs = 1000;
            Assert.True(Medals.HasAuthorTime(d));
            d.Laps = 2;
            Assert.False(Medals.HasAuthorTime(d));
        }

        [Fact]
        public void PersonalPath_IsIdAndLayoutHashInTheRecordsFolder()
        {
            var d = Doc();
            Assert.Equal(Path.Combine("records", "a.b-" + LayoutHash.Of(d) + ".ghost.json"), RecordPaths.Personal("records", d));
        }

        [Theory]
        [InlineData("m.ssmap.json", "m")]
        [InlineData("a.b.SSMAP.JSON", "a.b")]
        public void AuthorPath_SitsNextToTheMapFile(string file, string stem)
        {
            var d = Doc();
            Assert.Equal(Path.Combine("maps", stem + "-" + LayoutHash.Of(d) + ".author.ghost"),
                RecordPaths.Author(Path.Combine("maps", file), d));
        }

        [Fact]
        public void AuthorPath_RejectsAFileThatIsNotAMap() =>
            Assert.Throws<ArgumentException>(() => RecordPaths.Author("notes.txt", Doc()));

        [Theory]
        [InlineData("..\\evil")]
        [InlineData("../evil")]
        [InlineData("a/b/c")]
        [InlineData("C:\\evil")]
        [InlineData("abc\n")]
        [InlineData("con.map")]
        [InlineData("")]
        [InlineData(null)]
        public void PersonalPath_RejectsUnsafeIds(string id)
        {
            var d = Doc();
            d.Id = id;
            Assert.Throws<ArgumentException>(() => RecordPaths.Personal("records", d));
        }

        [Fact]
        public void Scanner_IgnoresRecordAndAuthorGhosts()
        {
            var root = Directory.CreateTempSubdirectory("records-scan").FullName;
            try
            {
                var maps = Directory.CreateDirectory(Path.Combine(root, "pkg", "maps")).FullName;
                var d = Doc();
                var map = Path.Combine(maps, "a.b.ssmap.json");
                File.WriteAllText(map, "{}");
                File.WriteAllText(RecordPaths.Personal(maps, d), "{}");
                File.WriteAllText(RecordPaths.Author(map, d), "{}");

                var list = MapFileScanner.EnumerateMapFiles(maps, root);

                Assert.Equal(new[] { map }, list.UserFiles);
                Assert.Equal(new[] { map }, list.PluginFiles);
            }
            finally { Directory.Delete(root, true); }
        }
    }
}
