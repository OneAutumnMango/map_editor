using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using MapMaker.Format;
using MapMaker.Format.Editing;

namespace MapMaker.Editor
{
    /// <summary>The player's blueprints folder (shared by every map), with failures logged and toasted.</summary>
    internal static class BlueprintStore
    {
        private static string Dir => Path.Combine(Paths.ConfigPath, "MapMaker", "blueprints");

        /// <summary>Goes up on every save and delete: the palette relists.</summary>
        public static int Version { get; private set; }

        public static List<string> Ids() => Try("list", () => Blueprints.List(Dir).ConvertAll(Blueprints.Id)) ?? new List<string>();

        public static MapDocument Load(string id) => Try("load", () => Blueprints.Load(Dir, Blueprints.NameOf(id)));

        public static string Save(string name, MapDocument blueprint) => Try("save", () =>
        {
            var used = Blueprints.Save(Dir, name, blueprint);
            Version++;
            return used;
        });

        public static void Delete(string id) => Try("delete", () =>
        {
            Blueprints.Delete(Dir, Blueprints.NameOf(id));
            Version++;
            return id;
        });

        private static T Try<T>(string what, Func<T> f) where T : class
        {
            try { return f(); }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Editor] blueprint {what} failed: {e}");
                UI.Toast.Show($"Blueprint {what} failed (see the log)", 4);
                return null;
            }
        }
    }
}
