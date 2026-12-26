using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace OneTap {
    /// Your apps, in a row under the monitor. Drag one onto the screen, or along the row to reorder.
    partial class UI {
        const int MostApps = 29, PerRow = 10; const double Cell = 62;
        double fit = 1;

        // ---- one logo, the same everywhere ----
        FrameworkElement Logo(Slot s, double size) {
            var box = new Grid { Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false }; var pic = Icons.Of(Icons.Key(s));
            Image Img(ImageSource src, double z) { var i = new Image { Source = src, Width = z, Height = z, Stretch = Stretch.Uniform }; RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality); return i; }
            if (pic != null && Icons.Dark(pic)) box.Children.Add(new Border { CornerRadius = new CornerRadius(size * .29), Background = Brushes.White, Child = Img(pic, size * .7) });
            else if (pic != null) box.Children.Add(Img(pic, size));
            else box.Children.Add(new Border { CornerRadius = new CornerRadius(size * .29), Background = B(Tint(Art0(s))), Child = new System.Windows.Shapes.Path { Data = Geometry.Parse(s.Kind == "web" ? "M10,1 A9,9 0 1 1 9.99,1 M1,10 H19 M10,1 C5,6 5,14 10,19 C15,14 15,6 10,1" : "M1,3 H17 V15 H1 Z M1,7 H17"), Width = size * .42, Height = size * (s.Kind == "web" ? .42 : .32), Stretch = Stretch.Fill, Stroke = B("#0E1445"), StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
            // Claude twice: the one in the browser carries the browser's own logo on its corner.
            if (s.Kind == "claude" && Icons.Of("browser") is ImageSource br) box.Children.Add(new Border { Width = size * .48, Height = size * .48, CornerRadius = new CornerRadius(size * .24), Background = Brushes.White, Child = Img(br, size * .34), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, -size * .13, -size * .1) });
            return box;
        }
        static Slot Copy(Slot s) => new Slot { Kind = s.Kind, Arg = s.Arg };
        static bool Alike(Slot a, Slot b) { string x = Same(a), y = Same(b); return x == y && (x != "app" && x != "file" && x != "web" && x != "start" || string.Equals(a.Arg, b.Arg, StringComparison.OrdinalIgnoreCase)); }

        // ---- the row ----
        void HookShelf() {
            var row = F<WrapPanel>("Shelf"); var home = F<Border>("ShelfBox"); home.AllowDrop = true;
            home.DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None; e.Handled = true; };
            home.Drop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] f) foreach (var x in f.Where(File.Exists)) AddApp(FromFile(x)); };
            F<Button>("EveryClose").Click += (_, __) => CloseEvery(); F<Rectangle>("Shade3").MouseLeftButtonDown += (_, __) => CloseEvery();
            F<TextBox>("Seek").TextChanged += (_, __) => { F<UIElement>("SeekGhost").Visibility = F<TextBox>("Seek").Text == "" ? Visibility.Visible : Visibility.Collapsed; FillEvery(); };
            F<TextBox>("Seek").KeyDown += (_, e) => { if (e.Key != Key.Enter || F<TextBox>("Seek").Text.Trim() == "") return; e.Handled = true; if (F<WrapPanel>("EveryList").Children.OfType<Button>().FirstOrDefault() is Button b && b.Tag == null) b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); };
            F<Button>("EveryFile").Click += (_, __) => { var d = new Microsoft.Win32.OpenFileDialog { Title = "Choose any file", Filter = "All files|*.*", DereferenceLinks = false, InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) }; if (d.ShowDialog(w) == true) Chosen(FromFile(d.FileName)); };
            Shelve(); Icons.Load(cfg.Setups.SelectMany(u => u.Slots).Concat(cfg.Apps).ToArray()).ContinueWith(_ => app.Dispatcher.BeginInvoke((Action)Redraw));
        }
        static Slot FromFile(string f) { string x = System.IO.Path.GetExtension(f).ToLowerInvariant(); return new Slot { Kind = x == ".exe" || x == ".lnk" || x == ".url" ? "app" : "file", Arg = f }; }
        void Redraw() { Shelve(); if (!busy) for (int i = 0; i < 4; i++) if (cfg.Shown(i)) Paint(i); }

        void Shelve() {
            var row = F<WrapPanel>("Shelf"); row.Children.Clear();
            foreach (var s in cfg.Apps) row.Children.Add(Cube(s));
            if (cfg.Apps.Count < MostApps) {
                var add = new Button { Style = (Style)w.FindResource("App"), Width = Cell - 8, Height = Cell - 8, Margin = new Thickness(4), ToolTip = "Add an app", Content = new System.Windows.Shapes.Path { Data = Geometry.Parse("M8,0 V16 M0,8 H16"), Stroke = Brushes.White, StrokeThickness = 2.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, HorizontalAlignment = HorizontalAlignment.Center } };
                System.Windows.Automation.AutomationProperties.SetName(add, "Add an app"); add.Click += (_, __) => { if (!busy) OpenEvery(-1); }; row.Children.Add(add);
            }
            FitSmallScreens((row.Children.Count + PerRow - 1) / PerRow);
        }

        FrameworkElement Cube(Slot s) {
            var x = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = B("#4A4A52"), BorderBrush = B("#161618"), BorderThickness = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -3, -3, 0), Visibility = Visibility.Hidden, Cursor = Cursors.Hand, ToolTip = "Remove", Child = new System.Windows.Shapes.Path { Data = Geometry.Parse("M0,0 L7,7 M7,0 L0,7"), Stroke = Brushes.White, StrokeThickness = 1.8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            var face = new Border { CornerRadius = new CornerRadius(18), Background = Brushes.Transparent, Child = Logo(s, 42) }; ((FrameworkElement)face.Child).VerticalAlignment = VerticalAlignment.Center;
            var c = new Button { Width = Cell, Height = Cell, Cursor = Cursors.Hand, ToolTip = s.Label, Tag = s, FocusVisualStyle = (Style)w.FindResource("Focus"), Template = bare, Content = new Grid { Width = Cell - 4, Height = Cell - 4, Children = { face, x } } };
            System.Windows.Automation.AutomationProperties.SetName(c, s.Label + ". Drag onto your screen");
            c.MouseEnter += (_, __) => { if (carried != null) return; face.Background = B("#2C2C31"); x.Visibility = Visibility.Visible; }; c.MouseLeave += (_, __) => { face.Background = Brushes.Transparent; x.Visibility = Visibility.Hidden; };
            x.PreviewMouseLeftButtonDown += (_, e) => { e.Handled = true; Remove(s); };
            c.PreviewMouseLeftButtonDown += (_, e) => { if (busy || e.Handled || x.IsMouseOver) return; from = e.GetPosition(F<Canvas>("Air")); pressed = c; c.CaptureMouse(); e.Handled = true; };
            c.PreviewMouseMove += (_, e) => { if (pressed != c) return; var p = e.GetPosition(F<Canvas>("Air")); if (carried == null) { if ((p - from).Length < 6) return; Lift(s, c); } Carry(p); };
            c.PreviewMouseLeftButtonUp += (_, e) => { if (pressed != c) return; e.Handled = true; bool was = carried != null; var p = e.GetPosition(F<Canvas>("Air")); int t = was ? Over(p) : -1, at = was && t < 0 ? Between(p) : -1; Let(); if (!was) Hold(s, c); else if (t >= 0) PlaceApp(s, t); else if (at >= 0) MoveApp(s, at); };
            c.LostMouseCapture += (_, __) => { if (pressed == c) Let(); };
            c.KeyDown += (_, e) => { if (e.Key == Key.Enter || e.Key == Key.Space) { Hold(s, c); e.Handled = true; } else if (e.Key == Key.Delete) { Remove(s); e.Handled = true; } };
            return c;
        }
        static readonly ControlTemplate bare = (ControlTemplate)System.Windows.Markup.XamlReader.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'><Border Background='Transparent'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border></ControlTemplate>");

        // ---- carrying one ----
        Button pressed; Slot carried, held; Point from; FrameworkElement ghost; UIElement left;
        void Lift(Slot s, Button c) {
            Unhold(); carried = s; left = c; c.Opacity = .3; ghost = Logo(s, 64); F<Canvas>("Air").Children.Add(ghost); Mouse.OverrideCursor = Cursors.Hand; Say("Drop " + s.Label + " where you want it.");
            if (Motion) { var z = new ScaleTransform(.65, .65); ghost.RenderTransformOrigin = new Point(.5, .5); ghost.RenderTransform = z; var a = new DoubleAnimation(1, TimeSpan.FromMilliseconds(140)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } }; z.BeginAnimation(ScaleTransform.ScaleXProperty, a); z.BeginAnimation(ScaleTransform.ScaleYProperty, a); }
        }
        void Carry(Point p) {
            Canvas.SetLeft(ghost, p.X - 32); Canvas.SetTop(ghost, p.Y - 32); int t = Over(p); var land = F<Rectangle>("Land"); var line = F<Rectangle>("Line");
            land.Visibility = t >= 0 ? Visibility.Visible : Visibility.Collapsed; line.Visibility = Visibility.Collapsed;
            if (t >= 0) { var r = At(tiles[t]); land.RadiusX = land.RadiusY = 18; Canvas.SetLeft(land, r.X); Canvas.SetTop(land, r.Y); land.Width = r.Width; land.Height = r.Height; return; }
            int n = Between(p); if (n < 0) return; var row = F<WrapPanel>("Shelf").Children; bool end = n >= cfg.Apps.Count; var q = At((FrameworkElement)row[end ? cfg.Apps.Count - 1 : n]);
            line.Visibility = Visibility.Visible; Canvas.SetLeft(line, (end ? q.Right : q.Left) - 2); Canvas.SetTop(line, q.Top + 8); line.Height = q.Height - 16;
        }
        void Let() {
            var c = pressed; pressed = null; carried = null; if (left != null) left.Opacity = 1; left = null; if (ghost != null) F<Canvas>("Air").Children.Remove(ghost); ghost = null; Mouse.OverrideCursor = null;
            F<Rectangle>("Land").Visibility = F<Rectangle>("Line").Visibility = Visibility.Collapsed; c?.ReleaseMouseCapture();
        }
        Rect At(FrameworkElement e) => e.TransformToVisual(F<Canvas>("Air")).TransformBounds(new Rect(e.RenderSize));
        int Over(Point p) { for (int i = 0; i < 4; i++) if (cfg.Shown(i) && At(tiles[i]).Contains(p)) return i; return -1; }
        /// Where in the row it would land, or -1 when it isn't over the row.
        int Between(Point p) {
            var b = At(F<Border>("ShelfBox")); b.Inflate(10, 10); if (!b.Contains(p)) return -1; var row = F<WrapPanel>("Shelf").Children;
            for (int i = 0; i < cfg.Apps.Count; i++) { var r = At((FrameworkElement)row[i]); if (p.Y < r.Bottom && p.X < r.X + r.Width / 2) return i; if (p.Y < r.Bottom && i + 1 < cfg.Apps.Count && At((FrameworkElement)row[i + 1]).Y > r.Y + 5 && p.X >= r.X + r.Width / 2) return i + 1; }
            return cfg.Apps.Count;
        }

        // ---- or without dragging: click it, then click the spot ----
        void Hold(Slot s, Button c) { bool same = held == s; Unhold(); if (same) { Say(Tip()); return; } held = s; ((Border)((Grid)c.Content).Children[0]).BorderBrush = B("#1ED760"); ((Border)((Grid)c.Content).Children[0]).BorderThickness = new Thickness(2.5); left = null; Say("Now click where " + s.Label + " should go."); }
        void Unhold() { if (held == null) return; held = null; foreach (var b in F<WrapPanel>("Shelf").Children.OfType<Button>()) if (b.Content is Grid g) ((Border)g.Children[0]).BorderThickness = new Thickness(0); }
        /// True when a click on tile i was the answer to "where?".
        bool Answer(int i) { if (held == null) return false; var s = held; Unhold(); PlaceApp(s, i); return true; }

        void PlaceApp(Slot s, int i) {
            cfg.Slots[i] = Copy(s); cfg.Save(); Paint(i); Say(s.Label + " will open there next time.");
            if (Motion) tiles[i].BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(.35, 1, TimeSpan.FromMilliseconds(240)));
        }
        void MoveApp(Slot s, int to) { int was = cfg.Apps.IndexOf(s); if (was < 0) return; if (to > was) to--; if (to == was) return; cfg.Apps.RemoveAt(was); cfg.Apps.Insert(Math.Min(to, cfg.Apps.Count), s); cfg.Save(); Shelve(); }
        void Remove(Slot s) { cfg.Apps.Remove(s); cfg.Save(); Unhold(); Shelve(); Say(s.Label + " is off the row. Press + to bring it back."); }
        void AddApp(Slot s) {
            if (cfg.Apps.Any(a => Alike(a, s))) { Say(s.Label + " is already in the row."); return; } if (cfg.Apps.Count >= MostApps) { Say("The row is full. Remove one first.", true); return; }
            cfg.Apps.Add(s); cfg.Save(); Shelve(); Say(s.Label + " is in the row. Drag it onto your screen."); if (Icons.Of(Icons.Key(s)) == null) Icons.Load(s).ContinueWith(_ => app.Dispatcher.BeginInvoke((Action)Redraw));
        }

        // ---- every app on this PC ----
        List<Icons.Found> every = new List<Icons.Found>(); int target = -1; readonly Dictionary<string, List<ContentControl>> waiting = new Dictionary<string, List<ContentControl>>();
        bool EveryOpen => F<Grid>("Every").IsVisible;
        void OpenEvery(int tile) {
            target = tile; F<TextBlock>("EveryTitle").Text = tile < 0 ? "Add apps" : "Choose an app"; F<Grid>("Picker").Visibility = Visibility.Collapsed; var p = F<Grid>("Every"); p.Visibility = Visibility.Visible; F<TextBox>("Seek").Text = ""; FillEvery(); F<TextBox>("Seek").Focus();
            if (Motion) p.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
            Icons.Every(l => app.Dispatcher.BeginInvoke((Action)(() => { every = l; if (EveryOpen) FillEvery(); })), k => app.Dispatcher.BeginInvoke((Action)(() => { if (waiting.TryGetValue(k, out var spots)) foreach (var c in spots) c.Content = Logo((Slot)c.Tag, 48); })));
        }
        void CloseEvery() { if (!EveryOpen) return; F<Grid>("Every").Visibility = Visibility.Collapsed; waiting.Clear(); F<WrapPanel>("EveryList").Children.Clear(); }
        void Chosen(Slot s) { if (target < 0) { AddApp(s); FillEvery(); F<TextBox>("Seek").Focus(); F<TextBox>("Seek").SelectAll(); return; } int t = target; CloseEvery(); if (!cfg.Apps.Any(a => Alike(a, s)) && cfg.Apps.Count < MostApps) AddApp(s); PlaceApp(s, t); Icons.Load(s).ContinueWith(_ => app.Dispatcher.BeginInvoke((Action)Redraw)); }

        void FillEvery() {
            var list = F<WrapPanel>("EveryList"); list.Children.Clear(); waiting.Clear(); string q = F<TextBox>("Seek").Text.Trim();
            void Add(Slot s, string name) {
                var pic = new ContentControl { Tag = s, Content = Logo(s, 48), Focusable = false, HorizontalAlignment = HorizontalAlignment.Center }; string key = Icons.Key(s); if (Icons.Of(key) == null) { if (!waiting.TryGetValue(key, out var l)) waiting[key] = l = new List<ContentControl>(); l.Add(pic); }
                bool on = target < 0 && cfg.Apps.Any(a => Alike(a, s)); var b = new Button { Style = (Style)w.FindResource("App"), Width = 121, Padding = new Thickness(6, 16, 6, 12), FontSize = 14, ToolTip = s.Kind == "web" ? null : name, Tag = on ? "on" : null, Content = new StackPanel { Children = { pic, new TextBlock { Text = name, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 10, 0, 0) } } } };
                System.Windows.Automation.AutomationProperties.SetName(b, name); b.Click += (_, __) => { if (on) { var a = cfg.Apps.First(z => Alike(z, s)); Remove(a); FillEvery(); } else Chosen(Copy(s)); }; list.Children.Add(b);
            }
            if (Web(q) is Slot site) Add(site, "Add " + site.Label);
            foreach (var f in every.Where(f => q == "" || f.Name.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0)) Add(f.Slot, f.Name);
            var none = F<TextBlock>("EveryNone"); none.Text = every.Count == 0 ? "Looking for your apps\u2026" : "No app with that name. Type a website, like youtube.com, or choose a file."; none.Visibility = list.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        static Slot Web(string t) { if (t == "" || t.Contains(" ") || t.Contains("\"")) return null; if (!t.Contains("://")) t = "https://" + t; return Uri.TryCreate(t, UriKind.Absolute, out var u) && (u.Scheme == "https" || u.Scheme == "http") && u.Host.Contains(".") && !u.Host.EndsWith(".") && u.Host.Split('.').Last().Length > 1 ? new Slot { Kind = "web", Arg = u.AbsoluteUri } : null; }
    }
}
