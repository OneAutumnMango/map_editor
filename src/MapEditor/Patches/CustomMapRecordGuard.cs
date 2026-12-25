using System;
using Game.GameMode;
using HarmonyLib;
using Player;

namespace MapEditor.Patches
{
    /// <summary>
    /// Keeps runs on a custom map out of the stock level's records. The time trial saves the personal-best ghost
    /// under the selected level's name (<c>PlayerGhostUtils.Save</c> → <c>ghosts/&lt;level&gt;/player_ghost_*.skid</c>,
    /// called only from <c>PlayerNetworking.SaveGhostContents</c> in the ScoreBoard state,
    /// GameModeStateMachineTimeTrial.cs:202), so a short custom map would become the stock personal best. While a
    /// custom map is built (<see cref="InitLevelPatch.BuiltDoc"/>), the save is skipped and reported as not saved:
    /// the ScoreBoard then neither keeps the ghost nor fires the Steam "beat personal best" event (both are gated on
    /// that result, :210-224). The Steam "beat the game ghost" event (<c>BeatGameGhostTime</c>, :206-208) is skipped
    /// too. A stock level carrying the editor's live (unbuilt) pieces counts as custom. In-run ghost recording (<c>GhostContents</c>) is untouched.
    /// </summary>
    internal static class CustomMapRecordGuard
    {
        private static bool _loggedSave, _loggedBeat;

        internal static bool CustomMapBuilt
        {
            get
            {
                try
                {
                    if (InitLevelPatch.BuiltDoc != null) return true;
                    // A stock level changed by the editor's live pieces (an own-root session, nothing built).
                    var ed = MapEditor.Editor.EditorController.Instance;
                    return ed && ed.HasLiveEdits;
                }
                catch (Exception) { return false; }
            }
        }

        [HarmonyPatch(typeof(PlayerGhostUtils), nameof(PlayerGhostUtils.Save))]
        private static class SavePatch
        {
            private static bool Prefix(ref (bool, PlayerGhostUtils.PlayerGhost, string) __result)
            {
                if (!CustomMapBuilt) return true;
                __result = (false, default(PlayerGhostUtils.PlayerGhost), null);
                if (!_loggedSave)
                {
                    _loggedSave = true;
                    Plugin.Log.LogInfo($"Custom map '{InitLevelPatch.BuiltMapId ?? "editor live pieces"}' on this level: personal-best ghosts are not saved (logged once)");
                }
                return false;
            }
        }

        [HarmonyPatch(typeof(GameModeStateMachineTimeTrial), "BeatGameGhostTime")]
        private static class BeatGameGhostPatch
        {
            private static bool Prefix()
            {
                if (!CustomMapBuilt) return true;
                if (!_loggedBeat)
                {
                    _loggedBeat = true;
                    Plugin.Log.LogInfo("Custom map built: the 'beat the game ghost' event is skipped (logged once)");
                }
                return false;
            }
        }
    }
}
