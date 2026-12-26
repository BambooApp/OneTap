using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace OneTap {
    /// Spotify never draws its page smaller than 800 x 600, so in a small tile the play bar is cut off.
    /// Its own zoom (Ctrl and minus) makes the whole player fit instead.
    static class Shrink {
        [DllImport("user32")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] static extern uint GetDpiForWindow(IntPtr h);
        [DllImport("user32")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32")] static extern void keybd_event(byte k, byte s, uint f, UIntPtr e);

        const double Step = 0.9129; // one press, measured: 1.2 to the power of a half
        const int Most = 8;         // about 48 percent; smaller can't be read
        static readonly string File_ = Path.Combine(Config.Dir, "spotify-zoom.txt");

        public static bool Can(string proc) => proc == "spotify";
        static double Scale(IntPtr h) { try { uint d = GetDpiForWindow(h); return d > 0 ? d / 96.0 : 1; } catch (EntryPointNotFoundException) { return 1; } }

        /// The smallest this window can be with everything still in sight.
        public static void Least(IntPtr h, out int w, out int t) { double k = Scale(h) * Math.Pow(Step, Most); w = (int)Math.Ceiling(800 * k); t = (int)Math.Ceiling(600 * k); }

        public static void Fit(IntPtr h) {
            var v = Native.Visible(h); double s = Scale(h), k = Math.Min(1, Math.Min(v.W / (800 * s), v.H / (600 * s)));
            Set(h, k >= 1 ? 0 : Math.Min(Most, (int)Math.Ceiling(Math.Log(k) / Math.Log(Step) - 0.02)));
        }
        public static void Reset(IntPtr h) => Set(h, 0);

        static void Set(IntPtr h, int n) {
            long was = 0; int had = 0;
            try { var p = File.ReadAllText(File_).Split(' '); long.TryParse(p[0], out was); int.TryParse(p[1], out had); } catch (IOException) { } catch (IndexOutOfRangeException) { }
            if (n == had && (n == 0 || was == h.ToInt64())) return; // already right: don't touch it
            for (int i = 0; i < 60 && (Held(0x11) || Held(0x12) || Held(0x10) || Held(0x5B) || Held(0x5C)); i++) Thread.Sleep(30); // your own keys first
            var before = GetForegroundWindow();
            for (int i = 0; i < 20 && GetForegroundWindow() != h; i++) { Native.SetForegroundWindow(h); Thread.Sleep(40); }
            Thread.Sleep(120); bool ok = Press(h, 0x30);
            for (int i = 0; i < n && ok; i++) ok = Press(h, 0xBD);
            if (before != IntPtr.Zero && before != h) Native.SetForegroundWindow(before);
            Config.Note($"spotify zoom {n}: {(ok ? "done" : "could not reach it")}");
            if (ok) try { File.WriteAllText(File_, h.ToInt64() + " " + n); } catch (IOException) { }
        }
        static bool Held(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;
        static bool Press(IntPtr h, byte key) {
            if (GetForegroundWindow() != h) return false; // never type into some other program
            keybd_event(0x11, 0, 0, UIntPtr.Zero); keybd_event(key, 0, 0, UIntPtr.Zero); Thread.Sleep(15); keybd_event(key, 0, 2, UIntPtr.Zero); keybd_event(0x11, 0, 2, UIntPtr.Zero); Thread.Sleep(45); return true;
        }
    }
}
