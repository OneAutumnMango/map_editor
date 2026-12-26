using System;
using HarmonyLib;
using MapEditor.Editor;
using Player;
using UnityEngine.InputSystem;

namespace MapEditor.Patches
{
    /// <summary>
    /// The game sets a time-trial rewind spot on R (SphereCarController.cs:1339), the key that restarts a test drive.
    /// Skipped while test driving only; real races keep it.
    /// </summary>
    [HarmonyPatch(typeof(SphereCarController), nameof(SphereCarController.SetRewindSpot), typeof(InputAction.CallbackContext))]
    internal static class RewindSpotPatch
    {
        private static bool _logged;

        private static bool Prefix()
        {
            try { return !TestDrive.Running; }
            catch (Exception e)
            {
                if (!_logged) { _logged = true; Plugin.Log.LogError($"[Editor] the rewind spot guard failed: {e}"); }
                return true;
            }
        }
    }
}
