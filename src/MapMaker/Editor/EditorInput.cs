using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MapMaker.Editor
{
    /// <summary>
    /// Editor input (spike §1, §2, §8). Borrows the local player's <see cref="PlayerInput"/>: remembers its action map,
    /// switches it to the game's own "ObstaclePlacement" map (so rebinds and the gamepad keep working) and subscribes
    /// to its actions. Editor-only keys (grid, undo, copy, ...) are read from <see cref="Keyboard.current"/> on keys
    /// that map does not use. "Pressed" values are true only on the frame the action fired.
    /// </summary>
    public class EditorInput
    {
        public const string PlacementMap = "ObstaclePlacement";
        // PlaceObstacle is Hold(duration=0.5) in PlayerInputs; the editor places on the press (E8: tap, no hold).

        private PlayerInput _inputs;
        private string _prevMap;
        private bool _uiHasTextFocus;
        private readonly List<(InputAction a, Action<InputAction.CallbackContext> h, bool all)> _subs =
            new List<(InputAction, Action<InputAction.CallbackContext>, bool)>();

        // Polled/latched state from the action callbacks.
        private Vector2 _move, _rotateAxis;
        private float _vertical, _yaw, _pitch;
        private bool _surfaceSnap, _anchorSnap, _rotate, _rotateSuppressed, _grab;
        private int _speedFrame = -1, _quarterFrame = -1, _placedFrame = -1, _hintsFrame = -1, _resetGhostsFrame = -1;
        private bool _hintsAction;
        private static readonly HashSet<string> FailedActions = new HashSet<string>();

        /// <summary>Camera rig handlers (EditorCamera); LookAround from the mouse is passed only while <see cref="OrbitHeld"/>.</summary>
        public event Action<InputAction.CallbackContext> LookAround;
        public event Action<InputAction.CallbackContext> Zoom;
        public event Action<InputAction.CallbackContext> VerticalZoom;
        /// <summary>Raised when mouse orbit input stops reaching the rig (MMB released), so the rig can zero its input.</summary>
        public event Action OrbitReleased;

        public bool Attached => _inputs != null;
        public string PreviousMap => _prevMap;

        // ------------------------------------------------------------ placement (ObstaclePlacement map)
        public Vector2 Move => Blocked ? Vector2.zero : _move;
        /// <summary>Movement keys read from the keyboard (grid-step taps) are live: attached and no text field has focus.</summary>
        public bool MoveKeysLive => !Blocked;
        public float Vertical => Blocked ? 0f : _vertical;
        public bool SpeedCyclePressed => !Blocked && _speedFrame == Time.frameCount;
        public bool SurfaceSnapHeld => !Blocked && _surfaceSnap;
        /// <summary>
        /// Anchor snap held: G on the keyboard (not with Ctrl, so Ctrl shortcuts never snap), or the map's
        /// EnableAnchorSnap action from a gamepad (its keyboard binding, Ctrl, is ignored: see Attach).
        /// </summary>
        public bool AnchorSnapHeld => !Blocked && (_anchorSnap || Key(k => k.gKey.isPressed && !Ctrl(k)));
        /// <summary>V held with G: the anchor snap moves the piece without turning it. Not with Ctrl (Ctrl+V pastes).</summary>
        public bool NoTurnHeld => Key(k => k.gKey.isPressed && k.vKey.isPressed && !Ctrl(k));
        public bool QuarterTurnPressed => !Blocked && _quarterFrame == Time.frameCount && !Key(Ctrl); // Ctrl+R repeats, not turns
        /// <summary>EnableRotation held (RMB / Alt / RT), unless <see cref="SuppressRotateHold"/> was called during this hold.</summary>
        public bool RotateHeld => !Blocked && _rotate && !_rotateSuppressed;
        /// <summary>Alt+R (roll) used the Alt hold: the rotation sphere stays off until EnableRotation is released (E8).</summary>
        public void SuppressRotateHold() { if (_rotate) _rotateSuppressed = true; }
        /// <summary>The map's Grab action held (LMB / Space / A): drags the rotation sphere while <see cref="RotateHeld"/> (E7).</summary>
        public bool GrabHeld => !Blocked && _grab;
        /// <summary>The map's ResetGhosts action (X / R3) fired this frame: restart the replay ghost near the cursor (E7).</summary>
        public bool ResetGhostsPressed => !Blocked && _resetGhostsFrame == Time.frameCount && !Key(Ctrl) // not with Ctrl (shortcut chords)
                                          && !Key(k => k.gKey.isPressed); // G + X steps through joints
        /// <summary>X this frame with G held: show the next joint of the anchor snap. Not with Ctrl, nor while only a gamepad holds the snap.</summary>
        public bool NextJointPressed => Key(k => k.gKey.isPressed && k.xKey.wasPressedThisFrame && !Ctrl(k));
        public Vector2 RotateAxis => Blocked ? Vector2.zero : _rotateAxis;
        public float YawAxis => Blocked ? 0f : _yaw;
        public float PitchAxis => Blocked ? 0f : _pitch;
        /// <summary>The place action was pressed this frame (Enter / Start): one place per press, no hold, no repeat (E8).</summary>
        public bool PlaceCompleted => !Blocked && _placedFrame == Time.frameCount;
        /// <summary>Shift held (keyboard): with R, a 90° pitch (E8).</summary>
        public bool ShiftHeld => Key(Shift);
        /// <summary>Alt held (keyboard): with R, a 90° roll (E8).</summary>
        public bool AltHeld => Key(k => k.leftAltKey.isPressed || k.rightAltKey.isPressed);
        /// <summary>R pressed on the keyboard this frame (the action may not fire with a modifier on some bindings).</summary>
        public bool RawRPressed => Key(k => k.rKey.wasPressedThisFrame && !Ctrl(k));

        // ------------------------------------------------------------ editor keys (keyboard, not in the map)
        public bool GridSmaller => Key(k => k.leftBracketKey.wasPressedThisFrame);
        public bool GridBigger => Key(k => k.rightBracketKey.wasPressedThisFrame);
        public bool Undo => Key(k => Ctrl(k) && k.zKey.wasPressedThisFrame && !Shift(k));
        public bool Redo => Key(k => Ctrl(k) && (k.yKey.wasPressedThisFrame || (k.zKey.wasPressedThisFrame && Shift(k))));
        public bool Copy => Key(k => Ctrl(k) && k.cKey.wasPressedThisFrame);
        public bool Paste => Key(k => Ctrl(k) && k.vKey.wasPressedThisFrame);
        public bool Duplicate => Key(k => Ctrl(k) && k.dKey.wasPressedThisFrame);
        public bool Delete => Key(k => k.deleteKey.wasPressedThisFrame);
        /// <summary>Ctrl+R: repeat the step between the last two copies.</summary>
        public bool Repeat => Key(k => Ctrl(k) && k.rKey.wasPressedThisFrame);
        /// <summary>P: eyedropper. Not with Ctrl.</summary>
        public bool Eyedropper => Key(k => k.pKey.wasPressedThisFrame && !Ctrl(k));
        /// <summary>Ctrl+A this frame: select every piece. Never while a text field has focus.</summary>
        public bool SelectAll => Key(k => Ctrl(k) && k.aKey.wasPressedThisFrame);
        /// <summary>Ctrl held (keyboard): a click toggles a piece in or out of the selection.</summary>
        public bool CtrlHeld => Key(Ctrl);
        public bool Save => Key(k => Ctrl(k) && k.sKey.wasPressedThisFrame);
        /// <summary>N: toggle grid snap (same as the map panel's Grid button). Not with Ctrl.</summary>
        public bool ToggleGrid => Key(k => k.nKey.wasPressedThisFrame && !Ctrl(k));
        /// <summary>H / J / K this frame: mirror across X / Y / Z (0, 1, 2); -1 otherwise. Not with Ctrl, never while typing.</summary>
        public int MirrorAxis
        {
            get
            {
                var kb = Keyboard.current;
                if (kb == null || _uiHasTextFocus || Ctrl(kb)) return -1;
                if (kb.hKey.wasPressedThisFrame) return 0;
                if (kb.jKey.wasPressedThisFrame) return 1;
                if (kb.kKey.wasPressedThisFrame) return 2;
                return -1;
            }
        }
        /// <summary>1 / 2 / 3 (top row) this frame: lock the rotation sphere to world X / Y / Z (0, 1, 2); -1 otherwise. Not with Ctrl.</summary>
        public int LockAxisPressed => Key(k => k.digit1Key.wasPressedThisFrame && !Ctrl(k)) ? 0
            : Key(k => k.digit2Key.wasPressedThisFrame && !Ctrl(k)) ? 1
            : Key(k => k.digit3Key.wasPressedThisFrame && !Ctrl(k)) ? 2 : -1;
        /// <summary>0 (top row): reset the rotation. Not with Ctrl.</summary>
        public bool ResetRotationPressed => Key(k => k.digit0Key.wasPressedThisFrame && !Ctrl(k));
        /// <summary>Backspace: clear the test-drive replay (E5, E7, E8). Not in the ObstaclePlacement map.</summary>
        public bool ClearTrail => Key(k => k.backspaceKey.wasPressedThisFrame && !Ctrl(k)); // clears the replay (E8: no trail)
        /// <summary>B: toggle the scale tool (E8). Not with Ctrl.</summary>
        public bool ScaleTogglePressed => Key(k => k.bKey.wasPressedThisFrame && !Ctrl(k));
        /// <summary>Escape: clear the selection; also cancels a scale drag. The game does nothing with it here (spike §1).</summary>
        public bool EscapePressed => Key(k => k.escapeKey.wasPressedThisFrame);
        /// <summary>LMB held (scale handle drag).</summary>
        public bool ClickHeld => !_uiHasTextFocus && Mouse.current != null && Mouse.current.leftButton.isPressed;
        /// <summary>Tab: show or hide the palette (E4).</summary>
        public bool TogglePalette => Key(k => k.tabKey.wasPressedThisFrame && !Ctrl(k));
        /// <summary>The map's ToggleInputHints action (T / L3, rebinds kept); T on the keyboard if the action is missing.</summary>
        public bool ToggleHints => !_uiHasTextFocus && (_hintsAction ? _hintsFrame == Time.frameCount : Key(k => k.tKey.wasPressedThisFrame));

        /// <summary>
        /// Set by the UI while a text field has focus: the player's input is deactivated (so W/A/S/D do not move the
        /// piece) and every editor key reads false. Cleared: input is reactivated on the placement map.
        /// </summary>
        public bool UiHasTextFocus
        {
            get => _uiHasTextFocus;
            set
            {
                if (_uiHasTextFocus == value) return;
                _uiHasTextFocus = value;
                if (_inputs == null) return;
                try
                {
                    if (value) _inputs.DeactivateInput();
                    else { _inputs.ActivateInput(); _inputs.SwitchCurrentActionMap(PlacementMap); }
                }
                catch (Exception e) { Plugin.Log.LogError($"[Editor] text focus input switch failed: {e}"); }
                if (value) ClearState();
            }
        }

        // ------------------------------------------------------------ mouse
        public Vector2 MousePos => Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero;
        /// <summary>LMB press frame; false while a text field has focus (that click only ends the edit, it never picks).</summary>
        public bool ClickPressed => !_uiHasTextFocus && Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
        /// <summary>MMB held: the camera orbits only then, because LMB picks (spec, spike §8 notes).</summary>
        public bool OrbitHeld => Mouse.current != null && Mouse.current.middleButton.isPressed;

        private float _middleTravel;

        /// <summary>MMB released without dragging (a drag orbits). Read once per frame: it follows the travel.</summary>
        public bool MiddleClicked()
        {
            var m = Mouse.current;
            if (m == null || _uiHasTextFocus) return false;
            if (m.middleButton.wasPressedThisFrame) _middleTravel = 0f;
            _middleTravel += m.delta.ReadValue().magnitude;
            return m.middleButton.wasReleasedThisFrame && _middleTravel < 6f;
        }

        private bool Blocked => _uiHasTextFocus || _inputs == null;

        /// <summary>The borrowed player's action <c>ObstaclePlacement/name</c> (effective bindings, for the hints row); null when detached or missing.</summary>
        public InputAction FindPlacementAction(string name)
        {
            try { return _inputs != null ? _inputs.actions.FindActionMap(PlacementMap)?.FindAction(name) : null; }
            catch { return null; }
        }

        private bool Key(Func<Keyboard, bool> f)
        {
            var kb = Keyboard.current;
            return kb != null && !_uiHasTextFocus && f(kb);
        }

        private static bool Ctrl(Keyboard k) => k.leftCtrlKey.isPressed || k.rightCtrlKey.isPressed;
        private static bool Shift(Keyboard k) => k.leftShiftKey.isPressed || k.rightShiftKey.isPressed;

        // ------------------------------------------------------------ lifecycle

        /// <summary>Saves the current map name, switches to ObstaclePlacement and subscribes.</summary>
        public void Attach(PlayerInput inputs)
        {
            if (_inputs != null) Detach();
            _prevMap = inputs.currentActionMap?.name;
            _inputs = inputs;
            inputs.ActivateInput();
            inputs.SwitchCurrentActionMap(PlacementMap); // disables "Player": car inputs get canceled
            var map = inputs.actions.FindActionMap(PlacementMap);
            if (map == null) throw new InvalidOperationException($"action map '{PlacementMap}' not found");

            Sub(map, "HorizontalAxis", c => _move = c.canceled ? Vector2.zero : c.ReadValue<Vector2>(), true);
            Sub(map, "VerticalAxis", c => _vertical = c.canceled ? 0f : c.ReadValue<Vector2>().y, true);
            Sub(map, "EnableSpeedUp", c => _speedFrame = Time.frameCount, false);
            Sub(map, "EnableSnapToSurface", c => _surfaceSnap = !c.canceled, true);
            // Keyboard anchor snap is G (AnchorSnapHeld): the action's keyboard binding (Ctrl) would snap on Ctrl shortcuts.
            // A keyboard event never sets or clears it (a Ctrl press must not drop a held LT); canceled (every control
            // released) always clears it.
            Sub(map, "EnableAnchorSnap", c =>
            {
                if (c.canceled) _anchorSnap = false;
                else if (!(c.control?.device is Keyboard)) _anchorSnap = true;
            }, true);
            Sub(map, "QuarterTurnRotation", c => _quarterFrame = Time.frameCount, false);
            Sub(map, "EnableRotation", OnRotate, true);
            Sub(map, "Grab", c => _grab = !c.canceled, true);
            Sub(map, "ResetGhosts", c => _resetGhostsFrame = Time.frameCount, false);
            Sub(map, "ObstacleRotationHorizontalAxis", OnRotateAxis, true);
            Sub(map, "RotateWorldY", c => _yaw = c.canceled ? 0f : c.ReadValue<float>(), true);
            Sub(map, "RotateLocalX", c => _pitch = c.canceled ? 0f : c.ReadValue<float>(), true);
            Sub(map, "PlaceObstacle", OnPlace, true);
            Sub(map, "LookAroundXZ", OnLook, true);
            Sub(map, "Zoom", c => Zoom?.Invoke(c), true);
            Sub(map, "VerticalZoom", c => VerticalZoom?.Invoke(c), true);
            _hintsAction = Sub(map, "ToggleInputHints", c => _hintsFrame = Time.frameCount, false);
        }

        /// <summary>Unsubscribes and restores the saved action map (Player if none). Safe to call twice.</summary>
        public void Detach()
        {
            foreach (var (a, h, all) in _subs)
            {
                try { a.performed -= h; if (all) { a.started -= h; a.canceled -= h; } }
                catch (Exception e) { Plugin.Log.LogError($"[Editor] unsubscribe failed: {e}"); }
            }
            _subs.Clear();
            var inputs = _inputs;
            _inputs = null;
            _uiHasTextFocus = false;
            _hintsAction = false;
            ClearState();
            if (inputs == null) return; // also covers a destroyed PlayerInput (Unity null)
            inputs.ActivateInput();
            inputs.SwitchCurrentActionMap(string.IsNullOrEmpty(_prevMap) || _prevMap == PlacementMap ? "Player" : _prevMap);
        }

        /// <summary>
        /// Called every editor frame: the game re-forces the Player map (RaceCountdown, respawn), so switch back.
        /// Action subscriptions live on the asset's actions and survive a map switch.
        /// </summary>
        public void Reassert()
        {
            if (_inputs == null || _uiHasTextFocus) return;
            if (!_inputs.inputIsActive) _inputs.ActivateInput();
            if (_inputs.currentActionMap?.name != PlacementMap)
            {
                _inputs.SwitchCurrentActionMap(PlacementMap);
                ClearState();
            }
        }

        private void ClearState()
        {
            _move = _rotateAxis = Vector2.zero;
            _vertical = _yaw = _pitch = 0f;
            _surfaceSnap = _anchorSnap = _rotate = _rotateSuppressed = _grab = false;
        }

        // The Hold interaction raises started on the press (then performed after 0.5 s, canceled on an early
        // release): place on started only, so one press is one place and holding never repeats.
        private void OnPlace(InputAction.CallbackContext c)
        {
            if (c.started) _placedFrame = Time.frameCount;
        }

        // EnableRotation (hold): the camera is locked while it is held, as the game's _cameraBind.SetIsLocked
        // (Obstacle.cs:1109, :1184); any orbit input already reaching the rig is zeroed when it starts.
        private void OnRotate(InputAction.CallbackContext c)
        {
            bool was = _rotate;
            _rotate = !c.canceled;
            if (!_rotate) _rotateSuppressed = false;
            if (_rotate && !was) { _mouseOrbiting = false; OrbitReleased?.Invoke(); }
        }

        // Obstacle.RotateHorizontalWithInput / HandleMouseOrbitalInputs (Obstacle.cs:897-921): a mouse delta is scaled
        // by 0.035, then clamped to 1.
        private void OnRotateAxis(InputAction.CallbackContext c)
        {
            if (c.canceled) { _rotateAxis = Vector2.zero; return; }
            var v = c.ReadValue<Vector2>();
            if (c.control?.device is Mouse) v *= PlacementCursor.MouseRotateScale;
            _rotateAxis = Vector2.ClampMagnitude(v, 1f);
        }

        private bool _mouseOrbiting;
        private void OnLook(InputAction.CallbackContext c)
        {
            if (_rotate && !_rotateSuppressed && !c.canceled) return; // camera locked while rotating
            bool mouse = c.control?.device is Mouse;
            if (mouse && !c.canceled && !OrbitHeld)
            {
                if (_mouseOrbiting) { _mouseOrbiting = false; OrbitReleased?.Invoke(); }
                return;
            }
            if (mouse) _mouseOrbiting = !c.canceled;
            if (_uiHasTextFocus && !c.canceled) return;
            LookAround?.Invoke(c);
        }

        private bool Sub(InputActionMap map, string action, Action<InputAction.CallbackContext> h, bool all)
        {
            var a = map.FindAction(action);
            if (a == null) { Plugin.Log.LogWarning($"[Editor] action '{PlacementMap}/{action}' not found"); return false; }
            Action<InputAction.CallbackContext> safe = c =>
            {
                try { h(c); }
                catch (Exception e)
                {
                    if (FailedActions.Add(action)) Plugin.Log.LogError($"[Editor] input '{action}' failed (logged once per action): {e}");
                }
            };
            a.performed += safe;
            if (all) { a.started += safe; a.canceled += safe; }
            _subs.Add((a, safe, all));
            return true;
        }
    }
}
