using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace AILauncher.Services
{
    internal sealed class NativeWindow : IManagedWindow
    {
        private const uint QueryLimited = 0x1000, Owner = 4;
        private const int ExtendedStyle = -20, Style = -16, ToolOrNoActivate = 0x80 | 0x08000000;
        private const int SizingFrame = 0x40000, ShowRestore = 9;
        private const uint NoZOrderNoActivateAsync = 0x0004 | 0x0010 | 0x4000;
        private const int ExtendedFrame = 9, Cloaked = 14;
        private static readonly int Self = SelfId();
        private static int SelfId() { using (var p = Process.GetCurrentProcess()) return p.Id; }

        public IntPtr Handle { get; private set; }
        private uint _pid;
        private long _created;
        private Placement _original;
        private WindowTarget _target;
        private bool _moved;

        public bool IsMinimized { get { return IsIconic(Handle); } }
        public bool IsVisible { get { return IsWindowVisible(Handle) && !IsCloaked(Handle); } }
        public bool CanArrange
        {
            get
            {
                return IsVisible && IsWindowEnabled(Handle) && !IsMinimized &&
                    (GetWindowLong(Handle, Style) & SizingFrame) != 0 && !IsHungAppWindow(Handle);
            }
        }
        public string Title
        {
            get
            {
                var title = new StringBuilder(256);
                GetWindowText(Handle, title, title.Capacity);
                return title.ToString();
            }
        }

        public static IList<IManagedWindow> Find(WindowTarget target)
        {
            var windows = new List<IManagedWindow>();
            if (!target.Trackable) return windows;
            EnumWindows(delegate(IntPtr hwnd, IntPtr arg)
            {
                if (!IsWindowVisible(hwnd) || IsCloaked(hwnd) || GetWindow(hwnd, Owner) != IntPtr.Zero ||
                    (GetWindowLong(hwnd, ExtendedStyle) & ToolOrNoActivate) != 0 || GetWindowTextLength(hwnd) == 0)
                    return true;
                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                if (pid == 0 || pid == Self) return true;
                long created;
                if (!Identify(hwnd, pid, target, out created)) return true;
                var placement = new Placement { Length = Marshal.SizeOf(typeof(Placement)) };
                if (!GetWindowPlacement(hwnd, ref placement)) return true;
                windows.Add(new NativeWindow
                {
                    Handle = hwnd, _pid = pid, _created = created, _original = placement, _target = target
                });
                return true;
            }, IntPtr.Zero);
            return windows;
        }

        private static bool IsCloaked(IntPtr hwnd)
        {
            int value;
            return DwmGetWindowAttribute(hwnd, Cloaked, out value, sizeof(int)) == 0 && value != 0;
        }

        private static bool Identify(IntPtr hwnd, uint pid, WindowTarget target, out long created)
        {
            created = 0;
            IntPtr process = OpenProcess(QueryLimited, false, pid);
            if (process == IntPtr.Zero) return false;
            try
            {
                long exit, kernel, user;
                if (!GetProcessTimes(process, out created, out exit, out kernel, out user)) return false;
                int len = 1024;
                var path = new StringBuilder(len);
                string image = QueryFullProcessImageName(process, 0, path, ref len) ? path.ToString() : null;
                if (target.Matches(image, target.AppId == null ? null : ReadAppId(process))) return true;
                if (target.AppId == null || !string.Equals(image,
                    Path.Combine(Environment.SystemDirectory, "ApplicationFrameHost.exe"), StringComparison.OrdinalIgnoreCase))
                    return false;

                // Some Store apps expose their visible frame in a different host process.
                bool childMatches = false;
                EnumChildWindows(hwnd, delegate(IntPtr child, IntPtr unused)
                {
                    uint childPid;
                    GetWindowThreadProcessId(child, out childPid);
                    if (childPid == 0 || childPid == pid) return true;
                    var childProcess = OpenProcess(QueryLimited, false, childPid);
                    if (childProcess == IntPtr.Zero) return true;
                    try { childMatches = target.Matches(null, ReadAppId(childProcess)); }
                    finally { CloseHandle(childProcess); }
                    return !childMatches;
                }, IntPtr.Zero);
                return childMatches;
            }
            finally { CloseHandle(process); }
        }

        private static string ReadAppId(IntPtr process)
        {
            int length = 512;
            var buffer = new StringBuilder(length);
            return GetApplicationUserModelId(process, ref length, buffer) == 0 ? buffer.ToString() : null;
        }

        public bool StillMatches()
        {
            uint pid;
            GetWindowThreadProcessId(Handle, out pid);
            if (pid == 0 || pid != _pid || GetWindow(Handle, Owner) != IntPtr.Zero) return false;
            long created;
            return Identify(Handle, pid, _target, out created) && created == _created;
        }

        public bool SameWindow(IManagedWindow candidate)
        {
            var other = candidate as NativeWindow;
            return other != null && other.Handle == Handle && other._pid == _pid && other._created == _created;
        }

        public async Task<bool> FocusAsync()
        {
            if (!StillMatches() || IsHungAppWindow(Handle)) return false;
            IntPtr focus = Handle;
            if (!IsWindowEnabled(focus))
            {
                focus = GetLastActivePopup(Handle);
                uint pid;
                GetWindowThreadProcessId(focus, out pid);
                if (pid != _pid || !IsWindowEnabled(focus) || !IsWindowVisible(focus)) return false;
            }
            if (IsIconic(focus)) ShowWindowAsync(focus, ShowRestore);
            else if (!IsWindowVisible(focus)) return false;
            for (int i = 0; i < 5; i++)
            {
                uint pid;
                GetWindowThreadProcessId(focus, out pid);
                if (pid != _pid || !StillMatches()) return false;
                if (!IsIconic(focus) && SetForegroundWindow(focus)) return true;
                await Task.Delay(45);
            }
            return false;
        }

        public Rectangle Frame
        {
            get
            {
                Rect32 rect;
                if (DwmGetWindowAttribute(Handle, ExtendedFrame, out rect, Marshal.SizeOf(typeof(Rect32))) != 0 &&
                    !GetWindowRect(Handle, out rect)) return Rectangle.Empty;
                return rect.Rect;
            }
        }

        public async Task<bool> PlaceAsync(Rectangle cell, Func<bool> valid)
        {
            if (!valid() || !CanArrange || !StillMatches() || cell.Width < 100 || cell.Height < 70) return false;
            if (IsZoomed(Handle))
            {
                _moved = true;
                if (!ShowWindowAsync(Handle, ShowRestore)) return false;
                for (int i = 0; i < 10 && IsZoomed(Handle); i++) await Task.Delay(35);
                if (!valid() || IsZoomed(Handle) || !CanArrange || !StillMatches()) return false;
            }
            Rect32 raw;
            if (!GetWindowRect(Handle, out raw)) return false;
            Rectangle frame = Frame;
            if (frame.IsEmpty) return false;
            // Keep DWM's invisible resize borders out of the visible gap.
            int dx = Math.Max(0, Math.Min(32, frame.Left - raw.Left));
            int dy = Math.Max(0, Math.Min(32, frame.Top - raw.Top));
            int right = Math.Max(0, Math.Min(32, raw.Right - frame.Right));
            int bottom = Math.Max(0, Math.Min(32, raw.Bottom - frame.Bottom));
            if (!valid() || !StillMatches() || !SetWindowPos(Handle, IntPtr.Zero, cell.X - dx, cell.Y - dy,
                cell.Width + dx + right, cell.Height + dy + bottom, NoZOrderNoActivateAsync)) return false;
            _moved = true;
            // A program may enforce a minimum size. Verify the real frame instead of trusting SetWindowPos.
            for (int attempt = 0; attempt < 6; attempt++)
            {
                await Task.Delay(55);
                if (!valid() || !StillMatches()) return false;
                var actual = Frame;
                if (Math.Abs(actual.X - cell.X) <= 12 && Math.Abs(actual.Y - cell.Y) <= 12 &&
                    Math.Abs(actual.Width - cell.Width) <= 16 && Math.Abs(actual.Height - cell.Height) <= 16) return true;
            }
            return false;
        }

        public bool Restore()
        {
            if (!_moved) return true;
            if (!StillMatches() || !IsVisible || !IsWindowEnabled(Handle) || IsHungAppWindow(Handle)) return false;
            var original = _original;
            original.Flags |= 0x4; // WPF_ASYNCWINDOWPLACEMENT; Windows adjusts disconnected displays.
            if (!SetWindowPlacement(Handle, ref original)) return false;
            _moved = false;
            return true;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Point32 { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)]
        private struct Rect32
        {
            public int Left, Top, Right, Bottom;
            public Rectangle Rect { get { return Rectangle.FromLTRB(Left, Top, Right, Bottom); } }
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct Placement
        {
            public int Length, Flags, ShowCmd;
            public Point32 Min, Max;
            public Rect32 Normal;
        }

        private delegate bool EnumCallback(IntPtr hwnd, IntPtr arg);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumCallback callback, IntPtr parameter);
        [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr root, EnumCallback callback, IntPtr parameter);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsHungAppWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern IntPtr GetLastActivePopup(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd, int command);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint command);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr hwnd);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder value, int count);
        [DllImport("user32.dll")] private static extern bool GetWindowPlacement(IntPtr hwnd, ref Placement placement);
        [DllImport("user32.dll")] private static extern bool SetWindowPlacement(IntPtr hwnd, ref Placement placement);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect32 rect);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll")] private static extern bool GetProcessTimes(IntPtr process, out long created, out long exit, out long kernel, out long user);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr handle, int flags, StringBuilder path, ref int length);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)] private static extern int GetApplicationUserModelId(IntPtr handle, ref int length, StringBuilder id);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out Rect32 rect, int size);
    }
}
