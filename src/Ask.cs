using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media.Animation;

namespace OneTap {
    /// One line over whatever you're doing. Enter, and it's sent in Bamboo's chat.
    class Ask {
        static Ask on; readonly Window w; readonly Clips clips; readonly Clips.Clip pic; bool busy, closing, with;
        T F<T>(string n) where T : class => (T)w.FindName(n);
        public static bool Active => on != null;
        public static void Toggle(Clips c) { if (on != null) { if (!on.busy) on.Close(); return; } var a = new Ask(c); if (!a.closing) on = a; }

        Ask(Clips c) {
            clips = c; using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("ask.xaml")) w = (Window)XamlReader.Load(s);
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("onetap.ico")) F<Image>("Logo").Source = System.Linq.Enumerable.First(System.Linq.Enumerable.OrderByDescending(System.Windows.Media.Imaging.BitmapDecoder.Create(s, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames, f => f.PixelWidth));
            Look.Apply(w); var q = F<TextBox>("Words");
            q.TextChanged += (_, __) => F<UIElement>("Ghost").Visibility = q.Text == "" ? Visibility.Visible : Visibility.Collapsed;
            w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && !busy) { Close(); e.Handled = true; } else if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0) { Send(); e.Handled = true; } };
            F<Button>("Go").Click += (_, __) => Send(); w.Deactivated += (_, __) => { if (!busy) Close(); }; w.Closed += (_, __) => on = null;
            // A picture you just copied can come along, if you say so.
            if (clips.All.Count > 0 && clips.All[0].Kind == 'p' && (DateTime.Now - clips.All[0].When).TotalMinutes < 5) {
                pic = clips.All[0]; try { F<Image>("Thumb").Source = Clips.Picture(pic.Data, 120); F<Button>("Pic").Visibility = Visibility.Visible; } catch (Exception e) when (e is NotSupportedException || e is System.IO.FileFormatException) { pic = null; }
                F<Button>("Pic").Click += (_, __) => { with = !with; F<TextBlock>("PicWord").Text = with ? "Picture added" : "Add the picture you copied"; F<Button>("Pic").Tag = with ? "on" : null; q.Focus(); };
            }
            Paste.Center(w, .3); Paste.Raise(w); q.Focus();
            if (SystemParameters.ClientAreaAnimation) w.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)));
        }
        void Close() { if (closing) return; closing = true; w.Close(); }

        async void Send() {
            var q = F<TextBox>("Words"); string t = q.Text.Trim(); if (busy || t == "" && !with) return; busy = true;
            q.IsReadOnly = true; F<Button>("Go").IsEnabled = false; F<Button>("Pic").Visibility = Visibility.Collapsed; F<TextBlock>("State").Text = "Opening Bamboo\u2026"; F<TextBlock>("State").Visibility = Visibility.Visible;
            var last = clips.All.Count > 0 ? clips.All[0] : null; Clips.Quiet++; bool ok = false;
            try { ok = await Bamboo.Say(w.Dispatcher, t, with ? pic : null, () => w.Dispatcher.Invoke(() => { w.Topmost = false; w.Opacity = 0; w.Hide(); })); } catch (Exception e) { Config.Log(e); }
            try { if (!ok && t != "") Clips.Put(new Clips.Clip { Kind = 't', Text = t }); else if (last != null) Clips.Put(last); } catch (ExternalException) { } // your clipboard as it was
            await Task.Delay(300); Clips.Quiet--;
            if (ok) { Close(); return; }
            F<TextBlock>("State").Text = "Bamboo is open. Sign in if it asks, open the chat and press Ctrl + V."; w.BeginAnimation(UIElement.OpacityProperty, null); w.Opacity = 1; w.Show(); w.Topmost = true; await Task.Delay(8000); Close();
        }
    }
}
