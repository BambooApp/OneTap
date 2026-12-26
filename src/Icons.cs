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

        public static string Key(Slot s) => s.Kind == "claude" ? "claudeapp" : s.Kind == "start" ? "start:" + s.Arg.Split('|')[0] : s.Kind == "web" ? "web:" + Slot.Host(s.Arg) : s.Kind == "app" || s.Kind == "file" ? s.Arg : s.Kind;
        static ImageSource For(Slot s) {
            if (s.Kind == "start") { string id = s.Arg.Split('|')[0]; return Try(() => Store(id)) ?? Image("shell:AppsFolder\\" + id); }
            if (s.Kind == "web") return Try(() => Site(Slot.Host(s.Arg)));
            return s.Kind == "app" || s.Kind == "file" ? Path(s.Arg) : null;
        }
        /// A website's own little logo, from the site itself.
        static ImageSource Site(string host) {
            try {
                var q = (System.Net.HttpWebRequest)System.Net.WebRequest.Create("https://" + host + "/favicon.ico"); q.Timeout = q.ReadWriteTimeout = 5000; q.UserAgent = "Mozilla/5.0"; var m = new MemoryStream();
                using (var r = q.GetResponse()) using (var b = r.GetResponseStream()) { var buf = new byte[16384]; int n; while ((n = b.Read(buf, 0, buf.Length)) > 0 && m.Length < 2000000) m.Write(buf, 0, n); }
                m.Position = 0; var f = BitmapDecoder.Create(m, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.OrderByDescending(x => x.PixelWidth).First(); f.Freeze(); return f;
            } catch (System.Net.WebException) { } catch (NotSupportedException) { } catch (InvalidOperationException) { } return null;
        }

        // ---- everything in the Start list ----
        public class Found { public string Name; public Slot Slot; }
        [ComImport, Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IShellItem2 { void a(); void b(); void c(); void d(); void e(); void f(); void g(); void h(); void i(); void j(); void k(); void l(); void m(); [PreserveSig] int GetString([In] ref PKEY k, out IntPtr s); }
        [StructLayout(LayoutKind.Sequential)] struct PKEY { public Guid F; public int Id; }
        static readonly System.Text.RegularExpressions.Regex Junk = new System.Text.RegularExpressions.Regex(@"uninstall|\u0443\u0434\u0430\u043b\u0438\u0442\u044c|\u0434\u0435\u0438\u043d\u0441\u0442\u0430\u043b|\u0441\u043f\u0440\u0430\u0432\u043a\u0430|readme|release notes|\bhelp\b|\bmanual\b|documentation|website|web site", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// First the names, then each logo as it comes.
        public static void Every(Action<List<Found>> names, Action<string> got) {
            var t = new Thread(() => {
                try {
                    var l = new List<Found> { new Found { Name = "Claude in browser", Slot = new Slot { Kind = "claude" } } };
                    Walk((n, id, i) => {
                        if (Junk.IsMatch(n) || id.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return; string to = ""; var k = new PKEY { F = new Guid("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25"), Id = 2 };
                        if (((IShellItem2)i).GetString(ref k, out var p) == 0) { to = Marshal.PtrToStringUni(p) ?? ""; Marshal.FreeCoTaskMem(p); }
                        if (to.StartsWith("http", StringComparison.OrdinalIgnoreCase) || to != "" && !to.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !to.Contains("://") && !to.EndsWith(".msc", StringComparison.OrdinalIgnoreCase) && File.Exists(to)) return; // guides and web links are not apps
                        string proc = to.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? System.IO.Path.GetFileNameWithoutExtension(to).ToLowerInvariant() : Try2(() => Program(id)) is string e ? System.IO.Path.GetFileNameWithoutExtension(e).ToLowerInvariant() : ""; if (proc == "update") proc = n.ToLowerInvariant().Replace(" ", "");
                        string own = n == "Claude" ? "claudeapp" : proc == "chrome" && n == "Google Chrome" ? "chrome" : proc == "spotify" ? "spotify" : proc == "notepad" ? "notepad" : null;
                        l.Add(new Found { Name = n, Slot = own != null ? new Slot { Kind = own } : new Slot { Kind = "start", Arg = id + "|" + proc + "|" + n.Replace("|", " ") } });
                    });
                    l = l.GroupBy(f => f.Name).Select(g => g.First()).OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList(); names(l);
                    foreach (var f in l) { string key = Key(f.Slot); if (Of(key) != null) continue; Keep(key, () => For(f.Slot)); if (Of(key) != null) got(key); }
                } catch (Exception e) { Config.Log(e); }
            }) { IsBackground = true }; t.SetApartmentState(ApartmentState.STA); t.Start();
        }
        static string Try2(Func<string> f) { try { return f(); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is COMException || e is ArgumentException || e is System.Xml.XmlException) { return null; } }
        static void Walk(Action<string, string, IShellItem> each) {
            var ii = typeof(IShellItem).GUID; if (SHCreateItemFromParsingName("shell:AppsFolder", IntPtr.Zero, ref ii, out object f) != 0) return;
            var how = new Guid("94f60519-2850-4924-aa5a-d15e84868039"); var what = typeof(IEnumShellItems).GUID; ((IShellItem)f).BindToHandler(IntPtr.Zero, ref how, ref what, out object en);
            while (((IEnumShellItems)en).Next(1, out var i, out uint got) == 0 && got == 1) { string n = Name(i, 0), id = Name(i, 0x80018001); if (n != null && id != null) each(n, id, i); }
        }

        /// A black logo would vanish on the dark window.
        static readonly Dictionary<ImageSource, bool> dark = new Dictionary<ImageSource, bool>();
        public static bool Dark(ImageSource i) {
            if (i == null) return false; if (dark.TryGetValue(i, out bool d)) return d; if (!(i is BitmapSource b)) return false; var f = new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0); int w = f.PixelWidth, h = f.PixelHeight; var px = new byte[w * h * 4]; f.CopyPixels(px, w * 4, 0);
            long n = 0, sum = 0; for (int k = 0; k < px.Length; k += 4) if (px[k + 3] > 100) { n++; sum += (px[k] + px[k + 1] * 6 + px[k + 2] * 3) / 10; } return dark[i] = n > 0 && n < (long)w * h * 95 / 100 && sum / n < 62;
        }

        /// Looks them up away from the window, so nothing waits. Then says so.
        public static Task Load(params Slot[] more) {
            var done = new TaskCompletionSource<bool>();
            var t = new Thread(() => {
                try {
                    Keep("claudeapp", () => Claude()); Keep("browser", () => Path(Engine.DefaultBrowser()));
                    Keep("chrome", () => Path(Engine.AppPath("chrome.exe")) ?? Start("Google Chrome"));
                    Keep("notepad", () => Path(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "notepad.exe")) ?? Start("Notepad"));
                    Keep("spotify", () => Path(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Spotify\Spotify.exe")) ?? Start("Spotify", "Spotify Music"));
                    foreach (var s in more) { var q = s; Keep(Key(q), () => For(q)); }
                    lock (kept) if (more.Length > 1) Config.Note("logos found: " + string.Join(", ", new[] { "claudeapp", "browser", "chrome", "notepad", "spotify" }.Where(kept.ContainsKey)));
                } catch (Exception e) { Config.Log(e); }
                done.TrySetResult(true);
            }) { IsBackground = true }; t.SetApartmentState(ApartmentState.STA); t.Start(); return done.Task;
        }
        static void Keep(string key, Func<ImageSource> get) { lock (kept) if (kept.ContainsKey(key)) return; ImageSource i = null; try { i = get(); } catch (Exception e) when (e is COMException || e is IOException || e is ArgumentException || e is UnauthorizedAccessException || e is InvalidCastException) { } if (i != null) lock (kept) kept[key] = i; }

        static ImageSource Claude() => Path(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"AnthropicClaude\claude.exe")) ?? Start("Claude");
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern int GetPackagesByPackageFamily(string family, ref uint count, IntPtr[] names, ref uint len, IntPtr buf);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern int GetPackagePathByFullName(string full, ref uint len, System.Text.StringBuilder path);

        /// A store app's own program carries its logo clean. Windows 10 would hand it over on a coloured square.
        static ImageSource Store(string id) => Path(Program(id));
        static string Program(string id) {
            int cut = id.IndexOf('!'); if (cut < 0) return null; uint n = 0, len = 0; GetPackagesByPackageFamily(id.Substring(0, cut), ref n, null, ref len, IntPtr.Zero); if (n == 0) return null;
            var buf = Marshal.AllocHGlobal((int)len * 2); try {
                var names = new IntPtr[n]; if (GetPackagesByPackageFamily(id.Substring(0, cut), ref n, names, ref len, buf) != 0) return null;
                uint pl = 1024; var dir = new System.Text.StringBuilder(1024); if (GetPackagePathByFullName(Marshal.PtrToStringUni(names[0]), ref pl, dir) != 0) return null;
                var x = new System.Xml.XmlDocument(); x.Load(System.IO.Path.Combine(dir.ToString(), "AppxManifest.xml"));
                foreach (System.Xml.XmlElement a in x.GetElementsByTagName("Application")) if (a.GetAttribute("Id") == id.Substring(cut + 1)) return System.IO.Path.Combine(dir.ToString(), a.GetAttribute("Executable"));
            } catch (System.Xml.XmlException) { } finally { Marshal.FreeHGlobal(buf); }
            return null;
        }
        static ImageSource Try(Func<ImageSource> f) { try { return f(); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is COMException || e is ArgumentException) { return null; } }
        static ImageSource Path(string p) => p != null && File.Exists(p) ? Image(p) : null;

        /// An app from the Start list, by its name there. Store apps have no program file to ask.
        static ImageSource Start(params string[] names) {
            if (start == null) {
                start = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); Walk((n, id, _) => { if (!start.ContainsKey(n)) start[n] = id; });
            }
            foreach (var n in names) if (start.TryGetValue(n, out string id)) { var i = Try(() => Store(id)); if (i != null) Config.Note(n + ": its own logo"); else i = Image("shell:AppsFolder\\" + id); if (i != null) return i; }
            return null;
        }
        static string Name(IShellItem i, uint form) { try { i.GetDisplayName(form, out var p); string s = Marshal.PtrToStringUni(p); Marshal.FreeCoTaskMem(p); return s; } catch (Exception e) when (e is COMException || e is ArgumentException) { return null; } }

        static ImageSource Image(string path) => Image(path, 256);
        static ImageSource Image(string path, int size) {
            var want = typeof(IShellItemImageFactory).GUID; if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref want, out object o) != 0) return null;
            if (((IShellItemImageFactory)o).GetImage(new SIZE { X = size, Y = size }, 0x5, out var bmp) != 0) return null; // the picture itself, never a preview
            var dc = GetDC(IntPtr.Zero);
            try {
                GetObjectW(bmp, Marshal.SizeOf<BITMAP>(), out var b); int w = b.W, h = Math.Abs(b.H); if (w < 1 || h < 1 || b.Bpp != 32) return null;
                var px = new byte[w * h * 4]; var bi = new BITMAPINFO { Size = 40, W = w, H = -h, Planes = 1, Bits = 32 }; if (GetDIBits(dc, bmp, 0, (uint)h, px, ref bi, 0) == 0) return null;
                // Still on a flat square? Take the square away, from the edges in.
                int P(int x, int y) => BitConverter.ToInt32(px, (y * w + x) * 4); int c0 = P(0, 0); bool Like(int i) => Math.Abs(px[i] - (c0 & 255)) + Math.Abs(px[i + 1] - (c0 >> 8 & 255)) + Math.Abs(px[i + 2] - (c0 >> 16 & 255)) < 60;
                if ((c0 >> 24 & 255) == 255 && c0 == P(w - 1, 0) && c0 == P(0, h - 1) && c0 == P(w - 1, h - 1) && c0 == P(w / 2, 0) && c0 == P(0, h / 2)) {
                    var q = new Stack<int>(); q.Push(0); while (q.Count > 0) { int k = q.Pop(), i = k * 4; if (px[i + 3] == 0 || !Like(i)) continue; px[i] = px[i + 1] = px[i + 2] = px[i + 3] = 0; int x = k % w, y = k / w; if (x > 0) q.Push(k - 1); if (x < w - 1) q.Push(k + 1); if (y > 0) q.Push(k - w); if (y < h - 1) q.Push(k + w); }
                }
                // Some come with a wide empty edge. Cut it, so they all look one size.
                int l = w, t = h, r = -1, d = -1; for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) if (px[(y * w + x) * 4 + 3] > 12) { if (x < l) l = x; if (x > r) r = x; if (y < t) t = y; if (y > d) d = y; }
                // An old app with only a small picture gets it in the middle of a big empty frame. Ask for the small one then.
                if (size == 256 && w == 256) { int ink = 0; for (int y = 6; y < h - 6; y++) for (int x = 6; x < w - 6; x++) if (px[(y * w + x) * 4 + 3] > 12) ink++; if (ink < 60 * 60) return Image(path, 48); }
                if (r < 0) return null; int s = Math.Max(r - l, d - t) + 1; int cx = (l + r + 1 - s) / 2, cy = (t + d + 1 - s) / 2; cx = Math.Max(0, Math.Min(cx, w - s)); cy = Math.Max(0, Math.Min(cy, h - s));
                var all = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, px, w * 4); var cut = new CroppedBitmap(all, new Int32Rect(cx, cy, Math.Min(s, w), Math.Min(s, h))); var flat = new WriteableBitmap(cut); flat.Freeze(); return flat;
            } finally { ReleaseDC(IntPtr.Zero, dc); DeleteObject(bmp); }
        }
    }
}
