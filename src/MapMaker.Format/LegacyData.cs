using System.IO;

namespace MapMaker.Format
{
    /// <summary>The mod was called MapEditor up to 0.6: takes over its maps, records and settings.</summary>
    public static class LegacyData
    {
        private const string OldName = "MapEditor", NewName = "MapMaker";
        private const string OldSettings = "slipskid.mapeditor.cfg", NewSettings = "slipskid.mapmaker.cfg";

        /// <summary>Moves the data folder and copies the settings, never over newer ones. True when settings were copied.</summary>
        public static bool Adopt(string configDir)
        {
            string from = Path.Combine(configDir, OldName), to = Path.Combine(configDir, NewName);
            if (Directory.Exists(from) && !Directory.Exists(to)) Directory.Move(from, to);

            string oldCfg = Path.Combine(configDir, OldSettings), newCfg = Path.Combine(configDir, NewSettings);
            if (!File.Exists(oldCfg) || File.Exists(newCfg)) return false;
            File.Copy(oldCfg, newCfg);
            return true;
        }
    }
}
