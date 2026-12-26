using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace OneTap {
    /// Reads and writes Windows shortcut (.lnk) files.
    static class Shortcut {
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        interface IShellLinkW {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder f, int n, IntPtr fd, uint flags);
            void GetIDList(out IntPtr p); void SetIDList(IntPtr p);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string s);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string s);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string s);
            void GetHotkey(out short k); void SetHotkey(short k);
            void GetShowCmd(out int c); void SetShowCmd(int c);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n, out int i);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string s, int i);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string s, uint r);
            void Resolve(IntPtr h, uint f);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string s);
        }

        public static void Create(string lnk, string exe, string args, string dir, string about, string icon) {
            var o = new ShellLink(); var l = (IShellLinkW)o;
            l.SetPath(exe); l.SetArguments(args); l.SetWorkingDirectory(dir); l.SetDescription(about); l.SetIconLocation(icon, 0);
            ((IPersistFile)o).Save(lnk, true);
        }

        public static string Target(string lnk) {
            try {
                var o = new ShellLink(); ((IPersistFile)o).Load(lnk, 0);
                var s = new StringBuilder(1024); ((IShellLinkW)o).GetPath(s, 1024, IntPtr.Zero, 0);
                return s.Length > 0 ? s.ToString() : lnk;
            } catch (COMException) { return lnk; }
        }
    }
}
