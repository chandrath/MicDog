using System;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace MicDog.Core.Hotkey
{
    public class GlobalHotkeyManager : IDisposable
    {
        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private const int WM_HOTKEY = 0x0312;
        private const int HOTKEY_ID = 9001;

        private const uint MOD_ALT = 0x0001;
        private const uint MOD_CONTROL = 0x0002;
        private const uint MOD_SHIFT = 0x0004;
        private const uint MOD_WIN = 0x0008;

        private HwndSource? _hwndSource;
        private bool _isRegistered;

        public event Action? HotkeyPressed;

        public void Initialize(IntPtr windowHandle)
        {
            _hwndSource = HwndSource.FromHwnd(windowHandle);
            _hwndSource?.AddHook(HwndHook);
        }

        public bool Register(string hotkeyString)
        {
            Unregister();
            if (_hwndSource == null) return false;

            ParseHotkey(hotkeyString, out uint modifiers, out uint key);
            if (key == 0) return false;

            _isRegistered = RegisterHotKey(_hwndSource.Handle, HOTKEY_ID, modifiers, key);
            return _isRegistered;
        }

        public void Unregister()
        {
            if (_isRegistered && _hwndSource != null)
            {
                UnregisterHotKey(_hwndSource.Handle, HOTKEY_ID);
                _isRegistered = false;
            }
        }

        private IntPtr HwndHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_HOTKEY && wParam.ToInt32() == HOTKEY_ID)
            {
                HotkeyPressed?.Invoke();
                handled = true;
            }
            return IntPtr.Zero;
        }

        private static void ParseHotkey(string hotkey, out uint modifiers, out uint virtualKey)
        {
            modifiers = 0;
            virtualKey = 0;

            if (string.IsNullOrWhiteSpace(hotkey)) return;

            string[] parts = hotkey.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            foreach (var part in parts)
            {
                if (part.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || part.Equals("Control", StringComparison.OrdinalIgnoreCase))
                    modifiers |= MOD_CONTROL;
                else if (part.Equals("Alt", StringComparison.OrdinalIgnoreCase))
                    modifiers |= MOD_ALT;
                else if (part.Equals("Shift", StringComparison.OrdinalIgnoreCase))
                    modifiers |= MOD_SHIFT;
                else if (part.Equals("Win", StringComparison.OrdinalIgnoreCase))
                    modifiers |= MOD_WIN;
                else
                {
                    if (Enum.TryParse<Key>(part, true, out var key))
                    {
                        virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
                    }
                }
            }
        }

        public void Dispose()
        {
            Unregister();
            _hwndSource?.RemoveHook(HwndHook);
            _hwndSource = null;
        }
    }
}
