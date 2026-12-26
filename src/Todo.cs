using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;

using System.Windows.Threading;

namespace OneTap {
    /// What you asked for, and how it went. Sent to Bamboo in one tap, ticked from the answer you copy.
    class Todo {
        class Item { public int How; public bool Sent; public string Text = "", Why = ""; } // How: 0 to do, 1 done, 2 not done
        class Line { public int How; public string Text, Why; public string Whole; }
        class Doubt { public Item Mine; public Line Theirs; }
        static readonly string Path_ = System.IO.Path.Combine(Config.Dir, "my-list.txt");

        readonly List<Item> all = new List<Item>(); readonly List<Doubt> doubts = new List<Doubt>(); readonly Clips clips;
        Window w; bool sending; Item editing; Action keep; string draft = "";
        T F<T>(string n) where T : class => (T)w.FindName(n);
        public Todo(Clips c) { clips = c; Load(); c.Words = Heard; }
        /// Half-typed words or a send under way: not the moment to restart for an update.
        public bool Busy => sending || w != null && (editing != null || F<TextBox>("New").Text != "");

        void Load() { try { if (File.Exists(Path_)) foreach (var l in File.ReadAllLines(Path_)) { var p = l.Split('\t'); if (p.Length >= 3 && int.TryParse(p[0], out int h)) all.Add(new Item { How = h, Sent = p[1] == "1", Text = p[2], Why = p.Length > 3 ? p[3] : "" }); } } catch (IOException e) { Config.Log(e); } }
        void Save() { try { Directory.CreateDirectory(Config.Dir); string t = Path_ + ".new"; File.WriteAllLines(t, all.Select(i => i.How + "\t" + (i.Sent ? "1" : "0") + "\t" + i.Text + "\t" + i.Why)); if (File.Exists(Path_)) File.Replace(t, Path_, null); else File.Move(t, Path_); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Config.Log(e); } }

        // ---- reading a list ----
        const string Yes = "\u2705|\u2714|\u2611|\\[[xX]\\]", No = "\u274C|\u274E|\u2717|\u2718|\u2716|\u2612|\u2715", Empty = "\u2B1C|\u2610|\\[ \\]";
        static readonly Regex Mark = new Regex("^(?<m>" + Yes + "|" + No + "|" + Empty + ")\uFE0F?\\s*|\\s*(?<m>" + Yes + "|" + No + "|" + Empty + ")\uFE0F?$"), Dot = new Regex(@"^\s*([-*\u2022\u2013\u25CF\u25E6]|\d+[.)])\s+");
        static string Clean(string s) => Regex.Replace(s.Replace("**", ""), @"\s+", " ").Trim();
        static int How(string m) => Regex.IsMatch(m, "^(" + Yes + ")$") ? 1 : Regex.IsMatch(m, "^(" + No + ")$") ? 2 : 0;

        /// Only the lines with a tick or a cross. The last word on a thing is the one that counts.
        static List<Line> Marked(string text) {
            var r = new List<Line>();
            foreach (var raw in text.Split('\n')) {
                string s = Clean(Dot.Replace(raw, "")); var m = Mark.Match(s); if (!m.Success) continue; string rest = Clean(s.Remove(m.Index, m.Length)).Trim('-', '\u2013', '\u2014', ' '); if (rest.Length < 2 || rest.Length > 600) continue;
                var cut = Regex.Match(rest, @"^(.{3,}?)(?::\s+|\s+[-\u2013\u2014]\s+)(.+)$"); var l = new Line { How = How(m.Groups["m"].Value), Whole = rest, Text = cut.Success ? cut.Groups[1].Value.Trim() : rest, Why = cut.Success ? cut.Groups[2].Value.Trim() : "" };
                r.RemoveAll(x => Same(x.Text) == Same(l.Text)); r.Add(l);
            }
            return r;
        }
        static string[] Bits(string s) => Regex.Matches(s.ToLowerInvariant(), @"[\p{L}\p{Nd}]+").Cast<Match>().Select(m => m.Value).ToArray();
        static string Same(string s) => string.Join(" ", Bits(s));
        /// 1 is the same thing, 0 has nothing in common.
        static double Near(Item i, Line l) {
            string a = Same(i.Text), b = Same(l.Whole); if (a == "" || b == "") return 0; if (b == a || b.StartsWith(a + " ")) return 1; if (Same(l.Text) == a) return 1;
            var x = Bits(i.Text).Distinct().ToArray(); double best = 0;
            foreach (var t in new[] { l.Text, l.Whole }) { var y = Bits(t).Distinct().ToArray(); if (y.Length > 0) best = Math.Max(best, 2.0 * x.Intersect(y).Count() / (x.Length + y.Length)); }
            return best;
        }

        class Match_ { public Item I; public Line L; public double S; }
        List<Match_> Pair(List<Line> lines) {
            var r = new List<Match_>();
            foreach (var p in all.SelectMany(i => lines.Select(l => new Match_ { I = i, L = l, S = Near(i, l) })).Where(p => p.S >= .3).OrderByDescending(p => p.S)) if (!r.Any(q => q.I == p.I || q.L == p.L)) r.Add(p);
            return r;
        }
        static void Set(Item i, Line l) {
            string a = Same(i.Text); string why = l.Why; if (l.Whole.StartsWith(i.Text, StringComparison.OrdinalIgnoreCase)) why = l.Whole.Substring(i.Text.Length).Trim(' ', ':', '-', '\u2013', '\u2014', '.', ',');
            i.How = l.How; i.Why = l.How == 0 || Regex.IsMatch(why, @"^(done|not done|fixed|live)\.?$", RegexOptions.IgnoreCase) ? "" : why; i.Sent = false;
        }
        static Item Fresh(Line l) { var i = new Item { Text = l.Text }; Set(i, l); i.Why = Regex.IsMatch(l.Why, @"^(done|not done|fixed|live)\.?$", RegexOptions.IgnoreCase) ? "" : l.Why; return i; }

        void Merge(List<Line> lines) {
            var pairs = Pair(lines);
            foreach (var l in lines) { var p = pairs.FirstOrDefault(q => q.L == l); if (p == null) all.Add(Fresh(l)); else if (p.S >= .6) Set(p.I, l); else doubts.Add(new Doubt { Mine = p.I, Theirs = l }); }
            Save();
        }
        /// One thing to do, a pasted list, or a list with ticks already on it.
        void Take(string text) {
            var marked = Marked(text); if (marked.Count > 0) { Merge(marked); return; }
            var lines = text.Split('\n').Where(s => s.Trim() != "").ToList(); if (lines.Any(s => Dot.IsMatch(s)) && lines.Count > 1) lines = lines.Where(s => Dot.IsMatch(s)).ToList(); // a heading is not a thing to do
            foreach (var s in lines.Select(s => Clean(lines.Count > 1 ? Dot.Replace(s, "") : s)).Where(s => s != "").Take(200)) if (!all.Any(i => i.How != 1 && Same(i.Text) == Same(s) && Same(s) != "")) all.Add(new Item { Text = s.Length > 600 ? s.Substring(0, 600) : s });
            Save();
        }

        /// You copied something. If it says how your list went, offer to tick it.
        void Heard(string text) {
            if (sending || text.Length > 60000) return; var lines = Marked(text); if (lines.Count == 0) return; var pairs = Pair(lines); int known = pairs.Count(p => p.S >= .6);
            if (known == 0 && lines.Count < 3 || lines.All(l => pairs.Any(p => p.L == l && p.S >= .6 && p.I.How == l.How && !p.I.Sent))) return;
            int yes = lines.Count(l => l.How == 1), no = lines.Count - yes; string sum = (yes > 0 ? yes + " done" : "") + (yes > 0 && no > 0 ? ", " : "") + (no > 0 ? no + " not done" : "");
            Toast.Show(known > 0 ? "You copied an answer" : "You copied a checklist", sum, known > 0 ? "Update my list" : "Add to my list", () => { Merge(lines); if (w == null) Open(); else Fill(); }, 14);
        }

        // ---- the window ----
        public void Toggle() { if (w != null) { if (!sending) w.Close(); } else Open(); }
        void Open() {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("todo.xaml")) w = (Window)XamlReader.Load(s);
            Look.Apply(w); var q = F<TextBox>("New"); var win = w;
            q.TextChanged += (_, __) => F<UIElement>("Ghost").Visibility = q.Text == "" ? Visibility.Visible : Visibility.Collapsed;
            q.PreviewKeyDown += (_, e) => { if (e.Key != Key.Enter) return; e.Handled = true; if (q.Text.Trim() == "") return; Take(q.Text); q.Clear(); Fill(true); };
            DataObject.AddPastingHandler(q, (_, e) => { if (e.DataObject.GetData(DataFormats.UnicodeText) is string t && t.Trim().Contains("\n")) { e.CancelCommand(); w.Dispatcher.BeginInvoke((Action)(() => { Take(t); Fill(true); })); } });
            w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && !sending) { e.Handled = true; if (editing != null) { editing = null; Fill(); q.Focus(); } else win.Close(); } };
            bool gone = false; w.Closing += (_, __) => { gone = true; draft = q.Text; }; w.Closed += (_, __) => { w = null; editing = null; keep = null; };
            // A click anywhere else puts it away. What you were changing is kept, and so is what you half typed.
            w.Deactivated += (_, __) => { if (sending || gone) return; keep?.Invoke(); win.Close(); };
            F<Button>("Close").Click += (_, __) => win.Close(); F<Grid>("Head").MouseLeftButtonDown += (_, __) => { try { win.DragMove(); } catch (InvalidOperationException) { } };
            F<Button>("Clear").Click += (_, __) => { all.RemoveAll(i => i.How == 1); Save(); Fill(); }; F<Button>("Send").Click += (_, __) => Send();
            Fill(); Paste.Center(w, .22); Paste.Raise(w); q.Text = draft; q.CaretIndex = draft.Length; q.Focus();
            if (SystemParameters.ClientAreaAnimation) w.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)));
        }

        static Brush B(string c) => (Brush)new BrushConverter().ConvertFromString(c);
        List<Item> ToSend() { var open = all.Where(i => i.How != 1).ToList(); var fresh = open.Where(i => !i.Sent).ToList(); return fresh.Count > 0 ? fresh : open; }

        void Fill(bool last = false) {
            if (w == null) return; var list = F<StackPanel>("List"); list.Children.Clear(); doubts.RemoveAll(d => !all.Contains(d.Mine));
            foreach (var d in doubts) list.Children.Add(Ask(d));
            FrameworkElement end = null; foreach (var i in all.Where(i => i.How != 1)) list.Children.Add(end = Row(i)); foreach (var i in all.Where(i => i.How == 1)) list.Children.Add(Row(i));
            int done = all.Count(i => i.How == 1); F<TextBlock>("Count").Text = all.Count == 0 ? "" : done == all.Count ? "All done" : done + " of " + all.Count + " done";
            if (all.Count == 0) list.Children.Add(new TextBlock { Text = "Write what you want done, or paste a whole list.\nOne tap sends it to Bamboo.", Foreground = B("#A7A7AD"), TextAlignment = TextAlignment.Center, LineHeight = 23, Margin = new Thickness(20, 22, 20, 18), TextWrapping = TextWrapping.Wrap });
            var go = ToSend(); F<Button>("Send").Content = go.Count > 0 && go[0].Sent ? "Send again" : "Send " + go.Count + " to Bamboo"; F<Button>("Send").Visibility = go.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            F<Button>("Clear").Visibility = done > 0 ? Visibility.Visible : Visibility.Collapsed; F<UIElement>("Foot").Visibility = all.Count > 0 ? Visibility.Visible : Visibility.Collapsed; F<UIElement>("State").Visibility = Visibility.Collapsed;
            if (last && end != null) end.Dispatcher.BeginInvoke((Action)end.BringIntoView, DispatcherPriority.Loaded);
        }

        FrameworkElement Row(Item i) {
            var dot = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(i.How == 0 ? 2 : 0), BorderBrush = B("#6A6A72"), Background = i.How == 1 ? B("#1ED760") : i.How == 2 ? B("#FF453A") : Brushes.Transparent };
            var mark = new System.Windows.Shapes.Path { StrokeThickness = 2.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Data = Geometry.Parse(i.How == 2 ? "M0,0 L8,8 M8,0 L0,8" : "M0,4 L4,8 L11,0"), Width = i.How == 2 ? 11 : 14, Height = 11, Stroke = i.How == 2 ? Brushes.White : B("#0B0B0C"), Opacity = i.How == 0 ? 0 : 1 }; dot.Child = mark;
            // A bigger place to press than the circle itself.
            var press = new Border { Background = Brushes.Transparent, Padding = new Thickness(14, 12, 12, 12), Cursor = Cursors.Hand, Child = dot, VerticalAlignment = VerticalAlignment.Top, ToolTip = i.How == 1 ? "Not done" : "Done" };
            if (i.How == 0) { press.MouseEnter += (_, __) => { mark.Opacity = .5; mark.Stroke = Brushes.White; }; press.MouseLeave += (_, __) => mark.Opacity = 0; }
            press.MouseLeftButtonUp += (_, e) => { e.Handled = true; i.How = i.How == 1 ? 2 : 1; i.Why = ""; i.Sent = false; Save(); Fill(); };
            System.Windows.Automation.AutomationProperties.SetName(press, (i.How == 1 ? "Done: " : i.How == 2 ? "Not done: " : "To do: ") + i.Text);
            FrameworkElement words;
            if (editing == i) {
                var t = new TextBox { Text = i.Text, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Foreground = Brushes.White, CaretBrush = Brushes.White, Margin = new Thickness(-2, 0, 0, 0), Padding = new Thickness(0) };
                void Keep() { if (editing != i) return; editing = null; keep = null; string s = Clean(t.Text); if (s == "") all.Remove(i); else if (s != i.Text) { i.Text = s; i.Sent = false; } Save(); Fill(); }
                keep = Keep; t.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Keep(); F<TextBox>("New").Focus(); } }; t.LostKeyboardFocus += (_, __) => t.Dispatcher.BeginInvoke((Action)Keep); t.Loaded += (_, __) => { t.Focus(); t.CaretIndex = t.Text.Length; }; words = t;
            } else {
                words = new TextBlock { Text = i.Text, TextWrapping = TextWrapping.Wrap, Foreground = i.How == 1 ? B("#A7A7AD") : Brushes.White, Cursor = Cursors.IBeam, Background = Brushes.Transparent, ToolTip = "Click to change it" };
                words.MouseLeftButtonUp += (_, e) => { e.Handled = true; editing = i; Fill(); };
            }
            var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 14, 46, 15), Children = { words } };
            string under = i.Why != "" ? i.Why : i.Sent && i.How != 1 ? "Sent to Bamboo" : ""; if (under != "") mid.Children.Add(new TextBlock { Text = under, Foreground = i.How == 2 && i.Why != "" ? B("#FF8A80") : B("#8A8A90"), FontSize = 13.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
            var x = new Button { Style = (Style)w.FindResource("X"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 12, 12, 0), Opacity = 0, ToolTip = "Remove" }; System.Windows.Automation.AutomationProperties.SetName(x, "Remove: " + i.Text); x.Click += (_, __) => { all.Remove(i); Save(); Fill(); };
            var body = new DockPanel { Children = { press, mid } };
            var card = new Border { CornerRadius = new CornerRadius(20), Margin = new Thickness(0, 0, 0, 8), Background = B("#1C1C1F"), Child = new Grid { Children = { body, x } } };
            card.MouseEnter += (_, __) => { x.Opacity = 1; card.Background = B("#232327"); }; card.MouseLeave += (_, __) => { x.Opacity = 0; card.Background = B("#1C1C1F"); }; return card;
        }

        /// Worded too differently to be sure. Asked, never guessed.
        FrameworkElement Ask(Doubt d) {
            TextBlock T(string s, string c, double top) => new TextBlock { Text = s, Foreground = B(c), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0) };
            Button P(string s, string bg, string fg, Action a) { var b = new Button { Style = (Style)w.FindResource("Pill"), Content = s, Background = B(bg), Foreground = B(fg), Margin = new Thickness(0, 0, 8, 0) }; b.Click += (_, __) => { doubts.Remove(d); a(); Save(); Fill(); }; return b; }
            return new Border { CornerRadius = new CornerRadius(24), Background = B("#26262A"), Padding = new Thickness(18, 16, 18, 18), Margin = new Thickness(0, 0, 0, 12), Child = new StackPanel { Children = {
                new TextBlock { Text = "Are these the same?", FontWeight = FontWeights.Bold }, T("Yours: " + d.Mine.Text, "#FFFFFF", 8), T("The answer: " + (d.Theirs.How == 1 ? "\u2705 " : "\u274C ") + d.Theirs.Whole, "#A7A7AD", 3),
                new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0), Children = { P("Yes, same", "#FFFFFF", "#0B0B0C", () => Set(d.Mine, d.Theirs)), P("No, add it", "#3A3A41", "#FFFFFF", () => all.Add(Fresh(d.Theirs))) } } } } };
        }

        async void Send() {
            var go = ToSend(); if (sending || go.Count == 0) return; sending = true; F<Button>("Send").IsEnabled = false; F<TextBlock>("State").Text = "Opening Bamboo\u2026"; F<TextBlock>("State").Visibility = Visibility.Visible;
            string say = (go.Count == 1 ? "Ask Claude to do this:\n" : "Ask Claude to do these:\n") + string.Join("\n", go.Select(i => "- " + i.Text)) + "\n\nWhen Claude is finished, end your answer with this same list, word for word, one line each. Start the line with \u2705 only if it's really done, or \u274C if it isn't, with a short reason after a dash.";
            var last = clips.All.Count > 0 ? clips.All[0] : null; Clips.Quiet++; bool ok = false; var win = w;
            try { ok = await Bamboo.Say(win.Dispatcher, say, null, () => win.Dispatcher.Invoke(() => { win.Topmost = false; win.Hide(); })); } catch (Exception e) { Config.Log(e); }
            try { if (!ok) Clips.Put(new Clips.Clip { Kind = 't', Text = say }); else if (last != null) Clips.Put(last); } catch (ExternalException) { } // your clipboard as it was
            await Task.Delay(300); Clips.Quiet--; sending = false;
            if (ok) { foreach (var i in go) { i.Sent = true; i.How = 0; i.Why = ""; } Save(); if (w == win) win.Close(); Toast.Show("Sent to Bamboo", "When it answers, copy the answer and I'll tick your list.", null, null, 6); return; }
            if (w != win) return; Fill(); F<Button>("Send").IsEnabled = true; F<TextBlock>("State").Text = "Bamboo is open. Sign in if it asks, open the chat and press Ctrl + V."; F<TextBlock>("State").Visibility = Visibility.Visible; win.Show(); win.Topmost = true;
        }
    }

    /// A few words at the bottom of the screen. Never takes the keyboard, leaves by itself.
    static class Toast {
        [DllImport("user32")] static extern int GetWindowLongW(IntPtr h, int i);
        [DllImport("user32")] static extern int SetWindowLongW(IntPtr h, int i, int v);
        static Window on;
        public static void Show(string big, string soft, string yes, Action act, int seconds) {
            on?.Close(); Window w; using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("toast.xaml")) w = (Window)XamlReader.Load(s); on = w; T F<T>(string n) where T : class => (T)w.FindName(n);
            Look.Apply(w); var h = new WindowInteropHelper(w).EnsureHandle(); SetWindowLongW(h, -20, GetWindowLongW(h, -20) | 0x08000080);
            F<TextBlock>("Big").Text = big; F<TextBlock>("Soft").Text = soft; var y = F<Button>("Yes"); if (yes == null) y.Visibility = Visibility.Collapsed; else y.Content = yes; System.Windows.Automation.AutomationProperties.SetName(y, yes ?? "");
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) }; t.Tick += (_, __) => w.Close(); w.MouseEnter += (_, __) => t.Stop(); w.MouseLeave += (_, __) => t.Start(); w.Closed += (_, __) => { t.Stop(); if (on == w) on = null; };
            y.Click += (_, __) => { w.Close(); act?.Invoke(); }; F<Button>("No").Click += (_, __) => w.Close();
            Paste.Center(w, .96); t.Start(); if (SystemParameters.ClientAreaAnimation) w.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
        }
    }
}
