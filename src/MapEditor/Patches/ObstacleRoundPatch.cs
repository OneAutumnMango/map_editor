using System;
using Game;
using HarmonyLib;
using MapEditor.Building;

namespace MapEditor.Patches
{
    /// <summary>
    /// <c>LevelManager.InitLevel</c> runs once per match, so traps the game deletes during a round (ObstacleDelete,
    /// mode rules) are respawned when the match leaves the scoreboard. Not on <c>GameState.ResetPlayers</c> as such:
    /// that also follows obstacle placement, and would undo a delete trap before its round is raced.
    /// Server only: <c>SetState</c> does nothing on clients, and neither does the spawner.
    /// </summary>
    [HarmonyPatch(typeof(GameManager), nameof(GameManager.SetState))]
    internal static class ObstacleRoundPatch
    {
        private static void Prefix(GameManager __instance, GameManager.GameState newState)
        {
            try
            {
                if (!__instance.IsServer || !__instance.networkVariables ||
                    __instance.networkVariables.state.Value != GameManager.GameState.ScoreBoard) return;
                if (newState != GameManager.GameState.SelectingObstacles && newState != GameManager.GameState.ResetPlayers) return;
                var editor = Editor.EditorController.Instance;
                ObstacleSpawner.RespawnMissing(editor ? editor.ShownDoc : InitLevelPatch.BuiltDoc, MapBuilder.LastRoot);
            }
            catch (Exception e) { Plugin.Log.LogError($"[Traps] respawn at the round reset failed: {e}"); }
        }
    }
}
