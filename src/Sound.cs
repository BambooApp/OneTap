using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace OneTap {
    /// Hears what the computer is playing (not the microphone) and hands it to the film, in step with the picture.
    class Sound : IDisposable {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Devices { }
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
        interface IDevices { void Enum(); [PreserveSig] int Default(int flow, int role, out IDevice d); }
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("D666063F-1587-4E43-81F1-B948E807363F")]
        interface IDevice { void Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); void Props(); void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id); }
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2")]
        interface IClient {
            void Initialize(int share, uint flags, long buffer, long period, IntPtr format, IntPtr session); void Size(); void Latency(); void Padding(); void Supported();
            void MixFormat(out IntPtr f); void Period(); void Start(); void Stop(); void Reset(); void Event(); void Service(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        }
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317")]
        interface ICapture { [PreserveSig] int Get(out IntPtr data, out uint frames, out uint flags, out long pos, out long qpc); [PreserveSig] int Release(uint frames); [PreserveSig] int Next(out uint frames); }

        public readonly int Rate; // of the film's sound: 44100 or 48000
        IDevices all; IClient client; ICapture cap; string id = ""; int inRate, ch, bits; bool real;
        Thread work; Film2 film; long origin, written; volatile bool stop; long end; double carry; short lastL, lastR; public string Report = "";

        /// Null when this computer has nothing to play sound on.
        public static Sound TryOpen() { try { var s = new Sound(); return s; } catch (Exception e) when (e is COMException || e is InvalidCastException || e is NotSupportedException || e is UnauthorizedAccessException) { return null; } }
        Sound() { all = (IDevices)new Devices(); Open(); Rate = inRate == 44100 ? 44100 : 48000; }

        void Open() {
            Marshal.ThrowExceptionForHR(all.Default(0, 0, out var dev)); dev.GetId(out id);
            var g = typeof(IClient).GUID; dev.Activate(ref g, 23, IntPtr.Zero, out object o); client = (IClient)o;
            client.MixFormat(out IntPtr f);
            try {
                int tag = (ushort)Marshal.ReadInt16(f); ch = Marshal.ReadInt16(f, 2); inRate = Marshal.ReadInt32(f, 4); bits = Marshal.ReadInt16(f, 14);
                real = tag == 3 || tag == 0xFFFE && Marshal.ReadInt32(f, 24) == 3;
                if (ch < 1 || !(real && bits == 32) && bits != 16 && bits != 24 && bits != 32) throw new NotSupportedException("sound format");
                client.Initialize(0, 0x20000, 5000000, 0, f, IntPtr.Zero); // "loopback": what goes to the speakers
            } finally { Marshal.FreeCoTaskMem(f); }
            g = typeof(ICapture).GUID; client.Service(ref g, out o); cap = (ICapture)o; carry = 0; client.Start();
        }
        void Shut() { try { client?.Stop(); } catch (COMException) { } if (cap != null) Marshal.ReleaseComObject(cap); if (client != null) Marshal.ReleaseComObject(client); cap = null; client = null; }

        static long Now => (long)(Stopwatch.GetTimestamp() * (10000000.0 / Stopwatch.Frequency));
        long At(long time) => (long)((time - origin) * (double)Rate / 10000000); // the sound frame that belongs to this moment

        /// The picture has just started: this moment is zero for both.
        public void Begin(Film2 f) { film = f; origin = Now; work = new Thread(Run) { IsBackground = true, Name = "Sound", Priority = ThreadPriority.AboveNormal }; work.SetApartmentState(ApartmentState.MTA); work.Start(); }
        /// length: how long the picture became, in 100 ns.
        public void End(long length) { end = length * Rate / 10000000; stop = true; work?.Join(5000); }

        void Run() {
            long heard = 0, checkedAt = Now; int opened = 1;
            try {
                while (!stop) {
                    bool any = false;
                    if (cap != null) {
                        int hr; while ((hr = cap.Next(out uint next)) >= 0 && next > 0) {
                            if ((hr = cap.Get(out IntPtr p, out uint n, out uint flags, out _, out long qpc)) < 0) break;
                            any = true; heard += n; Take(p, (int)n, (flags & 2) != 0, (flags & 4) != 0 ? Now - n * 10000000L / inRate : qpc); cap.Release(n);
                        }
                        if (hr < 0) Shut(); // headphones pulled out, for example
                    }
                    if (Now - checkedAt > 10000000) { // moved to other speakers? follow
                        checkedAt = Now;
                        try { bool other = cap == null; if (!other && all.Default(0, 0, out var d) >= 0) { d.GetId(out string x); other = x != id; } if (other) { Shut(); Open(); opened++; } } catch (Exception e) when (e is COMException || e is NotSupportedException) { Shut(); }
                    }
                    // Nothing playing sends nothing at all, so the quiet is written by us. The film needs both to move along.
                    if (!any) { Quiet(At(Now - 2500000)); Thread.Sleep(8); }
                }
                Quiet(end);
            } catch (Exception e) { Config.Log(e); try { while (!stop) { Quiet(At(Now - 2500000)); Thread.Sleep(30); } Quiet(end); } catch (Exception) { } }
            finally { Shut(); Report = $"sound {Rate} Hz from {inRate} Hz x{ch}, heard {heard}, wrote {written}, opened {opened}"; }
        }

        void Quiet(long until) { while (written < until) { int n = (int)Math.Min(until - written, Rate / 10); film.AddSound(new short[n * 2], n, written, Rate); written += n; lastL = lastR = 0; } }

        void Take(IntPtr p, int n, bool silent, long time) {
            long at = At(time); if (at - written > Rate / 50) Quiet(at); // a real gap, more than 20 ms
            int skip = 0; if (at < 0 && written == 0) skip = (int)Math.Min(n, -at * inRate / Rate); // from before the picture began
            if (skip >= n) return;
            var raw = new byte[n * ch * bits / 8]; if (!silent) Marshal.Copy(p, raw, 0, raw.Length);
            int b = bits / 8, step = b * ch;
            float One(int f, int c) {
                int i = f * step + c * b;
                return real ? BitConverter.ToSingle(raw, i) : b == 2 ? BitConverter.ToInt16(raw, i) / 32768f : b == 3 ? ((raw[i] << 8 | raw[i + 1] << 16 | raw[i + 2] << 24) >> 8) / 8388608f : BitConverter.ToInt32(raw, i) / 2147483648f;
            }
            short Mix(int f, int side) { // surround folds into two: center and the back pair a little quieter
                float v = ch == 1 ? One(f, 0) : One(f, side);
                if (ch >= 6) v = (v + .7f * One(f, 2) + .7f * One(f, 4 + side)) / 1.7f; else if (ch == 4) v = (v + .7f * One(f, 2 + side)) / 1.5f;
                return (short)(Math.Max(-1f, Math.Min(1f, v)) * 32767);
            }
            short[] o; int m;
            if (inRate == Rate) { m = n - skip; o = new short[m * 2]; for (int i = 0; i < m; i++) { o[2 * i] = Mix(i + skip, 0); o[2 * i + 1] = Mix(i + skip, 1); } }
            else {
                double r = inRate / (double)Rate; int have = n - skip; o = new short[((int)(have / r) + 3) * 2]; m = 0; // between two samples, a straight line
                for (; carry < have; carry += r) {
                    int i = (int)carry; double t = carry - i; short l0 = i == 0 ? lastL : Mix(skip + i - 1, 0), r0 = i == 0 ? lastR : Mix(skip + i - 1, 1), l1 = Mix(skip + i, 0), r1 = Mix(skip + i, 1);
                    o[2 * m] = (short)(l0 + (l1 - l0) * t); o[2 * m + 1] = (short)(r0 + (r1 - r0) * t); m++;
                }
                carry -= have; lastL = Mix(n - 1, 0); lastR = Mix(n - 1, 1);
            }
            if (m > 0) { film.AddSound(o, m, written, Rate); written += m; }
        }

        public void Dispose() { stop = true; if (work == null) Shut(); if (all != null) { Marshal.ReleaseComObject(all); all = null; } }
    }
}
