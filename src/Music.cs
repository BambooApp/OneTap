using System;
using System.Collections.Generic;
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

        readonly Window w; readonly IntPtr hwnd; readonly Config cfg; readonly DispatcherTimer tick; readonly Action off; readonly StackPanel box; readonly Button hide; readonly FrameworkElement big, small;
        readonly List<Row> rows = new List<Row>(); GlobalSystemMediaTransportControlsSessionManager all; bool looking, placed, moving, told;

        /// One thing that plays: its picture, its name, its own three buttons.
        class Row {
            public string App, Song; public FrameworkElement View; public GlobalSystemMediaTransportControlsSession At; public DateTime Heard = DateTime.UtcNow; public int Late;
            public T F<T>(string n) where T : class => (T)View.FindName(n);
        }

        public Music(Config c, Action turnedOff) {
            cfg = c; off = turnedOff;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("music.xaml")) w = (Window)XamlReader.Load(s);
            Look.Apply(w); hwnd = new WindowInteropHelper(w).EnsureHandle(); SetWindowLongW(hwnd, -20, GetWindowLongW(hwnd, -20) | 0x08000080); // never takes the keyboard, not in Alt+Tab
            box = (StackPanel)w.FindName("Rows"); hide = (Button)w.FindName("Off"); big = (FrameworkElement)w.FindName("Big"); small = (FrameworkElement)w.FindName("Small");
            hide.Click += (_, __) => Fold(true); Movable(small, _ => () => Fold(false)); big.Cursor = Cursors.SizeAll;
            Movable(big, d => { for (; d != null && d != big; d = VisualTreeHelper.GetParent(d)) foreach (var r in rows) if (d == r.F<Border>("Grab")) return () => OpenPlayer(r); return null; });
            // The X is there only while the mouse is.
            w.MouseEnter += (_, __) => { hide.IsHitTestVisible = true; hide.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(120))); };
            w.MouseLeave += (_, __) => { hide.IsHitTestVisible = false; hide.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(250)) { BeginTime = TimeSpan.FromMilliseconds(350) }); };
            hide.IsHitTestVisible = false; w.SizeChanged += (_, e) => { if (placed && e.PreviousSize.Height > 0) w.Dispatcher.BeginInvoke((Action)Grown, DispatcherPriority.ContextIdle); }; // once Windows has the new size
            tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) }; tick.Tick += (_, __) => Update();
        }

        Row Make(string app) {
            var o = new Row { App = app }; using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("musicrow.xaml")) o.View = (FrameworkElement)XamlReader.Load(s);
            Press(o, "Prev", s => s.TrySkipPreviousAsync()); Press(o, "Play", s => s.TryTogglePlayPauseAsync()); Press(o, "Next", s => s.TrySkipNextAsync());
            return o;
        }

        /// Take it anywhere, buttons included: past a few pixels it is a drag, before that a plain click.
        void Movable(FrameworkElement all, Func<DependencyObject, Action> clicked) {
            System.Drawing.Point from = default; RECT start = default; bool held = false; Action click = null;
            bool In<T>(DependencyObject d) { for (; d != null && d != all; d = VisualTreeHelper.GetParent(d)) if (d is T) return true; return false; }
            all.PreviewMouseLeftButtonDown += (_, e) => {
                var src = e.OriginalSource as DependencyObject; if (hide.IsMouseOver) return; from = System.Windows.Forms.Cursor.Position; Native.GetWindowRect(hwnd, out start); held = true; moving = false; click = null;
                if (!In<Button>(src)) { click = clicked(src); all.CaptureMouse(); e.Handled = true; } // a button keeps its own press until it turns out to be a drag
            };
            all.PreviewMouseMove += (_, e) => {
                if (!held) return; if (e.LeftButton != MouseButtonState.Pressed) { held = moving = false; return; } var p = System.Windows.Forms.Cursor.Position; int dx = p.X - from.X, dy = p.Y - from.Y;
                if (!moving && Math.Abs(dx) + Math.Abs(dy) > 5) { moving = true; if (!all.IsMouseCaptured) all.CaptureMouse(); }
                if (moving) { Native.SetWindowPos(hwnd, IntPtr.Zero, start.L + dx, start.T + dy, 0, 0, 0x15); e.Handled = true; }
            };
            all.PreviewMouseLeftButtonUp += (_, e) => { if (!held) return; held = false; bool m = moving; moving = false; if (all.IsMouseCaptured) all.ReleaseMouseCapture(); if (m) { Dropped(); e.Handled = true; } else click?.Invoke(); };
            all.LostMouseCapture += (_, e) => { if (held && e.OriginalSource == all) { held = false; if (moving) { moving = false; Dropped(); } } };
        }

        void Shape() { big.Visibility = cfg.MusicSmall ? Visibility.Collapsed : Visibility.Visible; small.Visibility = cfg.MusicSmall ? Visibility.Visible : Visibility.Collapsed; }
        /// The bar becomes a small round button where it was, and back.
        void Fold(bool on) {
            if (cfg.MusicSmall == on) return; cfg.MusicSmall = on; keep = true; Shape(); cfg.Save();
            if (SystemParameters.ClientAreaAnimation) (on ? small : big).BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
        }
        bool keep;
        /// Ctrl + Alt + M
        public void Flip() { if (!cfg.Music) { cfg.Music = true; cfg.MusicSmall = false; Shape(); cfg.Save(); off(); Start(); Update(); } else Fold(!cfg.MusicSmall); }

        public void Start() => tick.Start(); // the first look comes once the app is up
        public void Stop() { tick.Stop(); Hide(); }
        void Hide() { if (w.IsVisible) w.Hide(); }

        void Press(Row o, string n, Func<GlobalSystemMediaTransportControlsSession, IAsyncOperation<bool>> act) => o.F<Button>(n).Click += async (_, __) => {
            var s = o.At; if (s == null) return;
            if (n == "Play") Icon(o, o.F<System.Windows.Shapes.Path>("PlayIcon").Tag as string != "playing"); // answer the finger at once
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
                var list = all.GetSessions().GroupBy(x => x.SourceAppUserModelId).Select(g => g.OrderBy(x => Plays(x) ? 0 : 1).First()).ToList();
                foreach (var s in list) if (Plays(s)) { var o = rows.FirstOrDefault(x => x.App == s.SourceAppUserModelId); if (o == null) rows.Add(o = Make(s.SourceAppUserModelId)); o.Heard = DateTime.UtcNow; }
                // Something you paused stays for two minutes, so you can start it again. The last one stays as long as it's open.
                rows.RemoveAll(o => list.All(x => x.SourceAppUserModelId != o.App)); bool any = list.Any(Plays);
                var latest = rows.OrderByDescending(o => o.Heard).FirstOrDefault(); rows.RemoveAll(o => o != latest && DateTime.UtcNow - o.Heard > TimeSpan.FromMinutes(2));
                if (rows.Count == 0) { var s = list.FirstOrDefault(x => Spot(x.SourceAppUserModelId)) ?? all.GetCurrentSession(); if (s != null) rows.Add(Make(s.SourceAppUserModelId)); }
                foreach (var o in rows.ToList()) { o.At = list.FirstOrDefault(x => x.SourceAppUserModelId == o.App); if (o.At == null || !await Fill(o)) rows.Remove(o); }
                var show = rows.OrderBy(o => Spot(o.App) ? 0 : 1).Take(3).Select(o => o.View).ToList();
                if (!show.SequenceEqual(box.Children.Cast<FrameworkElement>())) {
                    var fresh = show.Where(v => !box.Children.Contains(v)).ToList(); box.Children.Clear(); foreach (var v in show) box.Children.Add(v);
                    if (SystemParameters.ClientAreaAnimation && w.IsVisible) foreach (var v in fresh) v.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)));
                }
                if (show.Count == 0) { Hide(); return; }
                var first = rows.OrderByDescending(o => Plays(o.At)).ThenBy(o => Spot(o.App) ? 0 : 1).First(); ((Image)w.FindName("SmallArt")).Source = first.F<Image>("Art").Source; ((UIElement)w.FindName("Ring")).Opacity = any ? 1 : 0;
                if (!cfg.Music || Covered()) Hide(); else if (!w.IsVisible) Appear();
            } catch (Exception e) { if (!told) { told = true; Config.Log(e); } all = null; try { Hide(); } catch (InvalidOperationException) { } }
            finally { looking = false; }
        }

        static bool Plays(GlobalSystemMediaTransportControlsSession x) => x.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        static bool Spot(string app) => app.IndexOf("spotify", StringComparison.OrdinalIgnoreCase) >= 0;

        /// False when it has nothing to show.
        async Task<bool> Fill(Row o) {
            var s = o.At; var p = await Wait(s.TryGetMediaPropertiesAsync()); if (string.IsNullOrEmpty(p?.Title)) return false;
            bool on = Plays(s); Icon(o, on); var t = s.GetTimelineProperties(); double total = (t.EndTime - t.StartTime).TotalSeconds, at = (t.Position - t.StartTime).TotalSeconds;
            if (on && t.LastUpdatedTime.Year > 2000) at += (DateTimeOffset.Now - t.LastUpdatedTime).TotalSeconds;
            o.F<Border>("Done").Width = total > 1 ? Math.Max(0, Math.Min(1, at / total)) * 164 : 0;
            string key = p.Title + "|" + p.Artist; bool fresh = key != o.Song;
            if (fresh) { o.Song = key; o.Late = 6; o.F<TextBlock>("Title").Text = p.Title; o.F<TextBlock>("Artist").Text = string.IsNullOrEmpty(p.Artist) ? "Playing now" : p.Artist; }
            if (o.Late > 0) { // the picture often comes a moment after the name
                o.Late--; var art = await Art(p.Thumbnail); if (art != null) o.Late = 0;
                if (art != null || fresh) { o.F<Image>("Art").Source = art; o.F<UIElement>("Note").Visibility = art == null ? Visibility.Visible : Visibility.Collapsed; }
            }
            return true;
        }

        /// Another row came or went: near the bottom it grows upward, so it never leaves the screen.
        void Grown() {
            Native.GetWindowRect(hwnd, out var r); var s = Native.Screens().OrderBy(q => Math.Abs((q.Work.L + q.Work.R) / 2 - (r.L + r.R) / 2)).First().Work; bool low = seat.B > 0 && (seat.T + seat.B) / 2 > (s.T + s.B) / 2;
            int y = Math.Max(s.T, Math.Min(low ? seat.B - r.H : r.T, s.B - r.H)); int x = seat.B > 0 && (seat.L + seat.R) / 2 > (s.L + s.R) / 2 ? seat.R - r.W : seat.B > 0 ? seat.L : r.L; // on the right side it stays against the right
            x = Math.Max(s.L, Math.Min(x, s.R - r.W)); Native.SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, 0x15); Native.GetWindowRect(hwnd, out seat);
            if (keep) { keep = false; cfg.MusicAt = x + "," + y; cfg.Save(); }
        }
        RECT seat;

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

        static void Icon(Row o, bool playing) { var p = o.F<System.Windows.Shapes.Path>("PlayIcon"); p.Tag = playing ? "playing" : "paused"; p.Data = Geometry.Parse(playing ? "M0,0 H4 V14 H0 Z M8,0 H12 V14 H8 Z" : "M0,0 L14,8 L0,16 Z"); p.Width = playing ? 14 : 16; p.Height = playing ? 16 : 18;
            p.Margin = new Thickness(playing ? 0 : 4, 0, 0, 0); // a triangle is heavier on its left: 2 to the right puts its weight on the middle
            o.F<Button>("Play").ToolTip = playing ? "Pause" : "Play"; System.Windows.Automation.AutomationProperties.SetName(o.F<Button>("Play"), playing ? "Pause" : "Play"); }

        /// A film or a game on the whole of this screen: the bar steps aside.
        bool Covered() {
            if (Draw.Active || Shot.Active) return true; // never over the drawing window's own buttons
            var f = GetForegroundWindow(); if (f == IntPtr.Zero || f == hwnd) return false; Native.GetWindowRect(f, out var r); Native.GetWindowRect(hwnd, out var me); string p = Native.ProcOf(f);
            if (p == "explorer" || p == "") return false;
            return Native.Screens().Any(s => r.L <= s.Full.L && r.T <= s.Full.T && r.R >= s.Full.R && r.B >= s.Full.B && !Native.IsZoomed(f) && me.L < s.Full.R && me.R > s.Full.L && me.T < s.Full.B && me.B > s.Full.T);
        }

        void Appear() {
            w.Show(); if (!placed) { Shape(); w.UpdateLayout(); placed = true; Native.GetWindowRect(hwnd, out var r); var main = Native.Screens()[0].Work; int x = main.L + 4, y = main.B - r.H - 4; var c = cfg.MusicAt.Split(',');
                if (c.Length == 2 && int.TryParse(c[0], out int cx) && int.TryParse(c[1], out int cy) && Native.Screens().Any(s => cx + r.W / 2 > s.Work.L && cx + r.W / 2 < s.Work.R && cy + r.H / 2 > s.Work.T && cy + r.H / 2 < s.Work.B)) { x = cx; y = cy; }
                Native.SetWindowPos(hwnd, new IntPtr(-1), x, y, 0, 0, 0x11); Native.GetWindowRect(hwnd, out seat); }
            if (SystemParameters.ClientAreaAnimation) w.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
        }

        /// Let go near an edge and it lines up with it. Never left half off the screen.
        void Dropped() {
            Native.GetWindowRect(hwnd, out var r); int mx = (r.L + r.R) / 2, my = (r.T + r.B) / 2;
            var s = Native.Screens().OrderBy(q => Math.Max(0, Math.Max(q.Work.L - mx, mx - q.Work.R)) + Math.Max(0, Math.Max(q.Work.T - my, my - q.Work.B))).First().Work;
            int x = r.L - s.L < 40 ? s.L + 4 : s.R - r.R < 40 ? s.R - r.W - 4 : r.L, y = r.T - s.T < 40 ? s.T + 4 : s.B - r.B < 40 ? s.B - r.H - 4 : r.T;
            Native.SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, 0x15); Native.GetWindowRect(hwnd, out seat); cfg.MusicAt = x + "," + y; cfg.Save();
        }

        void OpenPlayer(Row o) { string app = o.App;
            string name = app.ToLowerInvariant().Contains("spotify") ? "spotify" : Path.GetFileNameWithoutExtension(app).ToLowerInvariant(); string title = o.F<TextBlock>("Title").Text;
            var h = Native.AppWindows().Where(x => { string p = Native.ProcOf(x); return p == name || name.Contains(p) && p.Length > 3; }).OrderBy(x => Native.Title(x).Contains(title) ? 0 : 1).FirstOrDefault();
            if (h != IntPtr.Zero) { if (Native.IsIconic(h)) Native.ShowWindowAsync(h, 9); Native.SetForegroundWindow(h); }
            else if (name == "spotify") try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("spotify:") { UseShellExecute = true })?.Dispose(); } catch (System.ComponentModel.Win32Exception) { }
        }
    }
}
