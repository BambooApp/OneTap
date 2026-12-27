using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace OneTap {
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT {
        public int L, T, R, B;
        public RECT(int l, int t, int r, int b) { L = l; T = t; R = r; B = b; }
        public int W => R - L; public int H => B - T;
        public bool Near(RECT o, int d = 2) => Math.Abs(L - o.L) <= d && Math.Abs(T - o.T) <= d && Math.Abs(R - o.R) <= d && Math.Abs(B - o.B) <= d;
    }

    public class Screen2 { public string Name; public bool Primary; public RECT Full, Work; }

    static class Native {
        delegate bool EnumWin(IntPtr h, IntPtr p);
        delegate bool EnumMon(IntPtr m, IntPtr dc, ref RECT r, IntPtr p);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct MONITORINFOEX { public int cb; public RECT mon, work; public uint flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dev; }

        [DllImport("user32")] static extern bool EnumWindows(EnumWin f, IntPtr p);
        [DllImport("user32")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, EnumMon f, IntPtr p);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfoW(IntPtr m, ref MONITORINFOEX i);
        [DllImport("user32")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32")] public static extern bool IsZoomed(IntPtr h);
        [DllImport("user32")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32")] static extern int GetWindowLongW(IntPtr h, int i);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint f);
        [DllImport("user32")] public static extern bool ShowWindowAsync(IntPtr h, int c);
        [DllImport("user32")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
        [DllImport("user32")] public static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int n);
        [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int r, int n);
        [DllImport("dwmapi")] public static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int n);
        [DllImport("kernel32")] static extern IntPtr OpenProcess(uint a, bool i, uint pid);
        [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr p, uint f, StringBuilder s, ref int n);

        [DllImport("shlwapi", CharSet = CharSet.Unicode)] static extern int AssocQueryStringW(uint f, int what, string ext, string verb, StringBuilder s, ref int n);
        /// Name of the program that opens this kind of file, or null when Windows won't say (Store apps).
        public static string OpenerOf(string file) {
            var s = new StringBuilder(1024); int n = 1024;
            if (AssocQueryStringW(0, 2, Path.GetExtension(file), null, s, ref n) != 0 || s.Length == 0) return null;
            string p = Path.GetFileNameWithoutExtension(s.ToString()).ToLowerInvariant();
            return p == "openwith" || p == "rundll32" ? null : p;
        }

        [DllImport("user32")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32")] public static extern bool AllowSetForegroundWindow(int pid);
        public static string Title(IntPtr h) { var s = new StringBuilder(512); GetWindowTextW(h, s, 512); return s.ToString(); }

        /// Lower-case exe name without extension that owns a window.
        public static string ProcOf(IntPtr h) => Path.GetFileNameWithoutExtension(PathOf(h)).ToLowerInvariant();
        public static string PathOf(IntPtr h) {
            GetWindowThreadProcessId(h, out uint pid);
            var p = OpenProcess(0x1000, false, pid);
            if (p == IntPtr.Zero) return "";
            try {
                var s = new StringBuilder(1024); int n = 1024;
                return QueryFullProcessImageNameW(p, 0, s, ref n) ? s.ToString() : "";
            } finally { CloseHandle(p); }
        }

        /// Something drawn over the screen, not a window you work in: clicks fall through it, or it floats on top with no title bar and no edges to drag.
        public static bool Overlay(IntPtr h) { int ex = GetWindowLongW(h, -20), st = GetWindowLongW(h, -16); return (ex & 0x20) != 0 || (ex & 0x08000000) != 0 || (ex & 8) != 0 && (st & 0x40000) == 0 && (st & 0xC00000) != 0xC00000; }
        public static bool OnTop(IntPtr h) => (GetWindowLongW(h, -20) & 8) != 0;
        public static bool Resizable(IntPtr h) => (GetWindowLongW(h, -16) & 0x40000) != 0;

        /// Real app windows, front-most first. Skips hidden, tool, owned and other-desktop windows.
        public static List<IntPtr> AppWindows(bool mine = false) {
            var list = new List<IntPtr>();
            uint me = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
            EnumWindows((h, _) => {
                if (!IsWindowVisible(h) || GetWindow(h, 4) != IntPtr.Zero) return true;
                if ((GetWindowLongW(h, -20) & 0x80) != 0 || Overlay(h)) return true;
                GetWindowThreadProcessId(h, out uint pid); if (pid == me && !mine) return true;
                if (DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0) return true;
                if (!IsIconic(h)) { GetWindowRect(h, out var r); if (r.W < 120 || r.H < 80) return true; }
                if (Title(h).Length == 0) return true;
                list.Add(h); return true;
            }, IntPtr.Zero);
            return list;
        }

        /// The edges you can see. Windows draws an invisible border around most windows.
        public static RECT Visible(IntPtr h) {
            GetWindowRect(h, out var w);
            return DwmGetWindowAttribute(h, 9, out RECT r, 16) == 0 && r.W > 0 ? r : w;
        }

        public static List<Screen2> Screens() {
            var list = new List<Screen2>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr m, IntPtr dc, ref RECT r, IntPtr p) => {
                var i = new MONITORINFOEX { cb = Marshal.SizeOf(typeof(MONITORINFOEX)) };
                if (GetMonitorInfoW(m, ref i)) list.Add(new Screen2 { Name = i.dev, Primary = (i.flags & 1) != 0, Full = i.mon, Work = i.work });
                return true;
            }, IntPtr.Zero);
            list.Sort((a, b) => a.Primary != b.Primary ? (a.Primary ? -1 : 1) : a.Full.L.CompareTo(b.Full.L));
            return list;
        }
    }
}
