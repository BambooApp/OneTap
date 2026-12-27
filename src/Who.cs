using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace OneTap {
    /// Is this open window that app? Asked several ways, because apps answer to different ones.
    static class Who {
        [DllImport("shell32")] static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);
        [DllImport("shell32")] static extern int SHGetPropertyStoreForWindow(IntPtr h, [In] ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore s);
        [DllImport("kernel32")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern int GetPackageFamilyName(IntPtr p, ref uint n, StringBuilder s);
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("ole32")] static extern int PropVariantClear(ref VARIANT v);
        [StructLayout(LayoutKind.Sequential)] struct KEY { public Guid F; public int Id; }
        [StructLayout(LayoutKind.Sequential)] struct VARIANT { public ushort Type, a, b, c; public IntPtr P, Q; }
        [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IPropertyStore { [PreserveSig] int GetCount(out uint n); [PreserveSig] int GetAt(uint i, out KEY k); [PreserveSig] int GetValue([In] ref KEY k, out VARIANT v); }

        /// The name an app gives its windows for the taskbar.
        static string TaskbarId(IntPtr h) {
            try { var iid = typeof(IPropertyStore).GUID; if (SHGetPropertyStoreForWindow(h, ref iid, out var s) != 0 || s == null) return ""; var k = new KEY { F = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 }; string r = ""; if (s.GetValue(ref k, out var v) == 0) { if (v.Type == 31) r = Marshal.PtrToStringUni(v.P) ?? ""; PropVariantClear(ref v); } Marshal.ReleaseComObject(s); return r; } catch (COMException) { return ""; }
        }
        static string Family(IntPtr h) {
            GetWindowThreadProcessId(h, out uint pid); var p = OpenProcess(0x1000, false, pid); if (p == IntPtr.Zero) return ""; try { uint n = 300; var s = new StringBuilder(300); return GetPackageFamilyName(p, ref n, s) == 0 ? s.ToString() : ""; } finally { CloseHandle(p); }
        }

        /// id: how the Start list names the app.
        public static bool Owns(string id, IntPtr h) {
            string t = TaskbarId(h); if (t != "" && string.Equals(t, id, StringComparison.OrdinalIgnoreCase)) return true;
            int cut = id.IndexOf('!'); return cut > 0 && t == "" && string.Equals(Family(h), id.Substring(0, cut), StringComparison.OrdinalIgnoreCase);
        }

        /// Clearly part of that app, though its program has another name: a launcher and what it launches. Never just "it appeared at the same moment".
        public static bool Kin(IntPtr h, string name, string exe) {
            bool Has(string s) => !string.IsNullOrEmpty(s) && name.Length > 2 && s.IndexOf(name, StringComparison.CurrentCultureIgnoreCase) >= 0;
            if (string.IsNullOrEmpty(name)) return false; if (Has(Native.Title(h))) return true; string p = Native.PathOf(h); if (p == "") return false;
            try { var i = System.Diagnostics.FileVersionInfo.GetVersionInfo(p); if (Has(i.ProductName) || Has(i.FileDescription)) return true; } catch (IOException) { }
            string home = exe == null ? "" : Path.GetDirectoryName(exe) ?? ""; return home.Count(c => c == '\\') >= 2 && home.IndexOf(@"\Windows\", StringComparison.OrdinalIgnoreCase) < 0 && p.StartsWith(home + "\\", StringComparison.OrdinalIgnoreCase);
        }

        /// The program behind an entry in the Start list, or null.
        public static string Program(string id, string name) {
            try {
                string f = id;
                if (id.StartsWith("{") && id.IndexOf('}') is int e && e > 0 && Guid.TryParse(id.Substring(0, e + 1), out var g) && SHGetKnownFolderPath(g, 0, IntPtr.Zero, out var p) == 0) { f = Marshal.PtrToStringUni(p) + id.Substring(e + 1); Marshal.FreeCoTaskMem(p); }
                if (f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return f;
                foreach (var root in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms }.Select(Environment.GetFolderPath)) foreach (var l in Files(root, name + ".lnk")) { string to = Shortcut.Target(l); if (to.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return to; }
            } catch (Exception e) when (e is IOException || e is ArgumentException || e is UnauthorizedAccessException || e is COMException) { }
            return null;
        }
        static IEnumerable<string> Files(string dir, string name) {
            string[] a = { }, d = { }; try { a = Directory.GetFiles(dir, name); d = Directory.GetDirectories(dir); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { }
            return a.Concat(d.SelectMany(x => Files(x, name)));
        }
        /// "discord" for Discord.exe. An updater is only the door, so its own name says nothing.
        public static string Short(string exe, string name) { string s = exe == null ? "" : Path.GetFileNameWithoutExtension(exe).ToLowerInvariant(); return s == "update" ? name.ToLowerInvariant().Replace(" ", "") : s; }
    }
}
