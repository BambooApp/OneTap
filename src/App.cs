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
            AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception x) Config.Log(x); };
            if (args.Contains("--selftest")) { new UI(new Application(), true); return 77; }
            if (Updater.HandOver(args)) return 0;
            bool go = args.Contains("--go"), tray = args.Contains("--tray");
            bool first;
            using (var one = new Mutex(false, "OneTap.Running"))
            using (var sGo = new EventWaitHandle(false, EventResetMode.AutoReset, "OneTap.Go"))
            using (var sShow = new EventWaitHandle(false, EventResetMode.AutoReset, "OneTap.Show")) {
                // After an update the old copy needs a moment to close.
                try { first = one.WaitOne(args.Contains("--updated") ? 10000 : 0); } catch (AbandonedMutexException) { first = true; }
                if (!first) { Native.AllowSetForegroundWindow(-1); (go ? sGo : sShow).Set(); return 0; } // already running: just tell it
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                // From the very first moment, waiting code comes back to this thread, where the windows live.
                SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(app.Dispatcher));
                app.DispatcherUnhandledException += (_, e) => { Config.Log(e.Exception); e.Handled = true; }; // one fault never takes the app down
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
            grips = new[] { F<Thumb>("GX"), F<Thumb>("GL"), F<Thumb>("GR") };
            BuildLayouts(); FitSmallScreens();

            hwnd = new WindowInteropHelper(w).EnsureHandle();
            int round = 1; // the window draws its own corners
             Native.DwmSetWindowAttribute(hwnd, 33, ref round, 4);
            HwndSource.FromHwnd(hwnd).AddHook(Hook);
            F<TextBlock>("Ver").Text = Updater.Nice(Updater.Mine);
            if (test) {
                foreach (var x in new[] { "card.xaml", "draw.xaml", "rec.xaml", "music.xaml", "musicrow.xaml", "clips.xaml", "ask.xaml", "todo.xaml", "toast.xaml" }) using (var s = asm.GetManifestResourceStream(x)) XamlReader.Load(s);
                Refresh(); return;
            }
            Undo.Load();
            F<Grid>("Bar").MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) w.DragMove(); };
            w.Deactivated += (_, __) => { if (!rising) w.Topmost = false; }; // on top until you click something else
            // Settings drop down under their button. A click anywhere else, or Esc, puts them away.
            var drop = F<Grid>("Drop"); void Drop(bool on) {
                drop.Visibility = on ? Visibility.Visible : Visibility.Collapsed; if (!on || !SystemParameters.ClientAreaAnimation) return; var t = new TranslateTransform(); F<Border>("DropCard").RenderTransform = t;
                t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-14, 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } }); drop.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(130)));
            }
            F<Button>("Gear").Click += (_, __) => Drop(true); F<Border>("DropCard").MouseLeftButtonDown += (_, e) => e.Handled = true; drop.MouseLeftButtonDown += (_, e) => { Drop(false); e.Handled = true; }; w.Deactivated += (_, __) => Drop(false);
            w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && drop.IsVisible) { Drop(false); F<Button>("Gear").Focus(); e.Handled = true; } };
            F<Button>("Min").Click += (_, __) => w.WindowState = WindowState.Minimized;
            F<Button>("Close").Click += (_, __) => Hide();
            w.Closing += (_, e) => { e.Cancel = true; Hide(); };
            F<Button>("Go").Click += (_, __) => Run(false);
            F<Button>("Back").Click += (_, __) => PutBack();
            HookGrips();
            System.Windows.Automation.AutomationProperties.SetName(F<Button>("Back"), "Put it back");
            F<Button>("NameClose").Click += (_, __) => CloseNamer(); F<Rectangle>("Shade2").MouseLeftButtonDown += (_, __) => CloseNamer();
            F<Button>("NameOk").Click += (_, __) => NameDone(F<TextBox>("NameBox").Text); F<TextBox>("NameBox").KeyDown += (_, e) => { if (e.Key == Key.Enter) NameDone(F<TextBox>("NameBox").Text); };
            F<Button>("NameDel").Click += (_, __) => DeleteSetup();
            for (int i = 0; i < 4; i++) { int n = i; tiles[i].Click += (_, __) => { if (!busy) Pick(n); }; tiles[i].RenderTransform = new TranslateTransform(); }

            var auto = F<CheckBox>("Auto"); auto.IsChecked = Config.StartsWithWindows;
            auto.Click += (_, __) => Try(() => Config.StartsWithWindows = auto.IsChecked == true);
            var keep = F<CheckBox>("Keep"); keep.IsChecked = cfg.Reuse;
            keep.Click += (_, __) => { cfg.Reuse = keep.IsChecked == true; cfg.Save(); Say(cfg.Reuse ? "I'll use tabs, notes and apps you already have open." : "I'll open new windows every time."); };
            Native.RegisterHotKey(hwnd, 2, 0x4000, 0x21); // also covers programs running as administrator
            PageUpKey.Start(() => app.Dispatcher.BeginInvoke((Action)TakeShot), () => app.Dispatcher.BeginInvoke((Action)Shot.Cancel));
            Icons.Load(cfg.Setups.SelectMany(u => u.Slots).ToArray()); clips = new Clips(w, hwnd); todo = new Todo(clips); music = new Music(cfg, () => F<CheckBox>("MusicOn").IsChecked = cfg.Music);
            var mus = F<CheckBox>("MusicOn"); mus.IsChecked = cfg.Music; if (cfg.Music) music.Start();
            mus.Click += (_, __) => { cfg.Music = mus.IsChecked == true; cfg.Save(); if (cfg.Music) { music.Start(); Say("Play a song and the bar shows up. Drag it anywhere."); } else { music.Stop(); Say("Music bar is off."); } };
            F<Button>("QShot").Click += async (_, __) => { w.Hide(); await Task.Delay(250); TakeShot(); };
            F<Button>("QClip").Click += (_, __) => { w.Hide(); clips.Toggle(); }; F<Button>("QList").Click += (_, __) => { w.Hide(); todo.Toggle(); }; F<Button>("QAsk").Click += (_, __) => { w.Hide(); Ask.Toggle(clips); };
            Native.RegisterHotKey(hwnd, 18, 0x4003, 0x56); Native.RegisterHotKey(hwnd, 19, 0x4003, 0x42); Native.RegisterHotKey(hwnd, 20, 0x4003, 0x4D); Native.RegisterHotKey(hwnd, 21, 0x4003, 0x4E);
            Try(() => { if (!File.Exists(Config.DesktopIcon)) Config.AddDesktopIcon(); }); // always there, never asked about

            F<Button>("PickClose").Click += (_, __) => ClosePicker();
            F<Rectangle>("Shade").MouseLeftButtonDown += (_, __) => ClosePicker();
            w.PreviewKeyDown += (_, e) => {
                int num = e.Key >= Key.D1 && e.Key <= Key.D6 ? e.Key - Key.D1 : e.Key >= Key.NumPad1 && e.Key <= Key.NumPad6 ? e.Key - Key.NumPad1 : -1;
                if (num >= 0 && num < cfg.Setups.Count && Keyboard.Modifiers == ModifierKeys.None && !F<Grid>("Picker").IsVisible && !F<Grid>("Namer").IsVisible) { RunSetup(num); e.Handled = true; return; } if (e.Key == Key.Escape && F<Grid>("Picker").IsVisible) { ClosePicker(); e.Handled = true; } else if (e.Key == Key.Escape && F<Grid>("Namer").IsVisible) { CloseNamer(); e.Handled = true; } };
            F<Button>("UseFile").Click += (_, __) => PickFile();
            for (int i = 0; i < 4; i++) {
                int n = i; tiles[i].AllowDrop = true;
                tiles[i].DragOver += (_, e) => { e.Effects = !busy && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None; e.Handled = true; };
                tiles[i].Drop += (_, e) => { if (!busy && e.Data.GetData(DataFormats.FileDrop) is string[] f && f.Length > 0 && File.Exists(f[0])) { picking = n; UseFile(f[0]); } };
            }
            F<Button>("UseUrl").Click += (_, __) => UseUrl();
            F<TextBox>("Url").KeyDown += (_, e) => { if (e.Key == Key.Enter) UseUrl(); };
            F<TextBox>("Url").TextChanged += (_, __) => { F<TextBlock>("UrlErr").Visibility = Visibility.Collapsed; F<UIElement>("UrlGhost").Visibility = F<TextBox>("Url").Text == "" ? Visibility.Visible : Visibility.Collapsed; };
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, __) => app.Dispatcher.BeginInvoke((Action)Refresh);

            tray = new WF.NotifyIcon { Text = "Sunday: click to set up your screen", Visible = true };
            using (var s = asm.GetManifestResourceStream("onetap.ico")) tray.Icon = new System.Drawing.Icon(s, WF.SystemInformation.SmallIconSize);
            tray.MouseClick += (_, e) => { if (e.Button == WF.MouseButtons.Left) RunQuiet(); };
            var m = new WF.ContextMenuStrip();
            void Fill() {
                m.Items.Clear();
                for (int i = 0; i < cfg.Setups.Count; i++) { int n = i; m.Items.Add(new WF.ToolStripMenuItem(cfg.Setups.Count == 1 ? "Set up my screen" : cfg.Setups[i].Name, null, (_, __) => RunSetup(n)) { ShortcutKeyDisplayString = i == 0 ? "" : "Ctrl+Alt+" + (i + 1), Checked = cfg.Setups.Count > 1 && i == cfg.At }); }
                if (Undo.Any) m.Items.Add(new WF.ToolStripMenuItem("Put it back", null, (_, __) => PutBack()) { ShortcutKeyDisplayString = "Ctrl+Alt+0" });
                m.Items.Add(new WF.ToolStripSeparator());
                if (Recorder.Active) m.Items.Add("Stop filming", null, (_, __) => Recorder.Stop());
                else m.Items.Add(new WF.ToolStripMenuItem("Take a picture or video", null, async (_, __) => { await Task.Delay(250); TakeShot(); }) { ShortcutKeyDisplayString = "Page Up" });
                m.Items.Add(new WF.ToolStripMenuItem("Things you copied", null, (_, __) => clips.Toggle()) { ShortcutKeyDisplayString = "Ctrl+Alt+V" }); m.Items.Add(new WF.ToolStripMenuItem("My list", null, (_, __) => todo.Toggle()) { ShortcutKeyDisplayString = "Ctrl+Alt+N" }); m.Items.Add(new WF.ToolStripMenuItem("Ask Bamboo", null, (_, __) => Ask.Toggle(clips)) { ShortcutKeyDisplayString = "Ctrl+Alt+B" });
                m.Items.Add(new WF.ToolStripMenuItem(cfg.Music && !cfg.MusicSmall ? "Hide the music bar" : "Show the music bar", null, (_, __) => music.Flip()) { ShortcutKeyDisplayString = "Ctrl+Alt+M" });
                m.Items.Add(new WF.ToolStripMenuItem("Open Sunday", null, (_, __) => Show()) { ShortcutKeyDisplayString = "Ctrl+Alt+1" });
                m.Items.Add("Quit", null, (_, __) => app.Shutdown());
            }
            m.Opening += (_, e) => { Fill(); e.Cancel = false; }; Fill();
            tray.ContextMenuStrip = m;
            Refresh(); HotKeys();
            if (cfg.LastVersion != Updater.Mine.ToString()) { news = cfg.LastVersion != ""; cfg.LastVersion = Updater.Mine.ToString(); cfg.Save(); }
            KeepUpdated();
        }

        Clips clips; Todo todo; Music music; bool news;
        async void KeepUpdated() {
            await Task.Delay(1500); // let the window appear first
            while (true) {
                lastCheck = DateTime.UtcNow; look = false;
                ready = await Task.Run(() => Updater.Check());
                if (ready != null) break;
                // every 5 minutes, and whenever the window is opened
                while (DateTime.UtcNow - lastCheck < TimeSpan.FromMinutes(5) && !(look && DateTime.UtcNow - lastCheck > TimeSpan.FromSeconds(20))) await Task.Delay(500);
            }
            // Switch straight away, unless something is in the middle of happening. A picker left open behind other apps is not.
            while (busy || dragging || Shot.Active || Recorder.Active || Draw.Active || Ask.Active || clips.Open || todo.Busy || Native.ProcOf(Paste.Front()).StartsWith("onetap") && (F<Grid>("Picker").IsVisible || F<Grid>("Namer").IsVisible)) await Task.Delay(300);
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

        public void Dispose() { Recorder.Finish(); tray.Visible = false; tray.Dispose(); for (int i = 2; i < 22; i++) Native.UnregisterHotKey(hwnd, i); }
        IntPtr Hook(IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled) { if (msg == 0x31D) clips?.Changed(); if (msg == 0x312) { handled = true; int id = wp.ToInt32(); if (id == 2) TakeShot(); else if (id == 10) PutBack(); else if (id == 11) Summon(); else if (id == 18) clips.Toggle(); else if (id == 19) Ask.Toggle(clips); else if (id == 20) music.Flip(); else if (id == 21) todo.Toggle(); else RunSetup(id - 11); } return IntPtr.Zero; }

        public void Show() { look = true; int h = DateTime.Now.Hour; F<TextBlock>("Hello").Text = h < 5 || h >= 18 ? "Good evening" : h < 12 ? "Good morning" : "Good afternoon"; Refresh(); if (news) { news = false; Say("Updated to version " + Updater.Nice(Updater.Mine) + "."); } w.Show(); if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal; w.Topmost = true; w.Activate(); F<Button>("Go").Focus(); }

        /// Ctrl + Alt + 1: Sunday comes up over everything. Again, and it goes away.
        async void Summon() {
            if (w.IsActive && w.IsVisible) { Hide(); return; }
            Show(); rising = true;
            for (int i = 0; i < 6 && w.IsVisible && !busy; i++) { // above other always-on-top windows too, even if they push back
                w.Topmost = true; Native.SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, 0x3); if (!w.IsActive) { Native.SetForegroundWindow(hwnd); w.Activate(); }
                await Task.Delay(50);
            }
            rising = false; if (busy) w.Topmost = false;
        }
        bool rising;

        void Hide() {
            ClosePicker(); CloseNamer(); w.Hide();
            if (cfg.ToldAboutTray) return;
            cfg.ToldAboutTray = true; cfg.Save();
            tray.ShowBalloonTip(6000, "Sunday is still ready", "Press Ctrl + Alt + 1 to open it. Click this icon to set up your screen.", WF.ToolTipIcon.None);
        }

        void Say(string s, bool bad = false) { var t = F<TextBlock>("Status"); t.Text = s; t.Foreground = bad ? B("#FFC46B") : B("#A7A7AD"); }
        void Try(Action a) { try { a(); } catch (Exception e) { Say("Windows didn't allow that: " + e.Message, true); } }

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
            BuildSetups(); Arrange();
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

        // ---- saved setups ----
        void BuildSetups() {
            var row = F<StackPanel>("Setups"); row.Children.Clear();
            for (int i = 0; i < cfg.Setups.Count; i++) {
                int n = i; bool here = i == cfg.At; var name = new TextBlock { Text = cfg.Setups[i].Name };
                var b = new RadioButton { Style = (Style)w.FindResource("Set"), IsChecked = here, GroupName = "set", Content = name, ToolTip = here ? "Tap to rename or delete" : (i == 0 ? "Press 1 here to set it up" : "Ctrl + Alt + " + (i + 1) + " sets it up right away") };
                if (here) {
                    var pen = new System.Windows.Shapes.Path { Data = Geometry.Parse("M1,12 L2,8.6 L9,1.6 L11.4,4 L4.4,11 Z"), Stroke = B("#0B0B0C"), StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round, Margin = new Thickness(9, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center, Opacity = 0.65 };
                    b.Content = null; b.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { name, pen } };
                }
                System.Windows.Automation.AutomationProperties.SetName(b, cfg.Setups[i].Name + (here ? ". Rename or delete" : ""));
                b.Click += (_, __) => { if (busy) return; if (n == cfg.At) OpenNamer(false); else GoTo(n); };
                row.Children.Add(b);
            }
            if (cfg.Setups.Count < Config.Most) {
                var add = new Button { Style = (Style)w.FindResource("Quiet"), Content = cfg.Setups.Count < 3 ? "+  New setup" : "+", Margin = new Thickness(4, 0, 4, 0), Padding = new Thickness(0), ToolTip = "Save another screen, like Study or Work" };
                System.Windows.Automation.AutomationProperties.SetName(add, "New setup"); add.Click += (_, __) => { if (!busy) OpenNamer(true); }; row.Children.Add(add);
            }
        }

        void GoTo(int n) {
            cfg.At = n; cfg.Save(); Refresh(); Say(cfg.Now.Name + " is ready. Press the button to set it up.");
            if (Motion) for (int i = 0; i < cfg.Count; i++) tiles[i].BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180 + i * 60)));
        }
        void RunSetup(int n) { if (busy || n < 0 || n >= cfg.Setups.Count) return; if (n != cfg.At) { cfg.At = n; cfg.Save(); Refresh(); } Run(true); }

        void HotKeys() {
            for (int i = 0; i <= Config.Most; i++) Native.UnregisterHotKey(hwnd, 10 + i);
            Native.RegisterHotKey(hwnd, 11, 0x4003, 0x31); // opens Sunday
            for (int i = 1; i < cfg.Setups.Count; i++) Native.RegisterHotKey(hwnd, 11 + i, 0x4003, (uint)(0x31 + i));
            if (Undo.Any) Native.RegisterHotKey(hwnd, 10, 0x4003, 0x30);
            F<Button>("Back").Visibility = Undo.Any ? Visibility.Visible : Visibility.Collapsed; F<Button>("Go").Width = Undo.Any ? 270 : 300;
        }

        bool making; bool sure;
        void OpenNamer(bool fresh) {
            making = fresh; sure = false; var ideas = F<UniformGrid>("Ideas"); ideas.Children.Clear();
            F<TextBlock>("NameTitle").Text = fresh ? "New setup" : "Edit " + cfg.Now.Name;
            F<TextBlock>("NameHelp").Text = fresh ? "It starts as a copy of this screen. Then tap the tiles to change it." : "Changes to tiles, sizes and screen are saved by themselves.";
            if (fresh) foreach (var idea in new[] { "Study", "Work", "Chill", "Gaming" }.Where(x => cfg.Setups.All(u => u.Name != x))) {
                var b = new Button { Style = (Style)w.FindResource("Choice"), Content = idea, Background = B("#232327") }; b.Click += (_, __) => NameDone(idea); ideas.Children.Add(b);
            }
            ideas.Visibility = ideas.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            F<TextBlock>("NameLabel").Text = fresh && ideas.Children.Count > 0 ? "Or your own name" : "Name"; F<Button>("NameOk").Content = fresh ? "Create" : "Save name";
            F<TextBox>("NameBox").Text = fresh ? "" : cfg.Now.Name; var del = F<Button>("NameDel"); del.Content = "Delete this setup"; del.Visibility = !fresh && cfg.Setups.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            var p = F<Grid>("Namer"); p.Visibility = Visibility.Visible; if (Motion) p.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
            if (fresh && ideas.Children.Count > 0) ((Button)ideas.Children[0]).Focus(); else { F<TextBox>("NameBox").Focus(); F<TextBox>("NameBox").SelectAll(); }
        }
        void CloseNamer() => F<Grid>("Namer").Visibility = Visibility.Collapsed;
        void NameDone(string name) {
            name = name.Trim(); if (name == "") { F<TextBox>("NameBox").Focus(); return; }
            if (making) { cfg.Setups.Add(cfg.Now.Copy(name)); cfg.At = cfg.Setups.Count - 1; } else cfg.Now.Name = name;
            cfg.Save(); CloseNamer(); Refresh(); HotKeys(); if (making) Say(name + " is saved. Tap the tiles to change what opens."); F<Button>("Go").Focus();
        }
        void DeleteSetup() {
            if (!sure) { sure = true; F<Button>("NameDel").Content = "Tap again to delete " + cfg.Now.Name; return; }
            string name = cfg.Now.Name; cfg.Setups.RemoveAt(cfg.At); cfg.At = Math.Max(0, cfg.At - 1); cfg.Save(); CloseNamer(); Refresh(); HotKeys(); Say(name + " is deleted.");
        }

        async void PutBack() {
            if (busy || !Undo.Any) return; busy = true;
            try { await Task.Run(() => Undo.PutBack()); Say("Everything is back where it was."); } catch (Exception e) { Config.Log(e); }
            busy = false; HotKeys();
        }

        // ---- dragging the lines between tiles ----
        Thumb[] grips; bool dragging;
        void HookGrips() {
            for (int i = 0; i < 3; i++) {
                int k = i; var g = grips[i];
                g.DragStarted += (_, __) => dragging = true;
                g.DragDelta += (_, __) => { var p = Mouse.GetPosition(F<Grid>("Stage")); Split(k, k == 0 ? p.X / F<Grid>("Stage").Width : p.Y / F<Grid>("Stage").Height, true); };
                g.DragCompleted += (_, __) => { dragging = false; cfg.Save(); };
                g.MouseDoubleClick += (_, e) => { Split(k, .5, false); cfg.Save(); e.Handled = true; };
                g.KeyDown += (_, e) => { int d = e.Key == Key.Left || e.Key == Key.Up ? -1 : e.Key == Key.Right || e.Key == Key.Down ? 1 : 0; if (d == 0) return; Split(k, (k == 0 ? cfg.Now.X : k == 1 ? cfg.Now.L : cfg.Now.R) + d * .05, false); cfg.Save(); e.Handled = true; };
            }
        }
        void Split(int k, double v, bool snap) {
            if (busy) return; v = Math.Max(.2, Math.Min(.8, v));
            if (snap) foreach (double s in new[] { .25, 1 / 3.0, .5, 2 / 3.0, .75 }) if (Math.Abs(v - s) < .018) v = s;
            if (k == 0) cfg.Now.X = v; else if (k == 1) cfg.Now.L = v; else cfg.Now.R = v;
            Arrange(); int a = (int)Math.Round(v * 100); Say((k == 0 ? "Left " : "Top ") + a + "%, " + (k == 0 ? "right " : "bottom ") + (100 - a) + "%");
        }

        readonly List<RadioButton> lays = new List<RadioButton>();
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
                row.Children.Add(b); lays.Add(b);
            }
        }
        static void Put(UIElement e, int[] s) { Grid.SetColumn(e, s[0]); Grid.SetRow(e, s[1]); Grid.SetColumnSpan(e, s[2]); Grid.SetRowSpan(e, s[3]); }

        /// Where tile i sits on the little monitor, 0 to 1.
        Rect Place(int i) {
            int n = cfg.Count; double x = n == 1 ? 1 : cfg.Now.X, l = n == 4 ? cfg.Now.L : 1, t = n >= 3 ? cfg.Now.R : 1;
            return i == 0 ? new Rect(0, 0, x, l) : i == 1 ? new Rect(x, 0, 1 - x, t) : i == 2 ? new Rect(x, t, 1 - x, 1 - t) : new Rect(0, l, x, 1 - l);
        }

        void Arrange() {
            var stage = F<Grid>("Stage"); double sw = stage.Width, sh = stage.Height; int n = cfg.Count;
            lays[n - 1].IsChecked = true;
            for (int i = 0; i < 4; i++) {
                var dash = F<Rectangle>("D" + i); tiles[i].Visibility = dash.Visibility = cfg.Shown(i) ? Visibility.Visible : Visibility.Collapsed;
                if (!cfg.Shown(i)) continue;
                var p = Place(i);
                foreach (var e in new FrameworkElement[] { tiles[i], dash }) {
                    double gap = e == dash ? 3 : 2; e.HorizontalAlignment = HorizontalAlignment.Left; e.VerticalAlignment = VerticalAlignment.Top;
                    e.Margin = new Thickness(p.X * sw + gap, p.Y * sh + gap, 0, 0); e.Width = Math.Max(1, p.Width * sw - 2 * gap); e.Height = Math.Max(1, p.Height * sh - 2 * gap);
                }
                Paint(i);
            }
            void Grip(int k, bool on, double x, double y, double ww, double h, Thickness pad) { var g = grips[k]; g.Visibility = on ? Visibility.Visible : Visibility.Collapsed; g.Width = ww; g.Height = h; g.Padding = pad; g.Margin = new Thickness(x - ww / 2, y - h / 2, 0, 0); }
            double gx = cfg.Now.X * sw;
            Grip(0, n > 1, gx, sh / 2, 22, 52, new Thickness(6.5, 6, 6.5, 6));
            Grip(1, n == 4, gx / 2, cfg.Now.L * sh, 52, 22, new Thickness(6, 6.5, 6, 6.5));
            Grip(2, n >= 3, gx + (sw - gx) / 2, cfg.Now.R * sh, 52, 22, new Thickness(6, 6.5, 6, 6.5));
        }

        /// Laptops with little height get the same window, just smaller.
        void FitSmallScreens() {
            double k = Math.Min(1, SystemParameters.WorkArea.Height / (w.Height - 30));
            if (k < 1) { F<Grid>("Root").LayoutTransform = new ScaleTransform(k, k); w.Width *= k; w.Height *= k; }
        }

        void Paint(int i) {
            var s = cfg.Slots[i]; string look = Art0(s); bool tall = Place(i).Height > .75;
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
            busy = true; w.Topmost = false; ClosePicker(); CloseNamer(); Lock(true);
            var go = F<Button>("Go"); go.Content = "Setting up\u2026";
            var names = on.Select(i => cfg.Slots[i].Label).ToList();
            Say("Opening " + (names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " and " + names.Last()) + ".");
            foreach (int i in on) Leave(i);
            var start = DateTime.UtcNow; List<int> bad; var engine = new Engine(cfg);
            try {
                bad = await Task.Run(() => engine.Run((i, ok) => {
                    // let the tile finish leaving before it lands again
                    int wait = Motion ? (int)Math.Max(0, 240 + i * 90 - (DateTime.UtcNow - start).TotalMilliseconds) : 0;
                    Task.Delay(wait).ContinueWith(_ => app.Dispatcher.BeginInvoke((Action)(() => { if (ok) Land(i); })));
                }));
            } catch (Exception e) { bad = on; Config.Log(e); }
            await Task.Delay(Motion ? 420 : 0);
            busy = false; Lock(false); HotKeys(); go.Content = "Set up my screen";
            for (int i = 0; i < 4; i++) Land(i);
            if (bad.Count == 0) Say(engine.TooBig.Count == 0 ? "All set. Everything is in its place." : "All set. " + (cfg.Slots[engine.TooBig[0]].Kind == "spotify" ? "Spotify can't go smaller while it's open. Quit it and press again for your exact size." : cfg.Slots[engine.TooBig[0]].Label + " can't be that small, so it got a bit more room."));
            else {
                Say((bad.Count == on.Count && on.Count > 1 ? "None of the apps opened. Try once more." : string.Join(" and ", bad.Select(i => cfg.Slots[i].Label)) + " didn't open. Tap the tile to pick something else."), true);
                if (quiet) { w.Show(); w.Activate(); }
            }
        }

        void Lock(bool on) { F<StackPanel>("Layouts").IsEnabled = F<StackPanel>("Setups").IsEnabled = F<StackPanel>("Screens").IsEnabled = !on; foreach (var g in grips) g.Opacity = on ? 0 : 1; }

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
            if (Recorder.Active) { Recorder.Stop(); return; } // Page Up again ends the filming
            try { Shot.Press(async (bmp, screen, film) => {
                try {
                    if (film is RECT area) {
                        await Task.Delay(120); // let the frozen picture disappear first
                        Recorder.Start(area, screen, (f, first, s) => { try { Shot.CopyFile(f); } catch (Exception e) { Config.Log(e); } using (first) Card.Show(f, s, first); },
                            e => tray.ShowBalloonTip(5000, "The video didn't save", e.Message, WF.ToolTipIcon.Warning));
                    } else using (bmp) { Shot.Copy(bmp); string f = await Task.Run(() => Shot.Save(bmp)); Card.Show(f, screen); }
                } catch (Exception e) { Config.Log(e); tray.ShowBalloonTip(5000, "That didn't save", e.Message, WF.ToolTipIcon.Warning); }
            }); } catch (Exception e) { Config.Log(e); }
        }

        // ---- choosing what goes in a tile ----
        void Pick(int i) {
            picking = i;
            int c = cfg.Count;
            F<TextBlock>("PickTitle").Text = "What goes " + (c == 1 ? "on the screen" : i == 0 ? (c == 4 ? "top left" : "on the left") : i == 1 ? (c == 2 ? "on the right" : "top right") : i == 2 ? "bottom right" : "bottom left") + "?";
            var g = F<UniformGrid>("Choices"); g.Children.Clear();
            var now = cfg.Slots[i]; string is_ = Same(now); Button chosen = null;
            void Add(string kind, string text) {
                var pic = new Grid { Width = 58, Height = 58, HorizontalAlignment = HorizontalAlignment.Center }; string own = kind == "app" && is_ == "app" ? now.Arg : kind == "claude" ? "claudeapp" : kind; var logo = Icons.Of(own);
                if (logo != null) { var im = new Image { Source = logo, Stretch = Stretch.Uniform }; RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality); pic.Children.Add(im); }
                else pic.Children.Add(new Border { CornerRadius = new CornerRadius(17), Background = kind == "app" ? B("#34343A") : B(Tint(Art0(kind))), Child = new System.Windows.Shapes.Path { Data = Geometry.Parse(kind == "app" ? "M8,0 V16 M0,8 H16" : "M1,3 H17 V15 H1 Z M1,7 H17"), Stroke = kind == "app" ? Brushes.White : B("#0E1445"), StrokeThickness = 2.4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
                // Claude twice: the one in the browser carries the browser's own logo on its corner.
                if (kind == "claude" && Icons.Of("browser") is ImageSource br) { var im = new Image { Source = br, Width = 20, Height = 20 }; RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality); pic.Children.Add(new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = Brushes.White, Child = im, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, -8, -6) }); }
                var b = new Button { Style = (Style)w.FindResource("App"), Padding = new Thickness(6, 20, 6, 15), Content = new StackPanel { Children = { pic, new TextBlock { Text = kind == "app" && is_ == "app" ? now.Label : text, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(2, 12, 2, 0) } } } };
                System.Windows.Automation.AutomationProperties.SetName(b, text); if (is_ == kind) { b.Tag = "on"; chosen = b; } b.Click += (_, __) => { if (kind == "app") PickApp(); else Use(kind, ""); }; g.Children.Add(b);
            }
            Add("claudeapp", "Claude app"); Add("claude", "Claude in browser"); Add("chrome", "Chrome"); Add("spotify", "Spotify"); Add("notepad", "Notepad"); Add("app", "Another app");
            bool file = now.Kind == "file", web = now.Kind == "web"; if (file) chosen = F<Button>("UseFile"); F<Button>("UseFile").Tag = file ? "on" : null; F<TextBlock>("FileNow").Text = file ? System.IO.Path.GetFileName(now.Arg) : "A note, Word, PDF, anything";
            F<Border>("UrlBox").BorderBrush = web ? B("#1ED760") : Brushes.Transparent; F<TextBox>("Url").Text = web ? now.Arg : "";
            var p = F<Grid>("Picker"); p.Visibility = Visibility.Visible;
            if (Motion) {
                var t = new TranslateTransform(); F<Border>("Sheet").RenderTransform = t;
                t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(40, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                p.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
            }
            (chosen ?? (Button)g.Children[0]).Focus();
        }
        /// Chrome or Spotify you once picked by hand is the same Chrome and Spotify.
        static string Same(Slot s) {
            if (s.Kind != "app") return s.Kind; string f = s.Arg.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? Shortcut.Target(s.Arg) : s.Arg;
            switch (System.IO.Path.GetFileNameWithoutExtension(f).ToLowerInvariant()) { case "chrome": return "chrome"; case "spotify": return "spotify"; case "notepad": return "notepad"; case "claude": return "claudeapp"; default: return "app"; }
        }

        void ClosePicker() { var p = F<Grid>("Picker"); if (!p.IsVisible) { p.Visibility = Visibility.Collapsed; return; } p.Visibility = Visibility.Collapsed; tiles[picking].Focus(); }
        void Use(string kind, string arg) { if (kind == "app") Icons.Load(new Slot { Kind = kind, Arg = arg }); cfg.Slots[picking] = new Slot { Kind = kind, Arg = arg }; cfg.Save(); Paint(picking); ClosePicker(); Say(cfg.Slots[picking].Label + " will open there next time."); }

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
