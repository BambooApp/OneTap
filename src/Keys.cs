using System;
using System.Runtime.InteropServices;
using System.Threading;
using WF = System.Windows.Forms;

namespace OneTap {
    /// Page Up belongs to Sunday: it hears the key before other programs do, and keeps it.
    static class PageUpKey {
        delegate IntPtr Proc(int code, IntPtr msg, ref Info i);
        [StructLayout(LayoutKind.Sequential)] struct Info { public uint vk, scan, flags, time; public IntPtr extra; }
        [DllImport("user32", SetLastError = true)] static extern IntPtr SetWindowsHookExW(int id, Proc p, IntPtr mod, uint thread);
        [DllImport("user32")] static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr msg, ref Info i);
        [DllImport("user32")] static extern short GetAsyncKeyState(int vk);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string n);

        static Proc keep; static IntPtr hook; static bool down, escDown; static Action act, esc;
        static bool Held(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

        public static void Start(Action pageUp, Action escape) {
            act = pageUp; esc = escape; keep = Hear;
            var t = new Thread(() => { // its own thread, so typing never waits for the app
                Hook();
                // The newest listener hears keys first. Renewing keeps Sunday ahead of programs started later.
                var again = new WF.Timer { Interval = 15000 }; again.Tick += (_, __) => { if (!down) Hook(); }; again.Start();
                WF.Application.Run();
            }) { IsBackground = true, Name = "Page Up", Priority = ThreadPriority.AboveNormal };
            t.SetApartmentState(ApartmentState.STA); t.Start();
        }

        static void Hook() {
            var fresh = SetWindowsHookExW(13, keep, GetModuleHandleW(null), 0);
            if (fresh == IntPtr.Zero) return;
            if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
            hook = fresh;
        }

        static IntPtr Hear(int code, IntPtr msg, ref Info i) {
            // Esc is only taken while a screenshot is open, wherever the keyboard happens to be.
            if (code == 0 && i.vk == 0x1B && (Shot.Active || escDown)) {
                bool press = (int)msg == 0x100 || (int)msg == 0x104;
                if (press && !escDown) { escDown = true; esc(); } else if (!press) escDown = false;
                return (IntPtr)1;
            }
            if (code == 0 && i.vk == 0x21) {
                bool press = (int)msg == 0x100 || (int)msg == 0x104;
                if (press && !down) {
                    if (Held(0x10) || Held(0x11) || Held(0x12) || Held(0x5B) || Held(0x5C)) return CallNextHookEx(hook, code, msg, ref i); // Ctrl/Shift/Alt/Win + Page Up stay normal
                    down = true; act(); return (IntPtr)1;
                }
                if (down) { if (!press) down = false; return (IntPtr)1; }
            }
            return CallNextHookEx(hook, code, msg, ref i);
        }
    }
}
