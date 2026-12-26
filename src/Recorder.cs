using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace OneTap {
    /// Films part of the screen into an MP4, with the video maker built into Windows.
    class Recorder {
        static Recorder on; public static bool Active => on != null;
        readonly RECT area; readonly Screen2 screen; readonly Action<string, Bitmap, Screen2> done; readonly Action<Exception> failed;
        readonly Window bar; readonly WF.Form[] edge = new WF.Form[4]; readonly DispatcherTimer tick; readonly Stopwatch clock = Stopwatch.StartNew();
        volatile bool stop; readonly Thread work; Exception error; Bitmap first; readonly string file;
        public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Screen recordings");

        [DllImport("user32")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint a);
        [DllImport("user32")] static extern int GetWindowLongW(IntPtr h, int i);
        [DllImport("user32")] static extern int SetWindowLongW(IntPtr h, int i, int v);

        public static void Start(RECT area, Screen2 s, Action<string, Bitmap, Screen2> done, Action<Exception> failed) { if (on == null) on = new Recorder(area, s, done, failed); }
        public static void Stop() => on?.End();

        class Edge : WF.Form {
            public Edge(Rectangle r) { FormBorderStyle = WF.FormBorderStyle.None; ShowInTaskbar = false; StartPosition = WF.FormStartPosition.Manual; BackColor = Color.FromArgb(255, 69, 58); AutoScaleMode = WF.AutoScaleMode.None; Bounds = r; TopMost = true; }
            protected override bool ShowWithoutActivation => true;
            protected override WF.CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x080800A8; return p; } } // never in the way of the mouse
        }

        Recorder(RECT a, Screen2 s, Action<string, Bitmap, Screen2> d, Action<Exception> f) {
            a.R -= a.W & 1; a.B -= a.H & 1; area = a; screen = s; done = d; failed = f;
            Directory.CreateDirectory(Folder); file = Path.Combine(Folder, "Recording " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss") + ".mp4");
            const int t = 4; var o = s.Full;
            int l = Math.Max(o.L, a.L - t), u = Math.Max(o.T, a.T - t), r = Math.Min(o.R, a.R + t), b = Math.Min(o.B, a.B + t);
            var rs = new[] { new Rectangle(l, u, r - l, t), new Rectangle(l, b - t, r - l, t), new Rectangle(l, u, t, b - u), new Rectangle(r - t, u, t, b - u) };
            for (int i = 0; i < 4; i++) { edge[i] = new Edge(rs[i]); SetWindowDisplayAffinity(edge[i].Handle, 0x11); edge[i].Show(); Native.SetWindowPos(edge[i].Handle, new IntPtr(-1), rs[i].X, rs[i].Y, rs[i].Width, rs[i].Height, 0x10); }

            using (var x = Assembly.GetExecutingAssembly().GetManifestResourceStream("rec.xaml")) bar = (Window)XamlReader.Load(x);
            Look.Apply(bar);
            var h = new WindowInteropHelper(bar).EnsureHandle(); SetWindowLongW(h, -20, GetWindowLongW(h, -20) | 0x08000000);
            bool hidden = SetWindowDisplayAffinity(h, 0x11);
            ((System.Windows.Controls.Button)bar.FindName("Stop")).Click += (_, __) => End();
            Native.SetWindowPos(h, IntPtr.Zero, s.Work.L + 10, s.Work.T + 10, 0, 0, 0x15); bar.Show(); Native.GetWindowRect(h, out var w);
            int x0 = Math.Max(s.Work.L, Math.Min(s.Work.R - w.W, a.L + (a.W - w.W) / 2)), y0 = a.B + 4 + w.H <= s.Work.B ? a.B + 4 : a.T - 4 - w.H >= s.Work.T ? a.T - 4 - w.H : s.Work.B - w.H;
            Native.SetWindowPos(h, new IntPtr(-1), x0, y0, 0, 0, 0x11);
            var time = (System.Windows.Controls.TextBlock)bar.FindName("Time");
            tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            tick.Tick += (_, __) => {
                time.Text = clock.Elapsed.ToString(clock.Elapsed.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss");
                if (!hidden && y0 < a.B && y0 + w.H > a.T && clock.Elapsed.TotalSeconds > 2) bar.Opacity = 0; // older Windows would film the bar too. Page Up still stops it.
                if (error != null && !stop) End();
            };
            tick.Start();
            work = new Thread(Film) { IsBackground = true, Name = "Film", Priority = ThreadPriority.AboveNormal }; work.SetApartmentState(ApartmentState.MTA); work.Start();
        }

        async void End() {
            if (stop) return; stop = true; tick.Stop();
            ((System.Windows.Controls.TextBlock)bar.FindName("Time")).Text = "Saving\u2026";
            await Task.Run(() => work.Join());
            foreach (var e in edge) e.Close(); bar.Close(); on = null;
            if (error != null) { try { File.Delete(file); } catch (IOException) { } failed(error); } else done(file, first, screen);
        }
        /// When Sunday is being closed: finish the file first.
        public static void Finish() { var r = on; if (r == null) return; r.stop = true; r.work.Join(8000); }

        // ---- the filming itself ----
        [StructLayout(LayoutKind.Sequential)] struct BMI { public int size, w, h; public short planes, bits; public int comp, img, xp, yp, used, imp, pad; }
        [StructLayout(LayoutKind.Sequential)] struct CURSOR { public int size, flags; public IntPtr h; public int x, y; }
        [StructLayout(LayoutKind.Sequential)] struct ICON { public bool isIcon; public int hx, hy; public IntPtr mask, color; }
        [DllImport("user32")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BMI b, uint u, out IntPtr bits, IntPtr s, uint o);
        [DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32")] static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32")] static extern bool BitBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, uint rop);
        [DllImport("gdi32")] static extern bool StretchBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, int sw, int sh, uint rop);
        [DllImport("gdi32")] static extern int SetStretchBltMode(IntPtr d, int m);
        [DllImport("gdi32")] static extern bool GdiFlush();
        [DllImport("user32")] static extern bool GetCursorInfo(ref CURSOR c);
        [DllImport("user32")] static extern bool GetIconInfo(IntPtr h, out ICON i);
        [DllImport("user32")] static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr i, int w, int h, uint s, IntPtr b, uint f);
        [DllImport("winmm")] static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm")] static extern uint timeEndPeriod(uint ms);

        void Film() {
            const int fps = 30; double k = Math.Min(1, Math.Min(3840.0 / area.W, 2160.0 / area.H));
            int w = Math.Max(64, (int)(area.W * k) & ~1), h = Math.Max(64, (int)(area.H * k) & ~1);
            IntPtr scr = IntPtr.Zero, mem = IntPtr.Zero, dib = IntPtr.Zero; Film2 film = null; Sound sound = null;
            timeBeginPeriod(1);
            try {
                sound = Sound.TryOpen(); film = new Film2(file, w, h, fps, sound?.Rate ?? 0); if (!film.HasSound) { sound?.Dispose(); sound = null; }
                scr = GetDC(IntPtr.Zero); mem = CreateCompatibleDC(scr);
                var b = new BMI { size = 40, w = w, h = -h, planes = 1, bits = 32 };
                dib = CreateDIBSection(scr, ref b, 0, out IntPtr bits, IntPtr.Zero, 0); SelectObject(mem, dib); SetStretchBltMode(mem, 4);
                sound?.Begin(film); var t = Stopwatch.StartNew(); long n = 0, last = -1;
                do {
                    if (w == area.W && h == area.H) BitBlt(mem, 0, 0, w, h, scr, area.L, area.T, 0x00CC0020); else StretchBlt(mem, 0, 0, w, h, scr, area.L, area.T, area.W, area.H, 0x00CC0020);
                    Mouse(mem, k); GdiFlush();
                    if (first == null) using (var v = new Bitmap(w, h, w * 4, System.Drawing.Imaging.PixelFormat.Format32bppRgb, bits)) first = new Bitmap(v);
                    long at = t.ElapsedTicks * 10000000L / Stopwatch.Frequency; if (at <= last) at = last + 1; last = at;
                    film.Add(bits, at, 10000000L / fps); n++;
                    double due = t.Elapsed.TotalMilliseconds; double next = Math.Ceiling((due + 1) * fps / 1000) * 1000 / fps;
                    int rest = (int)(next - due); if (rest > 0) Thread.Sleep(rest);
                } while (!stop || n < 5);
                sound?.End(last + 10000000L / fps); film.Finish(); Config.Note((sound?.Report ?? "no sound") + ". " + $"film {w}x{h}, {n} pictures in {t.Elapsed.TotalSeconds:0.0} s, pointer {pointer}");
            } catch (Exception e) { error = e; Config.Log(e); }
            finally { sound?.End(0); sound?.Dispose(); film?.Dispose(); if (mem != IntPtr.Zero) DeleteDC(mem); if (dib != IntPtr.Zero) DeleteObject(dib); if (scr != IntPtr.Zero) ReleaseDC(IntPtr.Zero, scr); timeEndPeriod(1); }
        }

        int pointer;
        void Mouse(IntPtr dc, double k) {
            var c = new CURSOR { size = Marshal.SizeOf(typeof(CURSOR)) };
            bool got = GetCursorInfo(ref c); pointer = c.flags; if (!got || c.flags != 1 || !GetIconInfo(c.h, out var i)) return;
            DrawIconEx(dc, (int)((c.x - area.L) * k) - i.hx, (int)((c.y - area.T) * k) - i.hy, c.h, 0, 0, 0, IntPtr.Zero, 3);
            if (i.mask != IntPtr.Zero) DeleteObject(i.mask); if (i.color != IntPtr.Zero) DeleteObject(i.color);
        }
    }

    /// The thin layer over Windows' own MP4 writer (Media Foundation).
    class Film2 : IDisposable {
        [DllImport("mfplat", PreserveSig = false)] static extern void MFStartup(uint v, uint f);
        [DllImport("mfplat", PreserveSig = false)] static extern void MFCreateMediaType(out IntPtr t);
        [DllImport("mfplat", PreserveSig = false)] static extern void MFCreateAttributes(out IntPtr a, uint n);
        [DllImport("mfplat", PreserveSig = false)] static extern void MFCreateSample(out IntPtr s);
        [DllImport("mfplat", PreserveSig = false)] static extern void MFCreateMemoryBuffer(uint n, out IntPtr b);
        [DllImport("mfreadwrite", PreserveSig = false, CharSet = CharSet.Unicode)] static extern void MFCreateSinkWriterFromURL(string url, IntPtr stream, IntPtr attr, out IntPtr w);
        [DllImport("kernel32", EntryPoint = "RtlMoveMemory")] static extern void Copy(IntPtr d, IntPtr s, UIntPtr n);

        delegate int F0(IntPtr t); delegate int F1(IntPtr t, int a); delegate int FL(IntPtr t, long a); delegate int FP(IntPtr t, IntPtr a);
        delegate int G32(IntPtr t, ref Guid k, uint v); delegate int G64(IntPtr t, ref Guid k, ulong v); delegate int GG(IntPtr t, ref Guid k, ref Guid v);
        delegate int Stream(IntPtr t, IntPtr type, out uint i); delegate int Input(IntPtr t, uint i, IntPtr type, IntPtr p); delegate int Write(IntPtr t, uint i, IntPtr s); delegate int Lock(IntPtr t, out IntPtr p, IntPtr m, IntPtr c);
        static T V<T>(IntPtr o, int slot) => Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(o), slot * IntPtr.Size));
        static void Ok(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }
        static Guid Id(string s) => new Guid(s);
        static readonly Guid Major = Id("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), Sub = Id("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"), Video = Id("73646976-0000-0010-8000-00AA00389B71"), H264 = Id("34363248-0000-0010-8000-00AA00389B71"), Rgb = Id("00000016-0000-0010-8000-00AA00389B71"),
            Rate = Id("20332624-fb0d-4d9e-bd0d-cbf6786c102e"), Lace = Id("e2724bb8-e676-4806-b4b2-a8d6efb44ccd"), Size = Id("1652c33d-d6b2-4012-b834-72030849a37d"), Fps = Id("c459a2e8-3d2c-4e44-b132-fee5156c7bb0"), Par = Id("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6"), Stride = Id("644b4e48-1e02-4516-b0eb-c01ca9d49ac6"), Hard = Id("a634a91c-822b-41b9-a494-4de4643612b0");
        static readonly Guid Audio = Id("73647561-0000-0010-8000-00AA00389B71"), Aac = Id("00001610-0000-0010-8000-00AA00389B71"), Pcm = Id("00000001-0000-0010-8000-00AA00389B71"), Bits = Id("f2deb57f-40fa-4764-aa33-ed4f2d1ff669"), Hz = Id("5faeeae7-0290-4c31-9e8a-c534f68d9dba"), Chans = Id("37e48bf5-645e-4c5b-89de-ada9e29b696a"), PerSec = Id("1aab75c8-cfef-451c-ab95-ac034b8e1731"), Block = Id("322de230-9eeb-43bd-ab7a-ff412251541d");
        static void Set(IntPtr o, Guid k, uint v) => Ok(V<G32>(o, 21)(o, ref k, v));
        static void Set(IntPtr o, Guid k, uint a, uint b) => Ok(V<G64>(o, 22)(o, ref k, ((ulong)a << 32) | b));
        static void Set(IntPtr o, Guid k, Guid v) => Ok(V<GG>(o, 24)(o, ref k, ref v));

        IntPtr writer; uint stream, voice; readonly int bytes; public bool HasSound { get; private set; }

        /// hz: the sound's rate, or 0 for a film without sound.
        public Film2(string file, int w, int h, int fps, int hz) {
            MFStartup(0x20070, 1); bytes = w * h * 4;
            // The graphics card first, then without it, then without sound: some film is better than none.
            foreach (var way in new[] { new { hard = true, hz }, new { hard = false, hz }, new { hard = false, hz = 0 } }) {
                try { Open(file, w, h, fps, way.hard, way.hz); HasSound = way.hz > 0; return; } catch (Exception e) { Dispose(); if (!way.hard && way.hz == 0) throw; Config.Log(e); }
            }
        }

        void Open(string file, int w, int h, int fps, bool hard, int hz) {
            MFCreateAttributes(out IntPtr at, 1); if (hard) Set(at, Hard, 1);
            try { MFCreateSinkWriterFromURL(file, IntPtr.Zero, at, out writer); } finally { Marshal.Release(at); }
            IntPtr Type(Guid sub) { MFCreateMediaType(out IntPtr t); Set(t, Major, Video); Set(t, Sub, sub); Set(t, Lace, 2); Set(t, Size, (uint)w, (uint)h); Set(t, Fps, (uint)fps, 1); Set(t, Par, 1, 1); return t; }
            var o = Type(H264); Set(o, Rate, (uint)Math.Max(3000000, Math.Min(28000000, (long)w * h * fps / 8)));
            try { Ok(V<Stream>(writer, 3)(writer, o, out stream)); } finally { Marshal.Release(o); }
            var i = Type(Rgb); Set(i, Stride, (uint)(w * 4));
            try { Ok(V<Input>(writer, 4)(writer, stream, i, IntPtr.Zero)); } finally { Marshal.Release(i); }
            if (hz > 0) {
                IntPtr Tone(Guid sub, uint persec) { MFCreateMediaType(out IntPtr t); Set(t, Major, Audio); Set(t, Sub, sub); Set(t, Bits, 16); Set(t, Hz, (uint)hz); Set(t, Chans, 2); Set(t, PerSec, persec); return t; }
                var a = Tone(Aac, 20000); try { Ok(V<Stream>(writer, 3)(writer, a, out voice)); } finally { Marshal.Release(a); }
                var p = Tone(Pcm, (uint)hz * 4); Set(p, Block, 4); try { Ok(V<Input>(writer, 4)(writer, voice, p, IntPtr.Zero)); } finally { Marshal.Release(p); }
            }
            Ok(V<F0>(writer, 5)(writer));
        }

        public void Add(IntPtr pixels, long at, long length) => Put(stream, pixels, bytes, at, length);
        public void AddSound(short[] s, int frames, long first, int hz) {
            var h = GCHandle.Alloc(s, GCHandleType.Pinned);
            try { long a = first * 10000000 / hz, b = (first + frames) * 10000000 / hz; Put(voice, h.AddrOfPinnedObject(), frames * 4, a, b - a); } finally { h.Free(); }
        }

        void Put(uint where, IntPtr data, int size, long at, long length) {
            MFCreateMemoryBuffer((uint)size, out IntPtr b); IntPtr s = IntPtr.Zero;
            try {
                Ok(V<Lock>(b, 3)(b, out IntPtr p, IntPtr.Zero, IntPtr.Zero)); Copy(p, data, (UIntPtr)(uint)size); Ok(V<F0>(b, 4)(b)); Ok(V<F1>(b, 6)(b, size));
                MFCreateSample(out s); Ok(V<FP>(s, 42)(s, b)); Ok(V<FL>(s, 36)(s, at)); Ok(V<FL>(s, 38)(s, length));
                Ok(V<Write>(writer, 6)(writer, where, s));
            } finally { if (s != IntPtr.Zero) Marshal.Release(s); Marshal.Release(b); }
        }
        public void Finish() => Ok(V<F0>(writer, 11)(writer));
        public void Dispose() { if (writer != IntPtr.Zero) { Marshal.Release(writer); writer = IntPtr.Zero; } }
    }
}
