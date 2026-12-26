using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace OneTap {
    /// Spotify never draws its page smaller than 800 x 600, so in a small tile the play bar is cut off.
    /// Its own zoom (Ctrl and minus) makes the whole player fit, down to 69 percent. Smaller than that only works from its start.
    static class Shrink {
        [DllImport("user32")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] static extern uint GetDpiForWindow(IntPtr h);
        [DllImport("user32")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32")] static extern void keybd_event(byte k, byte s, uint f, UIntPtr e);

        const double Step = 0.9129; // one press, measured: 1.2 to the power of a half
        const int Most = 4;         // Spotify stops here: 69 percent, measured
        static double next = 1;     // the scale Spotify is being started with
        static readonly string File_ = Path.Combine(Config.Dir, "spotify-zoom.txt");

        public static bool Can(string proc) => proc == "spotify";
        static double Scale(IntPtr h) { try { uint d = GetDpiForWindow(h); return d > 0 ? d / 96.0 : 1; } catch (EntryPointNotFoundException) { return 1; } }

        [StructLayout(LayoutKind.Sequential)] struct PT { public int x, y; }
        [DllImport("user32")] static extern IntPtr MonitorFromPoint(PT p, uint f);
        [DllImport("shcore")] static extern int GetDpiForMonitor(IntPtr m, int t, out uint x, out uint y);

        /// What to start Spotify with so it fits this tile exactly. Empty when its own zoom is enough, or it's already running.
        public static string Args(RECT tile) {
            next = 1; if (System.Diagnostics.Process.GetProcessesByName("Spotify").Length > 0) return "";
            double s = 1; try { if (GetDpiForMonitor(MonitorFromPoint(new PT { x = tile.L + 5, y = tile.T + 5 }, 2), 0, out uint d, out _) == 0) s = d / 96.0; } catch (DllNotFoundException) { }
            double k = Math.Min(tile.W / (800 * s), tile.H / (600 * s)); if (k >= Math.Pow(Step, Most)) return "";
            next = Math.Max(.4, Math.Floor(k * 100) / 100);
            return "--force-device-scale-factor=" + (next * s).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        }
        public static void Started(IntPtr h) { if (next < 1) Write(h, 0, next); }

        static void Read(IntPtr h, out int zoom, out double start) {
            zoom = 0; start = 1;
            try { var p = File.ReadAllText(File_).Split(' '); if (p.Length == 3 && p[0] == h.ToInt64().ToString()) { int.TryParse(p[1], out zoom); double.TryParse(p[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out start); } else if (p.Length == 3 && p[1] != "0") zoom = 99; } catch (IOException) { } // 99: another window was zoomed, so set this one afresh
            if (start < .3 || start > 1) start = 1;
        }
        static void Write(IntPtr h, int zoom, double start) { try { File.WriteAllText(File_, FormattableString.Invariant($"{h.ToInt64()} {zoom} {start}")); } catch (IOException) { } }

        /// The smallest this window can be with everything still in sight.
        public static void Least(IntPtr h, out int w, out int t) { Read(h, out _, out double f); double k = Scale(h) * f * Math.Pow(Step, Most); w = (int)Math.Ceiling(800 * k); t = (int)Math.Ceiling(600 * k); }

        public static void Fit(IntPtr h) {
            var v = Native.Visible(h); Read(h, out _, out double f); double s = Scale(h), k = Math.Min(1, Math.Min(v.W / (800 * s), v.H / (600 * s))) / f;
            Set(h, Math.Abs(k - 1) < .01 ? 0 : Math.Max(-3, Math.Min(Most, (int)Math.Ceiling(Math.Log(k) / Math.Log(Step) - 0.02))));
        }
        public static void Reset(IntPtr h) { Read(h, out _, out double f); Set(h, f < 1 ? -3 : 0); }

        static void Set(IntPtr h, int n) {
            Read(h, out int had, out double start); if (n == had) return; // already right: don't touch it
            for (int i = 0; i < 60 && (Held(0x11) || Held(0x12) || Held(0x10) || Held(0x5B) || Held(0x5C)); i++) Thread.Sleep(30); // your own keys first
            var before = GetForegroundWindow();
            for (int i = 0; i < 20 && GetForegroundWindow() != h; i++) { Native.SetForegroundWindow(h); Thread.Sleep(40); }
            Thread.Sleep(120); bool ok = Press(h, 0x30);
            for (int i = 0; i < Math.Abs(n) && ok; i++) ok = Press(h, n > 0 ? (byte)0xBD : (byte)0xBB);
            if (before != IntPtr.Zero && before != h) Native.SetForegroundWindow(before);
            Config.Note($"spotify zoom {n}, started at {start}: {(ok ? "done" : "could not reach it")}");
            if (ok) Write(h, n, start);
        }
        static bool Held(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;
        static bool Press(IntPtr h, byte key) {
            if (GetForegroundWindow() != h) return false; // never type into some other program
            keybd_event(0x11, 0, 0, UIntPtr.Zero); keybd_event(key, 0, 0, UIntPtr.Zero); Thread.Sleep(15); keybd_event(key, 0, 2, UIntPtr.Zero); keybd_event(0x11, 0, 2, UIntPtr.Zero); Thread.Sleep(45); return true;
        }
    }
}
