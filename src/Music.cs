using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace OneTap {
    /// The little music bar: whatever is playing (Spotify first), over everything, with its three buttons.
    class Music {
        [DllImport("user32")] static extern int GetWindowLongW(IntPtr h, int i);
        [DllImport("user32")] static extern int SetWindowLongW(IntPtr h, int i, int v);
        [DllImport("user32")] static extern IntPtr GetForegroundWindow();

        readonly Window w; readonly IntPtr hwnd; readonly Config cfg; readonly DispatcherTimer tick; readonly Action off;
        T F<T>(string n) where T : class => (T)w.FindName(n);
        GlobalSystemMediaTransportControlsSessionManager all; GlobalSystemMediaTransportControlsSession now; string song = null, app = ""; bool looking, placed, moving;

        public Music(Config c, Action turnedOff) {
            cfg = c; off = turnedOff;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("music.xaml")) w = (Window)XamlReader.Load(s);
            Look.Apply(w); hwnd = new WindowInteropHelper(w).EnsureHandle(); SetWindowLongW(hwnd, -20, GetWindowLongW(hwnd, -20) | 0x08000080); // never takes the keyboard, not in Alt+Tab
            Press("Prev", s => s.TrySkipPreviousAsync()); Press("Play", s => s.TryTogglePlayPauseAsync()); Press("Next", s => s.TrySkipNextAsync());
            F<Button>("Off").Click += (_, __) => { cfg.Music = false; cfg.Save(); Hide(); off(); };
            var grab = F<Border>("Grab"); System.Drawing.Point from = default; RECT start = default; bool held = false;
            grab.MouseLeftButtonDown += (_, e) => { from = System.Windows.Forms.Cursor.Position; Native.GetWindowRect(hwnd, out start); held = true; moving = false; grab.CaptureMouse(); e.Handled = true; };
            grab.MouseMove += (_, __) => {
                if (!held) return; var p = System.Windows.Forms.Cursor.Position; int dx = p.X - from.X, dy = p.Y - from.Y;
                if (moving || Math.Abs(dx) + Math.Abs(dy) > 5) { moving = true; Native.SetWindowPos(hwnd, IntPtr.Zero, start.L + dx, start.T + dy, 0, 0, 0x15); }
            };
            grab.MouseLeftButtonUp += (_, __) => { if (!held) return; held = false; grab.ReleaseMouseCapture(); if (moving) { moving = false; Dropped(); } else OpenPlayer(); };
            grab.LostMouseCapture += (_, __) => { if (held) { held = false; if (moving) { moving = false; Dropped(); } } };
            tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) }; tick.Tick += (_, __) => Update(); 
        }

        public void Start() => tick.Start(); // the first look comes once the app is up
        public void Stop() { tick.Stop(); Hide(); }
        void Hide() { if (w.IsVisible) w.Hide(); }

        void Press(string n, Func<GlobalSystemMediaTransportControlsSession, IAsyncOperation<bool>> act) => F<Button>(n).Click += async (_, __) => {
            var s = now; if (s == null) return;
            if (n == "Play") Icon(F<System.Windows.Shapes.Path>("PlayIcon").Tag as string != "playing"); // answer the finger at once
            try { await Wait(act(s)); } catch (Exception e) { Config.Log(e); } await Task.Delay(180); Update();
        };

        /// Waits for a Windows answer without needing any extra files beside the app.
        static async Task<T> Wait<T>(IAsyncOperation<T> op, int ms = 4000) {
            for (int i = 0; op.Status == AsyncStatus.Started && i < ms / 12; i++) await Task.Delay(12);
            if (op.Status != AsyncStatus.Completed) { op.Cancel(); throw op.ErrorCode ?? new TimeoutException(); }
            return op.GetResults();
        }

        async void Update() {
            if (looking || moving) return; looking = true;
            try {
                if (all == null) all = await Wait(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
                var list = all.GetSessions().ToList(); bool Plays(GlobalSystemMediaTransportControlsSession x) => x.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                bool Spot(GlobalSystemMediaTransportControlsSession x) => x.SourceAppUserModelId.IndexOf("spotify", StringComparison.OrdinalIgnoreCase) >= 0;
                var s = list.FirstOrDefault(x => Spot(x) && Plays(x)) ?? list.FirstOrDefault(Plays) ?? list.FirstOrDefault(Spot) ?? all.GetCurrentSession();
                if (s == null) { now = null; song = null; Hide(); return; }
                now = s; app = s.SourceAppUserModelId; var p = await Wait(s.TryGetMediaPropertiesAsync());
                if (string.IsNullOrEmpty(p?.Title)) { Hide(); return; }
                string key = app + "|" + p.Title + "|" + p.Artist;
                Icon(Plays(s)); var t = s.GetTimelineProperties(); double total = (t.EndTime - t.StartTime).TotalSeconds, at = (t.Position - t.StartTime).TotalSeconds;
                if (Plays(s) && t.LastUpdatedTime.Year > 2000) at += (DateTimeOffset.Now - t.LastUpdatedTime).TotalSeconds;
                F<Border>("Done").Width = total > 1 ? Math.Max(0, Math.Min(1, at / total)) * F<Border>("Line").ActualWidth : 0;
                if (key != song) {
                    F<TextBlock>("Title").Text = p.Title; F<TextBlock>("Artist").Text = string.IsNullOrEmpty(p.Artist) ? "Playing now" : p.Artist; w.ToolTip = null;
                    var art = await Art(p.Thumbnail); F<Image>("Art").Source = art; F<UIElement>("Note").Visibility = art == null ? Visibility.Visible : Visibility.Collapsed;
                    song = key; // art that comes late is picked up below
                    late = art == null ? 6 : 0;
                } else if (late > 0) { late--; var art = await Art(p.Thumbnail); if (art != null) { late = 0; F<Image>("Art").Source = art; F<UIElement>("Note").Visibility = Visibility.Collapsed; } }
                if (!cfg.Music || Covered()) Hide(); else if (!w.IsVisible) Appear();
            } catch (Exception e) { if (!told) { told = true; Config.Log(e); } all = null; Hide(); }
            finally { looking = false; }
        }
        int late; bool told;

        static async Task<BitmapSource> Art(IRandomAccessStreamReference r) {
            if (r == null) return null;
            try {
                using (var s = await Wait(r.OpenReadAsync())) {
                    if (s.Size == 0 || s.Size > 8000000) return null; var d = new DataReader(s); var load = d.LoadAsync((uint)s.Size);
                    for (int i = 0; load.Status == AsyncStatus.Started && i < 200; i++) await Task.Delay(10);
                    var b = new byte[d.UnconsumedBufferLength]; d.ReadBytes(b); if (b.Length == 0) return null;
                    var img = new BitmapImage(); img.BeginInit(); img.CacheOption = BitmapCacheOption.OnLoad; img.DecodePixelHeight = 160; img.StreamSource = new MemoryStream(b); img.EndInit(); img.Freeze(); return img;
                }
            } catch (Exception) { return null; }
        }

        void Icon(bool playing) { var p = F<System.Windows.Shapes.Path>("PlayIcon"); p.Tag = playing ? "playing" : "paused"; p.Data = Geometry.Parse(playing ? "M0,0 H4 V14 H0 Z M8,0 H12 V14 H8 Z" : "M0,0 L14,8 L0,16 Z"); p.Width = playing ? 14 : 16; p.Height = playing ? 16 : 18;
            p.Margin = new Thickness(playing ? 0 : 4, 0, 0, 0); // a triangle is heavier on its left: 2 to the right puts its weight on the middle
            F<Button>("Play").ToolTip = playing ? "Pause" : "Play"; System.Windows.Automation.AutomationProperties.SetName(F<Button>("Play"), playing ? "Pause" : "Play"); }

        /// A film or a game on the whole of this screen: the bar steps aside.
        bool Covered() {
            var f = GetForegroundWindow(); if (f == IntPtr.Zero || f == hwnd) return false; Native.GetWindowRect(f, out var r); Native.GetWindowRect(hwnd, out var me); string p = Native.ProcOf(f);
            if (p == "explorer" || p == "") return false;
            return Native.Screens().Any(s => r.L <= s.Full.L && r.T <= s.Full.T && r.R >= s.Full.R && r.B >= s.Full.B && !Native.IsZoomed(f) && me.L < s.Full.R && me.R > s.Full.L && me.T < s.Full.B && me.B > s.Full.T);
        }

        void Appear() {
            w.Show(); if (!placed) { placed = true; Native.GetWindowRect(hwnd, out var r); var main = Native.Screens()[0].Work; int x = main.L + 4, y = main.B - r.H - 4; var c = cfg.MusicAt.Split(',');
                if (c.Length == 2 && int.TryParse(c[0], out int cx) && int.TryParse(c[1], out int cy) && Native.Screens().Any(s => cx + r.W / 2 > s.Work.L && cx + r.W / 2 < s.Work.R && cy + r.H / 2 > s.Work.T && cy + r.H / 2 < s.Work.B)) { x = cx; y = cy; }
                Native.SetWindowPos(hwnd, new IntPtr(-1), x, y, 0, 0, 0x11); }
            if (SystemParameters.ClientAreaAnimation) w.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
        }

        /// Let go near an edge and it lines up with it. Never left half off the screen.
        void Dropped() {
            Native.GetWindowRect(hwnd, out var r); int mx = (r.L + r.R) / 2, my = (r.T + r.B) / 2;
            var s = Native.Screens().OrderBy(q => Math.Max(0, Math.Max(q.Work.L - mx, mx - q.Work.R)) + Math.Max(0, Math.Max(q.Work.T - my, my - q.Work.B))).First().Work;
            int x = r.L - s.L < 40 ? s.L + 4 : s.R - r.R < 40 ? s.R - r.W - 4 : r.L, y = r.T - s.T < 40 ? s.T + 4 : s.B - r.B < 40 ? s.B - r.H - 4 : r.T;
            Native.SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, 0x15); cfg.MusicAt = x + "," + y; cfg.Save();
        }

        void OpenPlayer() {
            string name = app.ToLowerInvariant().Contains("spotify") ? "spotify" : Path.GetFileNameWithoutExtension(app).ToLowerInvariant(); string title = F<TextBlock>("Title").Text;
            var h = Native.AppWindows().Where(x => { string p = Native.ProcOf(x); return p == name || name.Contains(p) && p.Length > 3; }).OrderBy(x => Native.Title(x).Contains(title) ? 0 : 1).FirstOrDefault();
            if (h != IntPtr.Zero) { if (Native.IsIconic(h)) Native.ShowWindowAsync(h, 9); Native.SetForegroundWindow(h); }
            else if (name == "spotify") try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("spotify:") { UseShellExecute = true })?.Dispose(); } catch (System.ComponentModel.Win32Exception) { }
        }
    }
}
