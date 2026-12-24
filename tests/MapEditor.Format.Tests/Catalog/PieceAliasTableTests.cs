using System;
using System.IO;
using System.Linq;
using MapEditor.Format.Catalog;
using Xunit;

namespace MapEditor.Format.Tests.Catalog
{
    public class PieceAliasTableTests
    {
        private const string Canon = "tile/R001B101/100x100x100/road/Snake";

        [Fact]
        public void ExactAlias_Resolves_WithPayload()
        {
            var t = new PieceAliasTable<int>();
            Assert.True(t.Add("Snake/tile/abc", Canon, 90));
            Assert.True(t.TryResolve("Snake/tile/abc", out var e));
            Assert.Equal(Canon, e.Target);
            Assert.Equal(90, e.Payload);
            Assert.False(t.TryResolve("Bridge/tile/abc", out _));
            Assert.False(t.TryResolve(null, out _));
        }

        [Fact]
        public void ConflictingTarget_FirstWins_AndIsReported()
        {
            var t = new PieceAliasTable<int>();
            Assert.True(t.Add("a", "x", 1));
            Assert.True(t.Add("a", "x", 2)); // same target: fine
            Assert.False(t.Add("a", "y", 3));
            Assert.True(t.TryResolve("a", out var e));
            Assert.Equal("x", e.Target);
            Assert.Single(t.Conflicts);
        }

        [Fact]
        public void SharedPropAlias_ResolvesForAnyLevelPrefix()
        {
            var t = new PieceAliasTable<int>();
            t.Add(PieceAliasTable<int>.SharedPropKey("SandEnvironmentBiomeVisuals/Cactus"), "biome/SandEnvironmentBiomeVisuals/Cactus", 0);
            Assert.True(t.TryResolve("Snake/prop/SandEnvironmentBiomeVisuals/Cactus", out var e));
            Assert.Equal("biome/SandEnvironmentBiomeVisuals/Cactus", e.Target);
            Assert.True(t.TryResolve("Bridge/prop/SandEnvironmentBiomeVisuals/Cactus", out _));
            Assert.False(t.TryResolve("Snake/tile/SandEnvironmentBiomeVisuals/Cactus", out _));
        }

        [Fact]
        public void Sorted_IsOrdinal()
        {
            var t = new PieceAliasTable<int>();
            t.Add("b", "x", 0); t.Add("B", "x", 0); t.Add("a", "x", 0);
            Assert.Equal(new[] { "B", "a", "b" }, t.Sorted().Select(kv => kv.Key));
        }

        /// <summary>A map saved with pre-0.2 ids still validates, and every id resolves through the alias table.</summary>
        [Fact]
        public void LegacyIdMap_LoadsValidates_AndResolves()
        {
            var doc = MapSerializer.Load(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "legacy-ids.ssmap.json")));
            var r = MapValidator.Validate(doc, h => h == "Snake");
            Assert.True(r.IsValid, string.Join("; ", r.Issues));
            var t = new PieceAliasTable<int>();
            t.Add("Snake/tile/937aee88-8809-43ac-b997-2bdf09025a51", "tile/R001B101/100x100x100/road/Snake", 0);
            t.Add("Bridge/tile/4fffba57-0725-45ed-8f2d-386c3859335b", "tile/R001B101/100x100x100/road/Bridge", 0);
            t.Add("Bridge/tile/3b996356-d376-43c1-9df4-71091f5358b0", "tile/R001B101/100x100x100/road/Bridge", 0);
            t.Add(PieceAliasTable<int>.SharedPropKey("SandEnvironmentBiomeVisuals/Cactus_001"), "biome/SandEnvironmentBiomeVisuals/Cactus_001", 0);
            Assert.All(doc.Pieces, p => Assert.True(t.TryResolve(p.Piece, out _), p.Piece));
        }
    }
}
