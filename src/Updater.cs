using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;

namespace OneTap {
    /// Keeps the app in one permanent place and swaps in new versions by itself.
    static class Updater {
#if TESTFEED
        const string Feed = "http://127.0.0.1:8099/";
#else
        const string Feed = "https://raw.githubusercontent.com/BambooApp/OneTap/main/";
#endif
        public static readonly string Home = Path.Combine(Config.Dir, "OneTap.exe");
        static readonly string Old = Path.Combine(Config.Dir, "OneTap.old.exe"), New = Path.Combine(Config.Dir, "OneTap.new.exe");
        static string Me => Assembly.GetExecutingAssembly().Location;
        public static readonly Version Mine = Assembly.GetExecutingAssembly().GetName().Version;
        public static string Nice(Version v) => v.Major + "." + v.Minor + (v.Build > 0 ? "." + v.Build : "");

        static Version VersionOf(string exe) { try { return new Version(FileVersionInfo.GetVersionInfo(exe).FileVersion); } catch (Exception) { return new Version(0, 0); } }
        static void Remove(string f) { try { File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

        /// A running program can't be overwritten, but it can be renamed out of the way.
        static void PutInPlace(string fresh) {
            Remove(Old);
            if (File.Exists(Old)) File.Move(Old, Old + "." + DateTime.Now.Ticks);
            bool had = File.Exists(Home);
            if (had) File.Move(Home, Old);
            try { File.Move(fresh, Home); } catch { if (had) File.Move(Old, Home); throw; }
        }

        /// Opened from Downloads or anywhere else: install if newer, then hand over. True means this copy should close.
        public static bool HandOver(string[] args) {
            if (string.Equals(Me, Home, StringComparison.OrdinalIgnoreCase)) {
                try { Config.RefreshIcons(); Config.AddStartMenu(); } catch (Exception e) { Config.Log(e); }
                foreach (var f in Directory.GetFiles(Config.Dir, "OneTap.old.exe*")) Remove(f);
                return false;
            }
            try {
                Directory.CreateDirectory(Config.Dir);
                if (VersionOf(Home) < Mine) {
                    int me = Process.GetCurrentProcess().Id;
                    foreach (var p in Process.GetProcesses().Where(p => p.Id != me && p.ProcessName.StartsWith("OneTap", StringComparison.OrdinalIgnoreCase))) // an older OneTap still running
                        try { p.Kill(); p.WaitForExit(4000); } catch (Exception) { }
                    File.WriteAllBytes(New, File.ReadAllBytes(Me));
                    PutInPlace(New);
                }
                try { Config.RefreshIcons(); Config.AddStartMenu(); } catch (Exception e) { Config.Log(e); }
                Start(string.Join(" ", args));
                return true;
            } catch (Exception e) { Config.Log(e); return false; } // can't install: still work from here
        }

        public static void Start(string args) => Process.Start(new ProcessStartInfo(Home, args) { UseShellExecute = false, WorkingDirectory = Config.Dir })?.Dispose();

        /// Fetches and installs a newer version. Returns it, or null when there is nothing new.
        public static Version Check() {
            if (!string.Equals(Me, Home, StringComparison.OrdinalIgnoreCase)) return null;
            try {
                string[] info; byte[] data; Version v;
                using (var web = new WebClient()) {
                    web.Headers[HttpRequestHeader.CacheControl] = "no-cache";
                    info = Latest(web).Split(new[] { '\r', '\n', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (info.Length < 2 || !Version.TryParse(info[0], out v) || v <= VersionOf(Home)) return null;
                    data = web.DownloadData(Feed + "versions/OneTap-" + info[0] + ".exe");
                }
                using (var sha = SHA256.Create())
                    if (!BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").Equals(info[1], StringComparison.OrdinalIgnoreCase)) return null; // half-published or damaged: try later
                File.WriteAllBytes(New, data);
                if (!Works(New)) { Remove(New); return null; }
                PutInPlace(New);
                return v;
            } catch (WebException) { return null; } // offline
            catch (Exception e) { Config.Log(e); return null; }
        }

        /// Asks GitHub directly, because its file servers can be 5 minutes behind.
        static string Latest(WebClient web) {
#if !TESTFEED
            try {
                using (var api = new WebClient()) {
                    api.Headers[HttpRequestHeader.UserAgent] = "Sunday"; api.Headers[HttpRequestHeader.Accept] = "application/vnd.github.raw";
                    return api.DownloadString("https://api.github.com/repos/BambooApp/OneTap/contents/latest.txt?ref=main");
                }
            } catch (WebException) { }
#endif
            return web.DownloadString(Feed + "latest.txt");
        }

        /// Never switch to a version that can't even open.
        static bool Works(string exe) {
            using (var p = Process.Start(new ProcessStartInfo(exe, "--selftest") { UseShellExecute = false })) {
                if (p.WaitForExit(30000)) return p.ExitCode == 77;
                try { p.Kill(); } catch (InvalidOperationException) { }
                return false;
            }
        }
    }
}
