using System;
using System.IO;
using Xunit;

namespace MapMaker.Format.Tests
{
    public class LegacyDataTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "mapmaker-legacy-" + Guid.NewGuid().ToString("N"));

        public LegacyDataTests() => Directory.CreateDirectory(_dir);
        public void Dispose() => Directory.Delete(_dir, true);

        private string Put(string relative, string text)
        {
            var path = Path.Combine(_dir, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
            return path;
        }

        private string Read(string relative) => File.ReadAllText(Path.Combine(_dir, relative));

        [Fact]
        public void Adopt_MovesTheOldFolderAndCopiesTheOldSettings()
        {
            Put("MapEditor/maps/a.ssmap.json", "map");
            Put("slipskid.mapeditor.cfg", "settings");

            Assert.True(LegacyData.Adopt(_dir));

            Assert.Equal("map", Read("MapMaker/maps/a.ssmap.json"));
            Assert.False(Directory.Exists(Path.Combine(_dir, "MapEditor")));
            Assert.Equal("settings", Read("slipskid.mapmaker.cfg"));
        }

        [Fact]
        public void Adopt_NeverOverwritesNewData()
        {
            Put("MapEditor/maps/a.ssmap.json", "old");
            Put("MapMaker/maps/a.ssmap.json", "new");
            Put("slipskid.mapeditor.cfg", "old");
            Put("slipskid.mapmaker.cfg", "new");

            Assert.False(LegacyData.Adopt(_dir));

            Assert.Equal("new", Read("MapMaker/maps/a.ssmap.json"));
            Assert.Equal("old", Read("MapEditor/maps/a.ssmap.json"));
            Assert.Equal("new", Read("slipskid.mapmaker.cfg"));
        }

        [Fact]
        public void Adopt_DoesNothingOnAFreshInstall() => Assert.False(LegacyData.Adopt(_dir));
    }
}
