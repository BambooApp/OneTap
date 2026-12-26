using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace OneTap {
    /// Arrows, circles, pen, words and hiding private things, on top of a screenshot.
    class Draw {
        readonly Window w; readonly Canvas paper; readonly BitmapSource pic; readonly string file; readonly Screen2 screen;
        string tool = "Arrow"; Brush color; Point from; UIElement live; TextBox typing;
        T F<T>(string n) where T : class => (T)w.FindName(n);
        static Draw on;
        public static bool Active => on != null;

        public static void Open(string file, Screen2 s) { on?.w.Close(); on = new Draw(file, s); }

        Draw(string f, Screen2 s) {
            file = f; screen = s;
            using (var x = Assembly.GetExecutingAssembly().GetManifestResourceStream("draw.xaml")) w = (Window)XamlReader.Load(x);
            Look.Apply(w); paper = F<Canvas>("Paper");
            var img = new BitmapImage(); img.BeginInit(); img.CacheOption = BitmapCacheOption.OnLoad; img.CreateOptions = BitmapCreateOptions.PreservePixelFormat; img.StreamSource = new MemoryStream(File.ReadAllBytes(f)); img.EndInit();
            pic = new FormatConvertedBitmap(img, PixelFormats.Bgra32, null, 0); pic.Freeze();
            paper.Width = pic.PixelWidth; paper.Height = pic.PixelHeight; // one unit is one pixel of the picture
            paper.Children.Add(new Image { Source = pic, Width = pic.PixelWidth, Height = pic.PixelHeight, Stretch = Stretch.Fill });

            foreach (var c in new[] { "#FF453A", "#FFD02E", "#1ED760", "#3D8BFF", "#FFFFFF" }) {
                var b = (Brush)new BrushConverter().ConvertFromString(c); var d = new RadioButton { Style = (Style)w.FindResource("Dot"), Background = b, GroupName = "c" };
                d.Checked += (_, __) => { color = b; if (typing != null) typing.Foreground = typing.CaretBrush = b; };
                F<StackPanel>("Colors").Children.Add(d); if (color == null) d.IsChecked = true;
            }
            foreach (var t in new[] { "Arrow", "Circle", "Pen", "Text", "Blur" }) { var n = t; F<RadioButton>(t).Checked += (_, __) => { Settle(); tool = n; F<TextBlock>("Tip").Text = Tip(n); paper.Cursor = n == "Text" ? Cursors.IBeam : Cursors.Cross; }; }
            paper.Cursor = Cursors.Cross;
            paper.MouseLeftButtonDown += Down; paper.MouseMove += Move; paper.MouseLeftButtonUp += Up;
            F<Grid>("Bar").MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) w.DragMove(); };
            F<Button>("Close").Click += (_, __) => w.Close(); F<Button>("Undo").Click += (_, __) => Back(); F<Button>("Done").Click += (_, __) => Done();
            w.PreviewKeyDown += (_, e) => {
                if (e.Key == Key.Escape) { if (typing != null) Settle(); else w.Close(); e.Handled = true; }
                else if (typing == null && Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Z) { Back(); e.Handled = true; }
                else if (typing == null && (e.Key == Key.Enter || Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.C)) { Done(); e.Handled = true; }
            };
            w.Closed += (_, __) => { if (on == this) on = null; };

            // As big as the picture needs, within the screen it came from.
            var h = new WindowInteropHelper(w).EnsureHandle(); Native.SetWindowPos(h, IntPtr.Zero, s.Work.L + 10, s.Work.T + 10, 0, 0, 0x15);
            double k = 1; var src = HwndSource.FromHwnd(h); if (src?.CompositionTarget != null) k = src.CompositionTarget.TransformToDevice.M11;
            double maxW = s.Work.W / k, maxH = s.Work.H / k;
            w.Width = Math.Min(maxW, Math.Max(1010, pic.PixelWidth + 120)); w.Height = Math.Min(maxH, Math.Max(480, pic.PixelHeight + 230));
            w.Show(); Native.GetWindowRect(h, out var r); Native.SetWindowPos(h, IntPtr.Zero, s.Work.L + (s.Work.W - r.W) / 2, s.Work.T + (s.Work.H - r.H) / 2, 0, 0, 0x5);
            w.Activate();
        }

        static string Tip(string t) => t == "Arrow" ? "Drag to draw an arrow" : t == "Circle" ? "Drag to circle something" : t == "Pen" ? "Draw anything" : t == "Text" ? "Click where the words go, then type" : "Drag over anything private";
        /// How many picture pixels one screen pixel covers, so lines look the same on big and small pictures.
        double Unit { get { double shown = paper.TransformToAncestor(w).TransformBounds(new Rect(0, 0, 100, 100)).Width; return shown > 1 ? Math.Max(1, 100 / shown) : 1; } }
        static Effect Lift => new DropShadowEffect { BlurRadius = 5, ShadowDepth = 1, Opacity = 0.45, Color = Colors.Black };

        void Down(object _, MouseButtonEventArgs e) {
            bool was = typing != null; Settle(); from = e.GetPosition(paper); double u = Unit;
            if (tool == "Text") { if (!was) Type(from, u); e.Handled = true; return; }
            paper.CaptureMouse();
            if (tool == "Pen") live = new Polyline { Stroke = color, StrokeThickness = 5 * u, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Points = { from }, Effect = Lift };
            else if (tool == "Circle") live = new Ellipse { Stroke = color, StrokeThickness = 5 * u, Effect = Lift };
            else if (tool == "Arrow") live = new System.Windows.Shapes.Path { Stroke = color, StrokeThickness = 6 * u, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Effect = Lift };
            else live = new Rectangle { Stroke = Brushes.White, StrokeThickness = 2 * u, StrokeDashArray = { 4, 3 }, Fill = new SolidColorBrush(Color.FromArgb(110, 0, 0, 0)) };
            live.IsHitTestVisible = false; paper.Children.Add(live);
        }

        void Move(object _, MouseEventArgs e) {
            if (live == null) return; var p = e.GetPosition(paper);
            p.X = Math.Max(0, Math.Min(paper.Width, p.X)); p.Y = Math.Max(0, Math.Min(paper.Height, p.Y));
            if (live is Polyline l) { if ((p - l.Points[l.Points.Count - 1]).Length > 1.5 * Unit) l.Points.Add(p); }
            else if (live is System.Windows.Shapes.Path a) a.Data = Arrow(from, p, 24 * Unit);
            else { var r = new Rect(from, p); var s = (FrameworkElement)live; Canvas.SetLeft(s, r.X); Canvas.SetTop(s, r.Y); s.Width = r.Width; s.Height = r.Height; }
        }

        void Up(object _, MouseButtonEventArgs e) {
            if (live == null) return; paper.ReleaseMouseCapture(); var it = live; live = null; double far = (e.GetPosition(paper) - from).Length;
            if (far < 6 * Unit && !(it is Polyline)) { paper.Children.Remove(it); return; } // just a click
            if (it is Rectangle r) { paper.Children.Remove(it); Hide(new Int32Rect((int)Canvas.GetLeft(r), (int)Canvas.GetTop(r), (int)r.Width, (int)r.Height)); }
            Changed();
        }

        static Geometry Arrow(Point a, Point b, double head) {
            var v = b - a; if (v.Length < 1) return Geometry.Empty; head = Math.Min(head, v.Length * 0.6); v.Normalize();
            Point Wing(double deg) { var m = new Matrix(); m.Rotate(deg); return b - m.Transform(v) * head; }
            var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(a, false, false); c.LineTo(b, true, true); c.BeginFigure(Wing(33), false, false); c.LineTo(b, true, true); c.LineTo(Wing(-33), true, true); }
            g.Freeze(); return g;
        }

        /// Big solid blocks made from averages, so what was there can't be read back.
        void Hide(Int32Rect r) {
            r.Width = Math.Min(r.Width, pic.PixelWidth - r.X); r.Height = Math.Min(r.Height, pic.PixelHeight - r.Y); if (r.Width < 2 || r.Height < 2) return;
            int size = (int)Math.Max(16 * Math.Max(1, Unit), Math.Min(r.Width, r.Height) / 3.0), nx = Math.Max(1, (r.Width + size - 1) / size), ny = Math.Max(1, (r.Height + size - 1) / size);
            var px = new byte[r.Width * r.Height * 4]; pic.CopyPixels(r, px, r.Width * 4, 0);
            var sum = new long[nx * ny, 4];
            for (int y = 0; y < r.Height; y++) for (int x = 0; x < r.Width; x++) { int c = y / size * nx + x / size, i = (y * r.Width + x) * 4; sum[c, 0] += px[i]; sum[c, 1] += px[i + 1]; sum[c, 2] += px[i + 2]; sum[c, 3]++; }
            for (int y = 0; y < r.Height; y++) for (int x = 0; x < r.Width; x++) { int c = y / size * nx + x / size, i = (y * r.Width + x) * 4; for (int j = 0; j < 3; j++) px[i + j] = (byte)(sum[c, j] / sum[c, 3]); px[i + 3] = 255; }
            var img = new Image { Source = BitmapSource.Create(r.Width, r.Height, 96, 96, PixelFormats.Bgra32, null, px, r.Width * 4), Width = r.Width, Height = r.Height, Stretch = Stretch.Fill, IsHitTestVisible = false };
            Canvas.SetLeft(img, r.X); Canvas.SetTop(img, r.Y);
            int at = 1; while (at < paper.Children.Count && paper.Children[at] is Image) at++; paper.Children.Insert(at, img); // under the drawings
            order.Push(img);
        }
        readonly System.Collections.Generic.Stack<UIElement> order = new System.Collections.Generic.Stack<UIElement>();

        void Type(Point p, double u) {
            typing = new TextBox { Foreground = color, CaretBrush = color, Background = Brushes.Transparent, BorderThickness = new Thickness(0), FontFamily = w.FontFamily, FontWeight = FontWeights.ExtraBold, FontSize = 30 * u, MinWidth = 20 * u, AcceptsReturn = true, Padding = new Thickness(0), Effect = Lift };
            Canvas.SetLeft(typing, p.X); Canvas.SetTop(typing, Math.Max(0, p.Y - 20 * u)); paper.Children.Add(typing);
            var t = typing; w.Dispatcher.BeginInvoke((Action)(() => { t.Focus(); Keyboard.Focus(t); }), System.Windows.Threading.DispatcherPriority.Input);
        }

        /// Finishes typing: the box becomes plain words on the picture.
        void Settle() {
            if (typing == null) return; var t = typing; typing = null; paper.Children.Remove(t);
            if (t.Text.Trim() == "") return;
            var b = new TextBlock { Text = t.Text.TrimEnd(), Foreground = t.Foreground, FontFamily = t.FontFamily, FontWeight = t.FontWeight, FontSize = t.FontSize, Effect = Lift, IsHitTestVisible = false, Margin = new Thickness(2, 0, 0, 0) };
            Canvas.SetLeft(b, Canvas.GetLeft(t)); Canvas.SetTop(b, Canvas.GetTop(t)); paper.Children.Add(b); Changed();
        }

        void Changed() { var top = paper.Children[paper.Children.Count - 1]; if (!(top is Image) && !order.Contains(top)) order.Push(top); F<Button>("Undo").IsEnabled = order.Count > 0; }
        void Back() { Settle(); if (order.Count > 0) paper.Children.Remove(order.Pop()); F<Button>("Undo").IsEnabled = order.Count > 0; }

        void Done() {
            Settle();
            try {
                paper.UpdateLayout();
                var r = new RenderTargetBitmap(pic.PixelWidth, pic.PixelHeight, 96, 96, PixelFormats.Pbgra32); r.Render(paper);
                string stem = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(file), System.IO.Path.GetFileNameWithoutExtension(file) + " drawn"), f = stem + ".png";
                for (int i = 2; File.Exists(f); i++) f = stem + " " + i + ".png";
                var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(r)); using (var o = File.Create(f)) enc.Save(o);
                using (var b = new System.Drawing.Bitmap(f)) Shot.Copy(b);
                w.Close(); Card.Show(f, screen);
            } catch (Exception e) { Config.Log(e); F<TextBlock>("Tip").Text = "That didn't save. Try once more."; }
        }
    }
}
