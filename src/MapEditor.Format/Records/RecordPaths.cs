using System;
using System.IO;
using MapEditor.Format.Editing;

namespace MapEditor.Format.Records
{
    /// <summary>Where a map's ghosts live. The names carry <see cref="LayoutHash"/>, so an edited layout starts fresh.</summary>
    public static class RecordPaths
    {
        /// <summary>
        /// <c>&lt;recordsDir&gt;/&lt;id&gt;-&lt;hash&gt;.ghost.json</c>. The id may come from another player's file:
        /// throws <see cref="ArgumentException"/> unless it is a valid map id and safe as a file name.
        /// </summary>
        public static string Personal(string recordsDir, MapDocument d)
        {
            if (!MapValidator.IsValidId(d.Id) || MapFileRules.IsReservedName(d.Id))
                throw new ArgumentException($"'{d.Id}' cannot name a record file.", nameof(d));
            return Path.Combine(recordsDir, d.Id + "-" + LayoutHash.Of(d) + ".ghost.json");
        }

        /// <summary><c>&lt;mapFile without .ssmap.json&gt;-&lt;hash&gt;.author.ghost</c>, next to the map file.</summary>
        public static string Author(string mapFile, MapDocument d)
        {
            if (!mapFile.EndsWith(MapFileScanner.Extension, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"'{mapFile}' is not a map file.", nameof(mapFile));
            return mapFile.Substring(0, mapFile.Length - MapFileScanner.Extension.Length) + "-" + LayoutHash.Of(d) + ".author.ghost";
        }
    }
}
