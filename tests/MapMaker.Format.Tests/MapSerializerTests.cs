using System;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace MapMaker.Format.Tests
{
    public class MapSerializerTests
    {
        private static string ReadData(string name) =>
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", name));

        private static string Minimal => ReadData("minimal.ssmap.json");

        [Fact]
        public void Load_TrailingCommaAndContentAfterRoot_AreAccepted()
        {
            // Documented leniency: Newtonsoft's reader accepts both. Pinned so a change is deliberate.
            var json = Minimal.TrimEnd();
            Assert.EndsWith("}", json);
            json = json.Substring(0, json.Length - 1).TrimEnd() + ",}" + " trailing garbage";
            var doc = MapSerializer.Load(json);
            Assert.Equal("author.mapname", doc.Id);
        }

        [Fact]
        public void Load_Minimal_ReadsAllFields()
        {
            var doc = MapSerializer.Load(Minimal);

            Assert.Equal(1, doc.FormatVersion);
            Assert.Equal("author.mapname", doc.Id);
            Assert.Equal("Map Name", doc.Name);
            Assert.Equal("Author", doc.Author);
            Assert.Equal("1.0.0", doc.Version);
            Assert.Equal("LevelName", doc.Host);
            Assert.Equal("e64592a2e50e4642ac641c4eb3106496", doc.GameBuild);
            Assert.Equal(3, doc.Difficulty);
            Assert.False(doc.IsReversible);
            Assert.Single(doc.Pieces);
            Assert.Equal(4, doc.Pieces[0].Rot.Length);
            Assert.Equal(3, doc.Pieces[0].Pos.Length);
            Assert.Equal(3, doc.Pieces[0].Scale.Length);
            Assert.Equal("Asphalt", doc.Pieces[0].Surface);
            Assert.Equal(3, doc.Markers.Start.Pos.Length);
            Assert.Equal(10f, doc.Markers.Finish.Pos[0]);
            Assert.Equal(12f, doc.Markers.Podium.Pos[0]);
            Assert.Single(doc.Markers.Checkpoints);
            Assert.Equal(-50f, doc.DeathDepth);
        }

        [Fact]
        public void RoundTrip_PreservesDocument()
        {
            var doc = MapSerializer.Load(Minimal);
            doc.Pieces.Add(new PieceRef
            {
                Piece = "Other/prop/Root/Child",
                Pos = new[] { 1.5f, -2f, 3.25f },
                Rot = new[] { 0f, 0.7071068f, 0f, 0.7071068f },
                Scale = new[] { 2f, 2f, 2f },
                Surface = null,
            });
            doc.DeathDepth = -123.5f;
            doc.IsReversible = true;

            var copy = MapSerializer.Load(MapSerializer.Save(doc));

            Assert.Equal(doc.FormatVersion, copy.FormatVersion);
            Assert.Equal(doc.Id, copy.Id);
            Assert.Equal(doc.Name, copy.Name);
            Assert.Equal(doc.Author, copy.Author);
            Assert.Equal(doc.Version, copy.Version);
            Assert.Equal(doc.Host, copy.Host);
            Assert.Equal(doc.GameBuild, copy.GameBuild);
            Assert.Equal(doc.Difficulty, copy.Difficulty);
            Assert.Equal(doc.IsReversible, copy.IsReversible);
            Assert.Equal(doc.DeathDepth, copy.DeathDepth);
            Assert.Equal(doc.Pieces.Count, copy.Pieces.Count);
            for (int i = 0; i < doc.Pieces.Count; i++)
            {
                Assert.Equal(doc.Pieces[i].Piece, copy.Pieces[i].Piece);
                Assert.Equal(doc.Pieces[i].Pos, copy.Pieces[i].Pos);
                Assert.Equal(doc.Pieces[i].Rot, copy.Pieces[i].Rot);
                Assert.Equal(doc.Pieces[i].Scale, copy.Pieces[i].Scale);
                Assert.Equal(doc.Pieces[i].Surface, copy.Pieces[i].Surface);
            }
            AssertPose(doc.Markers.Start, copy.Markers.Start);
            AssertPose(doc.Markers.Finish, copy.Markers.Finish);
            AssertPose(doc.Markers.Podium, copy.Markers.Podium);
            Assert.Equal(doc.Markers.Checkpoints.Count, copy.Markers.Checkpoints.Count);
            for (int i = 0; i < doc.Markers.Checkpoints.Count; i++)
                AssertPose(doc.Markers.Checkpoints[i], copy.Markers.Checkpoints[i]);
        }

        [Fact]
        public void Save_UsesCamelCaseNames()
        {
            var json = MapSerializer.Save(MapSerializer.Load(Minimal));
            Assert.Contains("\"formatVersion\"", json);
            Assert.Contains("\"isReversible\"", json);
            Assert.Contains("\"gameBuild\"", json);
            Assert.Contains("\"deathDepth\"", json);
            Assert.Contains("\"checkpoints\"", json);
        }

        [Fact]
        public void Load_UnknownFields_Ignored()
        {
            var json = Minimal
                .Replace("\"formatVersion\": 1,", "\"formatVersion\": 1, \"futureThing\": {},")
                .Replace("\"surface\": \"Asphalt\"", "\"surface\": \"Asphalt\", \"extraPieceField\": 42");

            var doc = MapSerializer.Load(json);

            Assert.Equal("author.mapname", doc.Id);
            Assert.Single(doc.Pieces);
            Assert.Equal("Asphalt", doc.Pieces[0].Surface);
        }

        [Fact]
        public void Load_FutureFormatVersion_Throws()
        {
            var json = Minimal.Replace("\"formatVersion\": 1", "\"formatVersion\": 5");

            var ex = Assert.Throws<MapFormatException>(() => MapSerializer.Load(json));

            Assert.Contains("formatVersion 5", ex.Message);
        }

        [Fact]
        public void Load_FutureFormatVersion_WithIncompatibleShape_StillReportsVersion()
        {
            var json = "{ \"formatVersion\": 5, \"pieces\": { \"not\": \"an array\" } }";

            var ex = Assert.Throws<MapFormatException>(() => MapSerializer.Load(json));

            Assert.Contains("formatVersion 5", ex.Message);
        }

        [Fact]
        public void Load_WithBomAndCrlf_Loads()
        {
            var json = "\uFEFF" + Minimal.Replace("\r\n", "\n").Replace("\n", "\r\n");

            var doc = MapSerializer.Load(json);

            Assert.Equal("author.mapname", doc.Id);
        }

        [Fact]
        public void Load_BomBytesDecodedAsUtf8_Loads()
        {
            // File.ReadAllText strips the BOM; decoding raw bytes by hand does not.
            var bytes = new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(Minimal)).ToArray();
            var doc = MapSerializer.Load(Encoding.UTF8.GetString(bytes));
            Assert.Equal("author.mapname", doc.Id);
        }

        [Fact]
        public void Load_TrailingComma_Loads()
        {
            var json = Minimal.Replace("\"surface\": \"Asphalt\" }", "\"surface\": \"Asphalt\" },");

            var doc = MapSerializer.Load(json);

            Assert.Single(doc.Pieces);
        }

        [Fact]
        public void Load_MalformedJson_ThrowsWithPath()
        {
            var json = Minimal.Substring(0, Minimal.IndexOf("\"markers\"", StringComparison.Ordinal));

            var ex = Assert.Throws<MapFormatException>(() => MapSerializer.Load(json));

            Assert.False(string.IsNullOrEmpty(ex.JsonPath));
        }

        [Fact]
        public void Load_WrongArrayLength_Throws()
        {
            var json = Minimal.Replace("\"pos\": [0,0,0], \"rot\": [0,0,0,1], \"scale\"", "\"pos\": [0,0], \"rot\": [0,0,0,1], \"scale\"");

            var ex = Assert.Throws<MapFormatException>(() => MapSerializer.Load(json));

            Assert.Equal("pieces[0].pos", ex.JsonPath);
        }

        [Fact]
        public void Load_WrongRotLengthInMarker_ReportsMarkerPath()
        {
            var json = Minimal.Replace("\"checkpoints\": [ { \"pos\": [5,0,0], \"rot\": [0,0,0,1] } ]", "\"checkpoints\": [ { \"pos\": [5,0,0], \"rot\": [0,0,1] } ]");

            var ex = Assert.Throws<MapFormatException>(() => MapSerializer.Load(json));

            Assert.Equal("markers.checkpoints[0].rot", ex.JsonPath);
        }

        [Fact]
        public void Load_WrongTypeForField_ThrowsMapFormatException()
        {
            var json = Minimal.Replace("\"difficulty\": 3", "\"difficulty\": \"hard\"");

            var ex = Assert.Throws<MapFormatException>(() => MapSerializer.Load(json));

            Assert.Equal("difficulty", ex.JsonPath);
        }

        [Fact]
        public void Load_NonFiniteNumber_Throws()
        {
            var json = Minimal.Replace("\"pos\": [0,0,0], \"rot\": [0,0,0,1], \"scale\"", "\"pos\": [NaN,0,0], \"rot\": [0,0,0,1], \"scale\"");

            var ex = Assert.Throws<MapFormatException>(() => MapSerializer.Load(json));

            Assert.Equal("pieces[0].pos", ex.JsonPath);
        }

        [Fact]
        public void Load_EmptyOrNull_Throws()
        {
            Assert.Throws<MapFormatException>(() => MapSerializer.Load(null));
            Assert.Throws<MapFormatException>(() => MapSerializer.Load(""));
            Assert.Throws<MapFormatException>(() => MapSerializer.Load("null"));
            Assert.Throws<MapFormatException>(() => MapSerializer.Load("[]"));
        }

        [Fact]
        public void Load_HugeFile_Rejected()
        {
            var sb = new StringBuilder("{\"formatVersion\":1,\"pieces\":[");
            for (int i = 0; i < 20001; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append("{\"piece\":\"L/tile/x\",\"pos\":[0,0,0],\"rot\":[0,0,0,1],\"scale\":[1,1,1]}");
            }
            sb.Append("]}");

            var ex = Assert.Throws<MapFormatException>(() => MapSerializer.Load(sb.ToString()));

            Assert.Equal("pieces", ex.JsonPath);
        }

        [Fact]
        public void Load_ExactlyMaxPieces_Loads()
        {
            var sb = new StringBuilder("{\"formatVersion\":1,\"pieces\":[");
            for (int i = 0; i < 20000; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append("{\"piece\":\"L/tile/x\",\"pos\":[0,0,0],\"rot\":[0,0,0,1],\"scale\":[1,1,1]}");
            }
            sb.Append("]}");

            Assert.Equal(20000, MapSerializer.Load(sb.ToString()).Pieces.Count);
        }

        [Fact]
        public void Load_DeeplyNestedJson_ThrowsMapFormatException()
        {
            var json = "{\"formatVersion\":1,\"futureThing\":" + new string('[', 5000) + new string(']', 5000) + "}";

            Assert.Throws<MapFormatException>(() => MapSerializer.Load(json));
        }

        [Fact]
        public void Load_MissingOptionalArrays_UseDefaults()
        {
            var json = "{\"formatVersion\":1,\"pieces\":[{\"piece\":\"L/tile/x\"}]}";

            var doc = MapSerializer.Load(json);

            Assert.Equal(new[] { 0f, 0f, 0f }, doc.Pieces[0].Pos);
            Assert.Equal(new[] { 0f, 0f, 0f, 1f }, doc.Pieces[0].Rot);
            Assert.Equal(new[] { 1f, 1f, 1f }, doc.Pieces[0].Scale);
            Assert.Null(doc.Pieces[0].Surface);
            Assert.Equal(-50f, doc.DeathDepth);
        }

        [Fact]
        public void Load_HugeFormatVersion_ThrowsMapFormatException()
        {
            Assert.Throws<MapFormatException>(() => MapSerializer.Load("{\"formatVersion\":99999999999999999999999}"));
        }

        [Fact]
        public void Load_OverflowingDifficulty_ThrowsMapFormatException()
        {
            Assert.Throws<MapFormatException>(() => MapSerializer.Load("{\"formatVersion\":1,\"difficulty\":99999999999999999999}"));
        }

        [Fact]
        public void RoundTrip_NewFields()
        {
            var doc = MapSerializer.Load(Minimal);
            doc.Description = "d";
            doc.Laps = 3;
            doc.AuthorTimeMs = 61234;
            doc.AuthorLayout = "a1b2c3d4";

            var copy = MapSerializer.Load(MapSerializer.Save(doc));

            Assert.Equal(("d", 3, 61234, "a1b2c3d4"),
                (copy.Description, copy.Laps, copy.AuthorTimeMs, copy.AuthorLayout));
        }

        [Theory]
        [InlineData("{\"formatVersion\":1}")]
        [InlineData("{\"formatVersion\":1,\"description\":null,\"laps\":null,\"authorTimeMs\":null,\"authorLayout\":null}")]
        public void Missing_NewFields_Default(string json)
        {
            var doc = MapSerializer.Load(json);

            Assert.Equal(("", 1, 0, ""), (doc.Description, doc.Laps, doc.AuthorTimeMs, doc.AuthorLayout));
        }

        [Theory]
        [InlineData("2026-12-27T10:00:00Z")]
        [InlineData("2026-12-27T10:00:00+02:00")]
        public void RoundTrip_DateLikeStrings_Unchanged(string text)
        {
            var doc = MapSerializer.Load(Minimal);
            doc.Description = text;
            doc.Name = text;

            var copy = MapSerializer.Load(MapSerializer.Save(doc));

            Assert.Equal((text, text), (copy.Description, copy.Name));
        }

        private static void AssertPose(Pose expected, Pose actual)
        {
            if (expected == null) { Assert.Null(actual); return; }
            Assert.Equal(expected.Pos, actual.Pos);
            Assert.Equal(expected.Rot, actual.Rot);
        }
    }
}
