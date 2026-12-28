using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Game;
using Game.Levels;
using HarmonyLib;
using MapEditor.Discovery;
using MapEditor.Patches;
using Menus;
using Menus.UI;
using Unity.Netcode;

namespace MapEditor.Menu
{
    /// <summary>A new LevelManager starts with the stock list: add the map entries.</summary>
    [HarmonyPatch(typeof(LevelManager), "Awake")]
    internal static class LevelManagerAwakePatch
    {
        private static void Postfix(LevelManager __instance)
        {
            if (LevelManager.instance != __instance) return; // a duplicate that destroys itself
            try { CustomLevels.Sync("level manager created"); }
            catch (Exception e) { Plugin.Log.LogError($"Adding the maps to the level select failed: {e}"); }
        }
    }

    /// <summary>
    /// Refreshes the map entries right before the level select builds its list (maps saved since, or a client
    /// session that must see the stock list only). The list is not changed while the level select is shown.
    /// </summary>
    [HarmonyPatch(typeof(LevelSelect), nameof(LevelSelect.FocusUi))]
    internal static class LevelSelectFocusPatch
    {
        private static void Prefix()
        {
            try
            {
                // Files added since the game started (a shared map) appear without F8.
                Plugin.Instance.Rescan("level select opened");
                CustomLevels.Sync("level select opened");
                MapRepository.Instance.ShowErrors();
            }
            catch (Exception e) { Plugin.Log.LogError($"Refreshing the maps in the level select failed: {e}"); }
        }
    }

    /// <summary>
    /// A client receives positions in the host's list, which holds maps the client's list does not: translate them.
    /// One of the host's maps highlights the level it is built on.
    /// </summary>
    [HarmonyPatch(typeof(LevelSelect), nameof(LevelSelect.SelectLevelView))]
    internal static class ClientLevelIndexPatch
    {
        private static void Prefix(ref int index)
        {
            try
            {
                var stock = CustomLevels.Stock();
                if (!Network.MapSync.IsClientSession || stock == null) return;
                int mapped = Format.Sync.LevelIndex.ToClient(index, stock.Length, Network.MapSync.HostCustomCount);
                // -1 (no known host level) leaves the highlight as it was.
                index = mapped >= 0 ? mapped : Array.IndexOf(stock, CustomLevels.StockHost(Network.MapSync.HostMapLevel));
            }
            catch (Exception e) { Plugin.Log.LogError($"Translating the host's level selection failed: {e}"); }
        }
    }

    /// <summary>
    /// The locked label reads "Unfinished" while an unfinished map is shown. The game only toggles the label's
    /// visibility per level and writes its text when the localized string changes, so both are followed, and the
    /// game's text is put back for a stock locked level.
    /// </summary>
    [HarmonyPatch]
    internal static class LockedLabelPatch
    {
        internal const string Unfinished = "Unfinished";

        // A method a game update renamed is skipped: Harmony would otherwise throw and abort the remaining patches.
        private static bool Prepare()
        {
            if (TargetMethods().Any()) return true;
            Plugin.Log.LogWarning("Locked level label not patched: the level select methods were not found");
            return false;
        }

        private static IEnumerable<MethodBase> TargetMethods() =>
            new[] { "UpdateSelectedLevel", "UpdateHeaders" }
                .Select(n => (MethodBase)AccessTools.Method(typeof(LevelSelect), n))
                .Where(m => m != null);

        private static void Postfix(LevelSelect __instance, Level ____level)
        {
            try
            {
                var label = __instance.isLockedLevelLabel;
                if (!label) return;
                if (CustomLevels.TryGetMap(____level, out var entry) && entry.Unfinished)
                    label.text = Unfinished;
                else if (label.text == Unfinished && __instance.isLockedLevelLocalizedString != null)
                    label.text = __instance.isLockedLevelLocalizedString.GetLocalizedString();
            }
            catch (Exception e) { Plugin.Log.LogError($"Setting the locked level label failed: {e}"); }
        }
    }

    /// <summary>An unfinished map's row in the level select list reads "Unfinished" instead of "Locked".</summary>
    [HarmonyPatch(typeof(LevelSelectElement), nameof(LevelSelectElement.Init))]
    internal static class LockedRowLabelPatch
    {
        private static void Postfix(LevelSelectElement __instance, Level level, bool isLocked)
        {
            try
            {
                if (isLocked && __instance.lockedLabel && CustomLevels.TryGetMap(level, out var entry) && entry.Unfinished)
                    __instance.lockedLabel.text = LockedLabelPatch.Unfinished;
            }
            catch (Exception e) { Plugin.Log.LogError($"Setting the locked row label failed: {e}"); }
        }
    }

    /// <summary>
    /// The level select picked a level (host and clients both get here). On the host a map entry becomes the
    /// <see cref="InitLevelPatch.PendingMap"/> (announced to clients by MapSync) and its stock host level is selected
    /// in its place, so the game starts and names the host level everywhere; a stock level clears the map.
    /// </summary>
    [HarmonyPatch(typeof(GameManager), nameof(GameManager.SelectLevel), typeof(Level))]
    internal static class SelectLevelPatch
    {
        private static void Prefix(ref Level level)
        {
            try
            {
                var nm = NetworkManager.Singleton;
                bool server = nm != null && nm.IsServer;
                if (CustomLevels.TryGetMap(level, out var entry))
                {
                    var host = CustomLevels.StockHost(entry.Doc.Host);
                    if (host == null) { Plugin.Log.LogError($"Map '{entry.Doc.Id}': host level '{entry.Doc.Host}' not found"); return; }
                    level = host;
                    if (server) SetMap(entry.Doc, $"map '{entry.Doc.Id}' selected (host level '{host.name}')");
                }
                else if (level != null && server && !EditorLauncher.Busy)
                    SetMap(null, $"stock level '{level.name}' selected");
            }
            catch (Exception e) { Plugin.Log.LogError($"Level selection hook failed: {e}"); }
        }

        private static void SetMap(Format.MapDocument doc, string why)
        {
            // The level select calls this on every hover, and MapSync replaces PendingMap with a re-read copy: compare ids.
            if (string.Equals(doc?.Id, InitLevelPatch.PendingMap?.Id, StringComparison.Ordinal)) return;
            InitLevelPatch.PendingMap = doc;
            Plugin.Log.LogInfo(why);
            Network.MapSync.OnLocalMapChanged();
        }
    }

    /// <summary>Back at the main menu nothing is selected: the next race plays stock unless a map is picked.</summary>
    [HarmonyPatch(typeof(MainMenu), "Awake")]
    internal static class MainMenuClearMapPatch
    {
        private static void Postfix(MainMenu __instance)
        {
            if (MainMenu.instance != __instance) return;
            try { InitLevelPatch.PendingMap = null; }
            catch (Exception e) { Plugin.Log.LogError($"Clearing the selected map at the main menu failed: {e}"); }
        }
    }
}
