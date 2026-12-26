using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32;

namespace OneTap {
    /// Kinds: claude, claudeapp, web, notepad, onenote, spotify, app, file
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
                    case "onenote": return "OneNote";
                    case "spotify": return "Spotify";
                    case "web": return Host(Arg);
                    default: return Path.GetFileNameWithoutExtension(Arg);
                }
            }
        }
        public static string Host(string url) {
            try { var h = new Uri(url).Host; return h.StartsWith("www.") ? h.Substring(4) : h; } catch { return "Website"; }
        }
    }

    public class Config {
        public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OneTap");
        static readonly string File_ = Path.Combine(Dir, "settings.txt");
        public Slot[] Slots = { new Slot { Kind = "claude" }, new Slot { Kind = "notepad" }, new Slot { Kind = "spotify" }, new Slot { Kind = "none" } };
        /// How many apps share the screen, 1 to 4. Tiles: 0 left (or top left), 1 right (or top right), 2 bottom right, 3 bottom left.
        public int Count = 3;
        public bool Shown(int i) => i < Count;
        public bool Active(int i) => i < Count && Slots[i].Kind != "none";
        public string Screen = "";
        public bool ToldAboutTray, Reuse = true;
        public string LastVersion = "";

        public static Config Load() {
            var c = new Config();
            try {
                foreach (var line in File.ReadAllLines(File_)) {
                    int i = line.IndexOf('='); if (i < 0) continue;
                    string k = line.Substring(0, i), v = line.Substring(i + 1);
                    if (k == "screen") c.Screen = v;
                    else if (k == "version") c.LastVersion = v;
                    else if (k == "count") { if (int.TryParse(v, out int n) && n >= 1 && n <= 4) c.Count = n; }
                    else if (k == "reuse") c.Reuse = v == "1";
                    else if (k == "tray") c.ToldAboutTray = v == "1";
                    else if (k.StartsWith("slot")) {
                        var p = v.Split(new[] { '\t' }, 3); int n = k[4] - '0';
                        if (p.Length == 3 && n >= 0 && n < 4) { long.TryParse(p[1], out long w); c.Slots[n] = new Slot { Kind = p[0], LastWindow = w, Arg = p[2] }; }
                    }
                }
            } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return c;
        }

        public void Save() {
            try {
                Directory.CreateDirectory(Dir);
                var l = new List<string> { "screen=" + Screen, "tray=" + (ToldAboutTray ? "1" : "0"), "reuse=" + (Reuse ? "1" : "0"), "version=" + LastVersion };
                l.Add("count=" + Count);
                for (int i = 0; i < 4; i++) l.Add($"slot{i}={Slots[i].Kind}\t{Slots[i].LastWindow}\t{Slots[i].Arg}");
                File.WriteAllLines(File_, l);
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
        public static string DesktopIcon => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Set up my screen.lnk");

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

        /// Gives shortcuts made by an earlier version the current icon.
        public static void RefreshIcons() {
            if (File.Exists(Path.Combine(Dir, IconName))) return;
            IconFile();
            if (File.Exists(DesktopIcon)) AddDesktopIcon();
            File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Sunday.lnk")); AddStartMenu();
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
        }
        [System.Runtime.InteropServices.DllImport("shell32")] static extern void SHChangeNotify(int e, uint f, IntPtr a, IntPtr b);

        public static void AddStartMenu() {
            string menu = Environment.GetFolderPath(Environment.SpecialFolder.Programs), f = Path.Combine(menu, "Sunday.lnk");
            File.Delete(Path.Combine(menu, "OneTap.lnk")); // its name before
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
