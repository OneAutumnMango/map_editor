using System;
using CameraUtils;
using Cinemachine;
using Player;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MapMaker.Editor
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
        private CinemachineBrain _brain;
        private float _zoomHeld; // continuous zoom input (numpad +/-, dpad), -1..1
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
            _brain = _switcher && _switcher.brain ? _switcher.brain : _cam.GetComponent<CinemachineBrain>();
            _brainWasEnabled = _brain && _brain.enabled;
            if (_brain) _brain.enabled = false;
            var e = _cam.transform.eulerAngles;
            _yaw = e.y;
            _pitch = 30f;
            _distance = DefaultZoom;
        }

        /// <summary>
        /// Every editing frame: a round restart (after Load or New) puts the game's driving camera back, which would
        /// leave the view on the parked car while the cursor moves.
        /// </summary>
        public void Reassert()
        {
            if (!_rig || !_switcher || !_target) return;
            if (_switcher.ActiveObstacleCamera.Priority == 1 && _switcher.ActiveDrivingCamera.Priority == 0 &&
                _switcher.ObstacleFollow == _target) return;
            _switcher.ObstacleFollow = _target;
            _switcher.ObstacleLookAt = _target;
            _switcher.EnableObstacleMode();
            Plugin.Log.LogInfo("[Editor] the game had taken the camera: took it back");
        }

        public void Disable(bool instant)
        {
            if (_rig) RestoreRig(instant);
            if (_free)
            {
                _free = false;
                if (_brain) _brain.enabled = _brainWasEnabled;
                _brain = null;
            }
            _target = null;
            _zoomHeld = 0f;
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
        /// <summary>
        /// Zoom is ours, not <c>CinemachineOrbitalInputBind.Zoom</c>: the game's wheel binding is a 2DVector composite
        /// on scroll/up|down with Scale(factor=0.1) (PlayerInputs JSON), i.e. 0.1 for the single frame of a notch, and
        /// the bind applies <c>-input * 5 * deltaTime * clamp(d*1.25, 10, 100)</c> (CinemachineOrbitalInputBind.Update):
        /// about 0.15 m per notch at 15 m, which reads as "nothing happens". So: a wheel notch scales the distance by
        /// 0.85 (in) or 1/0.85 (out); a held key or dpad zooms at x2.5 per second. Applied to the active obstacle
        /// vcam's framing transposer (and the fallback's own distance).
        /// </summary>
        public void OnZoom(InputAction.CallbackContext c)
        {
            float y = c.canceled ? 0f : c.ReadValue<Vector2>().y;
            bool wheel = c.control?.device is Mouse;
            if (wheel)
            {
                if (Picker.PointerOverUi()) return; // the wheel scrolls the panel under the pointer instead
                if (c.performed && Mathf.Abs(y) > 0.0001f)
                    SetDistance(GetDistance() * (y > 0 ? 0.85f : 1f / 0.85f));
                return;
            }
            _zoomHeld = Mathf.Clamp(y * 10f, -1f, 1f); // undo Scale(factor=0.1) on the dpad/numpad composites
        }

        private CinemachineFramingTransposer ActiveBody()
        {
            if (!_rig || !_switcher) return null;
            var vcam = _switcher.ActiveObstacleCamera;
            return vcam ? vcam.GetCinemachineComponent<CinemachineFramingTransposer>() : null;
        }

        private float GetDistance()
        {
            var body = ActiveBody();
            return body ? body.m_CameraDistance : _distance;
        }

        private void SetDistance(float d)
        {
            d = Mathf.Clamp(d, 2f, 500f);
            if (_free) { _distance = d; return; }
            var body = ActiveBody();
            if (body) body.m_CameraDistance = d;
            else if (_orbital) _orbital.SetZoomDistance(d); // no framing transposer: best effort through the bind
        }
        public void OnVerticalZoom(InputAction.CallbackContext c) { if (_rig && _orbital) _orbital.RotateY(c); }
        public void OnOrbitReleased() { if (_rig && _orbital) _orbital.ClearRotation(); }

        /// <summary>Per frame: held zoom; the free fallback also moves the camera itself.</summary>
        public void Tick(EditorInput input)
        {
            if (_zoomHeld != 0f && Enabled) SetDistance(GetDistance() * Mathf.Pow(2.5f, -_zoomHeld * Time.unscaledDeltaTime));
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
            }
            var rot = Quaternion.Euler(_pitch, _yaw, 0f);
            _cam.transform.SetPositionAndRotation(_target.position - rot * Vector3.forward * _distance, rot);
        }
    }
}
