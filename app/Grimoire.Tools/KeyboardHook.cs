using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Grimoire.Tools
{
    public class KeyboardHook : IDisposable
    {
        public delegate int CallbackDelegate(int code, int wParam, int lParam);
        // Retain the public legacy delegate type; the native ABI uses pointer-sized values.
        private delegate IntPtr NativeCallbackDelegate(int code, IntPtr wParam, IntPtr lParam);

        private const int WH_KEYBOARD_LL = 13;

        private const int WM_KEYDOWN = 256;

        private const int WM_SYSKEYDOWN = 260;

        private readonly NativeCallbackDelegate hookCallback;

        public readonly List<Keys> TargetedKeys;

        private IntPtr _hookId;

        private volatile bool suppressHotkeyEvents;

        public static KeyboardHook Instance
        {
            get;
        } = new KeyboardHook();

        public event Action<Keys> KeyDown;

        public event Action<HotkeyGesture> GestureDown;

        public bool SuppressHotkeyEvents
        {
            get { return suppressHotkeyEvents; }
            set { suppressHotkeyEvents = value; }
        }

        [DllImport("user32", CallingConvention = CallingConvention.StdCall)]
        private static extern IntPtr SetWindowsHookEx(int idHook, NativeCallbackDelegate lpfn, IntPtr hInstance, uint threadId);

        [DllImport("user32", CallingConvention = CallingConvention.StdCall)]
        private static extern bool UnhookWindowsHookEx(IntPtr idHook);

        [DllImport("user32", CallingConvention = CallingConvention.StdCall)]
        private static extern IntPtr CallNextHookEx(IntPtr idHook, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int virtualKey);

        private KeyboardHook()
        {
            hookCallback = HookProc;
            _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, hookCallback, IntPtr.Zero, 0);
            TargetedKeys = new List<Keys>();
        }

        private IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code < 0)
            {
                return CallNextHookEx(_hookId, code, wParam, lParam);
            }
            if (wParam == new IntPtr(WM_KEYDOWN) || wParam == new IntPtr(WM_SYSKEYDOWN))
            {
                Keys keys = (Keys)Marshal.ReadInt32(lParam);
                if (!suppressHotkeyEvents && TargetedKeys.Contains(keys))
                {
                    GestureDown?.Invoke(new HotkeyGesture(keys, GetCurrentModifiers()));
                    this.KeyDown?.Invoke(keys);
                }
            }
            return CallNextHookEx(_hookId, code, wParam, lParam);
        }

        private static Keys GetCurrentModifiers()
        {
            Keys modifiers = Keys.None;
            if (IsKeyDown(Keys.ControlKey) || IsKeyDown(Keys.LControlKey) || IsKeyDown(Keys.RControlKey))
                modifiers |= Keys.Control;
            if (IsKeyDown(Keys.ShiftKey) || IsKeyDown(Keys.LShiftKey) || IsKeyDown(Keys.RShiftKey))
                modifiers |= Keys.Shift;
            if (IsKeyDown(Keys.Menu) || IsKeyDown(Keys.LMenu) || IsKeyDown(Keys.RMenu))
                modifiers |= Keys.Alt;
            return modifiers;
        }

        private static bool IsKeyDown(Keys key)
        {
            return (GetAsyncKeyState((int)key) & 0x8000) != 0;
        }

        public void Dispose()
        {
            if (_hookId == IntPtr.Zero) return;
            UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }
    }
}
