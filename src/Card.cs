using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Runtime.InteropServices;

namespace OneTap {
    /// The little card that slides in after a screenshot.
    class Card {
        [DllImport("user32")] static extern int GetWindowLongW(IntPtr h, int i);
        [DllImport("user32")] static extern int SetWindowLongW(IntPtr h, int i, int v);
        static Card last;
        readonly Window w; readonly DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) }; readonly string file;
        T F<T>(string n) where T : class => (T)w.FindName(n);

        public static void Show(string file, Screen2 s) { last?.w.Close(); last = new Card(file, s); }

        Card(string f, Screen2 s) {
            file = f;
            using (var x = Assembly.GetExecutingAssembly().GetManifestResourceStream("card.xaml")) w = (Window)XamlReader.Load(x);
            Look.Apply(w); var img = new BitmapImage(); img.BeginInit(); img.CacheOption = BitmapCacheOption.OnLoad; img.StreamSource = new MemoryStream(File.ReadAllBytes(f)); img.EndInit();
            var pic = F<Image>("Pic"); pic.Source = img;
            Point? down = null;
            pic.MouseLeftButtonDown += (_, e) => down = e.GetPosition(w);
            pic.MouseMove += (_, e) => {
                if (down is Point p && e.LeftButton == MouseButtonState.Pressed && (e.GetPosition(w) - p).Length > 5) {
                    down = null; t.Stop();
                    DragDrop.DoDragDrop(pic, new DataObject(DataFormats.FileDrop, new[] { file }), DragDropEffects.Copy);
                    w.Close();
                }
            };
            pic.MouseLeftButtonUp += (_, __) => { if (down != null) { down = null; Open(file); } };
            F<Button>("Open").Click += (_, __) => Open(file);
            F<Button>("Dir").Click += (_, __) => { Process.Start("explorer.exe", "/select,\"" + file + "\"")?.Dispose(); w.Close(); };
            F<Button>("Del").Click += (_, __) => {
                try { File.Delete(file); } catch (IOException) { return; }
                F<TextBlock>("Msg").Text = "Deleted."; F<TextBlock>("Sub").Visibility = F<UIElement>("Row").Visibility = Visibility.Collapsed; pic.Opacity = 0.25; pic.IsHitTestVisible = false;
                t.Interval = TimeSpan.FromSeconds(1.2); t.Stop(); t.Start();
            };
            w.MouseEnter += (_, __) => t.Stop(); w.MouseLeave += (_, __) => { if (w.IsVisible) t.Start(); };
            t.Tick += (_, __) => w.Close(); w.Closed += (_, __) => { t.Stop(); if (last == this) last = null; };

            var h = new WindowInteropHelper(w).EnsureHandle();
            SetWindowLongW(h, -20, GetWindowLongW(h, -20) | 0x08000000); // never takes the keyboard away
            w.SizeChanged += (_, __) => Corner(h, s); w.DpiChanged += (_, __) => w.Dispatcher.BeginInvoke((Action)(() => Corner(h, s)));
            Native.SetWindowPos(h, IntPtr.Zero, s.Work.L + 10, s.Work.T + 10, 0, 0, 0x15); // land on the right screen first, for its scale
            w.Show(); Corner(h, s); t.Start();
            if (SystemParameters.ClientAreaAnimation) {
                var m = new TranslateTransform(); F<Border>("Card").RenderTransform = m;
                m.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(60, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = new BackEase { Amplitude = 0.4, EasingMode = EasingMode.EaseOut } });
                w.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)));
            }
        }
        static void Corner(IntPtr h, Screen2 s) { Native.GetWindowRect(h, out var r); Native.SetWindowPos(h, IntPtr.Zero, s.Work.R - r.W, s.Work.B - r.H, 0, 0, 0x15); }
        void Open(string f) { Process.Start(new ProcessStartInfo(f) { UseShellExecute = true })?.Dispose(); w.Close(); }
    }
}
