using System;
using CameraUtils;
using Player;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MapEditor.Editor
{
    /// <summary>
    /// Editor camera (spike §4). Preferred: the game's obstacle vcam rig (follow/look-at an editor-owned target,
    /// <c>EnableObstacleMode</c>, orbit/zoom through <see cref="CinemachineOrbitalInputBind"/>), which gives the game's
    /// placement camera feel. Fallback when the rig is missing or throws: a free orbit camera with the Cinemachine
    /// brain disabled, MMB orbit and wheel zoom around the target.
    /// </summary>
    public class EditorCamera
    {
        private const float DefaultZoom = 15f;

        private readonly PlayerData _player;
        private Camera _cam;
        private CinemachineCameraSwitcher _switcher;
        private CinemachineOrbitalInputBind _orbital;
        private Transform _target, _prevFollow, _prevLookAt;
        private bool _rig, _free, _brainWasEnabled;
        private float _yaw, _pitch = 30f, _distance = DefaultZoom;
        private static bool _loggedRigFailure;

        public EditorCamera(PlayerData player) { _player = player; }

        public bool Enabled => _rig || _free;
        /// <summary>True when running on the free fallback instead of the game rig.</summary>
        public bool IsFallback => _free;
        public Camera Camera => _cam;

        /// <summary>Camera forward projected on the ground (not normalized), as <c>Obstacle.ProjectMovement</c> does.</summary>
        public Vector3 Forward => _cam ? Vector3.ProjectOnPlane(_cam.transform.forward, Vector3.up) : Vector3.forward;
        /// <summary>Camera right projected on the ground (not normalized), as <c>Obstacle.ProjectMovement</c> does.</summary>
        public Vector3 Right => _cam ? Vector3.ProjectOnPlane(_cam.transform.right, Vector3.up) : Vector3.right;

        public void Enable(Transform target)
        {
            if (Enabled) Disable(true);
            _target = target;
            (_cam, _switcher) = CameraManager.GetCamerasFromIndex(_player.LocalIndex);
            if (!_cam) throw new InvalidOperationException("no player camera");
            try
            {
                if (!_switcher || _switcher.obstacleCameras == null || _switcher.obstacleCameras.Length == 0)
                    throw new InvalidOperationException("no obstacle vcam rig on the player's camera switcher");
                _orbital = _switcher.GetComponent<CinemachineOrbitalInputBind>();
                _prevFollow = _switcher.ObstacleFollow;
                _prevLookAt = _switcher.ObstacleLookAt;
                _switcher.ObstacleFollow = target;
                _switcher.ObstacleLookAt = target;
                _rig = true; // from here Disable must undo the follow targets
                _switcher.EnableObstacleMode(); // obstacle vcam priority 1, driving 0
                // As Obstacle.SetDefaultOrbitalZoomDistance: reset the orbit, then zoom.
                if (_orbital) { _orbital.ResetWithInvertedZ(); _orbital.SetZoomDistance(DefaultZoom); }
                else Plugin.Log.LogWarning("[Editor] no CinemachineOrbitalInputBind: camera orbit/zoom unavailable");
            }
            catch (Exception e)
            {
                if (!_loggedRigFailure) { _loggedRigFailure = true; Plugin.Log.LogWarning($"[Editor] obstacle camera rig unavailable, using the free camera: {e.Message}"); }
                if (_rig) RestoreRig(true);
                EnableFree();
            }
        }

        private void EnableFree()
        {
            _free = true;
            _brainWasEnabled = _switcher && _switcher.brain && _switcher.brain.enabled;
            if (_switcher && _switcher.brain) _switcher.brain.enabled = false;
            var e = _cam.transform.eulerAngles;
            _yaw = e.y;
            _pitch = 30f;
            _distance = DefaultZoom;
        }

        public void Disable(bool instant)
        {
            if (_rig) RestoreRig(instant);
            if (_free)
            {
                _free = false;
                if (_switcher && _switcher.brain) _switcher.brain.enabled = _brainWasEnabled;
            }
            _target = null;
        }

        private void RestoreRig(bool instant)
        {
            _rig = false;
            if (!_switcher) return;
            try { if (_orbital) _orbital.ClearRotation(); }
            catch (Exception e) { Plugin.Log.LogError($"[Editor] orbit clear failed: {e}"); }
            try
            {
                _switcher.ObstacleFollow = _prevFollow;
                _switcher.ObstacleLookAt = _prevLookAt;
            }
            finally { _switcher.DisableObstacleMode(switchToHand: false, instant: instant); }
        }

        // ------------------------------------------------------------ input (rig mode, from EditorInput)
        public void OnLook(InputAction.CallbackContext c) { if (_rig && _orbital) _orbital.RotateX(c); }
        public void OnZoom(InputAction.CallbackContext c) { if (_rig && _orbital) _orbital.Zoom(c); }
        public void OnVerticalZoom(InputAction.CallbackContext c) { if (_rig && _orbital) _orbital.RotateY(c); }
        public void OnOrbitReleased() { if (_rig && _orbital) _orbital.ClearRotation(); }

        /// <summary>Per frame. Only the free fallback moves the camera itself.</summary>
        public void Tick(EditorInput input)
        {
            if (!_free || !_cam || !_target) return;
            var mouse = Mouse.current;
            if (mouse != null)
            {
                if (input.OrbitHeld)
                {
                    var d = mouse.delta.ReadValue() * 0.15f;
                    _yaw += d.x;
                    _pitch = Mathf.Clamp(_pitch - d.y, -80f, 89f);
                }
                var wheel = mouse.scroll.ReadValue().y;
                if (wheel != 0f) _distance = Mathf.Clamp(_distance * (wheel > 0 ? 0.9f : 1.1f), 2f, 150f);
            }
            var rot = Quaternion.Euler(_pitch, _yaw, 0f);
            _cam.transform.SetPositionAndRotation(_target.position - rot * Vector3.forward * _distance, rot);
        }
    }
}
