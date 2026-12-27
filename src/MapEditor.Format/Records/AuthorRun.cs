using System.IO;
using MapEditor.Format.Editing;

namespace MapEditor.Format.Records
{
    /// <summary>
    /// The author run is the time to beat: the best run of the map's layout, with its ghost. A faster run replaces
    /// both, a slower one changes nothing.
    /// </summary>
    public static class AuthorRun
    {
        public static bool Beats(MapDocument d, int ms) => ms > 0 && (!Medals.HasAuthorTime(d) || ms < d.AuthorTimeMs);

        /// <summary>
        /// Writes the ghost and time into the map at <paramref name="mapFile"/> when the file holds the layout that
        /// was driven and the run is faster than its author time. False: nothing was written.
        /// </summary>
        public static bool Promote(string mapFile, MapDocument driven, int ms, string ghostJson)
        {
            var doc = MapSerializer.Load(File.ReadAllText(mapFile));
            var layout = LayoutHash.Of(driven);
            if (LayoutHash.Of(doc) != layout || !Beats(doc, ms)) return false;
            // The ghost first: a time without its ghost would never be replaced by the same run again.
            MapFileRules.WriteAtomic(RecordPaths.Author(mapFile, doc), ghostJson);
            doc.AuthorTimeMs = ms;
            doc.AuthorLayout = layout;
            MapFileRules.WriteAtomic(mapFile, MapSerializer.Save(doc));
            return true;
        }

        /// <summary>
        /// Before <paramref name="doc"/> is saved over <paramref name="mapFile"/>: takes over a better author time of
        /// the same layout that a race has written into the file since the document was loaded.
        /// </summary>
        public static void KeepBest(MapDocument doc, string mapFile)
        {
            if (string.IsNullOrEmpty(mapFile) || !File.Exists(mapFile)) return;
            MapDocument file;
            try { file = MapSerializer.Load(File.ReadAllText(mapFile)); }
            catch (MapFormatException) { return; } // the save replaces the unreadable file
            var layout = LayoutHash.Of(doc);
            if (file.AuthorLayout != layout || LayoutHash.Of(file) != layout || !Beats(doc, file.AuthorTimeMs)) return;
            doc.AuthorTimeMs = file.AuthorTimeMs;
            doc.AuthorLayout = layout;
        }
    }
}
