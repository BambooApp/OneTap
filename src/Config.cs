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
        public Slot[] Slots = { new Slot { Kind = "claude" }, new Slot { Kind = "notepad" }, new Slot { Kind = "spotify" } };
        public string Screen = "";
        public bool ToldAboutTray, PageUp = true;
        public string LastVersion = "";

        public static Config Load() {
            var c = new Config();
            try {
                foreach (var line in File.ReadAllLines(File_)) {
                    int i = line.IndexOf('='); if (i < 0) continue;
                    string k = line.Substring(0, i), v = line.Substring(i + 1);
                    if (k == "screen") c.Screen = v;
                    else if (k == "version") c.LastVersion = v;
                    else if (k == "pageup") c.PageUp = v == "1";
                    else if (k == "tray") c.ToldAboutTray = v == "1";
                    else if (k.StartsWith("slot")) {
                        var p = v.Split(new[] { '\t' }, 3); int n = k[4] - '0';
                        if (p.Length == 3 && n >= 0 && n < 3) { long.TryParse(p[1], out long w); c.Slots[n] = new Slot { Kind = p[0], LastWindow = w, Arg = p[2] }; }
                    }
                }
            } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return c;
        }

        public void Save() {
            try {
                Directory.CreateDirectory(Dir);
                var l = new List<string> { "screen=" + Screen, "tray=" + (ToldAboutTray ? "1" : "0"), "pageup=" + (PageUp ? "1" : "0"), "version=" + LastVersion };
                for (int i = 0; i < 3; i++) l.Add($"slot{i}={Slots[i].Kind}\t{Slots[i].LastWindow}\t{Slots[i].Arg}");
                File.WriteAllLines(File_, l);
            } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        /// Last problem only, kept on this PC, so a fault can be looked at.
        public static void Log(Exception e) { try { Directory.CreateDirectory(Dir); File.WriteAllText(Path.Combine(Dir, "last-problem.txt"), DateTime.Now + "\r\n" + e); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

        public Screen2 PickScreen(List<Screen2> all) =>
            all.Find(s => s.Name == Screen) ?? all.Find(s => !s.Primary) ?? all[0];

        // ---- desktop icon and start-up ----
        public static string DesktopIcon => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Set up my screen.lnk");

        public static void AddDesktopIcon() {
            Shortcut.Create(DesktopIcon, Updater.Home, "--go", Dir, "Set up my second monitor");
        }

        public static void AddStartMenu() {
            string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "OneTap.lnk");
            if (!File.Exists(f)) { Directory.CreateDirectory(Path.GetDirectoryName(f)); Shortcut.Create(f, Updater.Home, "", Dir, "OneTap"); }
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
