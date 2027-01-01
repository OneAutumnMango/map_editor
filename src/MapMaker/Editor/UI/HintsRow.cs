using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace MapMaker.Editor.UI
{
    /// <summary>
    /// Bottom panel of control hints: the main keys, with an arrow button that expands to the full list (remembered
    /// for the session) and as many lines as the screen width needs. Placement actions show the effective (rebound)
    /// controls of the borrowed player's <c>ObstaclePlacement</c> actions, editor shortcuts their fixed keys.
    /// Rebuilt on each show (rebinds), toggled with T (the map's ToggleInputHints action).
    /// While test driving it is a short centred strip with the test-drive keys only, clear of the game HUD.
    /// </summary>
    public sealed class HintsRow
    {
        /// <summary>The panel's height on screen, 0 while hidden; the palette sits above it.</summary>
        public static float CurrentHeight { get; private set; } = LineHeight + 2 * Pad;

        private const float LineHeight = 28, KeyHeight = 26, LabelSize = 17, Pad = 6, LineGap = 4;
        private const float HintGap = 18, KeyGap = 3, ButtonWidth = 40;
        private static bool _expanded;

        private readonly RectTransform _panel, _lines, _arrow;
        private readonly GameObject _button;
        private bool _hidden, _driving, _builtHolding;
        private EditorController _ctrl;
        private bool Holding => _ctrl && _ctrl.Placement != null && _ctrl.Placement.Holding;

        /// <summary>The panel itself, the one part of the canvas that stays up during a test drive.</summary>
        public GameObject Panel => _panel.gameObject;
        private EditorInput _input;
        private float _builtWidth;
        private Button _jumps, _dashes, _magma;

        public HintsRow(RectTransform root)
        {
            var bg = UiKit.Panel(root, "HintsRow", UiKit.PanelColor);
            bg.raycastTarget = false;
            _panel = bg.rectTransform;
            UiKit.Anchor(_panel, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0), new Vector2(0, 8), new Vector2(-16, CurrentHeight));
            _lines = UiKit.Rect(bg.transform, "Lines");
            UiKit.Stretch(_lines, Pad, ButtonWidth + 2 * Pad, Pad, Pad);
            var v = UiKit.Column(_lines.gameObject, LineGap, 0);
            v.childAlignment = TextAnchor.MiddleCenter;

            var b = UiKit.Button(bg.transform, "", ToggleExpanded, ButtonWidth);
            UiKit.Anchor((RectTransform)b.transform, new Vector2(1, 0), new Vector2(1, 0), new Vector2(1, 0), new Vector2(-Pad, Pad), new Vector2(ButtonWidth, LineHeight));
            _button = b.gameObject;
            _arrow = UiKit.Arrow(b.transform, 16, UiKit.ArrowUp, UiKit.Accent);
        }

        public void Toggle()
        {
            _hidden = !_hidden;
            _panel.gameObject.SetActive(!_hidden);
            CurrentHeight = _hidden ? 0 : _panel.sizeDelta.y;
            Plugin.Log.LogInfo($"[Editor] hints {(_hidden ? "hidden" : "shown")}");
        }

        public void OnShow(EditorController ctrl)
        {
            _ctrl = ctrl;
            _input = ctrl.Input;
            SetDriving(false);
        }

        public void OnTestDrive() => SetDriving(true);

        private void SetDriving(bool driving)
        {
            _driving = driving;
            _panel.anchorMin = new Vector2(driving ? 0.5f : 0, 0);
            _panel.anchorMax = new Vector2(driving ? 0.5f : 1, 0);
            _panel.sizeDelta = new Vector2(-16, _panel.sizeDelta.y); // Rebuild sets the width while driving
            _button.SetActive(!driving);
            UiKit.Stretch(_lines, Pad, driving ? Pad : ButtonWidth + 2 * Pad, Pad, Pad);
            _panel.gameObject.SetActive(!_hidden);
            Build();
        }

        /// <summary>Every test-drive frame: the toggle buttons follow their settings (key or click).</summary>
        public void DriveTick()
        {
            ShowToggle(_jumps, "I Infinite jumps", Plugin.TestDriveInfiniteJumps.Value);
            ShowToggle(_dashes, "O Infinite dashes", Plugin.TestDriveInfiniteDashes.Value);
            ShowToggle(_magma, "P Magma immunity", Plugin.TestDriveMagmaImmunity.Value);
        }

        private static void ShowToggle(Button b, string name, bool on)
        {
            if (!b) return;
            var locked = Patches.GhostRecords.Validating; // validating ignores all three
            b.interactable = !locked;
            on &= !locked;
            var t = b.GetComponentInChildren<TextMeshProUGUI>();
            t.text = $"{name}: {(on ? "on" : "off")}";
            UiKit.SetOn(b, on);
        }

        /// <summary>Lays the hints out again when the screen width changed (or was not known yet at show), or the hands filled or emptied.</summary>
        public void Tick()
        {
            if (!_hidden && (Mathf.Abs(_panel.rect.width - _builtWidth) > 1f || Holding != _builtHolding)) Build();
        }

        private void ToggleExpanded()
        {
            _expanded = !_expanded;
            Build();
        }

        private void Build()
        {
            _builtWidth = _panel.rect.width;
            _builtHolding = Holding;
            _arrow.localEulerAngles = new Vector3(0, 0, _expanded ? UiKit.ArrowDown : UiKit.ArrowUp);
            try { Rebuild(); }
            catch (Exception e) { UiKit.LogOnce("hints", $"[Editor] building the hints row failed (logged once): {e}"); }
        }

        private void Rebuild()
        {
            for (int i = _lines.childCount - 1; i >= 0; i--)
            {
                var old = _lines.GetChild(i).gameObject;
                old.SetActive(false); // Destroy is deferred: keep it out of this frame's layout
                UnityEngine.Object.Destroy(old);
            }

            // The driving strip is one line, as wide as its content.
            float available = _driving ? float.MaxValue : (_builtWidth > 100 ? _builtWidth : 1900) - ButtonWidth - 3 * Pad;
            Transform line = null;
            float used = 0;
            int count = 0;

            void Add(string label, IEnumerable<(InputControl control, string text)> keys)
            {
                if (line == null) { line = NewLine(); count++; used = 0; }
                var group = UiKit.Row(line, "Hint " + label, LineHeight, KeyGap);
                group.childForceExpandHeight = false;
                float width = 0;
                foreach (var (c, text) in keys)
                {
                    UiKit.KeyIcon(group.transform, c, text, KeyHeight, out float w);
                    width += w + KeyGap;
                }
                var t = UiKit.Text(group.transform, label, LabelSize, TextAlignmentOptions.MidlineLeft, UiKit.TextColor);
                t.overflowMode = TextOverflowModes.Overflow;
                float lw = UiKit.LabelWidth(t, label, 4);
                UiKit.Size(t.gameObject, lw, LineHeight);
                width += lw;
                if (used > 0 && used + HintGap + width > available)
                {
                    line = NewLine();
                    count++;
                    group.transform.SetParent(line, false);
                    used = width;
                }
                else used += (used > 0 ? HintGap : 0) + width;
            }

            void Placement(string label, string action, InputControl also = null)
            {
                var a = _input?.FindPlacementAction(action);
                var controls = a != null ? PreferredControls(a) : new List<InputControl>();
                if (also != null && !controls.Contains(also)) controls.Insert(0, also);
                if (controls.Count > 0) Add(label, controls.Select(c => (c, (string)null))); // else unbound for these devices
            }

            var kb = Keyboard.current;
            var mouse = Mouse.current;
            (InputControl, string) K(InputControl c, string text) => (c, text);
            void Fixed(string label, params (InputControl, string)[] keys) => Add(label, keys);
            string drive;
            try { drive = Plugin.EditorTestDriveKey.Value.ToString(); } catch { drive = "F5"; }
            string surfaces;
            try { surfaces = Plugin.PresetPanelKey.Value.ToString(); } catch { surfaces = "F6"; }

            if (_driving)
            {
                Fixed("Restart", K(kb?.rKey, "R"));
                Fixed("Back to editor", K(null, drive));
                Fixed("Surfaces", K(null, surfaces));
                Button ToggleButton(string label, Action toggle)
                {
                    var b = UiKit.Button(line, label, () =>
                    {
                        toggle();
                        // Deselected, or Space (jump) would click it again.
                        UnityEngine.EventSystems.EventSystem.current?.SetSelectedGameObject(null);
                    }, 10, LineHeight); // widened to fit the label
                    used += HintGap + b.GetComponent<LayoutElement>().preferredWidth;
                    return b;
                }
                _jumps = ToggleButton("I Infinite jumps: off", TestDrive.ToggleInfiniteJumps);
                _dashes = ToggleButton("O Infinite dashes: off", TestDrive.ToggleInfiniteDashes);
                _magma = ToggleButton("P Magma immunity: off", TestDrive.ToggleMagmaImmunity);
                DriveTick();
                _panel.sizeDelta = new Vector2(used + 2 * Pad, LineHeight + 2 * Pad);
                CurrentHeight = _hidden ? 0 : _panel.sizeDelta.y;
                return;
            }

            // Main keys.
            Placement("Move", "HorizontalAxis");
            Placement("Up / down", "VerticalAxis");
            Placement("Turn 90\u00B0", "QuarterTurnRotation");
            // Enter places what is in hand; LMB selects (dropping it).
            if (_builtHolding)
            {
                Placement("Place", "PlaceObstacle");
                Fixed("Select", K(mouse?.leftButton, "LMB"));
                Fixed("Drop", K(kb?.escapeKey, "Esc"));
            }
            else
            {
                Fixed("Select", K(mouse?.leftButton, "LMB"));
                Fixed("Multi", K(kb?.ctrlKey, "Ctrl"), K(mouse?.leftButton, "Click"));
                Fixed("Deselect", K(kb?.escapeKey, "Esc"));
            }
            Fixed("All", K(kb?.ctrlKey, "Ctrl"), K(kb?.aKey, "A"));
            Fixed("Snap", K(kb?.gKey, "G"));
            Fixed("Next joint", K(kb?.gKey, "G"), K(kb?.xKey, "X"));
            Fixed("No turn", K(kb?.gKey, "G"), K(kb?.vKey, "V"));
            Fixed("Grid", K(kb?.nKey, "N"));
            Fixed("Mirror", K(kb?.hKey, "H"), K(kb?.jKey, "J"), K(kb?.kKey, "K"));
            Fixed("Orbit", K(mouse?.middleButton, "MMB"));
            Fixed("Zoom", K(mouse?.scroll, "Wheel"));
            Fixed("Undo / redo", K(kb?.ctrlKey, "Ctrl"), K(kb?.zKey, "Z"), K(kb?.yKey, "Y"));
            Fixed("Delete", K(kb?.deleteKey, "Del"));
            Fixed("Test drive", K(null, drive));
            Fixed("Surfaces", K(null, surfaces));
            Fixed("Exit", K(null, "Exit button"));
            if (_expanded)
            {
                Fixed("Pitch 90\u00B0", K(kb?.shiftKey, "Shift"), K(kb?.rKey, "R"));
                Fixed("Tilt 90\u00B0", K(kb?.altKey, "Alt"), K(kb?.rKey, "R"));
                Fixed("Scale mode", K(kb?.bKey, "B"));
                Placement("Speed", "EnableSpeedUp");
                Placement("Surface snap", "EnableSnapToSurface");
                Placement("Rotate sphere", "EnableRotation");
                Placement("Grab sphere", "Grab");
                Fixed("Lock axis", K(kb?.digit1Key, "1"), K(kb?.digit2Key, "2"), K(kb?.digit3Key, "3"));
                Fixed("Reset angles", K(kb?.digit0Key, "0"));
                Placement("Yaw", "RotateWorldY");
                Placement("Pitch", "RotateLocalX");
                Placement("Replay from here", "ResetGhosts");
                Fixed("Clear replay", K(kb?.backspaceKey, "Bksp"));
                Fixed("Copy / paste / duplicate", K(kb?.ctrlKey, "Ctrl"), K(kb?.cKey, "C"), K(kb?.vKey, "V"), K(kb?.dKey, "D"));
                Fixed("Repeat step", K(kb?.ctrlKey, "Ctrl"), K(kb?.rKey, "R"));
                Fixed("Eyedropper", K(kb?.pKey, "P"));
                Fixed("Save", K(kb?.ctrlKey, "Ctrl"), K(kb?.sKey, "S"));
                Fixed("Grid size", K(kb?.leftBracketKey, "["), K(kb?.rightBracketKey, "]"));
                Fixed("Palette", K(kb?.tabKey, "Tab"));
                var hints = _input?.FindPlacementAction("ToggleInputHints");
                var hintControls = hints != null ? PreferredControls(hints) : new List<InputControl>();
                Add("Hide hints", hintControls.Count > 0 ? hintControls.Select(c => (c, (string)null)) : new[] { K(kb?.tKey, "T") });
            }

            float height = count * LineHeight + (count - 1) * LineGap + 2 * Pad;
            _panel.sizeDelta = new Vector2(_panel.sizeDelta.x, height);
            CurrentHeight = _hidden ? 0 : height;
        }

        private Transform NewLine()
        {
            var h = UiKit.Row(_lines, "Line", LineHeight, HintGap);
            h.childAlignment = TextAnchor.MiddleCenter;
            h.childForceExpandHeight = false;
            return h.transform;
        }

        // Keyboard and mouse controls when the action has any (the editor is a mouse-and-keyboard tool), else the
        // others (gamepad). Distinct, at most four.
        private static List<InputControl> PreferredControls(InputAction a)
        {
            var all = a.controls.Where(c => c != null).Distinct().ToList();
            var km = all.Where(c => c.device is Keyboard || c.device is Mouse).ToList();
            return (km.Count > 0 ? km : all).Take(4).ToList();
        }
    }
}
