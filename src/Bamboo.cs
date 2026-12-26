using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace OneTap {
    /// Opens Bamboo's chat and pastes what was just copied into it. Nothing is sent until you press send.
    static class Bamboo {
#if TESTFEED
        const string Url = "http://127.0.0.1:8123/#chat", Site = "127.0.0.1";
#else
        const string Url = "https://appbamboo.co/#chat", Site = "appbamboo.co";
#endif
        [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] static extern void keybd_event(byte k, byte s, uint f, UIntPtr e);

        /// Your words (and maybe a picture), typed into the chat and sent.
        public static async Task<bool> Say(System.Windows.Threading.Dispatcher ui, string words, Clips.Clip pic, Action found) {
            void Put(Clips.Clip c) => ui.Invoke(() => Clips.Put(c)); var text = new Clips.Clip { Kind = 't', Text = words };
            Put(pic ?? text); ready = found; bool ok; try { ok = await Send(); } finally { ready = null; } if (!ok) return false; var h = GetForegroundWindow();
            if (pic != null) { await Task.Delay(1500); if (words != "") { Put(text); await Task.Delay(80); if (GetForegroundWindow() != h) return false; OneTap.Paste.Ctrl(0x56); } } // the picture settles first
            await Task.Delay(450); if (GetForegroundWindow() != h) return false; OneTap.Paste.Tap(0x0D); await Task.Delay(250); return true;
        }
        static Action ready;

        /// True when what was copied is in the chat.
        public static Task<bool> Send() => Task.Run(() => {
            try {
                var open = Native.AppWindows().Where(Tabs.IsBrowser).ToList(); var known = IntPtr.Zero;
                using (var stop = new CancellationTokenSource(5000)) known = Tabs.Find(open, Site, Tabs.Guess(Site), stop.Token);
                if (known != IntPtr.Zero && Paste(known, 700)) return true; // the chat that's already open
                string exe = known != IntPtr.Zero ? Native.PathOf(known) : Engine.DefaultBrowser(); // the browser you use Bamboo in
                if (exe == null) Process.Start(new ProcessStartInfo(Url) { UseShellExecute = true })?.Dispose(); else Process.Start(new ProcessStartInfo(exe, "\"" + Url + "\"") { UseShellExecute = false })?.Dispose();
                var t = Stopwatch.StartNew();
                while (t.ElapsedMilliseconds < 20000) {
                    Thread.Sleep(300);
                    foreach (var h in Native.AppWindows().Where(Tabs.IsBrowser).Take(4)) if (Paste(h, 0)) return true;
                }
            } catch (Exception e) { Config.Log(e); }
            return false;
        });

        static bool Paste(IntPtr h, int wait) {
            var t = Stopwatch.StartNew(); AutomationElement box = null;
            var want = new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit), new PropertyCondition(AutomationElement.NameProperty, "Ask for anything"));
            do {
                try { box = AutomationElement.FromHandle(h).FindFirst(TreeScope.Descendants, want); } catch (ElementNotAvailableException) { } catch (COMException) { }
                if (box == null) Thread.Sleep(100);
            } while (box == null && t.ElapsedMilliseconds < wait);
            if (box == null || !Tabs.Shows(h, Site)) return false;
            Thread.Sleep(350); ready?.Invoke(); if (Native.IsIconic(h)) Native.ShowWindowAsync(h, 9);
            SetForegroundWindow(h); try { box.SetFocus(); } catch (InvalidOperationException) { }
            for (int i = 0; i < 15 && GetForegroundWindow() != h; i++) Thread.Sleep(60);
            if (GetForegroundWindow() != h) return false; // never paste into some other program
            Thread.Sleep(150);
            keybd_event(0x11, 0, 0, UIntPtr.Zero); keybd_event(0x56, 0, 0, UIntPtr.Zero); Thread.Sleep(30); keybd_event(0x56, 0, 2, UIntPtr.Zero); keybd_event(0x11, 0, 2, UIntPtr.Zero);
            return true;
        }
    }
}
