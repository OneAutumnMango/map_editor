using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace MapEditor.Format.Tests
{
    public class MapFileScannerTests : IDisposable
    {
        private readonly string _root;
        private readonly string _user;
        private readonly string _plugins;

        public MapFileScannerTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "mapscan_" + Guid.NewGuid().ToString("N"));
            _user = Path.Combine(_root, "user");
            _plugins = Path.Combine(_root, "plugins");
            Directory.CreateDirectory(_user);
            Directory.CreateDirectory(_plugins);
        }

        public void Dispose()
        {
            try { Directory.Delete(_root, true); } catch { }
        }

        private static MapDocument Doc(string id) => new MapDocument
        {
            Id = id,
            Name = id,
            Author = "me",
            Version = "1.0.0",
            Host = "Level1",
            Difficulty = 3,
            Pieces = new List<PieceRef> { new PieceRef { Piece = "Level1/tile/abc" } },
            Markers = new Markers { Start = new Pose(), Finish = new Pose(), Podium = new Pose() },
        };

        private static string Write(string dir, string fileName, string id)
        {
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, fileName);
            File.WriteAllText(path, MapSerializer.Save(Doc(id)));
            return path;
        }

        private static bool Host(string h) => h == "Level1";

        [Fact]
        public void FindsUserAndPluginMaps()
        {
            Write(_user, "a.ssmap.json", "map-user");
            Write(Path.Combine(_plugins, "A-B", "maps"), "b.ssmap.json", "map-plugin");

            var r = MapFileScanner.Scan(_user, _plugins, Host);

            Assert.Empty(r.Errors);
            Assert.Equal(new[] { "map-plugin", "map-user" }, r.Maps.Select(m => m.Doc.Id).ToArray());
            Assert.True(r.Maps.Single(m => m.Doc.Id == "map-user").FromUserFolder);
            Assert.False(r.Maps.Single(m => m.Doc.Id == "map-plugin").FromUserFolder);
        }

        [Fact]
        public void FindsNestedMapsFolderAndIsCaseInsensitive()
        {
            Write(Path.Combine(_plugins, "A-B", "nested", "Maps"), "b.SSMAP.JSON", "map-nested");

            var r = MapFileScanner.Scan(_user, _plugins, Host);

            Assert.Single(r.Maps);
        }

        [Fact]
        public void IgnoresFilesOutsideMapsFolders()
        {
            Write(Path.Combine(_plugins, "A-B"), "x.ssmap.json", "map-x");
            Write(Path.Combine(_plugins, "A-B", "other"), "y.ssmap.json", "map-y");

            var r = MapFileScanner.Scan(_user, _plugins, Host);

            Assert.Empty(r.Maps);
            Assert.Empty(r.Errors);
        }

        [Fact]
        public void InvalidFile_ReportedNotListed()
        {
            string bad = Path.Combine(_user, "broken.ssmap.json");
            File.WriteAllText(bad, "{ not json");
            string unknownHost = Path.Combine(_user, "nohost.ssmap.json");
            var d = Doc("map-nohost");
            d.Host = "Nope";
            File.WriteAllText(unknownHost, MapSerializer.Save(d));

            var r = MapFileScanner.Scan(_user, _plugins, Host);

            Assert.Empty(r.Maps);
            Assert.Equal(2, r.Errors.Count);
            Assert.Contains(r.Errors, e => e.Contains("broken.ssmap.json"));
            Assert.Contains(r.Errors, e => e.Contains("nohost.ssmap.json") && e.Contains("host"));
        }

        [Fact]
        public void DuplicateId_UserWins_Warns()
        {
            string u = Write(_user, "a.ssmap.json", "same-id");
            string p = Write(Path.Combine(_plugins, "A-B", "maps"), "b.ssmap.json", "same-id");

            var r = MapFileScanner.Scan(_user, _plugins, Host);

            var m = Assert.Single(r.Maps);
            Assert.True(m.FromUserFolder);
            Assert.Equal(u, m.FilePath);
            Assert.Contains(r.Warnings, w => w.Contains(u) && w.Contains(p));
        }

        [Fact]
        public void DuplicateId_SameTier_FirstByPathWins()
        {
            string a = Write(Path.Combine(_plugins, "A-B", "maps"), "b.ssmap.json", "same-id");
            string z = Write(Path.Combine(_plugins, "Z-Z", "maps"), "a.ssmap.json", "same-id");

            var r = MapFileScanner.Scan(_user, _plugins, Host);

            var m = Assert.Single(r.Maps);
            Assert.Equal(a, m.FilePath);
            Assert.Contains(r.Warnings, w => w.Contains(a) && w.Contains(z));
        }

        [Fact]
        public void ValidationWarnings_ReportedForListedMap()
        {
            var d = Doc("map-warn");
            d.Difficulty = 9;
            string path = Path.Combine(_user, "w.ssmap.json");
            File.WriteAllText(path, MapSerializer.Save(d));

            var r = MapFileScanner.Scan(_user, _plugins, Host);

            Assert.Single(r.Maps);
            Assert.Contains(r.Warnings, w => w.Contains(path) && w.Contains("difficulty"));
        }

        [Fact]
        public void Scan_UnfinishedMap_ListedWithFlag()
        {
            var d = Doc("map-unfinished");
            d.Markers.Finish = null;
            File.WriteAllText(Path.Combine(_user, "u.ssmap.json"), MapSerializer.Save(d));

            var r = MapFileScanner.Scan(_user, _plugins, Host);

            Assert.Empty(r.Errors);
            Assert.True(Assert.Single(r.Maps).Unfinished);
        }

        [Fact]
        public void Scan_FinishedMap_FlagFalse()
        {
            Write(_user, "a.ssmap.json", "map-finished");

            var r = MapFileScanner.Scan(_user, _plugins, Host);

            Assert.False(Assert.Single(r.Maps).Unfinished);
        }

        [Fact]
        public void Scan_UnfinishedAndBroken_IsError()
        {
            var d = Doc("map-broken");
            d.Markers.Finish = null;
            d.Host = "Nope";
            File.WriteAllText(Path.Combine(_user, "x.ssmap.json"), MapSerializer.Save(d));

            var r = MapFileScanner.Scan(_user, _plugins, Host);

            Assert.Empty(r.Maps);
            Assert.Single(r.Errors);
        }

        [Fact]
        public void MissingDirs_EmptyResult_NoThrow()
        {
            var r = MapFileScanner.Scan(Path.Combine(_root, "nope1"), Path.Combine(_root, "nope2"), Host);
            Assert.Empty(r.Maps);
            Assert.Empty(r.Errors);

            var r2 = MapFileScanner.Scan(null, "", null);
            Assert.Empty(r2.Maps);
            Assert.Empty(r2.Errors);
        }

        [Fact]
        public void OversizedFile_Skipped()
        {
            string path = Path.Combine(_user, "big.ssmap.json");
            using (var fs = new FileStream(path, FileMode.Create))
                fs.SetLength(5 * 1024 * 1024 + 1);

            var r = MapFileScanner.Scan(_user, _plugins, Host);

            Assert.Empty(r.Maps);
            var e = Assert.Single(r.Errors);
            Assert.Contains("big.ssmap.json", e);
        }

        [Fact]
        public void LockedFile_ErrorRecorded_ScanContinues()
        {
            Write(_user, "ok.ssmap.json", "map-ok");
            string locked = Write(_user, "locked.ssmap.json", "map-locked");

            using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var r = MapFileScanner.Scan(_user, _plugins, Host);
                Assert.Equal("map-ok", Assert.Single(r.Maps).Doc.Id);
                Assert.Contains(r.Errors, e => e.Contains("locked.ssmap.json"));
            }
        }
    }
}
