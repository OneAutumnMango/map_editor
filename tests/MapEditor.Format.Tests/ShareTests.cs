using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MapEditor.Format.Export;
using MapEditor.Format.Records;
using MapEditor.Format.Sync;
using Xunit;

namespace MapEditor.Format.Tests
{
    public class ShareTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "mapeditor-share-" + Guid.NewGuid().ToString("N"));

        public ShareTests() => Directory.CreateDirectory(_dir);
        public void Dispose() => Directory.Delete(_dir, true);

        private static MapDocument Doc() => new MapDocument
        {
            Id = "my-track", Name = "My Track", Author = "me", Version = "1.0.0", Host = "level", Difficulty = 1,
            Pieces = new List<PieceRef> { new PieceRef { Piece = "tile/a/b/c/d" } },
            Markers = new Markers { Start = new Pose(), Finish = new Pose { Pos = new[] { 5f, 0f, 0f } } },
        };

        private string MapFile(MapDocument d)
        {
            var path = Path.Combine(_dir, "file-name.ssmap.json");
            File.WriteAllText(path, MapSerializer.Save(d));
            return path;
        }

        [Fact]
        public void Write_CopiesTheMapAndItsAuthorGhost()
        {
            var d = Doc();
            var map = MapFile(d);
            File.WriteAllText(RecordPaths.Author(map, d), "ghost");

            var folder = MapShare.Write(Path.Combine(_dir, "share"), d, map);

            var copy = Path.Combine(folder, "my-track.ssmap.json");
            Assert.Equal(File.ReadAllBytes(map), File.ReadAllBytes(copy));
            Assert.Equal("ghost", File.ReadAllText(RecordPaths.Author(copy, d)));
            Assert.Equal(2, Directory.GetFiles(folder).Length);
        }

        [Fact]
        public void Write_Again_DropsTheOldGhostAndKeepsOtherFiles()
        {
            var d = Doc();
            var map = MapFile(d);
            File.WriteAllText(RecordPaths.Author(map, d), "ghost");
            var folder = MapShare.Write(Path.Combine(_dir, "share"), d, map);
            File.WriteAllText(Path.Combine(folder, "notes.txt"), "mine");
            File.Delete(RecordPaths.Author(map, d));

            MapShare.Write(Path.Combine(_dir, "share"), d, map);

            Assert.Equal(new[] { "my-track.ssmap.json", "notes.txt" },
                Directory.GetFiles(folder).Select(Path.GetFileName).OrderBy(n => n));
        }

        [Fact]
        public void Write_RefusesAnUnfinishedMap()
        {
            var d = Doc();
            var map = MapFile(d);
            d.Markers.Finish = null;
            Assert.Throws<InvalidOperationException>(() => MapShare.Write(Path.Combine(_dir, "share"), d, map));
            Assert.False(Directory.Exists(Path.Combine(_dir, "share")));
        }

        // Host list: 3 stock + 2 maps, random, locked. Client list: 3 stock, random, locked.
        [Theory]
        [InlineData(2, 2)]
        [InlineData(3, -1)]
        [InlineData(4, -1)]
        [InlineData(5, 3)] // random
        [InlineData(6, 4)] // first locked level
        public void HostLevelIndex_MapsOntoTheClientsList(int host, int client) =>
            Assert.Equal(client, LevelIndex.ToClient(host, 3, 2));

        [Fact]
        public void Announce_CarriesTheHostsMapCount() =>
            Assert.Equal(7, SyncMessages.DecodeAnnounce(SyncMessages.Encode(new AnnounceMessage { CustomCount = 7 })).CustomCount);

        [Fact]
        public void Announce_OfAnotherVersionWithMoreBytes_StillReportsTheVersion()
        {
            var bytes = SyncMessages.Encode(new AnnounceMessage { ProtocolVersion = 99, MapId = "my-map" });
            Assert.Equal(99, SyncMessages.DecodeAnnounce(bytes).ProtocolVersion);
        }
    }
}
