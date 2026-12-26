using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OneTap {
    /// The apps' own logos, asked of Windows: the same pictures you see on the desktop and in Start.
    static class Icons {
        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IShellItem {
            void BindToHandler(IntPtr bc, [In] ref Guid how, [In] ref Guid what, [MarshalAs(UnmanagedType.IUnknown)] out object o); void GetParent(out IShellItem p); void GetDisplayName(uint form, out IntPtr name); }
        [ComImport, Guid("70629033-e363-4a28-a567-0db78006e6d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IEnumShellItems { [PreserveSig] int Next(uint n, out IShellItem i, out uint got); }
        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE s, int flags, out IntPtr bmp); }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct BITMAPINFO { public int Size, W, H; public short Planes, Bits; public int Comp, Image, Px, Py, Used, Imp; public int C0; }
        [StructLayout(LayoutKind.Sequential)] struct BITMAP { public int Type, W, H, Stride; public short Planes, Bpp; public IntPtr Data; }
        [DllImport("shell32", CharSet = CharSet.Unicode, PreserveSig = true)] static extern int SHCreateItemFromParsingName(string path, IntPtr bc, [In] ref Guid what, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        [DllImport("gdi32")] static extern bool DeleteObject(IntPtr h);
        [DllImport("gdi32")] static extern int GetObjectW(IntPtr h, int n, out BITMAP b);
        [DllImport("gdi32")] static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint first, uint lines, byte[] bits, ref BITMAPINFO i, uint use);
        [DllImport("user32")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32")] static extern int ReleaseDC(IntPtr h, IntPtr dc);

        static readonly Dictionary<string, ImageSource> kept = new Dictionary<string, ImageSource>(); static Dictionary<string, string> start;
        public static ImageSource Of(string key) { lock (kept) return kept.TryGetValue(key, out var i) ? i : null; }

        /// Looks them up away from the window, so nothing waits. Then says so.
        public static Task Load(params Slot[] more) {
            var done = new TaskCompletionSource<bool>();
            var t = new Thread(() => {
                try {
                    Keep("claudeapp", () => Claude()); Keep("browser", () => Path(Engine.DefaultBrowser()));
                    Keep("chrome", () => Path(Engine.AppPath("chrome.exe")) ?? Start("Google Chrome"));
                    Keep("notepad", () => Path(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "notepad.exe")) ?? Start("Notepad"));
                    Keep("spotify", () => Path(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Spotify\Spotify.exe")) ?? Start("Spotify", "Spotify Music"));
                    foreach (var s in more) if (s.Kind == "app") Keep(s.Arg, () => Path(s.Arg));
                    lock (kept) if (more.Length > 1) Config.Note("logos found: " + string.Join(", ", new[] { "claudeapp", "browser", "chrome", "notepad", "spotify" }.Where(kept.ContainsKey)));
                } catch (Exception e) { Config.Log(e); }
                done.TrySetResult(true);
            }) { IsBackground = true }; t.SetApartmentState(ApartmentState.STA); t.Start(); return done.Task;
        }
        static void Keep(string key, Func<ImageSource> get) { lock (kept) if (kept.ContainsKey(key)) return; ImageSource i = null; try { i = get(); } catch (Exception e) when (e is COMException || e is IOException || e is ArgumentException || e is UnauthorizedAccessException || e is InvalidCastException) { } if (i != null) lock (kept) kept[key] = i; }

        static ImageSource Claude() => Path(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"AnthropicClaude\claude.exe")) ?? Start("Claude");
        static ImageSource Path(string p) => p != null && File.Exists(p) ? Image(p) : null;

        /// An app from the Start list, by its name there. Store apps have no program file to ask.
        static ImageSource Start(params string[] names) {
            if (start == null) {
                start = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); var ii = typeof(IShellItem).GUID; if (SHCreateItemFromParsingName("shell:AppsFolder", IntPtr.Zero, ref ii, out object f) != 0) return null;
                var how = new Guid("94f60519-2850-4924-aa5a-d15e84868039"); var what = typeof(IEnumShellItems).GUID; ((IShellItem)f).BindToHandler(IntPtr.Zero, ref how, ref what, out object en);
                while (((IEnumShellItems)en).Next(1, out var i, out uint got) == 0 && got == 1) { string n = Name(i, 0), id = Name(i, 0x80018001); if (n != null && id != null && !start.ContainsKey(n)) start[n] = id; }
            }
            foreach (var n in names) if (start.TryGetValue(n, out string id)) { var i = Image("shell:AppsFolder\\" + id); if (i != null) return i; }
            return null;
        }
        static string Name(IShellItem i, uint form) { try { i.GetDisplayName(form, out var p); string s = Marshal.PtrToStringUni(p); Marshal.FreeCoTaskMem(p); return s; } catch (Exception e) when (e is COMException || e is ArgumentException) { return null; } }

        static ImageSource Image(string path) {
            var want = typeof(IShellItemImageFactory).GUID; if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref want, out object o) != 0) return null;
            if (((IShellItemImageFactory)o).GetImage(new SIZE { X = 256, Y = 256 }, 0x5, out var bmp) != 0) return null; // the picture itself, never a preview
            var dc = GetDC(IntPtr.Zero);
            try {
                GetObjectW(bmp, Marshal.SizeOf<BITMAP>(), out var b); int w = b.W, h = Math.Abs(b.H); if (w < 1 || h < 1 || b.Bpp != 32) return null;
                var px = new byte[w * h * 4]; var bi = new BITMAPINFO { Size = 40, W = w, H = -h, Planes = 1, Bits = 32 }; if (GetDIBits(dc, bmp, 0, (uint)h, px, ref bi, 0) == 0) return null;
                // Some come with a wide empty edge. Cut it, so they all look one size.
                int l = w, t = h, r = -1, d = -1; for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) if (px[(y * w + x) * 4 + 3] > 12) { if (x < l) l = x; if (x > r) r = x; if (y < t) t = y; if (y > d) d = y; }
                if (r < 0) return null; int s = Math.Max(r - l, d - t) + 1; int cx = (l + r + 1 - s) / 2, cy = (t + d + 1 - s) / 2; cx = Math.Max(0, Math.Min(cx, w - s)); cy = Math.Max(0, Math.Min(cy, h - s));
                var all = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, px, w * 4); var cut = new CroppedBitmap(all, new Int32Rect(cx, cy, Math.Min(s, w), Math.Min(s, h))); var flat = new WriteableBitmap(cut); flat.Freeze(); return flat;
            } finally { ReleaseDC(IntPtr.Zero, dc); DeleteObject(bmp); }
        }
    }
}
