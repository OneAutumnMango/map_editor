using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace MapEditor.Editor.UI
{
    /// <summary>
    /// Bottom row of control hints. Placement actions show the effective (rebound) controls of the borrowed
    /// player's <c>ObstaclePlacement</c> actions, editor shortcuts their fixed keys; all as the game's key sprites
    /// (<c>InputDeviceManager.GetIcon</c>) or text chips. Rebuilt on each show (rebinds), toggled with T
    /// (the map's ToggleInputHints action).
    /// </summary>
    public sealed class HintsRow
    {
        public const float Height = 78;
        private const float IconHeight = 24;

        private readonly RectTransform _panel, _row1, _row2;
        private bool _hidden;

        // Label, ObstaclePlacement action.
        private static readonly (string label, string action)[] PlacementHints =
        {
            ("Move", "HorizontalAxis"), ("Up / down", "VerticalAxis"), ("Speed", "EnableSpeedUp"),
            ("Surface snap", "EnableSnapToSurface"), ("Anchor snap", "EnableAnchorSnap"), ("Turn 90\u00B0", "QuarterTurnRotation"),
            ("Rotate sphere", "EnableRotation"), ("Grab sphere", "Grab"), ("Yaw", "RotateWorldY"), ("Pitch", "RotateLocalX"),
            ("Place (hold)", "PlaceObstacle"), ("Replay from here", "ResetGhosts"),
        };

        public HintsRow(RectTransform root)
        {
            var bg = UiKit.Panel(root, "HintsRow", UiKit.PanelColor);
            bg.raycastTarget = false;
            _panel = bg.rectTransform;
            UiKit.Anchor(_panel, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0), new Vector2(0, 8), new Vector2(-16, Height));
            UiKit.Column(bg.gameObject, 4, 6).childAlignment = TextAnchor.MiddleCenter;
            _row1 = Row(bg.transform, "Placement");
            _row2 = Row(bg.transform, "Editor");
        }

        private static RectTransform Row(Transform parent, string name)
        {
            var h = UiKit.Row(parent, name, 30, 18);
            h.childAlignment = TextAnchor.MiddleCenter;
            h.childForceExpandHeight = false;
            return (RectTransform)h.transform;
        }

        public void Toggle()
        {
            _hidden = !_hidden;
            _panel.gameObject.SetActive(!_hidden);
            Plugin.Log.LogInfo($"[Editor] hints {(_hidden ? "hidden" : "shown")}");
        }

        public void OnShow(EditorController ctrl)
        {
            _panel.gameObject.SetActive(!_hidden);
            try { Rebuild(ctrl.Input); }
            catch (Exception e) { UiKit.LogOnce("hints", $"[Editor] building the hints row failed (logged once): {e}"); }
        }

        private void Rebuild(EditorInput input)
        {
            Clear(_row1);
            Clear(_row2);
            foreach (var (label, action) in PlacementHints)
            {
                var a = input.FindPlacementAction(action);
                var controls = a != null ? PreferredControls(a) : new List<InputControl>();
                if (controls.Count == 0) continue; // unbound for these devices
                Hint(_row1, label, controls.Select(c => (c, (string)null)));
            }

            var kb = Keyboard.current;
            var mouse = Mouse.current;
            (InputControl, string) K(InputControl c, string text) => (c, text);
            Hint(_row2, "Select", new[] { K(mouse?.leftButton, "LMB") });
            Hint(_row2, "Orbit", new[] { K(mouse?.middleButton, "MMB") });
            Hint(_row2, "Zoom", new[] { K(mouse?.scroll, "Wheel") });
            Hint(_row2, "Undo / redo", new[] { K(kb?.ctrlKey, "Ctrl"), K(kb?.zKey, "Z"), K(kb?.yKey, "Y") });
            Hint(_row2, "Copy / paste / duplicate", new[] { K(kb?.ctrlKey, "Ctrl"), K(kb?.cKey, "C"), K(kb?.vKey, "V"), K(kb?.dKey, "D") });
            Hint(_row2, "Delete", new[] { K(kb?.deleteKey, "Del") });
            Hint(_row2, "Save", new[] { K(kb?.ctrlKey, "Ctrl"), K(kb?.sKey, "S") });
            Hint(_row2, "Grid", new[] { K(kb?.gKey, "G") });
            Hint(_row2, "Grid size", new[] { K(kb?.leftBracketKey, "["), K(kb?.rightBracketKey, "]") });
            Hint(_row2, "Palette", new[] { K(kb?.tabKey, "Tab") });
            var hints = input.FindPlacementAction("ToggleInputHints");
            var hintControls = hints != null ? PreferredControls(hints) : new List<InputControl>();
            Hint(_row2, "Hints", hintControls.Count > 0 ? hintControls.Select(c => (c, (string)null)) : new[] { K(kb?.tKey, "T") });
            string exit;
            try { exit = Plugin.EditorToggleKey.Value.ToString(); } catch { exit = "F7"; }
            string drive;
            try { drive = Plugin.EditorTestDriveKey.Value.ToString(); } catch { drive = "F5"; }
            Hint(_row2, "Test from cursor", new[] { K(null, drive) });
            Hint(_row2, "Clear replay", new[] { K(kb?.backspaceKey, "Backspace") });
            Hint(_row2, "Exit", new[] { K(null, exit) });
        }

        // Keyboard and mouse controls when the action has any (the editor is a mouse-and-keyboard tool), else the
        // others (gamepad). Distinct, at most four.
        private static List<InputControl> PreferredControls(InputAction a)
        {
            var all = a.controls.Where(c => c != null).Distinct().ToList();
            var km = all.Where(c => c.device is Keyboard || c.device is Mouse).ToList();
            return (km.Count > 0 ? km : all).Take(4).ToList();
        }

        private static void Hint(RectTransform row, string label, IEnumerable<(InputControl control, string text)> keys)
        {
            var group = UiKit.Row(row, "Hint " + label, 30, 3);
            group.childForceExpandHeight = false;
            group.childAlignment = TextAnchor.MiddleCenter;
            foreach (var (c, text) in keys)
                UiKit.KeyIcon(group.transform, c, text, IconHeight);
            var t = UiKit.Text(group.transform, label, 15, TextAlignmentOptions.MidlineLeft, UiKit.TextColor);
            UiKit.Size(t.gameObject, t.GetPreferredValues(label).x + 4, 30);
        }

        private static void Clear(RectTransform row)
        {
            for (int i = row.childCount - 1; i >= 0; i--) UnityEngine.Object.Destroy(row.GetChild(i).gameObject);
        }
    }
}
