using System;
using System.Runtime.InteropServices;
using System.Text;

namespace AILauncher.Services
{
    internal static class DialogCorners
    {
        private const int WindowCornerPreference = 33;
        private const int Round = 2;
        private const int CbtHook = 5;
        private const int CbtActivate = 5;

        internal static void Apply(IntPtr window)
        {
            int preference = Round;
            // Older Windows versions ignore this preference and keep their standard frame.
            DwmSetWindowAttribute(window, WindowCornerPreference, ref preference, sizeof(int));
        }

        internal static T ShowSystemDialog<T>(Func<T> show)
        {
            HookCallback callback = RoundActivatedDialog;
            IntPtr hook = SetWindowsHookEx(CbtHook, callback, IntPtr.Zero, GetCurrentThreadId());
            try
            {
                return show();
            }
            finally
            {
                if (hook != IntPtr.Zero)
                    UnhookWindowsHookEx(hook);
                GC.KeepAlive(callback);
            }
        }

        private static IntPtr RoundActivatedDialog(int code, IntPtr window, IntPtr data)
        {
            if (code == CbtActivate)
            {
                var className = new StringBuilder(32);
                GetClassName(window, className, className.Capacity);
                if (className.ToString() == "#32770")
                    Apply(window);
            }
            return CallNextHookEx(IntPtr.Zero, code, window, data);
        }

        private delegate IntPtr HookCallback(int code, IntPtr wParam, IntPtr lParam);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SetWindowsHookEx(int id, HookCallback callback, IntPtr module, uint threadId);

        [DllImport("user32.dll")]
        private static extern bool UnhookWindowsHookEx(IntPtr hook);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder className, int capacity);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    }
}
