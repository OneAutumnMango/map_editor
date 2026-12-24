using System;
using System.Collections.Generic;
using Xunit;

namespace MapEditor.Format.Tests
{
    public class TileIdHasherTests
    {
        [Fact]
        public void SameInputs_SameGuid()
        {
            Assert.Equal(TileIdHasher.For("a.b", "1.0.0", 7), TileIdHasher.For("a.b", "1.0.0", 7));
        }

        [Fact]
        public void DifferentIndex_DifferentGuid()
        {
            var seen = new HashSet<Guid>();
            for (int i = 0; i < 10000; i++)
                Assert.True(seen.Add(TileIdHasher.For("a.b", "1.0.0", i)), "collision at " + i);
        }

        [Fact]
        public void DifferentVersion_DifferentGuid()
        {
            Assert.NotEqual(TileIdHasher.For("a.b", "1.0.0", 0), TileIdHasher.For("a.b", "1.0.1", 0));
        }

        [Fact]
        public void KnownVector()
        {
            // Cross-checked against Python: uuid.uuid5(UUID('6f1e2a3b-0c4d-4e5f-8a9b-1c2d3e4f5a6b'), 'author.mapname|1.0.0|0')
            Assert.Equal(
                Guid.Parse("98e5eb0e-7b08-5c00-b476-6d16b64128b0"),
                TileIdHasher.For("author.mapname", "1.0.0", 0));
        }

        [Fact]
        public void NullMapId_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => TileIdHasher.For(null, "1.0.0", 0));
        }

        [Fact]
        public void NullMapVersion_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => TileIdHasher.For("a.b", null, 0));
        }

        [Fact]
        public void NegativeIndex_Throws()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => TileIdHasher.For("a.b", "1.0.0", -1));
        }
    }
}
