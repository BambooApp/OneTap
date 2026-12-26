using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace OneTap {
    /// "Put it back": remembers where windows were before Sunday moved them.
    static class Undo {
        [StructLayout(LayoutKind.Sequential)] struct PLACE { public int len, flags, show, minX, minY, maxX, maxY; public RECT normal; }
        [DllImport("user32")] static extern bool GetWindowPlacement(IntPtr h, ref PLACE p);
        [DllImport("user32")] static extern bool SetWindowPlacement(IntPtr h, ref PLACE p);
        class Was { public string Proc; public bool Fresh; public PLACE Place; public RECT Rect, Put; }

        static readonly string File_ = Path.Combine(Config.Dir, "put-back.txt");
        static readonly Dictionary<IntPtr, Was> moved = new Dictionary<IntPtr, Was>();
        static Dictionary<IntPtr, Was> now = new Dictionary<IntPtr, Was>();
        static List<IntPtr> order = new List<IntPtr>();

        public static bool Any { get { lock (moved) return moved.Keys.Any(Native.IsWindow); } }

        /// Before anything moves: note every window and which is in front.
        public static void Look() {
            var all = Native.AppWindows(); var d = new Dictionary<IntPtr, Was>();
            foreach (var h in all) {
                var p = new PLACE { len = Marshal.SizeOf(typeof(PLACE)) }; GetWindowPlacement(h, ref p); Native.GetWindowRect(h, out var r);
                d[h] = new Was { Proc = Native.ProcOf(h), Place = p, Rect = r };
            }
            lock (moved) { now = d; if (!moved.Keys.Any(Native.IsWindow)) { moved.Clear(); order = all; } }
        }

        public static void Moving(IntPtr h) {
            lock (moved) {
                bool known = now.TryGetValue(h, out var n);
                // Tapping twice must not forget the real starting place.
                if (moved.TryGetValue(h, out var m) && known && n.Place.show != 2 && n.Rect.Near(m.Put, 12)) return;
                moved[h] = known ? n : new Was { Proc = Native.ProcOf(h), Fresh = true };
            }
        }
        public static void Moved(IntPtr h) { lock (moved) if (moved.TryGetValue(h, out var m)) Native.GetWindowRect(h, out m.Put); }

        public static int PutBack() {
            KeyValuePair<IntPtr, Was>[] list; IntPtr[] z;
            lock (moved) { list = moved.ToArray(); z = order.ToArray(); moved.Clear(); order.Clear(); }
            int n = 0;
            foreach (var kv in list) {
                var h = kv.Key; var m = kv.Value;
                if (!Native.IsWindow(h) || Native.ProcOf(h) != m.Proc) continue;
                Native.GetWindowRect(h, out var r);
                if (Native.IsIconic(h) || !r.Near(m.Put, 12)) continue; // you've moved it yourself since: leave it
                n++;
                if (m.Fresh) { Native.ShowWindowAsync(h, 7); continue; } // opened by Sunday: tuck it away, never close it
                var p = m.Place; if (p.show == 2) p.show = 7; else if (p.show == 1) p.show = 4;
                SetWindowPlacement(h, ref p);
                if (p.show == 4) for (int i = 0; i < 3; i++) { // twice, because a screen with another scale resizes it
                    Native.SetWindowPos(h, IntPtr.Zero, m.Rect.L, m.Rect.T, m.Rect.W, m.Rect.H, 0x14);
                    Native.GetWindowRect(h, out r); if (r.Near(m.Rect, 1)) break;
                }
            }
            foreach (var kv in list) if (kv.Value.Proc == "spotify" && Native.IsWindow(kv.Key) && !Native.IsIconic(kv.Key)) Shrink.Reset(kv.Key);
            var after = IntPtr.Zero; // and the same one in front
            foreach (var h in z) if (Native.IsWindow(h) && !Native.IsIconic(h)) { Native.SetWindowPos(h, after, 0, 0, 0, 0, 0x4013); after = h; }
            Save(); return n;
        }

        // Kept on disk so an update in between doesn't lose it.
        public static void Save() {
            try {
                lock (moved) File.WriteAllLines(File_, new[] { string.Join(",", order.Select(h => h.ToInt64())) }.Concat(moved.Select(k => {
                    var m = k.Value; var p = m.Place; int[] v = { m.Fresh ? 1 : 0, p.flags, p.show, p.minX, p.minY, p.maxX, p.maxY, p.normal.L, p.normal.T, p.normal.R, p.normal.B, m.Rect.L, m.Rect.T, m.Rect.R, m.Rect.B, m.Put.L, m.Put.T, m.Put.R, m.Put.B };
                    return k.Key.ToInt64() + "|" + m.Proc + "|" + string.Join(",", v);
                })));
            } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        public static void Load() {
            try {
                var l = File.ReadAllLines(File_); if (l.Length == 0) return;
                lock (moved) {
                    order = l[0].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => new IntPtr(long.Parse(x))).ToList();
                    foreach (var line in l.Skip(1)) {
                        var c = line.Split('|'); var h = new IntPtr(long.Parse(c[0])); if (!Native.IsWindow(h) || Native.ProcOf(h) != c[1]) continue;
                        var v = c[2].Split(',').Select(int.Parse).ToArray();
                        moved[h] = new Was { Proc = c[1], Fresh = v[0] == 1, Place = new PLACE { len = Marshal.SizeOf(typeof(PLACE)), flags = v[1], show = v[2], minX = v[3], minY = v[4], maxX = v[5], maxY = v[6], normal = new RECT(v[7], v[8], v[9], v[10]) }, Rect = new RECT(v[11], v[12], v[13], v[14]), Put = new RECT(v[15], v[16], v[17], v[18]) };
                    }
                }
            } catch (IOException) { } catch (UnauthorizedAccessException) { } catch (FormatException) { } catch (IndexOutOfRangeException) { }
        }
    }
}
