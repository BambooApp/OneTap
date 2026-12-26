using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;

namespace OneTap {
    /// Finds a website that is already open in any browser, even in a tab that isn't showing.
    static class Tabs {
        static readonly HashSet<string> Browsers = new HashSet<string> { "chrome", "msedge", "brave", "opera", "vivaldi", "browser", "firefox", "zen", "librewolf", "waterfox", "floorp", "chromium", "thorium", "orbita" };
        public static bool IsBrowser(IntPtr h) => Browsers.Contains(Native.ProcOf(h));

        class Page { public IntPtr Win; public AutomationElement Bar; public List<AutomationElement> Items = new List<AutomationElement>(); }

        /// likely: could a tab with this title be the site? The address then has the final say.
        public static IntPtr Find(List<IntPtr> windows, string host, Func<string, bool> likely, CancellationToken stop) {
            var pages = new List<Page>();
            foreach (var h in windows) { // first choice: it's the page being shown
                if (stop.IsCancellationRequested) return IntPtr.Zero;
                try {
                    var p = Read(h, stop); pages.Add(p);
                    if (Same(Host(p), host)) return h;
                } catch (Exception e) when (Gone(e)) { }
            }
            int tries = 0;
            foreach (var p in pages) try { // otherwise look behind it
                var shown = p.Items.FirstOrDefault(Selected);
                foreach (var t in p.Items) {
                    if (stop.IsCancellationRequested || tries >= 8) return IntPtr.Zero;
                    if (shown != null && t.Equals(shown) || !likely(t.Current.Name)) continue;
                    tries++;
                    if (!Select(t)) continue;
                    var w = Stopwatch.StartNew();
                    while (w.ElapsedMilliseconds < 700) { Thread.Sleep(50); if (Same(Host(p), host)) return p.Win; }
                    if (shown != null) Select(shown); // wrong page: put things back
                }
            } catch (Exception e) when (Gone(e)) { }
            return IntPtr.Zero;
        }

        public static bool Shows(IntPtr h, string host) { try { return Same(Host(Read(h, CancellationToken.None)), host); } catch (Exception e) when (Gone(e)) { return false; } }

        static bool Gone(Exception e) => e is ElementNotAvailableException || e is InvalidOperationException || e is System.Runtime.InteropServices.COMException || e is TimeoutException || e is ElementNotEnabledException || e is ArgumentException;

        /// Walks the browser's own frame only. Never goes into the page itself.
        static Page Read(IntPtr h, CancellationToken stop) {
            var p = new Page { Win = h }; var q = new Queue<AutomationElement>(); q.Enqueue(AutomationElement.FromHandle(h));
            int seen = 0; var time = Stopwatch.StartNew(); var walk = TreeWalker.ControlViewWalker;
            while (q.Count > 0 && seen < 900 && time.ElapsedMilliseconds < 2500 && !stop.IsCancellationRequested) {
                for (var c = walk.GetFirstChild(q.Dequeue()); c != null; c = walk.GetNextSibling(c)) {
                    seen++; var k = c.Current.ControlType;
                    if (k == ControlType.Document) continue;
                    if (k == ControlType.TabItem) { p.Items.Add(c); continue; }
                    if (k == ControlType.Edit) { if (p.Bar == null && c.TryGetCurrentPattern(ValuePattern.Pattern, out _)) p.Bar = c; continue; }
                    if (k == ControlType.Button || k == ControlType.Text || k == ControlType.Image || k == ControlType.MenuItem) continue;
                    q.Enqueue(c);
                }
                if (p.Bar != null && p.Items.Count > 0 && q.Count == 0) break;
            }
            return p;
        }

        static string Host(Page p) {
            if (p.Bar == null) return "";
            string v = ((ValuePattern)p.Bar.GetCurrentPattern(ValuePattern.Pattern)).Current.Value ?? "";
            var m = Regex.Match(v.Trim(), @"^(?:[a-z][a-z0-9+.-]*://)?(?:www\.)?([^/\s:?#]+\.[^/\s:?#]+)", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value.ToLowerInvariant() : "";
        }
        static bool Same(string a, string b) => a != "" && (a == b || a.EndsWith("." + b));
        static bool Selected(AutomationElement t) => t.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var s) && ((SelectionItemPattern)s).Current.IsSelected;
        static bool Select(AutomationElement t) {
            if (t.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var s)) { ((SelectionItemPattern)s).Select(); return true; }
            if (t.TryGetCurrentPattern(InvokePattern.Pattern, out var i)) { ((InvokePattern)i).Invoke(); return true; }
            return false;
        }

        static readonly HashSet<string> Plain = new HashSet<string> { "home", "page", "with", "your", "from", "open", "online", "site", "login", "sign", "news", "best" };
        /// "Bamboo" is a fair guess for appbamboo.co, "YouTube" for youtube.com.
        public static Func<string, bool> Guess(string host) {
            var parts = host.Split('.'); string name = parts.Length > 1 ? parts[parts.Length - 2] : parts[0];
            var names = parts.Take(Math.Max(1, parts.Length - 1)).Where(x => x.Length > 2).ToArray();
            return title => {
                string t = title.ToLowerInvariant();
                return names.Any(n => t.Replace(" ", "").Contains(n)) || t.Contains(host) || Regex.Split(t, @"[^\p{L}\p{N}]+").Any(w => w.Length >= 4 && !Plain.Contains(w) && name.Contains(w));
            };
        }
    }
}
