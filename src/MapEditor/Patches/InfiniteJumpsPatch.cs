using HarmonyLib;
using MapEditor.Editor;
using Player;

namespace MapEditor.Patches
{
    /// <summary>
    /// Infinite jumps in a test drive: each jump of the edited car is given one unused air jump. A top-up of
    /// <c>jumpPhase</c> alone is not enough, the default rules have no air jumps (<c>maxAirJumps</c> 0). The rule's
    /// value is put back right after the jump.
    /// </summary>
    [HarmonyPatch(typeof(SphereCarController), "Jump")]
    internal static class InfiniteJumpsPatch
    {
        private static void Prefix(SphereCarController __instance, out int? __state)
        {
            __state = null;
            if (!TestDrive.Running || GhostRecords.Validating || !Plugin.TestDriveInfiniteJumps.Value) return;
            var player = EditorController.Instance.Player;
            if (!player || player.controller != __instance) return;
            __state = __instance.maxAirJumps;
            if (__instance.maxAirJumps < 1) __instance.maxAirJumps = 1;
            __instance.jumpPhase = 0;
        }

        private static void Finalizer(SphereCarController __instance, int? __state)
        {
            if (__state.HasValue) __instance.maxAirJumps = __state.Value;
        }
    }
}
