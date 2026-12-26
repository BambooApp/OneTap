using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace OneTap {
    /// The last 50 things you copied: words, pictures and files. Kept on this PC only, sealed to your Windows account.
    class Clips {
        public class Clip { public char Kind; public string Text = ""; public byte[] Data; public string Id; public DateTime When; }
        [DllImport("user32")] static extern bool AddClipboardFormatListener(IntPtr h);
        [DllImport("user32")] static extern uint GetClipboardSequenceNumber();

        const int Most = 50; static readonly string Dir = Path.Combine(Config.Dir, "copied");
        public readonly List<Clip> All = new List<Clip>(); public static int Quiet; // our own short-lived copies are not history
        readonly Window owner; Popup2 open;

        public Clips(Window o, IntPtr h) { owner = o; Load(); AddClipboardFormatListener(h); }
        public bool Open => open != null;

        // ---- hearing what is copied ----
        uint seen; bool reading; public Action<string> Words;
        public async void Changed() {
            if (Quiet > 0 || reading) return; reading = true;
            try {
                do { seen = GetClipboardSequenceNumber(); await Task.Delay(90); if (Quiet > 0) return; await Take(); } while (seen != GetClipboardSequenceNumber());
            } catch (Exception e) when (e is COMException || e is ExternalException || e is OutOfMemoryException || e is NotSupportedException || e is IOException || e is ArgumentException) { } finally { reading = false; }
        }

        async Task Take() {
            IDataObject d = null; for (int i = 0; i < 6 && d == null; i++) try { d = Clipboard.GetDataObject(); } catch (COMException) { await Task.Delay(60); }
            if (d == null) return;
            // Password managers mark what should not be remembered. Respect it.
            foreach (var f in new[] { "ExcludeClipboardContentFromMonitorProcessing", "Clipboard Viewer Ignore" }) if (d.GetDataPresent(f)) return;
            if (d.GetDataPresent("CanIncludeInClipboardHistory") && d.GetData("CanIncludeInClipboardHistory") is MemoryStream can && can.Length > 0 && can.ToArray().All(b => b == 0)) return;
            if (d.GetDataPresent(DataFormats.FileDrop) && d.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0) { Add('f', string.Join("\n", files), null); return; }
            if (d.GetDataPresent(DataFormats.UnicodeText) && d.GetData(DataFormats.UnicodeText) is string s && s.Trim() != "") { if (s.Length <= 400000) Add('t', s, null); Words?.Invoke(s); return; }
            byte[] png = d.GetDataPresent("PNG") && d.GetData("PNG") is MemoryStream m ? m.ToArray() : null;
            if (png == null && Clipboard.ContainsImage()) {
                var src = Clipboard.GetImage(); if (src == null) return; var flat = new FormatConvertedBitmap(src, PixelFormats.Bgr24, null, 0); flat.Freeze();
                png = await Task.Run(() => { var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(flat)); using (var o = new MemoryStream()) { e.Save(o); return o.ToArray(); } });
            }
            if (png != null && png.Length < 60000000) Add('p', "", png);
        }

        void Add(char kind, string text, byte[] data) {
            string id; using (var h = SHA256.Create()) id = kind + BitConverter.ToString(h.ComputeHash(data ?? Encoding.UTF8.GetBytes(text)), 0, 12).Replace("-", "");
            var c = All.FirstOrDefault(x => x.Id == id); if (c != null) All.Remove(c); else c = new Clip { Kind = kind, Text = text, Data = data, Id = id };
            c.When = DateTime.Now; All.Insert(0, c); Keep(c); while (All.Count > Most) Remove(All[All.Count - 1]);
        }

        // ---- on disk, sealed ----
        void Keep(Clip c) => Task.Run(() => { try { Directory.CreateDirectory(Dir); var body = c.Data ?? Encoding.UTF8.GetBytes(c.Text); File.WriteAllBytes(Path.Combine(Dir, c.Id), ProtectedData.Protect(body, null, DataProtectionScope.CurrentUser)); } catch (Exception e) when (e is IOException || e is CryptographicException || e is UnauthorizedAccessException) { } });
        void Load() {
            try {
                if (!Directory.Exists(Dir)) return;
                foreach (var f in new DirectoryInfo(Dir).GetFiles().OrderByDescending(x => x.LastWriteTime).Take(Most)) try {
                    var b = ProtectedData.Unprotect(File.ReadAllBytes(f.FullName), null, DataProtectionScope.CurrentUser); char k = f.Name[0];
                    All.Add(new Clip { Kind = k, Id = f.Name, When = f.LastWriteTime, Data = k == 'p' ? b : null, Text = k == 'p' ? "" : Encoding.UTF8.GetString(b) });
                } catch (CryptographicException) { }
            } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        void Remove(Clip c) { All.Remove(c); try { File.Delete(Path.Combine(Dir, c.Id)); } catch (IOException) { } }
        void Clear() { foreach (var c in All.ToList()) Remove(c); }

        public static BitmapSource Picture(byte[] b, int width) { var i = new BitmapImage(); i.BeginInit(); i.CacheOption = BitmapCacheOption.OnLoad; if (width > 0) i.DecodePixelWidth = width; i.StreamSource = new MemoryStream(b); i.EndInit(); i.Freeze(); return i; }
        public static void Put(Clip c) {
            if (c.Kind == 'p') using (var b = new System.Drawing.Bitmap(new MemoryStream(c.Data))) Shot.Copy(b);
            else if (c.Kind == 'f') { var l = new System.Collections.Specialized.StringCollection(); l.AddRange(c.Text.Split('\n')); var d = new System.Windows.Forms.DataObject(); d.SetFileDropList(l); System.Windows.Forms.Clipboard.SetDataObject(d, true, 10, 50); }
            else System.Windows.Forms.Clipboard.SetDataObject(new System.Windows.Forms.DataObject(System.Windows.Forms.DataFormats.UnicodeText, c.Text), true, 10, 50);
        }

        // ---- the window ----
        public void Toggle() { if (open != null) { open.Close(); return; } var p = new Popup2(this); if (!p.Gone) open = p; }

        class Popup2 {
            readonly Clips my; readonly Window w; readonly IntPtr before = Paste.Front(); readonly List<Clip> shown = new List<Clip>(); int at; bool closing, sure; public bool Gone => closing;
            T F<T>(string n) where T : class => (T)w.FindName(n);

            public Popup2(Clips m) {
                my = m; using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("clips.xaml")) w = (Window)XamlReader.Load(s);
                Look.Apply(w); var q = F<TextBox>("Find");
                q.TextChanged += (_, __) => { F<UIElement>("Ghost").Visibility = q.Text == "" ? Visibility.Visible : Visibility.Collapsed; at = 0; Fill(); };
                w.PreviewKeyDown += (_, e) => {
                    if (e.Key == Key.Escape) Close(); else if (e.Key == Key.Down) Go(at + 1); else if (e.Key == Key.Up) Go(at - 1); else if (e.Key == Key.Enter) { if (at < shown.Count) Use(shown[at]); }
                    else if (e.Key == Key.Delete && q.Text == "" && at < shown.Count) { my.Remove(shown[at]); Fill(); } else return; e.Handled = true;
                };
                w.Deactivated += (_, __) => Close(); w.Closed += (_, __) => my.open = null;
                F<Button>("Clear").Click += (_, __) => { if (!sure) { sure = true; F<Button>("Clear").Content = "Tap again to clear everything"; } else { my.Clear(); Fill(); F<Button>("Clear").Content = "Cleared"; } };
                Fill(); Paste.Center(w, .5); Paste.Raise(w); q.Focus();
                if (SystemParameters.ClientAreaAnimation) w.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)));
            }
            public void Close() { if (closing) return; closing = true; w.Close(); }

            void Fill() {
                string q = F<TextBox>("Find").Text.Trim(); var list = F<StackPanel>("List"); list.Children.Clear(); shown.Clear();
                shown.AddRange(my.All.Where(c => q == "" || c.Kind != 'p' && c.Text.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0)); at = Math.Min(at, Math.Max(0, shown.Count - 1));
                F<TextBlock>("None").Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed; F<TextBlock>("None").Text = q == "" ? "Nothing yet. Copy something and it shows up here." : "Nothing copied with those words.";
                F<Button>("Clear").Visibility = my.All.Count > 0 ? Visibility.Visible : Visibility.Hidden;
                for (int i = 0; i < shown.Count; i++) list.Children.Add(Row(shown[i], i)); Go(at);
            }

            UIElement Row(Clip c, int i) {
                FrameworkElement body;
                if (c.Kind == 'p') { ImageSource src = null; try { src = Picture(c.Data, 420); } catch (NotSupportedException) { } catch (FileFormatException) { } body = new Border { CornerRadius = new CornerRadius(12), MaxHeight = 130, HorizontalAlignment = HorizontalAlignment.Left, Child = new Image { Source = src, MaxHeight = 130, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly } }; }
                else {
                    string t = c.Kind == 'f' ? string.Join("\n", c.Text.Split('\n').Take(3).Select(Path.GetFileName)) : c.Text.Trim(); if (t.Length > 400) t = t.Substring(0, 400);
                    body = new TextBlock { Text = t, TextWrapping = TextWrapping.Wrap, MaxHeight = 62, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 15, LineHeight = 20 };
                }
                var foot = new TextBlock { Text = (c.Kind == 'p' ? "Picture" : c.Kind == 'f' ? "File" : "Text") + "  \u00b7  " + Ago(c.When), Foreground = Brush("#8A8A90"), FontSize = 12.5, Margin = new Thickness(0, 7, 0, 0) };
                var x = new Button { Style = (Style)w.FindResource("X"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -6, -8, 0), ToolTip = "Forget this", Opacity = 0 }; System.Windows.Automation.AutomationProperties.SetName(x, "Forget this");
                x.Click += (_, e) => { my.Remove(c); Fill(); e.Handled = true; };
                var card = new Border { CornerRadius = new CornerRadius(20), Padding = new Thickness(16, 13, 16, 12), Margin = new Thickness(0, 0, 0, 8), Cursor = Cursors.Hand, BorderThickness = new Thickness(2), Background = Brush("#1C1C1F"), Child = new Grid { Children = { new StackPanel { Children = { body, foot }, Margin = new Thickness(0, 0, 22, 0) }, x } } };
                card.MouseEnter += (_, __) => { x.Opacity = 1; Go(i, false); }; card.MouseLeave += (_, __) => x.Opacity = 0; card.MouseLeftButtonUp += (_, __) => Use(c);
                System.Windows.Automation.AutomationProperties.SetName(card, c.Kind == 'p' ? "Picture" : c.Text); return card;
            }
            static Brush Brush(string c) => (Brush)new BrushConverter().ConvertFromString(c);
            static string Ago(DateTime t) { var d = DateTime.Now - t; return d.TotalMinutes < 1 ? "just now" : d.TotalHours < 1 ? (int)d.TotalMinutes + " min ago" : t.Date == DateTime.Today ? t.ToString("t") : t.Date == DateTime.Today.AddDays(-1) ? "yesterday" : t.ToString("d"); }

            void Go(int n, bool scroll = true) {
                var l = F<StackPanel>("List").Children; if (l.Count == 0) return; at = Math.Max(0, Math.Min(l.Count - 1, n));
                for (int i = 0; i < l.Count; i++) { var b = (Border)l[i]; b.BorderBrush = i == at ? Brush("#1ED760") : Brushes.Transparent; b.Background = Brush(i == at ? "#26262A" : "#1C1C1F"); }
                if (scroll) ((FrameworkElement)l[at]).BringIntoView();
            }
            async void Use(Clip c) { Close(); try { Put(c); } catch (ExternalException e) { Config.Log(e); return; } await Paste.Into(before); }
        }
    }

    /// Shared by the small windows: where they open, and pasting into what was in front.
    static class Paste {
        [DllImport("user32")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32")] static extern void keybd_event(byte k, byte s, uint f, UIntPtr e);
        public static IntPtr Front() => GetForegroundWindow();
        public static bool KeysHeld => new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C }.Any(k => (GetAsyncKeyState(k) & 0x8000) != 0);

        public static async Task<bool> Into(IntPtr h) {
            if (h == IntPtr.Zero || !Native.IsWindow(h)) return false;
            for (int i = 0; i < 25 && GetForegroundWindow() != h; i++) { Native.SetForegroundWindow(h); await Task.Delay(30); }
            for (int i = 0; i < 50 && KeysHeld; i++) await Task.Delay(30);
            await Task.Delay(60); if (GetForegroundWindow() != h) return false; Ctrl(0x56); return true;
        }
        public static void Ctrl(byte k) { keybd_event(0x11, 0, 0, UIntPtr.Zero); keybd_event(k, 0, 0, UIntPtr.Zero); keybd_event(k, 0, 2, UIntPtr.Zero); keybd_event(0x11, 0, 2, UIntPtr.Zero); }
        public static void Tap(byte k) { keybd_event(k, 0, 0, UIntPtr.Zero); keybd_event(k, 0, 2, UIntPtr.Zero); }

        /// On the screen the mouse is on. high: 0 is the top, 1 the bottom.
        public static void Center(Window w, double high) {
            var h = new WindowInteropHelper(w).EnsureHandle(); var m = System.Windows.Forms.Cursor.Position; var all = Native.Screens();
            var s = (all.FirstOrDefault(x => m.X >= x.Full.L && m.X < x.Full.R && m.Y >= x.Full.T && m.Y < x.Full.B) ?? all[0]).Work;
            Native.SetWindowPos(h, IntPtr.Zero, s.L + 20, s.T + 20, 0, 0, 0x15); w.Show(); Native.GetWindowRect(h, out var r);
            Native.SetWindowPos(h, new IntPtr(-1), s.L + (s.W - r.W) / 2, s.T + Math.Max(0, (int)((s.H - r.H) * high)), 0, 0, 0x1);
        }
        public static void Raise(Window w) { var h = new WindowInteropHelper(w).Handle; w.Topmost = true; Native.SetForegroundWindow(h); w.Activate(); }
    }
}
