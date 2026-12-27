using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace OneTap {
    /// Opens the three apps and puts each one in its place.
    public class Engine {
        class Plan { public string Proc; public string File, Args = ""; public bool Shell; public Func<IntPtr, bool> Reuse; public bool AnyNew, OnlyOne; public Func<IntPtr, bool> Named; public string Host, Key, Also; public Func<string, bool> Likely; public Func<IntPtr, bool> Owns; public string Name, Called, Exe; public bool Is(IntPtr h) { string p = Native.ProcOf(h); if (Name != null && Tabs.IsBrowser(h)) return Owns != null && Owns(h) || Native.Title(h).IndexOf(Name, StringComparison.CurrentCultureIgnoreCase) >= 0; /* a site saved as an app lives in the browser: only its own window counts */ return p != "" && (p == Proc || p == Also) || Owns != null && Owns(h); } }

        readonly HashSet<IntPtr> claimed = new HashSet<IntPtr>();
        readonly ConcurrentDictionary<string, object> locks = new ConcurrentDictionary<string, object>();
        readonly Config cfg;
        HashSet<string> otherProcs = new HashSet<string>();
        /// Apps that ended up bigger than asked, whatever we tried.
        public readonly List<int> TooBig = new List<int>();
        public Engine(Config c) { cfg = c; }

        /// x: where left meets right. l, r: where top meets bottom on each side.
        static RECT[] Layout(int count, RECT a, int x, int l, int r) {
            if (count == 1) { x = a.R; l = r = a.B; } else if (count == 2) l = r = a.B; else if (count == 3) l = a.B;
            return new[] { new RECT(a.L, a.T, x, l), new RECT(x, a.T, a.R, r), new RECT(x, r, a.R, a.B), new RECT(a.L, l, x, a.B) };
        }

        /// Runs everything at once. landed(i, ok) fires as each one is done. Returns the slots that failed.
        public List<int> Run(Action<int, bool> landed) {
            Config.Note(null); Config.Note("start, apps: " + cfg.Count + ", use what is open: " + cfg.Reuse);
            var area = cfg.PickScreen(Native.Screens()).Work;
            int n = cfg.Count, sx = area.L + (int)(area.W * cfg.Now.X), sl = area.T + (int)(area.H * cfg.Now.L), sr = area.T + (int)(area.H * cfg.Now.R);
            var rects = Layout(n, area, sx, sl, sr);
            Undo.Look();
            var wins = new IntPtr[4]; var on = Enumerable.Range(0, 4).Where(cfg.Active).ToArray();
            var plans = cfg.Slots.Select((s, i) => { try { var m = cfg.Active(i) ? MakePlan(s) : null; if (m?.Key != null && cfg.Learned.TryGetValue(m.Key, out string also)) m.Also = also; return m; } catch (Exception e) { Config.Log(e); return null; } }).ToArray();
            otherProcs = new HashSet<string>(plans.Where(p => p != null && !p.AnyNew).Select(p => p.Proc));

            // Claim windows that are already open first, so a new one never steals them.
            foreach (int i in on.Where(i => plans[i] != null).OrderBy(i => plans[i].Named != null ? 0 : plans[i].Proc == "chrome" && plans[i].Host == null ? 2 : 1)) { if (cfg.Reuse || plans[i].OnlyOne) wins[i] = FindOpen(plans[i], cfg.Slots[i]); Config.Note($"tile {i} {cfg.Slots[i].Kind}: {(wins[i] != IntPtr.Zero ? "using what is open" : "opening new")}"); }

            Task.WaitAll(on.Select(i => Task.Factory.StartNew(() => {
                bool ok = false;
                try {
                  // A window that won't go where it's put was the wrong one. Try the next, then open a fresh one.
                  for (int go = 0; go < 3 && !ok && plans[i] != null; go++) {
                    bool found = wins[i] != IntPtr.Zero; if (go > 0) { wins[i] = found ? FindOpen(plans[i], new Slot()) : IntPtr.Zero; if (!found) break; Config.Note($"tile {i}: it wouldn't move, trying another"); }
                    if (wins[i] == IntPtr.Zero) {
                        bool sp = plans[i].Proc == "spotify"; if (sp && plans[i].File.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) plans[i].Args = Shrink.Args(rects[i]);
                        wins[i] = OpenNew(plans[i]); if (sp && wins[i] != IntPtr.Zero) Shrink.Started(wins[i]);
                    }
                    if (wins[i] != IntPtr.Zero && plans[i].Key != null && Who.Kin(wins[i], plans[i].Called, plans[i].Exe) && Native.ProcOf(wins[i]) is string pr && pr != "" && pr != plans[i].Proc && pr != "explorer" && pr != "applicationframehost" && !Tabs.IsBrowser(wins[i])) lock (cfg.Learned) cfg.Learned[plans[i].Key] = pr;
                    if (wins[i] != IntPtr.Zero) Undo.Moving(wins[i]);
                    ok = wins[i] != IntPtr.Zero && Place(wins[i], rects[i]);
                  }
                } catch (Exception e) { Config.Log(e); }
                Config.Note($"tile {i}: {(ok ? "in place" : "failed")}");
                landed(i, ok);
            }, TaskCreationOptions.LongRunning)).ToArray());

            // Some apps restore their old position just after opening, and some (Spotify)
            // refuse to go below a minimum size. Check again and shift the split if needed.
            Thread.Sleep(350);
            for (int pass = 0; pass < 2; pass++) {
                foreach (int i in on) if (Alive(wins[i]) && !Native.Visible(wins[i]).Near(rects[i])) Place(wins[i], rects[i], 5);
                var v = wins.Select((w, i) => Alive(w) ? Native.Visible(w) : rects[i]).ToArray();
                // Only a window that really stands in its place may ask for room, and never so much that the others are squeezed out.
                bool Big(int i, bool wide) => on.Contains(i) && Alive(wins[i]) && Good(v[i], rects[i]) && (wide ? v[i].W > rects[i].W + 2 && v[i].W <= area.W * .7 : v[i].H > rects[i].H + 2 && v[i].H <= area.H * .7);
                foreach (int i in on) if ((Big(i, true) || Big(i, false)) && !TooBig.Contains(i)) { TooBig.Add(i); Config.Note($"tile {i} wants {v[i].W}x{v[i].H}, asked for {rects[i].W}x{rects[i].H}"); }
                int nx = sx, nl = sl, nr = sr;
                if (n > 1) {
                    if (Big(1, true) || Big(2, true)) nx = area.R - Math.Max(on.Contains(1) ? v[1].W : 0, on.Contains(2) ? v[2].W : 0);
                    else if (Big(0, true) || Big(3, true)) nx = area.L + Math.Max(on.Contains(0) ? v[0].W : 0, on.Contains(3) ? v[3].W : 0);
                }
                if (n > 2) { if (Big(2, false)) nr = area.B - v[2].H; else if (Big(1, false)) nr = area.T + v[1].H; }
                if (n > 3) { if (Big(3, false)) nl = area.B - v[3].H; else if (Big(0, false)) nl = area.T + v[0].H; }
                nx = Clamp(nx, area.L + area.W * 3 / 20, area.R - area.W * 3 / 20);
                nl = Clamp(nl, area.T + area.H * 3 / 20, area.B - area.H * 3 / 20); nr = Clamp(nr, area.T + area.H * 3 / 20, area.B - area.H * 3 / 20);
                if (nx == sx && nl == sl && nr == sr) break;
                sx = nx; sl = nl; sr = nr; rects = Layout(n, area, sx, sl, sr);
            }

            foreach (int i in on) if (Alive(wins[i]) && plans[i].Proc == "spotify") Shrink.Fit(wins[i]);

            var failed = new List<int>();
            foreach (int i in on) {
                if (Alive(wins[i]) && There(wins[i], rects[i]) && Seen(wins[i], rects[i])) cfg.Slots[i].LastWindow = wins[i].ToInt64();
                else { failed.Add(i); TooBig.Remove(i); }
            }
            if (failed.Count > 0) Config.Note("not in place: " + string.Join(", ", failed));
            foreach (int i in on) if (Alive(wins[i])) Undo.Moved(wins[i]);
            Undo.Save(); cfg.Save();
            return failed;
        }

        [System.Runtime.InteropServices.DllImport("user32")] static extern IntPtr WindowFromPoint(System.Drawing.Point p);
        [System.Runtime.InteropServices.DllImport("user32")] static extern IntPtr GetAncestor(IntPtr h, uint f);
        /// "All set" is only said about what is really on the screen: big enough for its place, and in front there.
        static bool Seen(IntPtr h, RECT r) {
            var v = Native.Visible(h); if (Native.IsIconic(h) || !Native.IsWindowVisible(h) || Native.Resizable(h) && (v.W < r.W * .6 || v.H < r.H * .6)) return false;
            for (int go = 0; go < 6; go++) {
                int mine = 0, other = 0; foreach (var (x, y) in new[] { (.5, .5), (.2, .3), (.8, .3), (.2, .75), (.8, .75) }) {
                    var top = GetAncestor(WindowFromPoint(new System.Drawing.Point(v.L + (int)(Math.Min(v.W, r.W) * x), v.T + (int)(Math.Min(v.H, r.H) * y))), 2);
                    if (top == h || top == IntPtr.Zero || GetAncestor(top, 3) == h || Native.ProcOf(top) == Native.ProcOf(h)) mine++; else if (!Native.ProcOf(top).StartsWith("onetap") && !Native.OnTop(top)) other++; }
                if (other == 0 || mine > other) return true;
                Native.SetWindowPos(h, new IntPtr(-1), 0, 0, 0, 0, 0x4013); Native.SetWindowPos(h, new IntPtr(-2), 0, 0, 0, 0, 0x4013); Thread.Sleep(120);
            }
            return false;
        }
        /// In its place, or, when two apps both need more room than there is, covering most of it.
        static bool There(IntPtr h, RECT r) { var v = Native.Visible(h); if (Good(v, r)) return true; double w = Math.Min(v.R, r.R) - Math.Max(v.L, r.L), t = Math.Min(v.B, r.B) - Math.Max(v.T, r.T); return w > 0 && t > 0 && w * t >= .6 * r.W * r.H; }
        static bool Good(RECT is_, RECT want) => Math.Abs(is_.L - want.L) < 40 && Math.Abs(is_.T - want.T) < 40;
        static int Clamp(int v, int a, int b) => Math.Max(a, Math.Min(b, v));
        static bool Alive(IntPtr h) => h != IntPtr.Zero && Native.IsWindow(h);

        // ---- finding and opening ----
        bool Claim(IntPtr h) { lock (claimed) return claimed.Add(h); }
        bool Free(IntPtr h) { lock (claimed) return !claimed.Contains(h); }

        IntPtr FindOpen(Plan p, Slot s) {
            if (p.Host != null) {
                var last0 = new IntPtr(s?.LastWindow ?? 0);
                var list = Native.AppWindows().Where(h => Free(h) && Tabs.IsBrowser(h)).OrderBy(h => h == last0 ? 0 : 1).ToList();
                if (list.Count == 0) return IntPtr.Zero;
                using (var stop = new CancellationTokenSource(6000)) {
                    var look = Task.Run(() => Tabs.Find(list, p.Host, p.Likely, stop.Token));
                    try { if (look.Wait(8000) && look.Result != IntPtr.Zero && Claim(look.Result)) return look.Result; }
                    catch (AggregateException e) { Config.Log(e.InnerException); }
                }
                // Couldn't read the browser: fall back on the window's title.
                return list.FirstOrDefault(h => p.Reuse(h) && Claim(h));
            }
            if (p.Named != null) return Native.AppWindows().FirstOrDefault(h => Free(h) && p.Named(h) && Claim(h));
            if (p.Reuse == null) return IntPtr.Zero;
            var last = new IntPtr(s.LastWindow);
            foreach (var h in Native.AppWindows().OrderBy(h => h == last ? 0 : Native.Resizable(h) ? 1 : 2))
                if (Free(h) && p.Is(h) && p.Reuse(h) && Claim(h)) return h;
            return IntPtr.Zero;
        }

        IntPtr OpenNew(Plan p) {
            // Two slots using the same program take turns, so each gets its own window.
            lock (locks.GetOrAdd(p.Proc, _ => new object())) {
                var before = new HashSet<IntPtr>(Native.AppWindows());
                Process.Start(new ProcessStartInfo(p.File, p.Args) { UseShellExecute = p.Shell })?.Dispose();
                var t = Stopwatch.StartNew();
                while (t.ElapsedMilliseconds < 25000) {
                    // A file may open as a tab in a window that was already there, so look for its name.
                    if (p.Named != null) { var f = Native.AppWindows().FirstOrDefault(h => (cfg.Reuse || !before.Contains(h) || t.ElapsedMilliseconds > 4000) && Free(h) && p.Named(h) && Claim(h)); if (f != IntPtr.Zero) return f; }
                    foreach (var h in Native.AppWindows()) {
                        if (p.Named != null && t.ElapsedMilliseconds < 3000) break; // give the name a chance to show
                        if (before.Contains(h) || !Free(h)) continue;
                        string proc = Native.ProcOf(h);
                        bool mine = p.Is(h) || (p.AnyNew && t.ElapsedMilliseconds > 1500 && proc != "explorer" && !otherProcs.Contains(proc) && (p.Called == null || Who.Kin(h, p.Called, p.Exe) || Native.Resizable(h) && t.ElapsedMilliseconds > (p.Proc == "?" ? 5000 : 12000)));
                        if (mine && Claim(h)) return h;
                    }
                    // A program that only ever has one window may just bring the old one back.
                    if (t.ElapsedMilliseconds > 4000 && p.Reuse != null && p.Host == null) {
                        var h = FindOpen(p, new Slot());
                        if (h != IntPtr.Zero) return h;
                    }
                    Thread.Sleep(40);
                }
                return IntPtr.Zero;
            }
        }

        static Plan MakePlan(Slot s) {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            Func<IntPtr, bool> any = _ => true;
            switch (s.Kind) {
                case "claude": {
                    // "Claude" as the page's own name, not just a page that mentions it.
                    var rx = new Regex(@"(^|[-–—|] )Claude( [-–—|]|$)");
                    return Browser("https://claude.ai/new", h => rx.IsMatch(Native.Title(h)), n => rx.IsMatch(n) || n.Contains("Claude"));
                }
                case "claudeapp": {
                    string exe = Path.Combine(local, @"AnthropicClaude\claude.exe");
                    if (File.Exists(exe)) return new Plan { Proc = "claude", File = exe, OnlyOne = true, Reuse = any };
                    if (HasProtocol("claude")) return new Plan { Proc = "claude", File = "claude://", Shell = true, OnlyOne = true, Reuse = any };
                    goto case "claude";
                }
                case "web": {
                    var parts = Slot.Host(s.Arg).Split('.');
                    string word = parts.Length > 1 ? parts[parts.Length - 2] : parts[0];
                    return Browser(s.Arg, h => h.ToInt64() == s.LastWindow && Native.Title(h).IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0);
                }
                case "notepad": return new Plan { Proc = "notepad", File = "notepad.exe", Shell = true, Reuse = any };
                case "chrome": return new Plan { Proc = "chrome", File = AppPath("chrome.exe") ?? throw new FileNotFoundException("Chrome is not installed"), Args = "--new-window", Reuse = any };
                case "onenote": return new Plan { Proc = "onenote", File = AppPath("onenote.exe") ?? "onenote:", Shell = true, Reuse = any };
                case "spotify": {
                    foreach (var exe in new[] { Path.Combine(roaming, @"Spotify\Spotify.exe"), Path.Combine(local, @"Microsoft\WindowsApps\Spotify.exe") })
                        if (File.Exists(exe)) return new Plan { Proc = "spotify", File = exe, Shell = true, OnlyOne = true, Reuse = any };
                    if (HasProtocol("spotify")) return new Plan { Proc = "spotify", File = "spotify:", Shell = true, OnlyOne = true, Reuse = any };
                    return Browser("https://open.spotify.com", h => h.ToInt64() == s.LastWindow); // not installed: web player
                }
                case "start": { // an app from the Start list: its id, its program, its name
                    var p = s.Arg.Split('|'); string id = p[0], proc = p.Length > 1 && p[1] != "" ? p[1] : Who.Short(Who.Program(id, p[p.Length - 1]), p[p.Length - 1]);
                    return new Plan { Proc = proc != "" ? proc : "?", Key = "start:" + id, Name = p[p.Length - 1], Called = p[p.Length - 1], Exe = Who.Program(id, p[p.Length - 1]), Owns = h => Who.Owns(id, h), File = "shell:AppsFolder\\" + id, Shell = true, Reuse = any, AnyNew = true };
                }
                case "file": {
                    if (!File.Exists(s.Arg)) throw new FileNotFoundException("The file has moved or was deleted", s.Arg);
                    string opener = Native.OpenerOf(s.Arg);
                    var rx = new Regex(@"(^|[\s*\\/\[(])" + Regex.Escape(Path.GetFileNameWithoutExtension(s.Arg)) + "(" + Regex.Escape(Path.GetExtension(s.Arg)) + @")?($|[\s*\])])", RegexOptions.IgnoreCase);
                    return new Plan { Proc = opener ?? "?", File = s.Arg, Shell = true, AnyNew = true, Named = h => {
                        string proc = Native.ProcOf(h);
                        return (opener == null ? proc != "explorer" : proc == opener) && rx.IsMatch(Native.Title(h));
                    } };
                }
                default: {
                    string target = s.Arg.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? Shortcut.Target(s.Arg) : s.Arg;
                    return new Plan { Proc = Path.GetFileNameWithoutExtension(target).ToLowerInvariant(), Key = s.Arg, Called = s.Label, Exe = target, File = s.Arg, Shell = true, Reuse = any, AnyNew = true };
                }
            }
        }

        static Plan Browser(string url, Func<IntPtr, bool> reuse, Func<string, bool> likely = null) {
            string site = Slot.Host(url).ToLowerInvariant(); likely = likely ?? Tabs.Guess(site);
            string exe = DefaultBrowser();
            if (exe == null) return new Plan { Proc = "?", File = url, Shell = true, AnyNew = true, Host = site, Likely = likely, Reuse = reuse }; // let Windows choose
            string name = Path.GetFileNameWithoutExtension(exe).ToLowerInvariant();
            bool fox = Regex.IsMatch(name, "firefox|zen|librewolf|waterfox|floorp");
            return new Plan { Proc = name, File = exe, Args = (fox ? "-new-window " : "--new-window ") + "\"" + url + "\"", Reuse = reuse, Host = site, Likely = likely };
        }

        internal static string DefaultBrowser() {
            try {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice")) {
                    if (k?.GetValue("ProgId") is string id)
                        using (var c = Registry.ClassesRoot.OpenSubKey(id + @"\shell\open\command")) {
                            var m = Regex.Match(c?.GetValue(null) as string ?? "", "^\\s*(?:\"([^\"]+)\"|(\\S+\\.exe))", RegexOptions.IgnoreCase);
                            string exe = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
                            if (File.Exists(exe)) return exe;
                        }
                }
            } catch (System.Security.SecurityException) { }
            return AppPath("msedge.exe") ?? AppPath("chrome.exe");
        }

        internal static string AppPath(string exe) {
            foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
                using (var k = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\" + exe))
                    if (k?.GetValue(null) is string p && File.Exists(p = p.Trim('"'))) return p;
            return null;
        }

        static bool HasProtocol(string p) { using (var k = Registry.ClassesRoot.OpenSubKey(p)) return k?.GetValue("URL Protocol") != null; }

        // ---- placing ----
        static bool Place(IntPtr h, RECT want, int tries = 12) {
            const uint NoAsk = 0x400, NoActivate = 0x10, Async = 0x4000, NoMove = 2, NoSize = 1;
            for (int i = 0; i < tries && Native.IsWindow(h); i++) {
                if (Native.IsIconic(h) || Native.IsZoomed(h)) { Native.ShowWindowAsync(h, 9); Thread.Sleep(90); if (Native.IsIconic(h) || Native.IsZoomed(h)) continue; }
                Native.GetWindowRect(h, out var w); var v = Native.Visible(h);
                int l = want.L - (v.L - w.L), t = want.T - (v.T - w.T), r = want.R + (w.R - v.R), b = want.B + (w.B - v.B);
                // Spotify turns down anything under 800 x 600 when asked. It can be drawn smaller (Shrink), so after two polite
                // tries its size is set without asking. Other apps keep their minimum: forced smaller, they'd hide their buttons.
                bool firm = i >= 2 && (v.W > want.W + 2 || v.H > want.H + 2) && Shrink.Can(Native.ProcOf(h));
                if (firm) { Shrink.Least(h, out int lw, out int lt); r = Math.Max(r, l + lw); b = Math.Max(b, t + lt); }
                Native.SetWindowPos(h, IntPtr.Zero, l, t, r - l, b - t, NoActivate | (firm ? NoAsk : Async));
                Thread.Sleep(60);
                var now = Native.Visible(h);
                // Close enough, or the right corner but the app insists on being bigger.
                if (now.Near(want) || (i >= 4 && Math.Abs(now.L - want.L) <= 2 && Math.Abs(now.T - want.T) <= 2)) break;
            }
            if (!Native.IsWindow(h)) return false;
            // Bring to the front without stealing the keyboard.
            Native.SetWindowPos(h, new IntPtr(-1), 0, 0, 0, 0, NoActivate | Async | NoMove | NoSize);
            Native.SetWindowPos(h, new IntPtr(-2), 0, 0, 0, 0, NoActivate | Async | NoMove | NoSize);
            var e = Native.Visible(h);
            return Math.Abs(e.L - want.L) < 40 && Math.Abs(e.T - want.T) < 40;
        }
    }
}
