using System;
using HarmonyLib;
using Player;

namespace MapEditor.Editor
{
    /// <summary>
    /// <c>PlayerNetworking.FixedUpdate</c> sets <c>sphereRigidbody.isKinematic = !IsCarControllable || isDead ||
    /// finishedRace</c> every physics step (decompiled Player/PlayerNetworking.cs:437). The postfix re-parks the
    /// editor's car after that write, so it neither creeps on slopes nor dies while the editor is open.
    /// </summary>
    [HarmonyPatch(typeof(PlayerNetworking), "FixedUpdate")]
    internal static class EditorParkPatch
    {
        private static bool _logged;

        private static void Postfix(PlayerNetworking __instance)
        {
            var ed = EditorController.Instance;
            if (!ed || ed.Mode != EditorMode.Editing) return;
            try
            {
                var rb = __instance.carController ? __instance.carController.sphereRigidbody : null;
                if (rb) ed.ApplyPark(rb);
            }
            catch (Exception e)
            {
                if (_logged) return;
                _logged = true;
                Plugin.Log.LogError($"[Editor] parking the car failed: {e}");
            }
        }
    }
}

namespace MapEditor.Editor
{
    /// <summary>
    /// <c>SphereCarController.Teleport</c> is how the game moves the car on respawn, round restart and
    /// <c>PlacePlayerAtSpawn</c> (GameManager.cs:648-654). While Editing, the park would pin the car back to its
    /// entry pose; the postfix re-captures the park pose there instead and zeroes the motion restored on exit.
    /// </summary>
    [HarmonyPatch(typeof(SphereCarController), nameof(SphereCarController.Teleport))]
    internal static class EditorTeleportPatch
    {
        private static bool _logged;

        private static void Postfix(SphereCarController __instance)
        {
            var ed = EditorController.Instance;
            if (!ed || ed.Mode != EditorMode.Editing) return;
            try
            {
                if (__instance && __instance.sphereRigidbody) ed.RecaptureParkIfParked(__instance.sphereRigidbody);
            }
            catch (Exception e)
            {
                if (_logged) return;
                _logged = true;
                Plugin.Log.LogError($"[Editor] re-capturing the park pose failed: {e}");
            }
        }
    }
}
