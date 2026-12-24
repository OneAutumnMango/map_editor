using System;
using BepInEx.Unity.Mono.Configuration;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace MapEditor.Input
{
    /// <summary>
    /// Keyboard reads through the new Input System. The game's <c>UnityEngine.InputLegacyModule.dll</c> is code-stripped
    /// (no <c>Input.GetKey(KeyCode)</c>), so BepInEx's <c>KeyboardShortcut.IsDown()</c> throws MissingMethodException.
    /// Config entries keep the familiar <see cref="KeyboardShortcut"/> type; its KeyCodes are mapped to Input System keys.
    /// </summary>
    public static class Keys
    {
        /// <summary>True on the frame the shortcut's main key went down while all its modifiers are held.</summary>
        public static bool WasPressed(KeyboardShortcut shortcut)
        {
            var kb = Keyboard.current;
            if (kb == null || shortcut.MainKey == KeyCode.None) return false;
            var main = Control(kb, shortcut.MainKey);
            if (main == null || !main.wasPressedThisFrame) return false;
            foreach (var mod in shortcut.Modifiers)
                if (!IsHeld(kb, mod)) return false;
            return true;
        }

        /// <summary>True while <paramref name="key"/> is held. Unmapped keys read as not held.</summary>
        public static bool IsHeld(Keyboard kb, KeyCode key)
        {
            var c = Control(kb, key);
            return c != null && c.isPressed;
        }

        private static KeyControl Control(Keyboard kb, KeyCode code)
        {
            var key = ToKey(code);
            return key == Key.None ? null : kb[key];
        }

        /// <summary>Maps a legacy <see cref="KeyCode"/> to an Input System <see cref="Key"/>; <see cref="Key.None"/> if unknown.</summary>
        public static Key ToKey(KeyCode code)
        {
            if (code >= KeyCode.Alpha0 && code <= KeyCode.Alpha9)
                return code == KeyCode.Alpha0 ? Key.Digit0 : Key.Digit1 + (code - KeyCode.Alpha1);
            if (code >= KeyCode.Keypad0 && code <= KeyCode.Keypad9)
                return Key.Numpad0 + (code - KeyCode.Keypad0);
            switch (code)
            {
                case KeyCode.Return: return Key.Enter;
                case KeyCode.KeypadEnter: return Key.NumpadEnter;
                case KeyCode.KeypadPeriod: return Key.NumpadPeriod;
                case KeyCode.KeypadDivide: return Key.NumpadDivide;
                case KeyCode.KeypadMultiply: return Key.NumpadMultiply;
                case KeyCode.KeypadMinus: return Key.NumpadMinus;
                case KeyCode.KeypadPlus: return Key.NumpadPlus;
                case KeyCode.KeypadEquals: return Key.NumpadEquals;
                case KeyCode.LeftControl: return Key.LeftCtrl;
                case KeyCode.RightControl: return Key.RightCtrl;
                case KeyCode.LeftCommand: return Key.LeftMeta;
                case KeyCode.RightCommand: return Key.RightMeta;
                case KeyCode.LeftWindows: return Key.LeftMeta;
                case KeyCode.RightWindows: return Key.RightMeta;
                case KeyCode.BackQuote: return Key.Backquote;
                case KeyCode.Menu: return Key.ContextMenu;
                case KeyCode.Print: return Key.PrintScreen;
                case KeyCode.Numlock: return Key.NumLock;
            }
            // Most names match: A-Z, F1-F24, Space, Tab, Escape, arrows, Home/End, PageUp/Down, Insert, Delete,
            // Backspace, LeftShift, LeftAlt, Minus, Equals, Comma, Period, Slash, Semicolon, Quote, ...
            return Enum.TryParse(code.ToString(), out Key k) ? k : Key.None;
        }
    }
}
