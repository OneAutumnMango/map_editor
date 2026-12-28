using System.IO;
using MapEditor.Format.Editing;
using MapEditor.Format.Records;

namespace MapEditor.Format.Export
{
    /// <summary>A folder with one map's files, to send to someone who drops them into their maps folder.</summary>
    public static class MapShare
    {
        /// <summary>
        /// Copies the saved map and the author ghost of its current layout into <c>shareDir/&lt;id&gt;/</c> and returns
        /// that folder. Map and ghost files of an earlier share there are removed; other files are left alone.
        /// </summary>
        /// <exception cref="System.InvalidOperationException">The map cannot be shared; the message says why.</exception>
        public static string Write(string shareDir, MapDocument d, string mapFile)
        {
            ThunderstorePackage.CheckShareable(d, mapFile);
            string folder = Path.Combine(shareDir, d.Id);
            Directory.CreateDirectory(folder);
            foreach (var pattern in new[] { "*" + MapFileScanner.Extension, "*.author.ghost" })
                foreach (var old in Directory.GetFiles(folder, pattern))
                    File.Delete(old);

            string copy = Path.Combine(folder, MapFileRules.FileNameFor(d.Id));
            File.Copy(mapFile, copy, true);
            string ghost = RecordPaths.Author(mapFile, d);
            if (File.Exists(ghost)) File.Copy(ghost, RecordPaths.Author(copy, d), true);
            return folder;
        }
    }
}
