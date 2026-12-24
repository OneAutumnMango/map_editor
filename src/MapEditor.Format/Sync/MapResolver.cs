using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace MapEditor.Format.Sync
{
    /// <summary>A map file whose bytes match an announce, parsed and validated.</summary>
    public class ResolvedMap
    {
        public string FilePath;
        public MapDocument Doc;
        /// <summary>Where it was found: "user", "plugin", "received" or "transfer".</summary>
        public string Source;
    }

    /// <summary>
    /// Client side, pure file logic: finds a local copy of an announced map and checks received bytes.
    ///
    /// Received maps live in <c>BepInEx/config/MapEditor/maps/received/</c> as <c>&lt;id&gt;-&lt;sha8&gt;.ssmap.json</c>.
    /// The scanner only reads the top level of the user folder, so it never lists them: they are used only as
    /// exact (id + SHA-256) matches for a host's announce.
    /// </summary>
    public static class MapResolver
    {
        public const string ReceivedFolderName = "received";

        public static string ReceivedDir(string userMapsDir) => Path.Combine(userMapsDir, ReceivedFolderName);

        /// <summary>
        /// File name for a received map. Throws for an id that fails <see cref="MapValidator.IsValidId"/> or a
        /// malformed hash, so untrusted announce data can never form a path.
        /// </summary>
        public static string ReceivedFileName(string mapId, string sha256)
        {
            if (!MapValidator.IsValidId(mapId)) throw new ArgumentException("Invalid map id.", nameof(mapId));
            if (!MapHash.IsSha256Hex(sha256)) throw new ArgumentException("Invalid SHA-256.", nameof(sha256));
            return mapId + "-" + MapHash.Short(sha256) + MapFileScanner.Extension;
        }

        /// <summary>
        /// Basic sanity of an announce for a (non-stock) map; returns an error or null.
        /// </summary>
        public static string CheckAnnounce(AnnounceMessage a)
        {
            if (a == null) return "no announce";
            if (a.ProtocolVersion != SyncLimits.ProtocolVersion)
                return $"protocol version {a.ProtocolVersion}, this build speaks {SyncLimits.ProtocolVersion} (mixed mod versions)";
            if (a.IsStock) return null;
            if (!MapValidator.IsValidId(a.MapId)) return "invalid map id";
            if (!MapHash.IsSha256Hex(a.Sha256)) return "invalid SHA-256";
            if (a.Length <= 0 || a.Length > SyncLimits.MaxMapBytes)
                return $"map length {a.Length} out of range (1..{SyncLimits.MaxMapBytes} bytes)";
            return null;
        }

        /// <summary>
        /// Looks for an announced map: user folder, then plugin <c>maps</c> folders (in
        /// <see cref="MapFileScanner.EnumerateMapFiles"/> order), then the received folder. A file matches when its
        /// length and SHA-256 equal the announce and it parses and validates with the announced id and host.
        /// Returns null when none does. Never throws.
        /// </summary>
        public static ResolvedMap FindLocal(AnnounceMessage a, string userMapsDir, string pluginsDir,
            Func<string, bool> hostExists, List<string> log = null)
        {
            if (CheckAnnounce(a) != null || a.IsStock) return null;
            var candidates = new List<KeyValuePair<string, string>>();
            try
            {
                var files = MapFileScanner.EnumerateMapFiles(userMapsDir, pluginsDir);
                candidates.AddRange(files.UserFiles.Select(f => new KeyValuePair<string, string>(f, "user")));
                candidates.AddRange(files.PluginFiles.Select(f => new KeyValuePair<string, string>(f, "plugin")));
                if (!string.IsNullOrEmpty(userMapsDir))
                    candidates.Add(new KeyValuePair<string, string>(
                        Path.Combine(ReceivedDir(userMapsDir), ReceivedFileName(a.MapId, a.Sha256)), "received"));
            }
            catch (Exception e)
            {
                log?.Add("listing local maps failed: " + e.Message);
            }

            foreach (var c in candidates)
            {
                try
                {
                    var info = new FileInfo(c.Key);
                    if (!info.Exists || info.Length != a.Length) continue;
                    var bytes = File.ReadAllBytes(c.Key);
                    if (bytes.LongLength != a.Length || MapHash.Sha256Hex(bytes) != a.Sha256) continue;
                    var doc = ParseAndValidate(bytes, a, hostExists, out var error);
                    if (doc == null)
                    {
                        log?.Add(c.Key + ": same bytes as the host's map but " + error);
                        continue;
                    }
                    return new ResolvedMap { FilePath = c.Key, Doc = doc, Source = c.Value };
                }
                catch (Exception e)
                {
                    log?.Add(c.Key + ": " + e.Message);
                }
            }
            return null;
        }

        /// <summary>
        /// Parses map bytes as <c>*.ssmap.json</c> and validates them against the announce: size cap, UTF-8 JSON,
        /// <see cref="MapSerializer"/>, <see cref="MapValidator"/>, then id and host equal to the announced ones.
        /// Returns null with <paramref name="error"/> set when anything fails. Never throws.
        /// </summary>
        public static MapDocument ParseAndValidate(byte[] bytes, AnnounceMessage a, Func<string, bool> hostExists, out string error)
        {
            error = null;
            try
            {
                if (bytes == null || bytes.LongLength == 0) { error = "file is empty"; return null; }
                if (bytes.LongLength > SyncLimits.MaxMapBytes) { error = $"file is {bytes.LongLength} bytes, limit {SyncLimits.MaxMapBytes}"; return null; }
                string json = new UTF8Encoding(false, true).GetString(bytes);
                var doc = MapSerializer.Load(json);
                var v = MapValidator.Validate(doc, hostExists);
                if (!v.IsValid)
                {
                    error = "invalid map: " + string.Join("; ", v.Issues.Where(i => i.IsError).Select(i => i.Path + ": " + i.Message));
                    return null;
                }
                if (!string.Equals(doc.Id, a.MapId, StringComparison.Ordinal)) { error = $"map id '{doc.Id}' differs from the announced '{a.MapId}'"; return null; }
                if (!string.IsNullOrEmpty(a.HostLevel) && !string.Equals(doc.Host, a.HostLevel, StringComparison.Ordinal))
                {
                    error = $"host level '{doc.Host}' differs from the announced '{a.HostLevel}'";
                    return null;
                }
                return doc;
            }
            catch (MapFormatException e)
            {
                error = "invalid map file: " + (string.IsNullOrEmpty(e.JsonPath) ? "" : e.JsonPath + ": ") + e.Message;
                return null;
            }
            catch (Exception e)
            {
                error = "unreadable map file: " + e.Message;
                return null;
            }
        }

        /// <summary>
        /// Saves verified bytes as <c>received/&lt;id&gt;-&lt;sha8&gt;.ssmap.json</c> (temp file, then replace) and
        /// returns the path.
        /// </summary>
        public static string SaveReceived(string userMapsDir, AnnounceMessage a, byte[] bytes)
        {
            var dir = ReceivedDir(userMapsDir);
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, ReceivedFileName(a.MapId, a.Sha256));
            var tmp = path + ".tmp";
            File.WriteAllBytes(tmp, bytes);
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
            return path;
        }

        /// <summary>
        /// Deletes all but the <paramref name="keep"/> newest (by last write time) map files in <c>received/</c>.
        /// Returns the deleted paths. Never throws; files that cannot be deleted are skipped.
        /// </summary>
        public static List<string> PruneReceived(string userMapsDir, int keep)
        {
            var deleted = new List<string>();
            try
            {
                var dir = ReceivedDir(userMapsDir);
                if (!Directory.Exists(dir)) return deleted;
                var old = new DirectoryInfo(dir).GetFiles("*" + MapFileScanner.Extension)
                    .OrderByDescending(f => f.LastWriteTimeUtc).ThenBy(f => f.Name, StringComparer.Ordinal)
                    .Skip(Math.Max(0, keep));
                foreach (var f in old)
                {
                    try { f.Delete(); deleted.Add(f.FullName); }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
            return deleted;
        }
    }
}
