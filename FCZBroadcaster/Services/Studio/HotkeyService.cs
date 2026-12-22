using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Input;
using FCZBroadcaster.Services.Diagnostics;

namespace FCZBroadcaster.Services.Studio
{
    public enum HotkeyAction { ToggleMic, ToggleRecording, ToggleChatPanel, GoLive }

    /// <summary>A key combination such as "Ctrl+Alt+M" (parse/format helpers).</summary>
    public readonly record struct KeyGesture2(ModifierKeys Modifiers, Key Key)
    {
        public bool IsEmpty => Key == Key.None;

        public override string ToString()
        {
            if (IsEmpty) return string.Empty;
            var parts = new List<string>();
            if (Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
            if (Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
            if (Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
            if (Modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
            parts.Add(KeyName(Key));
            return string.Join("+", parts);
        }

        private static string KeyName(Key k) => k switch
        {
            >= Key.D0 and <= Key.D9 => ((int)(k - Key.D0)).ToString(),
            Key.OemPlus => "Plus",
            Key.OemMinus => "Minus",
            _ => k.ToString()
        };

        public static KeyGesture2 Parse(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return default;
            var mods = ModifierKeys.None;
            Key key = Key.None;
            foreach (var raw in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                switch (raw.ToLowerInvariant())
                {
                    case "ctrl": case "control": mods |= ModifierKeys.Control; break;
                    case "alt": mods |= ModifierKeys.Alt; break;
                    case "shift": mods |= ModifierKeys.Shift; break;
                    case "win": case "windows": mods |= ModifierKeys.Windows; break;
                    case "plus": key = Key.OemPlus; break;
                    case "minus": key = Key.OemMinus; break;
                    default:
                        if (raw.Length == 1 && char.IsDigit(raw[0])) key = Key.D0 + (raw[0] - '0');
                        else if (Enum.TryParse<Key>(raw, true, out var k)) key = k;
                        break;
                }
            }
            return new KeyGesture2(mods, key);
        }
    }

    public interface IHotkeyService : IDisposable
    {
        event EventHandler<HotkeyAction>? HotkeyPressed;
        /// <summary>true = push-to-talk key went down, false = released.</summary>
        event EventHandler<bool>? PushToTalkChanged;
        void Attach(IntPtr hwnd);
        /// <summary>Registers the given gestures. Returns a message per action that could not be registered.</summary>
        IReadOnlyDictionary<HotkeyAction, string> Apply(bool enabled, IDictionary<HotkeyAction, string> gestures, string pushToTalk);
        bool HandleMessage(int msg, IntPtr wParam);
    }

    /// <summary>
    /// System-wide hotkeys (RegisterHotKey) so the mic can be toggled while typing in the chatroom
    /// or another app. Push-to-talk uses a low-level keyboard hook (only installed when a PTT key is set),
    /// because RegisterHotKey reports presses but not releases.
    /// </summary>
    public sealed class HotkeyService : IHotkeyService
    {
        private const int WM_HOTKEY = 0x0312;
        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105;
        private const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_WIN = 0x8, MOD_NOREPEAT = 0x4000;

        private IntPtr _hwnd;
        private readonly Dictionary<int, HotkeyAction> _registered = new();
        private IntPtr _hook = IntPtr.Zero;
        private LowLevelKeyboardProc? _hookProc; // keep delegate alive
        private int _pttVk;
        private bool _pttDown;

        public event EventHandler<HotkeyAction>? HotkeyPressed;
        public event EventHandler<bool>? PushToTalkChanged;

        public void Attach(IntPtr hwnd) => _hwnd = hwnd;

        public IReadOnlyDictionary<HotkeyAction, string> Apply(bool enabled, IDictionary<HotkeyAction, string> gestures, string pushToTalk)
        {
            var errors = new Dictionary<HotkeyAction, string>();
            UnregisterAll();
            RemoveHook();
            if (!enabled || _hwnd == IntPtr.Zero) return errors;

            int id = 0x4F00;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (action, text) in gestures)
            {
                var g = KeyGesture2.Parse(text);
                if (g.IsEmpty) continue;
                if (g.Modifiers == ModifierKeys.None)
                {
                    errors[action] = "Needs Ctrl, Alt, Shift or Win";
                    continue;
                }
                if (!seen.Add(g.ToString()))
                {
                    errors[action] = "Already used by another action";
                    continue;
                }

                uint mods = MOD_NOREPEAT;
                if (g.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= MOD_ALT;
                if (g.Modifiers.HasFlag(ModifierKeys.Control)) mods |= MOD_CONTROL;
                if (g.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= MOD_SHIFT;
                if (g.Modifiers.HasFlag(ModifierKeys.Windows)) mods |= MOD_WIN;
                uint vk = (uint)KeyInterop.VirtualKeyFromKey(g.Key);

                if (RegisterHotKey(_hwnd, id, mods, vk))
                {
                    _registered[id] = action;
                    AppLog.Info("Hotkeys", $"{action} → {g}");
                }
                else
                {
                    errors[action] = "In use by another application";
                    AppLog.Warn("Hotkeys", $"Could not register {g} for {action} (in use by another application)");
                }
                id++;
            }

            var ptt = KeyGesture2.Parse(pushToTalk);
            if (!ptt.IsEmpty)
            {
                _pttVk = KeyInterop.VirtualKeyFromKey(ptt.Key);
                InstallHook();
                AppLog.Info("Hotkeys", $"Push-to-talk → hold {ptt.Key}");
            }
            return errors;
        }

        public bool HandleMessage(int msg, IntPtr wParam)
        {
            if (msg != WM_HOTKEY) return false;
            if (_registered.TryGetValue(wParam.ToInt32(), out var action))
            {
                try { HotkeyPressed?.Invoke(this, action); } catch (Exception ex) { AppLog.Error("Hotkeys", "Hotkey action failed", ex); }
                return true;
            }
            return false;
        }

        private void InstallHook()
        {
            if (_hook != IntPtr.Zero) return;
            _hookProc = HookCallback;
            using var proc = Process.GetCurrentProcess();
            using var module = proc.MainModule;
            _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _hookProc, GetModuleHandle(module?.ModuleName), 0);
            if (_hook == IntPtr.Zero)
                AppLog.Warn("Hotkeys", "Push-to-talk keyboard hook could not be installed");
        }

        private void RemoveHook()
        {
            if (_hook != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_hook);
                _hook = IntPtr.Zero;
            }
            if (_pttDown)
            {
                _pttDown = false;
                try { PushToTalkChanged?.Invoke(this, false); } catch { }
            }
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            // Keep this tiny: Windows drops hooks that take too long.
            if (nCode >= 0)
            {
                int vk = Marshal.ReadInt32(lParam);
                if (vk == _pttVk)
                {
                    int m = wParam.ToInt32();
                    if ((m == WM_KEYDOWN || m == WM_SYSKEYDOWN) && !_pttDown)
                    {
                        _pttDown = true;
                        try { PushToTalkChanged?.Invoke(this, true); } catch { }
                    }
                    else if ((m == WM_KEYUP || m == WM_SYSKEYUP) && _pttDown)
                    {
                        _pttDown = false;
                        try { PushToTalkChanged?.Invoke(this, false); } catch { }
                    }
                }
            }
            return CallNextHookEx(_hook, nCode, wParam, lParam);
        }

        private void UnregisterAll()
        {
            foreach (var id in _registered.Keys.ToList())
                UnregisterHotKey(_hwnd, id);
            _registered.Clear();
        }

        public void Dispose()
        {
            UnregisterAll();
            RemoveHook();
        }

        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? lpModuleName);
    }
}
