using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using MapMaker.Building;
using MapMaker.Discovery;
using MapMaker.Format;
using MapMaker.Format.Editing;

namespace MapMaker.Editor
{
    /// <summary>The player's surface library (shared by every map), with failures logged and toasted.</summary>
    internal static class SurfaceStore
    {
        private static string File_ => Path.Combine(Paths.ConfigPath, "MapMaker", SurfaceLibrary.FileName);
        private static List<SurfacePreset> _all;

        /// <summary>Goes up on every change: the surface lists refresh.</summary>
        public static int Version { get; private set; }

        /// <summary>The library's surfaces. Clone one before changing it.</summary>
        public static IReadOnlyList<SurfacePreset> All => _all ?? (_all = Load());

        public static SurfacePreset Find(string name) =>
            All.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

        public static bool Put(SurfacePreset p) => Store(SurfaceLibrary.Put(All, p));

        public static bool Remove(string name) =>
            Store(All.Where(p => !string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)).ToList());

        private static List<SurfacePreset> Load()
        {
            try
            {
                if (File.Exists(File_)) return SurfaceLibrary.Load(File_);
                // First run: start with the surfaces already in the player's own maps (not downloaded ones).
                var own = SurfaceLibrary.FromMaps(MapFileScanner.Scan(MapRepository.UserMapsDir, null, _ => true).Maps
                    .Where(m => !m.IsAutosave).Select(m => m.Doc));
                own.RemoveAll(p => SurfaceRegistry.IsGameSurfaceName(p.Name));
                SurfaceLibrary.Write(File_, own);
                Plugin.Log.LogInfo($"[Editor] surface library started with {own.Count} surface(s) from your maps");
                return own;
            }
            catch (Exception e)
            {
                Failed("load", e);
                return new List<SurfacePreset>();
            }
        }

        private static bool Store(List<SurfacePreset> next)
        {
            try
            {
                // An unreadable file must not be overwritten with what little was loaded.
                if (File.Exists(File_)) SurfaceLibrary.Load(File_);
                SurfaceLibrary.Write(File_, next);
                _all = next;
                Version++;
                return true;
            }
            catch (Exception e)
            {
                Failed("save", e);
                return false;
            }
        }

        private static void Failed(string what, Exception e)
        {
            Plugin.Log.LogError($"[Editor] surface library {what} failed: {e}");
            UI.Toast.Show($"Surface library {what} failed (see the log)", 4);
        }
    }
}
