using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace OneTap {
    /// Kinds: claude, claudeapp, web, notepad, chrome, onenote (no longer offered), spotify, app, file
    public class Slot {
        public string Kind, Arg = "";
        public long LastWindow;
        public string Label {
            get {
                switch (Kind) {
                    case "claude": return "Claude";
                    case "none": return "Empty";
                    case "claudeapp": return "Claude app";
                    case "notepad": return "Notepad";
                    case "chrome": return "Chrome";
                    case "onenote": return "OneNote";
                    case "spotify": return "Spotify";
                    case "web": return Host(Arg);
                    case "start": return Arg.Split('|').Last();
                    default: return Path.GetFileNameWithoutExtension(Arg);
                }
            }
        }
        public static string Host(string url) {
            try { var h = new Uri(url).Host; return h.StartsWith("www.") ? h.Substring(4) : h; } catch { return "Website"; }
        }
    }

    /// One saved screen: its name, how many apps, how big each is, what opens, and where.
    public class Setup {
        public string Name = "My setup", Screen = "";
        public int Count = 3;
        public double X = .5, L = .5, R = .5; // left/right split, then top/bottom on each side
        public Slot[] Slots = { new Slot { Kind = "claude" }, new Slot { Kind = "notepad" }, new Slot { Kind = "spotify" }, new Slot { Kind = "none" } };
        public Setup Copy(string name) => new Setup { Name = name, Screen = Screen, Count = Count, X = X, L = L, R = R, Slots = Array.ConvertAll(Slots, k => new Slot { Kind = k.Kind, Arg = k.Arg, LastWindow = k.LastWindow }) };
    }

    public class Config {
        public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OneTap");
        static readonly string File_ = Path.Combine(Dir, "settings.txt");
        public const int Most = 6;
        public List<Setup> Setups = new List<Setup> { new Setup() };
        public int At;
        public Setup Now => Setups[At];
        public Slot[] Slots => Now.Slots;
        /// How many apps share the screen, 1 to 4. Tiles: 0 left (or top left), 1 right (or top right), 2 bottom right, 3 bottom left.
        public int Count { get => Now.Count; set => Now.Count = value; }
        public string Screen { get => Now.Screen; set => Now.Screen = value; }
        public bool Shown(int i) => i < Count;
        public bool Active(int i) => i < Count && Slots[i].Kind != "none";
        public bool ToldAboutTray, Reuse = true, Music = true, MusicSmall;
        public string MusicAt = "";
        public string LastVersion = "";
        /// Which program really shows an app's window, learned each time one opens. A launcher often starts another.
        public Dictionary<string, string> Learned = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// The row of apps under the monitor.
        public List<Slot> Apps = new List<Slot> { new Slot { Kind = "claudeapp" }, new Slot { Kind = "claude" }, new Slot { Kind = "chrome" }, new Slot { Kind = "spotify" }, new Slot { Kind = "notepad" } };

        public static Config Load() {
            var c = new Config(); var u = c.Now; bool named = false, own = false;
            try {
                foreach (var line in File.ReadAllLines(File_)) {
                    int i = line.IndexOf('='); if (i < 0) continue;
                    string k = line.Substring(0, i), v = line.Substring(i + 1);
                    if (k == "at") int.TryParse(v, out c.At);
                    else if (k == "setup") { if (named) c.Setups.Add(u = new Setup()); named = true; u.Name = v; }
                    else if (k == "screen") u.Screen = v;
                    else if (k == "version") c.LastVersion = v;
                    else if (k == "count") { if (int.TryParse(v, out int n) && n >= 1 && n <= 4) u.Count = n; }
                    else if (k == "split") {
                        var p = v.Split('|');
                        double D(string t) => double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double d) ? Math.Max(.2, Math.Min(.8, d)) : .5;
                        if (p.Length == 3) { u.X = D(p[0]); u.L = D(p[1]); u.R = D(p[2]); }
                    }
                    else if (k == "music") c.Music = v == "1";
                    else if (k == "musicsmall") c.MusicSmall = v == "1";
                    else if (k == "musicat") c.MusicAt = v;
                    else if (k == "reuse") c.Reuse = v == "1";
                    else if (k == "tray") c.ToldAboutTray = v == "1";
                    else if (k == "learned") { var p = v.Split('\t'); if (p.Length == 2) c.Learned[p[0]] = p[1]; }
                    else if (k == "apps") { own = true; c.Apps.Clear(); }
                    else if (k == "app") { var p = v.Split(new[] { '\t' }, 2); if (p.Length == 2 && p[0] != "") c.Apps.Add(new Slot { Kind = p[0], Arg = p[1] }); }
                    else if (k.StartsWith("slot")) {
                        var p = v.Split(new[] { '\t' }, 3); int n = k[4] - '0';
                        if (p.Length == 3 && n >= 0 && n < 4) { long.TryParse(p[1], out long w); u.Slots[n] = new Slot { Kind = p[0], LastWindow = w, Arg = p[2] }; }
                    }
                }
            } catch (IOException) { } catch (UnauthorizedAccessException) { }
            if (!own) foreach (var s in c.Setups.SelectMany(x => x.Slots).Where(x => x.Kind == "web" || x.Kind == "app" && !new[] { "chrome", "google chrome", "spotify", "notepad", "claude" }.Contains(Path.GetFileNameWithoutExtension(x.Arg).ToLowerInvariant()))) if (!c.Apps.Any(a => a.Kind == s.Kind && a.Arg == s.Arg)) c.Apps.Add(new Slot { Kind = s.Kind, Arg = s.Arg }); // what you already use starts in the row
            if (c.At < 0 || c.At >= c.Setups.Count) c.At = 0;
            return c;
        }

        public void Save() {
            try {
                Directory.CreateDirectory(Dir);
                var l = new List<string> { "tray=" + (ToldAboutTray ? "1" : "0"), "reuse=" + (Reuse ? "1" : "0"), "version=" + LastVersion, "at=" + At, "music=" + (Music ? "1" : "0"), "musicsmall=" + (MusicSmall ? "1" : "0"), "musicat=" + MusicAt };
                l.Add("apps=" + Apps.Count); foreach (var a in Apps) l.Add("app=" + a.Kind + "\t" + a.Arg);
                foreach (var p in Learned.Take(200)) l.Add("learned=" + p.Key + "\t" + p.Value);
                foreach (var u in Setups) {
                    l.Add("setup=" + u.Name); l.Add("screen=" + u.Screen); l.Add("count=" + u.Count);
                    l.Add(FormattableString.Invariant($"split={u.X:0.###}|{u.L:0.###}|{u.R:0.###}"));
                    for (int i = 0; i < 4; i++) l.Add($"slot{i}={u.Slots[i].Kind}\t{u.Slots[i].LastWindow}\t{u.Slots[i].Arg}");
                }
                File.WriteAllLines(File_ + ".tmp", l); // never leave half a file
                if (File.Exists(File_)) File.Replace(File_ + ".tmp", File_, null); else File.Move(File_ + ".tmp", File_);
            } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        /// What the last tap did, for finding faults. No page titles or addresses.
        static readonly List<string> run = new List<string>();
        public static void Note(string s) {
            lock (run) {
                if (s == null) { run.Clear(); return; }
                run.Add(DateTime.Now.ToString("HH:mm:ss.fff ") + s);
                try { File.WriteAllLines(Path.Combine(Dir, "last-run.txt"), run); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        /// Last problem only, kept on this PC, so a fault can be looked at.
        public static void Log(Exception e) { try { Directory.CreateDirectory(Dir); File.WriteAllText(Path.Combine(Dir, "last-problem.txt"), DateTime.Now + "\r\n" + e); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

        public Screen2 PickScreen(List<Screen2> all) =>
            all.Find(s => s.Name == Screen) ?? all.Find(s => !s.Primary) ?? all[0];

        // ---- desktop icon and start-up ----
        public static string DesktopIcon => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Bamboo Sunday.lnk");

        public static void AddDesktopIcon() {
            Shortcut.Create(DesktopIcon, Updater.Home, "--go", Dir, "Set up my second monitor", IconFile());
        }

        /// Windows remembers old icons by file name, so each new picture gets a new name.
        const string IconName = "sunday-1.ico";
        static string IconFile() {
            string f = Path.Combine(Dir, IconName);
            if (!File.Exists(f)) using (var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("onetap.ico")) using (var o = File.Create(f)) s.CopyTo(o);
            return f;
        }

        /// Gives shortcuts made by an earlier version the current name and icon.
        public static void RefreshIcons() {
            string old = Path.Combine(Path.GetDirectoryName(DesktopIcon), "Set up my screen.lnk");
            if (File.Exists(old) && string.Equals(Shortcut.Target(old), Updater.Home, StringComparison.OrdinalIgnoreCase)) {
                if (File.Exists(DesktopIcon)) File.Delete(old); else File.Move(old, DesktopIcon); // moved, so it keeps its place
                SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
            }
            if (File.Exists(Path.Combine(Dir, IconName))) return;
            IconFile();
            if (File.Exists(DesktopIcon)) AddDesktopIcon();
            File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Bamboo Sunday.lnk")); AddStartMenu();
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
        }
        [System.Runtime.InteropServices.DllImport("shell32")] static extern void SHChangeNotify(int e, uint f, IntPtr a, IntPtr b);

        public static void AddStartMenu() {
            string menu = Environment.GetFolderPath(Environment.SpecialFolder.Programs), f = Path.Combine(menu, "Bamboo Sunday.lnk");
            File.Delete(Path.Combine(menu, "OneTap.lnk")); File.Delete(Path.Combine(menu, "Sunday.lnk")); // its names before
            if (!File.Exists(f)) { Directory.CreateDirectory(Path.GetDirectoryName(f)); Shortcut.Create(f, Updater.Home, "", Dir, "Sunday", IconFile()); }
        }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public static bool StartsWithWindows {
            get { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k?.GetValue("OneTap") != null; }
            set {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) {
                    if (value) k.SetValue("OneTap", "\"" + Updater.Home + "\" --tray"); else k.DeleteValue("OneTap", false);
                }
            }
        }
    }
}
