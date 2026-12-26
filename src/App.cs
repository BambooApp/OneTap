using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using WF = System.Windows.Forms;

namespace OneTap {
    static class Program {
        [STAThread]
        static int Main(string[] args) {
            if (args.Contains("--selftest")) { new UI(new Application(), true); return 77; }
            if (Updater.HandOver(args)) return 0;
            bool go = args.Contains("--go"), tray = args.Contains("--tray");
            bool first;
            using (var one = new Mutex(false, "OneTap.Running"))
            using (var sGo = new EventWaitHandle(false, EventResetMode.AutoReset, "OneTap.Go"))
            using (var sShow = new EventWaitHandle(false, EventResetMode.AutoReset, "OneTap.Show")) {
                // After an update the old copy needs a moment to close.
                try { first = one.WaitOne(args.Contains("--updated") ? 10000 : 0); } catch (AbandonedMutexException) { first = true; }
                if (!first) { (go ? sGo : sShow).Set(); return 0; } // already running: just tell it
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var ui = new UI(app);
                foreach (var p in new[] { Tuple.Create(sGo, (Action)ui.RunQuiet), Tuple.Create(sShow, (Action)ui.Show) })
                    ThreadPool.RegisterWaitForSingleObject(p.Item1, (_, __) => app.Dispatcher.BeginInvoke(p.Item2), null, -1, false);
                if (go) ui.RunQuiet(); else if (args.FirstOrDefault(x => x.StartsWith("--at=")) is string at) ui.ShowAt(at.Substring(5)); else if (!tray) ui.Show();
                app.Run();
                ui.Dispose();
                one.ReleaseMutex();
                if (ui.Restart) Updater.Start(ui.Again);
                return 0;
            }
        }
    }

    class UI : IDisposable {
        readonly Application app; readonly Window w; readonly WF.NotifyIcon tray;
        Config cfg = Config.Load();
        readonly Button[] tiles; bool busy; int picking; readonly IntPtr hwnd;
        Version ready; public bool Restart;
        T F<T>(string n) where T : class => (T)w.FindName(n);
        static Brush B(string c) => (Brush)new BrushConverter().ConvertFromString(c);
        static bool Motion => SystemParameters.ClientAreaAnimation;

        public UI(Application a, bool test = false) {
            app = a;
            var asm = Assembly.GetExecutingAssembly();
            using (var s = asm.GetManifestResourceStream("ui.xaml")) w = (Window)XamlReader.Load(s);
            using (var s = asm.GetManifestResourceStream("onetap.ico")) w.Icon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Look.Apply(w);
            tiles = new[] { F<Button>("T0"), F<Button>("T1"), F<Button>("T2"), F<Button>("T3") };
            BuildLayouts(); FitSmallScreens();

            hwnd = new WindowInteropHelper(w).EnsureHandle();
            int round = 1; // the window draws its own corners
             Native.DwmSetWindowAttribute(hwnd, 33, ref round, 4);
            HwndSource.FromHwnd(hwnd).AddHook(Hook);
            F<TextBlock>("Ver").Text = Updater.Nice(Updater.Mine);
            if (test) { Refresh(); return; }
            if (!Native.RegisterHotKey(hwnd, 1, 0x4003, 0x31)) F<TextBlock>("KeyHint").Text = "Page Up takes a screenshot.";

            F<Grid>("Bar").MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) w.DragMove(); };
            F<Button>("Min").Click += (_, __) => w.WindowState = WindowState.Minimized;
            F<Button>("Close").Click += (_, __) => Hide();
            w.Closing += (_, e) => { e.Cancel = true; Hide(); };
            F<Button>("Go").Click += (_, __) => Run(false);
            for (int i = 0; i < 4; i++) { int n = i; tiles[i].Click += (_, __) => { if (!busy) Pick(n); }; tiles[i].RenderTransform = new TranslateTransform(); }

            var auto = F<CheckBox>("Auto"); auto.IsChecked = Config.StartsWithWindows;
            auto.Click += (_, __) => Try(() => Config.StartsWithWindows = auto.IsChecked == true);
            var keep = F<CheckBox>("Keep"); keep.IsChecked = cfg.Reuse;
            keep.Click += (_, __) => { cfg.Reuse = keep.IsChecked == true; cfg.Save(); Say(cfg.Reuse ? "I'll use tabs, notes and apps you already have open." : "I'll open new windows every time."); };
            Native.RegisterHotKey(hwnd, 2, 0x4000, 0x21); // also covers programs running as administrator
            PageUpKey.Start(() => app.Dispatcher.BeginInvoke((Action)TakeShot), () => app.Dispatcher.BeginInvoke((Action)Shot.Cancel));
            F<Button>("Desk").Click += (_, __) => Try(() => { Config.AddDesktopIcon(); DeskLabel(); Say("Done. Double-click \u201cSet up my screen\u201d on your desktop any time."); });
            DeskLabel();

            F<Button>("PickClose").Click += (_, __) => ClosePicker();
            F<Rectangle>("Shade").MouseLeftButtonDown += (_, __) => ClosePicker();
            w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && F<Grid>("Picker").IsVisible) { ClosePicker(); e.Handled = true; } };
            F<Button>("UseFile").Click += (_, __) => PickFile();
            for (int i = 0; i < 4; i++) {
                int n = i; tiles[i].AllowDrop = true;
                tiles[i].DragOver += (_, e) => { e.Effects = !busy && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None; e.Handled = true; };
                tiles[i].Drop += (_, e) => { if (!busy && e.Data.GetData(DataFormats.FileDrop) is string[] f && f.Length > 0 && File.Exists(f[0])) { picking = n; UseFile(f[0]); } };
            }
            F<Button>("UseUrl").Click += (_, __) => UseUrl();
            F<TextBox>("Url").KeyDown += (_, e) => { if (e.Key == Key.Enter) UseUrl(); };
            F<TextBox>("Url").TextChanged += (_, __) => F<TextBlock>("UrlErr").Visibility = Visibility.Collapsed;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, __) => app.Dispatcher.BeginInvoke((Action)Refresh);

            tray = new WF.NotifyIcon { Text = "Sunday: click to set up your screen", Visible = true };
            using (var s = asm.GetManifestResourceStream("onetap.ico")) tray.Icon = new System.Drawing.Icon(s, WF.SystemInformation.SmallIconSize);
            tray.MouseClick += (_, e) => { if (e.Button == WF.MouseButtons.Left) RunQuiet(); };
            var m = new WF.ContextMenuStrip();
            m.Items.Add("Set up my screen", null, (_, __) => RunQuiet());
            m.Items.Add("Take a screenshot", null, async (_, __) => { await Task.Delay(250); TakeShot(); });
            m.Items.Add("Open Sunday", null, (_, __) => Show());
            m.Items.Add("Quit", null, (_, __) => app.Shutdown());
            tray.ContextMenuStrip = m;
            Refresh();
            if (cfg.LastVersion != Updater.Mine.ToString()) { news = cfg.LastVersion != ""; cfg.LastVersion = Updater.Mine.ToString(); cfg.Save(); }
            KeepUpdated();
        }

        bool news;
        async void KeepUpdated() {
            await Task.Delay(1500); // let the window appear first
            while (true) {
                lastCheck = DateTime.UtcNow; look = false;
                ready = await Task.Run(() => Updater.Check());
                if (ready != null) break;
                // every 5 minutes, and whenever the window is opened
                while (DateTime.UtcNow - lastCheck < TimeSpan.FromMinutes(5) && !(look && DateTime.UtcNow - lastCheck > TimeSpan.FromSeconds(20))) await Task.Delay(500);
            }
            // Switch straight away, unless something is in the middle of happening.
            while (busy || Shot.Active || F<Grid>("Picker").IsVisible) await Task.Delay(300);
            if (w.IsVisible && w.WindowState == WindowState.Normal) {
                Say("Updating to version " + Updater.Nice(ready) + "\u2026"); await Task.Delay(700);
                Native.GetWindowRect(hwnd, out var r); Again = "--updated --at=" + r.L + "," + r.T;
            }
            Restart = true; app.Shutdown();
        }
        DateTime lastCheck; bool look; public string Again = "--tray --updated";

        /// After an update, come back exactly where the window was.
        public void ShowAt(string at) {
            Show(); var p = at.Split(',');
            if (p.Length == 2 && int.TryParse(p[0], out int x) && int.TryParse(p[1], out int y)) Native.SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, 0x15);
        }

        public void Dispose() { tray.Visible = false; tray.Dispose(); Native.UnregisterHotKey(hwnd, 1); Native.UnregisterHotKey(hwnd, 2); }
        IntPtr Hook(IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled) { if (msg == 0x312) { handled = true; if (wp.ToInt32() == 2) TakeShot(); else RunQuiet(); } return IntPtr.Zero; }

        public void Show() { look = true; int h = DateTime.Now.Hour; F<TextBlock>("Hello").Text = h < 5 || h >= 18 ? "Good evening" : h < 12 ? "Good morning" : "Good afternoon"; Refresh(); if (news) { news = false; Say("Updated to version " + Updater.Nice(Updater.Mine) + "."); } w.Show(); if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal; w.Activate(); F<Button>("Go").Focus(); }

        void Hide() {
            ClosePicker(); w.Hide();
            if (cfg.ToldAboutTray) return;
            cfg.ToldAboutTray = true; cfg.Save();
            tray.ShowBalloonTip(6000, "Sunday is still ready", "Click this icon or press Ctrl + Alt + 1. Right-click it to quit.", WF.ToolTipIcon.None);
        }

        void Say(string s, bool bad = false) { var t = F<TextBlock>("Status"); t.Text = s; t.Foreground = bad ? B("#FFC46B") : B("#A7A7AD"); }
        void Try(Action a) { try { a(); } catch (Exception e) { Say("Windows didn't allow that: " + e.Message, true); } }
        void DeskLabel() => F<Button>("Desk").Content = File.Exists(Config.DesktopIcon) ? "The icon is on your desktop" : "Put a one-tap icon on my desktop";

        // ---- picture of the monitor ----
        void Refresh() {
            var all = Native.Screens(); var s = cfg.PickScreen(all);
            var row = F<StackPanel>("Screens"); row.Children.Clear();
            if (all.Count > 1)
                for (int i = 0; i < all.Count; i++) {
                    var sc = all[i];
                    var r = new RadioButton { Style = (Style)w.FindResource("Pill"), Content = sc.Primary ? "Main screen" : all.Count == 2 ? "Second screen" : "Screen " + (i + 1), IsChecked = sc == s, GroupName = "scr" };
                    r.Click += (_, __) => { cfg.Screen = sc.Name; cfg.Save(); Refresh(); };
                    row.Children.Add(r);
                }
            double k = Math.Min(520.0 / s.Work.W, 292.0 / s.Work.H);
            var stage = F<Grid>("Stage"); stage.Width = Math.Round(s.Work.W * k); stage.Height = Math.Round(s.Work.H * k);
            Arrange();
            if (!busy) Say(all.Count == 1 ? "I only see one screen, so I'll use this one. Plug in the second and I'll switch." : Tip());
        }

        static string Art0(Slot s) {
            if (s.Kind != "file") return Art0(s.Kind);
            string x = System.IO.Path.GetExtension(s.Arg).ToLowerInvariant();
            return ".txt.md.rtf.doc.docx.odt.one.pdf.log".Contains(x) && x != "" ? "note" : ".mp3.wav.flac.m4a".Contains(x) && x != "" ? "music" : "win";
        }
        static string Art0(string kind) => kind == "notepad" || kind == "onenote" ? "note" : kind == "spotify" ? "music" : kind.StartsWith("claude") ? "chat" : "win";
        static string Tint(string look) => look == "note" ? "#FFF1C9" : look == "music" ? "#86E3AE" : look == "chat" ? "#FFB595" : "#BFD6FF";

        string Tip() => Enumerable.Range(0, cfg.Count).Any(i => !cfg.Active(i)) ? "Tap the empty tile to choose what goes there." : "Tap a tile to change what opens there, or drop a file on it.";

        // ---- how many apps ----
        /// column, row, columns wide, rows tall
        static int[] Spot(int count, int i) =>
            count == 1 ? new[] { 0, 0, 2, 2 } :
            i == 0 ? new[] { 0, 0, 1, count == 4 ? 1 : 2 } :
            i == 1 ? new[] { 1, 0, 1, count == 2 ? 2 : 1 } :
            i == 2 ? new[] { 1, 1, 1, 1 } : new[] { 0, 1, 1, 1 };

        void BuildLayouts() {
            var row = F<StackPanel>("Layouts");
            for (int c = 1; c <= 4; c++) {
                int n = c;
                var b = new RadioButton { Style = (Style)w.FindResource("Lay"), GroupName = "lay", IsChecked = cfg.Count == n, ToolTip = n == 1 ? "One app, full screen" : n + " apps" };
                var g = new Grid { Width = 30, Height = 20, VerticalAlignment = VerticalAlignment.Center };
                g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition()); g.RowDefinitions.Add(new RowDefinition()); g.RowDefinitions.Add(new RowDefinition());
                for (int i = 0; i < n; i++) {
                    var q = new Rectangle { RadiusX = 3, RadiusY = 3, Margin = new Thickness(1) }; Put(q, Spot(n, i));
                    q.SetBinding(Shape.FillProperty, new System.Windows.Data.Binding("Foreground") { Source = b }); g.Children.Add(q);
                }
                b.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { g, new TextBlock { Text = n.ToString(), Margin = new Thickness(9, 0, 0, 1), VerticalAlignment = VerticalAlignment.Center } } };
                System.Windows.Automation.AutomationProperties.SetName(b, n == 1 ? "One app" : n + " apps");
                b.Checked += (_, __) => {
                    if (cfg.Count == n) return;
                    int was = cfg.Count; cfg.Count = n; cfg.Save(); Arrange(); Say(Tip());
                    if (Motion) for (int i = was; i < n; i++) tiles[i].BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
                };
                row.Children.Add(b);
            }
        }
        static void Put(UIElement e, int[] s) { Grid.SetColumn(e, s[0]); Grid.SetRow(e, s[1]); Grid.SetColumnSpan(e, s[2]); Grid.SetRowSpan(e, s[3]); }

        void Arrange() {
            for (int i = 0; i < 4; i++) {
                var v = cfg.Shown(i) ? Visibility.Visible : Visibility.Collapsed; var dash = F<Rectangle>("D" + i);
                tiles[i].Visibility = dash.Visibility = v;
                if (cfg.Shown(i)) { Put(tiles[i], Spot(cfg.Count, i)); Put(dash, Spot(cfg.Count, i)); Paint(i); }
            }
        }

        /// Laptops with little height get the same window, just smaller.
        void FitSmallScreens() {
            double k = Math.Min(1, SystemParameters.WorkArea.Height / (w.Height - 30));
            if (k < 1) { F<Grid>("Root").LayoutTransform = new ScaleTransform(k, k); w.Width *= k; w.Height *= k; }
        }

        void Paint(int i) {
            var s = cfg.Slots[i]; string look = Art0(s); bool tall = Spot(cfg.Count, i)[3] == 2;
            if (s.Kind == "none") {
                var plus = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                plus.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M13,0 V26 M0,13 H26"), Stroke = Brushes.White, StrokeThickness = 4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, HorizontalAlignment = HorizontalAlignment.Center });
                plus.Children.Add(new TextBlock { Text = "Add something", Foreground = Brushes.White, FontSize = 16, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 9, 0, 0) });
                tiles[i].Background = B("#232E78"); tiles[i].Content = plus;
                System.Windows.Automation.AutomationProperties.SetName(tiles[i], "Empty. Add something"); return;
            }
            var g = new Grid { Margin = new Thickness(14, 12, 14, 12) };
            var label = new TextBlock { Text = s.Label, FontSize = tall ? 24 : 19, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Top };
            g.Children.Add(label);
            var art = Art(look); art.VerticalAlignment = VerticalAlignment.Bottom; art.HorizontalAlignment = HorizontalAlignment.Left;
            g.Children.Add(new Viewbox { Child = art, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, MaxHeight = tall ? (look == "chat" ? 150 : 90) : 62, Margin = new Thickness(0, 34, 0, 0) });
            tiles[i].Background = B(Tint(look)); tiles[i].Content = g;
            System.Windows.Automation.AutomationProperties.SetName(tiles[i], s.Label + ". Change");
        }

        static FrameworkElement Art(string look) {
            var c = new Canvas(); const string ink = "#0E1547";
            void Box(double x, double y, double ww, double h, double r, string fill) {
                var q = new Rectangle { Width = ww, Height = h, RadiusX = r, RadiusY = r, Fill = B(fill) }; Canvas.SetLeft(q, x); Canvas.SetTop(q, y); c.Children.Add(q);
            }
            if (look == "chat") { // a little conversation
                c.Width = 200; c.Height = 140;
                Box(70, 0, 130, 36, 16, ink); Box(86, 15, 74, 6, 3, "#FFB595");
                Box(0, 48, 166, 60, 16, "#FFFFFF"); Box(16, 62, 130, 6, 3, ink); Box(16, 75, 108, 6, 3, ink); Box(16, 88, 62, 6, 3, ink);
                Box(0, 122, 200, 18, 9, "#FFD6C4");
            } else if (look == "note") { // written lines and a cursor
                c.Width = 170; c.Height = 62;
                Box(0, 2, 150, 7, 3.5, ink); Box(0, 21, 120, 7, 3.5, ink); Box(0, 40, 64, 7, 3.5, ink); Box(72, 33, 4, 22, 2, "#2438E8");
            } else if (look == "music") { // sound bars
                c.Width = 170; c.Height = 62; double[] h = { 22, 44, 62, 36, 54, 28, 48, 60, 32, 18, 40, 26 };
                for (int i = 0; i < h.Length; i++) Box(i * 14, 62 - h[i], 8, h[i], 4, ink);
            } else {
                c.Width = 120; c.Height = 76; Box(0, 0, 120, 76, 10, ink); Box(5, 18, 110, 53, 6, "#FFFFFF"); Box(9, 7, 5, 5, 2.5, "#FFFFFF"); Box(18, 7, 5, 5, 2.5, "#FFFFFF");
            }
            return c;
        }

        // ---- the one tap ----
        public void RunQuiet() => Run(true);

        async void Run(bool quiet) {
            if (busy) return;
            var on = Enumerable.Range(0, 4).Where(cfg.Active).ToList();
            if (on.Count == 0) { Say("Tap the tile first and choose what goes there.", true); if (quiet) { w.Show(); w.Activate(); } return; }
            busy = true; ClosePicker(); F<StackPanel>("Layouts").IsEnabled = false;
            var go = F<Button>("Go"); go.Content = "Setting up\u2026";
            var names = on.Select(i => cfg.Slots[i].Label).ToList();
            Say("Opening " + (names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " and " + names.Last()) + ".");
            foreach (int i in on) Leave(i);
            var start = DateTime.UtcNow; List<int> bad;
            try {
                bad = await Task.Run(() => new Engine(cfg).Run((i, ok) => {
                    // let the tile finish leaving before it lands again
                    int wait = Motion ? (int)Math.Max(0, 240 + i * 90 - (DateTime.UtcNow - start).TotalMilliseconds) : 0;
                    Task.Delay(wait).ContinueWith(_ => app.Dispatcher.BeginInvoke((Action)(() => { if (ok) Land(i); })));
                }));
            } catch (Exception e) { bad = on; Config.Log(e); }
            await Task.Delay(Motion ? 420 : 0);
            busy = false; F<StackPanel>("Layouts").IsEnabled = true; go.Content = "Set up my screen";
            for (int i = 0; i < 4; i++) Land(i);
            if (bad.Count == 0) Say("All set. Everything is in its place.");
            else {
                Say((bad.Count == on.Count && on.Count > 1 ? "None of the apps opened. Try once more." : string.Join(" and ", bad.Select(i => cfg.Slots[i].Label)) + " didn't open. Tap the tile to pick something else."), true);
                if (quiet) { w.Show(); w.Activate(); }
            }
        }

        void Leave(int i) {
            tiles[i].IsHitTestVisible = false;
            if (!Motion) { tiles[i].Opacity = 0; return; }
            var t = (TranslateTransform)tiles[i].RenderTransform; var d = TimeSpan.FromMilliseconds(220); var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
            var p = i == 0 ? TranslateTransform.XProperty : TranslateTransform.YProperty;
            t.BeginAnimation(p, new DoubleAnimation(i == 0 ? -300 : i == 1 ? -170 : 170, d) { EasingFunction = ease });
            tiles[i].BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, d));
        }

        void Land(int i) {
            if (tiles[i].IsHitTestVisible) return;
            tiles[i].IsHitTestVisible = true;
            if (!Motion) { tiles[i].Opacity = 1; return; }
            var t = (TranslateTransform)tiles[i].RenderTransform; var d = TimeSpan.FromMilliseconds(380);
            var p = i == 0 ? TranslateTransform.XProperty : TranslateTransform.YProperty;
            t.BeginAnimation(p, new DoubleAnimation(0, d) { EasingFunction = new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut } });
            tiles[i].BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(120)));
        }

        // ---- Page Up ----
        void TakeShot() {
            try { Shot.Press(async (bmp, screen) => {
                try {
                    using (bmp) { Shot.Copy(bmp); string f = await Task.Run(() => Shot.Save(bmp)); Card.Show(f, screen); }
                } catch (Exception e) { Config.Log(e); tray.ShowBalloonTip(5000, "The screenshot didn't save", e.Message, WF.ToolTipIcon.Warning); }
            }); } catch (Exception e) { Config.Log(e); }
        }

        // ---- choosing what goes in a tile ----
        void Pick(int i) {
            picking = i;
            int c = cfg.Count;
            F<TextBlock>("PickTitle").Text = "What goes " + (c == 1 ? "on the screen" : i == 0 ? (c == 4 ? "top left" : "on the left") : i == 1 ? (c == 2 ? "on the right" : "top right") : i == 2 ? "bottom right" : "bottom left") + "?";
            var g = F<UniformGrid>("Choices"); g.Children.Clear();
            void Add(string kind, string text) {
                var b = new Button { Style = (Style)w.FindResource("Choice"), Content = text, Background = B("#232327") };
                var dot = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(5), Background = B(Tint(Art0(kind))), Margin = new Thickness(0, 1, 12, 0) };
                b.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { dot, new TextBlock { Text = text } } };
                b.Click += (_, __) => { if (kind == "app") PickApp(); else Use(kind, ""); };
                g.Children.Add(b);
            }
            Add("claude", "Claude in browser"); Add("claudeapp", "Claude app"); Add("notepad", "Notepad"); Add("onenote", "OneNote"); Add("spotify", "Spotify"); Add("app", "Another app\u2026");
            F<TextBox>("Url").Text = cfg.Slots[i].Kind == "web" ? cfg.Slots[i].Arg : "";
            var p = F<Grid>("Picker"); p.Visibility = Visibility.Visible;
            if (Motion) {
                var t = new TranslateTransform(); F<Border>("Sheet").RenderTransform = t;
                t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(40, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                p.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
            }
            ((Button)g.Children[0]).Focus();
        }

        void ClosePicker() { var p = F<Grid>("Picker"); if (!p.IsVisible) { p.Visibility = Visibility.Collapsed; return; } p.Visibility = Visibility.Collapsed; tiles[picking].Focus(); }
        void Use(string kind, string arg) { cfg.Slots[picking] = new Slot { Kind = kind, Arg = arg }; cfg.Save(); Paint(picking); ClosePicker(); Say(cfg.Slots[picking].Label + " will open there next time."); }

        void PickApp() {
            var d = new Microsoft.Win32.OpenFileDialog { Title = "Choose any app or file", Filter = "All files|*.*", DereferenceLinks = false, InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms) };
            if (d.ShowDialog(w) == true) UseFile(d.FileName);
        }

        void PickFile() {
            var c = cfg.Slots[picking]; string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var d = new Microsoft.Win32.OpenFileDialog { Title = "Choose any file", Filter = "All files|*.*", InitialDirectory = c.Kind == "file" ? System.IO.Path.GetDirectoryName(c.Arg) : docs };
            if (d.ShowDialog(w) == true) UseFile(d.FileName);
        }
        void UseFile(string f) { string x = System.IO.Path.GetExtension(f).ToLowerInvariant(); Use(x == ".exe" || x == ".lnk" ? "app" : "file", f); }

        void UseUrl() {
            string t = F<TextBox>("Url").Text.Trim();
            if (t.Length > 0 && !t.Contains("://")) t = "https://" + t;
            if (Uri.TryCreate(t, UriKind.Absolute, out var u) && (u.Scheme == "https" || u.Scheme == "http") && u.Host.Contains(".") && !t.Contains("\"") && !t.Contains(" ")) Use("web", u.AbsoluteUri);
            else { F<TextBlock>("UrlErr").Visibility = Visibility.Visible; F<TextBox>("Url").Focus(); }
        }
    }
}
