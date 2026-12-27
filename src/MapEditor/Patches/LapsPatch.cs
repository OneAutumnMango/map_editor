using System;
using Game;
using Game.Levels;
using HarmonyLib;
using MapEditor.Format.Records;
using Player;

namespace MapEditor.Patches
{
    /// <summary>
    /// Laps on a custom map: a finish crossing before the last lap, with every checkpoint passed, does not finish.
    /// It rearms that player's checkpoints and toasts the lap. The timer, the run's ghost and a validation run are
    /// untouched, so the finish time is that of all laps. Counted by each car's owner; reset with the checkpoints.
    /// </summary>
    internal static class LapsPatch
    {
        private static readonly LapCounter Counter = new LapCounter();

        private static readonly System.Reflection.FieldInfo Passed = AccessTools.Field(typeof(CheckPoint), "_playerThatPassed");

        private static bool _logged, _loggedNone;

        [HarmonyPatch(typeof(PlayerData), nameof(PlayerData.FinishRace))]
        private static class FinishPatch
        {
            private static bool Prefix(PlayerData __instance, bool bypassCheckpoints)
            {
                try
                {
                    // bypassCheckpoints: the game ends the race for this player (last one standing), whatever the lap.
                    if (bypassCheckpoints || !__instance.IsOwner || !__instance.controller.car.gameObject.activeInHierarchy) return true;
                    var doc = GhostRecords.Driven();
                    if (doc == null || doc.Laps <= 1) return true;

                    var times = __instance.passedCheckPoints;
                    if (times.Count == 0)
                    {
                        // No checkpoint spawned: nothing would stop one crossing from counting every lap.
                        if (!_loggedNone) { _loggedNone = true; Plugin.Log.LogWarning("[Laps] the level has no checkpoint: one lap only (logged once)"); }
                        return true;
                    }
                    var all = true;
                    for (var i = 0; i < times.Count; i++) all &= times[i] != 0;

                    if (Counter.OnFinishCrossed(__instance.LocalIndex, doc.Laps, all, out var lap)) return true;
                    // From here the lap is counted: a failing rearm must not finish the race.
                    Rearm(__instance);
                    MapEditor.Editor.UI.Toast.Show($"Lap {lap}/{doc.Laps}", 3);
                    return false;
                }
                catch (Exception e)
                {
                    LogOnce($"[Laps] counting a lap failed (logged once): {e}");
                    return true;
                }
            }
        }

        // This player's checkpoints only: the others' gates and progress stay.
        private static void Rearm(PlayerData player)
        {
            try
            {
                player.ClearCheckpoints();
                foreach (var cp in LevelManager.instance.levelDefinition.checkpoints)
                {
                    if (!cp) continue;
                    ((System.Collections.Generic.List<PlayerData>)Passed.GetValue(cp)).Remove(player);
                    if (cp.splitScreenGates) cp.splitScreenGates.Activate(player, activate: true);
                }
            }
            catch (Exception e) { LogOnce($"[Laps] rearming the checkpoints failed (logged once): {e}"); }
        }

        [HarmonyPatch(typeof(LevelDefinition), nameof(LevelDefinition.ResetCheckPoints))]
        private static class ResetPatch
        {
            private static void Postfix() => Counter.Reset();
        }

        private static void LogOnce(string message)
        {
            if (_logged) return;
            _logged = true;
            Plugin.Log.LogError(message);
        }
    }
}
