using System.Collections.Generic;
using System.Linq;
using MapEditor.Format.Catalog;
using Xunit;

namespace MapEditor.Format.Tests
{
    public class MapValidatorTests
    {
        private static Pose P() => new Pose();

        private static MapDocument Good()
        {
            return new MapDocument
            {
                Id = "my-map_1.0",
                Name = "My Map",
                Author = "me",
                Version = "1.0.0",
                Host = "Level1",
                Difficulty = 3,
                Pieces = new List<PieceRef> { new PieceRef { Piece = "Level1/tile/abc" } },
                Markers = new Markers { Start = P(), Finish = P(), Podium = P() },
            };
        }

        private static bool Has(ValidationResult r, string path, bool isError) =>
            r.Issues.Any(i => i.Path == path && i.IsError == isError);

        [Fact]
        public void Valid_Minimal_NoIssues()
        {
            var r = MapValidator.Validate(Good(), h => true);
            Assert.True(r.IsValid);
            Assert.Empty(r.Issues);
        }

        [Fact]
        public void MissingStart_Error()
        {
            var d = Good(); d.Markers.Start = null;
            var r = MapValidator.Validate(d);
            Assert.False(r.IsValid);
            Assert.True(Has(r, "markers.start", true));
        }

        [Fact]
        public void MissingFinish_Error()
        {
            var d = Good(); d.Markers.Finish = null;
            var r = MapValidator.Validate(d);
            Assert.False(r.IsValid);
            Assert.True(Has(r, "markers.finish", true));
        }

        [Fact]
        public void MissingPodium_NoIssue()
        {
            var d = Good(); d.Markers.Podium = null;
            var r = MapValidator.Validate(d);
            Assert.True(r.IsValid);
            Assert.False(Has(r, "markers.podium", false));
        }

        [Fact]
        public void EmptyId_Error()
        {
            var d = Good(); d.Id = "";
            var r = MapValidator.Validate(d);
            Assert.False(r.IsValid);
            Assert.True(Has(r, "id", true));
        }

        [Theory]
        [InlineData("ab")]
        [InlineData("Has Space")]
        [InlineData("UPPER")]
        [InlineData("a/b/c")]
        [InlineData("..\\evil")]
        public void IdWithInvalidChars_Error(string id)
        {
            var d = Good(); d.Id = id;
            var r = MapValidator.Validate(d);
            Assert.True(Has(r, "id", true));
        }

        [Fact]
        public void IdTooLong_Error()
        {
            var d = Good(); d.Id = new string('a', 65);
            Assert.True(Has(MapValidator.Validate(d), "id", true));
        }

        [Fact]
        public void IdTrailingNewline_Error()
        {
            var d = Good(); d.Id = "abc\n";
            Assert.True(Has(MapValidator.Validate(d), "id", true));
        }

        [Fact]
        public void UnknownHost_Error()
        {
            var r = MapValidator.Validate(Good(), h => false);
            Assert.False(r.IsValid);
            Assert.True(Has(r, "host", true));
        }

        [Fact]
        public void NullHostExistsFunc_SkipsHostCheck()
        {
            Assert.True(MapValidator.Validate(Good(), null).IsValid);
        }

        [Fact]
        public void EmptyHost_Error()
        {
            var d = Good(); d.Host = null;
            Assert.True(Has(MapValidator.Validate(d), "host", true));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(6)]
        [InlineData(-1)]
        public void DifficultyOutOfRange_Warning(int diff)
        {
            var d = Good(); d.Difficulty = diff;
            var r = MapValidator.Validate(d);
            Assert.True(r.IsValid);
            Assert.True(Has(r, "difficulty", false));
        }

        [Theory]
        [InlineData("foo")]
        [InlineData("a/b")]
        [InlineData("a/other/x")]
        [InlineData("/tile/x")]
        [InlineData("a/tile/")]
        [InlineData("")]
        [InlineData(null)]
        public void BadPieceIdFormat_Error(string piece)
        {
            var d = Good(); d.Pieces[0].Piece = piece;
            var r = MapValidator.Validate(d);
            Assert.False(r.IsValid);
            Assert.True(Has(r, "pieces[0].piece", true));
        }

        [Theory]
        [InlineData("tile/R001B101/100x100x100/road/Snake")]
        [InlineData("tile/R163B000/200x200x200/vertical/Core 7 meltdown")]
        [InlineData("biome/SandEnvironmentBiomeVisuals/Pyramid_small_003")]
        [InlineData("biome/SandEnvironmentBiomeVisuals/Mountains/Mountain_001~4")]
        public void CanonicalPieceIds_Ok(string piece)
        {
            var d = Good(); d.Pieces[0].Piece = piece;
            Assert.True(MapValidator.Validate(d).IsValid);
        }

        [Theory]
        [InlineData("tile/R001B101/100x100x100/road")]
        [InlineData("tile/R001B101/100x100x100/road/")]
        [InlineData("biome/OnlyPrefab")]
        [InlineData("biome//x")]
        public void MalformedCanonicalPieceIds_Error(string piece)
        {
            var d = Good(); d.Pieces[0].Piece = piece;
            Assert.False(MapValidator.Validate(d).IsValid);
        }

        [Theory]
        [InlineData("tile/R001B101/100x100x100/road/Sna\u0000ke")]
        [InlineData("tile/R001B101/100x100x100/road/Snake\n")]
        [InlineData("biome/Sand/Cac\ttus")]
        [InlineData("Snake/tile/abc\u007f")]
        [InlineData("Snake/prop/a\u0085b")]
        public void PieceIdWithControlChars_Error(string piece)
        {
            var d = Good(); d.Pieces[0].Piece = piece;
            Assert.False(MapValidator.Validate(d).IsValid);
        }

        [Fact]
        public void PieceIdLength_CappedAt256()
        {
            var d = Good();
            string prefix = "biome/Sand/";
            d.Pieces[0].Piece = prefix + new string('a', MapValidator.MaxPieceIdLength - prefix.Length);
            Assert.True(MapValidator.Validate(d).IsValid);
            d.Pieces[0].Piece += "a";
            Assert.False(MapValidator.Validate(d).IsValid);
        }

        [Fact]
        public void PropPieceId_Ok()
        {
            var d = Good(); d.Pieces[0].Piece = "Level2/prop/some/key";
            Assert.True(MapValidator.Validate(d).IsValid);
        }

        [Fact]
        public void NonFiniteNumbers_Error()
        {
            var d = Good(); d.Pieces[0].Pos = new[] { float.NaN, 0f, 0f };
            var r = MapValidator.Validate(d);
            Assert.False(r.IsValid);
            Assert.True(Has(r, "pieces[0].pos", true));
        }

        [Fact]
        public void InfinityInRotAndScale_Error()
        {
            var d = Good();
            d.Pieces[0].Rot = new[] { 0f, float.PositiveInfinity, 0f, 1f };
            d.Pieces[0].Scale = new[] { 1f, float.NegativeInfinity, 1f };
            var r = MapValidator.Validate(d);
            Assert.True(Has(r, "pieces[0].rot", true));
            Assert.True(Has(r, "pieces[0].scale", true));
        }

        [Fact]
        public void ZeroQuaternion_Error()
        {
            var d = Good(); d.Pieces[0].Rot = new[] { 0f, 0f, 0f, 0f };
            var r = MapValidator.Validate(d);
            Assert.False(r.IsValid);
            Assert.True(Has(r, "pieces[0].rot", true));
        }

        [Fact]
        public void ZeroScaleComponent_Error()
        {
            var d = Good(); d.Pieces[0].Scale = new[] { 1f, 0f, 1f };
            Assert.True(Has(MapValidator.Validate(d), "pieces[0].scale", true));
        }

        [Fact]
        public void WrongArrayLength_Error()
        {
            var d = Good();
            d.Pieces[0].Pos = new[] { 0f, 0f };
            d.Pieces[0].Rot = new[] { 0f, 0f, 1f };
            d.Pieces[0].Scale = new[] { 1f };
            var r = MapValidator.Validate(d);
            Assert.True(Has(r, "pieces[0].pos", true));
            Assert.True(Has(r, "pieces[0].rot", true));
            Assert.True(Has(r, "pieces[0].scale", true));
        }

        [Fact]
        public void MarkerPoseChecks_Error()
        {
            var d = Good();
            d.Markers.Start = new Pose { Pos = new[] { float.NaN, 0f, 0f } };
            d.Markers.Finish = new Pose { Rot = new[] { 0f, 0f, 0f, 0f } };
            d.Markers.Podium = new Pose { Pos = new[] { 0f, float.PositiveInfinity, 0f } };
            d.Markers.Checkpoints.Add(P());
            d.Markers.Checkpoints.Add(P());
            d.Markers.Checkpoints.Add(new Pose { Rot = new[] { 0f, 0f, 0f, 0f } });
            var r = MapValidator.Validate(d);
            Assert.True(Has(r, "markers.start.pos", true));
            Assert.True(Has(r, "markers.finish.rot", true));
            Assert.True(Has(r, "markers.podium.pos", true));
            Assert.True(Has(r, "markers.checkpoints[2].rot", true));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(11)]
        public void Laps_OutOfRange_Errors(int laps)
        {
            var d = Good(); d.Laps = laps;
            d.Pieces.Add(new PieceRef { Piece = "obstacle/Checkpoint" });
            Assert.True(Has(MapValidator.Validate(d), "laps", true));
        }

        [Fact]
        public void Laps_WithoutCheckpoint_Errors()
        {
            var d = Good(); d.Laps = 2;
            Assert.True(Has(MapValidator.Validate(d), "laps", true));

            d.Pieces.Add(new PieceRef { Piece = ObstacleIds.For("BigCheckPoint") });
            var r = MapValidator.Validate(d);
            Assert.DoesNotContain(r.Issues, i => i.Path == "laps");
            Assert.True(r.IsValid);
        }

        [Fact]
        public void Laps_CheckpointInNonObstacleIdDoesNotCount()
        {
            var d = Good(); d.Laps = 2;
            d.Pieces[0].Piece = "biome/Sand/Checkpoint";
            Assert.True(Has(MapValidator.Validate(d), "laps", true));
        }

        [Fact]
        public void Description_TooLong_Errors()
        {
            var d = Good(); d.Description = new string('a', 200);
            Assert.True(MapValidator.Validate(d).IsValid);
            d.Description += "a";
            Assert.True(Has(MapValidator.Validate(d), "description", true));
        }

        [Theory]
        [InlineData("obstacle/")]
        [InlineData("obstacle/a/b")]
        [InlineData("obstacle/a\n")]
        public void MalformedObstacleIds_Error(string piece)
        {
            var d = Good(); d.Pieces[0].Piece = piece;
            Assert.True(Has(MapValidator.Validate(d), "pieces[0].piece", true));
        }

        [Fact]
        public void ObstacleIds_Helpers()
        {
            Assert.Equal("obstacle/a_b", ObstacleIds.For("a/b"));
            Assert.True(ObstacleIds.IsObstacle("obstacle/x"));
            Assert.False(ObstacleIds.IsObstacle("biome/obstacle/x"));
            Assert.False(ObstacleIds.IsObstacle(null));
            Assert.True(ObstacleIds.IsCheckpoint("obstacle/CHECKPOINT"));
            Assert.False(ObstacleIds.IsCheckpoint("obstacle/Saw"));
            Assert.False(ObstacleIds.IsCheckpoint(null));
        }

        [Fact]
        public void NullCollections_NoThrow()
        {
            Assert.False(MapValidator.Validate(null).IsValid);

            var d = Good();
            d.Pieces = null;
            d.Markers.Checkpoints = null;
            MapValidator.Validate(d);

            d = Good();
            d.Markers = null;
            Assert.False(MapValidator.Validate(d).IsValid);

            d = Good();
            d.Pieces = new List<PieceRef> { null, new PieceRef { Piece = "a/tile/x", Pos = null, Rot = null, Scale = null } };
            d.Markers.Checkpoints = new List<Pose> { null, new Pose { Pos = null, Rot = null } };
            d.Markers.Start = new Pose { Pos = null, Rot = null };
            var r = MapValidator.Validate(d);
            Assert.False(r.IsValid);
            Assert.True(Has(r, "pieces[0]", true));
            Assert.True(Has(r, "markers.checkpoints[0]", true));
        }
    }
}
