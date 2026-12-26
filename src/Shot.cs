using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace OneTap {
    /// Page Up: freezes the picture on every screen and lets you drag, click a window, or take it all.
    class Shot {
        [DllImport("user32")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);

        static readonly Color Ink = Color.FromArgb(11, 11, 12), Green = Color.FromArgb(30, 215, 96), Grey = Color.FromArgb(180, 180, 186), Red = Color.FromArgb(255, 69, 58);
        static volatile Shot open; public static bool Active => open != null;
        readonly List<Pane> panes = new List<Pane>(); readonly List<RECT> windows; readonly IntPtr before; bool film; readonly Action<Bitmap, Screen2, RECT?> done;

        /// Starts a screenshot. Pressing the key a second time takes the whole screen the mouse is on.
        public static void Press(Action<Bitmap, Screen2, RECT?> done) {
            if (open != null) open.Whole(); else open = new Shot(done);
        }

        Shot(Action<Bitmap, Screen2, RECT?> d) {
            done = d; before = GetForegroundWindow();
            windows = Native.AppWindows(true).Where(h => !Native.IsIconic(h)).Select(Native.Visible).ToList();
            foreach (var s in Native.Screens()) panes.Add(new Pane(this, s));   // picture first, before anything covers it
            try { foreach (var p in panes) p.Show(); } catch { foreach (var p in panes) p.Close(); throw; } // never leave a frozen screen behind
            (panes.FirstOrDefault(p => p.HasMouse) ?? panes[0]).Activate();
        }

        public static void Cancel() { var s = open; if (s != null) s.Finish(s.panes[0], null); }

        void Whole() { var p = panes.FirstOrDefault(x => x.HasMouse) ?? panes[0]; Finish(p, new Rectangle(Point.Empty, p.Size)); }

        /// Picture or video. Always starts on picture.
        void Switch(bool f) { if (film == f) return; film = f; foreach (var p in panes) p.Invalidate(); }

        void Finish(Pane p, Rectangle? area) {
            if (open != this) return; open = null;
            Bitmap got = null; RECT? where = null;
            if (area is Rectangle r) { r.Intersect(new Rectangle(Point.Empty, p.Size)); if (r.Width > 0 && r.Height > 0) { if (film) where = new RECT(p.Screen.Full.L + r.X, p.Screen.Full.T + r.Y, p.Screen.Full.L + r.Right, p.Screen.Full.T + r.Bottom); else got = p.Picture.Clone(r, PixelFormat.Format24bppRgb); } }
            foreach (var x in panes) x.Close();
            SetForegroundWindow(before); // so you can paste straight away
            if (got != null || where != null) done(got, p.Screen, where);
        }

        class Pane : Form {
            public readonly Screen2 Screen; public readonly Bitmap Picture; readonly Bitmap dim; readonly Shot shot;
            Point? from; bool dragging; Rectangle sel; bool hint; Rectangle pillAt, picAt, vidAt;
            public bool HasMouse => Bounds.Contains(Cursor.Position);

            public Pane(Shot s, Screen2 sc) {
                shot = s; Screen = sc; var f = sc.Full;
                Picture = new Bitmap(f.W, f.H, PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(Picture)) g.CopyFromScreen(f.L, f.T, 0, 0, Picture.Size);
                dim = new Bitmap(Picture);
                using (var g = Graphics.FromImage(dim)) using (var b = new SolidBrush(Color.FromArgb(140, Ink))) g.FillRectangle(b, 0, 0, f.W, f.H);
                AutoScaleMode = AutoScaleMode.None; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true;
                StartPosition = FormStartPosition.Manual; Bounds = new Rectangle(f.L, f.T, f.W, f.H);
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
                Cursor = Cursors.Cross; KeyPreview = true; Text = "Screenshot";
                hint = HasMouse; if (HasMouse) sel = Under(PointToLocal(Cursor.Position));
            }
            protected override void OnShown(EventArgs e) { base.OnShown(e); var f = Screen.Full; Native.SetWindowPos(Handle, new IntPtr(-1), f.L, f.T, f.W, f.H, 0x10); }
            Point PointToLocal(Point p) => new Point(p.X - Screen.Full.L, p.Y - Screen.Full.T);

            /// The front window at this point, or the whole screen when it's just the desktop.
            Rectangle Under(Point p) {
                int x = p.X + Screen.Full.L, y = p.Y + Screen.Full.T;
                foreach (var w in shot.windows)
                    if (x >= w.L && x < w.R && y >= w.T && y < w.B)
                        return Rectangle.Intersect(new Rectangle(w.L - Screen.Full.L, w.T - Screen.Full.T, w.W, w.H), ClientRectangle);
                return ClientRectangle;
            }

            void Select(Rectangle r) {
                if (r == sel) return;
                var a = sel; var b = r; a.Inflate(5, 5); b.Inflate(5, 5); sel = r;
                Invalidate(a); Invalidate(b);
            }

            protected override void OnMouseDown(MouseEventArgs e) {
                if (e.Button == MouseButtons.Right) { shot.Finish(this, null); return; }
                if (e.Button != MouseButtons.Left) return;
                if (hint && pillAt.Contains(e.Location)) { if (picAt.Contains(e.Location)) shot.Switch(false); else if (vidAt.Contains(e.Location)) shot.Switch(true); return; }
                from = e.Location;
            }
            protected override void OnMouseMove(MouseEventArgs e) {
                if (from is Point a) {
                    if (!dragging && Math.Abs(e.X - a.X) < 6 && Math.Abs(e.Y - a.Y) < 6) return;
                    if (!dragging) { dragging = true; if (hint) { hint = false; Invalidate(); } }
                    int x = Math.Max(0, Math.Min(Width, e.X)), y = Math.Max(0, Math.Min(Height, e.Y));
                    Select(Rectangle.FromLTRB(Math.Min(a.X, x), Math.Min(a.Y, y), Math.Max(a.X, x), Math.Max(a.Y, y)));
                } else {
                    bool on = hint && pillAt.Contains(e.Location); Cursor = on ? (picAt.Contains(e.Location) || vidAt.Contains(e.Location) ? Cursors.Hand : Cursors.Default) : Cursors.Cross;
                    Select(on ? Rectangle.Empty : Under(e.Location));
                }
            }
            protected override void OnMouseLeave(EventArgs e) { if (from == null) Select(Rectangle.Empty); }
            protected override void OnMouseUp(MouseEventArgs e) { if (from != null && e.Button == MouseButtons.Left) shot.Finish(this, dragging ? sel : Under(e.Location)); }
            protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Escape) shot.Finish(this, null); else if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.PageUp) shot.Whole(); }

            protected override void OnPaint(PaintEventArgs e) {
                var g = e.Graphics; var c = e.ClipRectangle;
                g.CompositingMode = CompositingMode.SourceCopy; g.DrawImage(dim, c, c, GraphicsUnit.Pixel);
                if (sel.Width > 0 && sel.Height > 0) {
                    var lit = Rectangle.Intersect(sel, c);
                    if (lit.Width > 0 && lit.Height > 0) g.DrawImage(Picture, lit, lit, GraphicsUnit.Pixel);
                    using (var p = new Pen(shot.film ? Red : Green, 4) { Alignment = PenAlignment.Inset }) g.DrawRectangle(p, sel);
                }
                if (hint) try { Hint(g); } catch (Exception x) { hint = false; Config.Log(x); } // the tip is optional, the screenshot is not
            }

            void Hint(Graphics g) {
                g.CompositingMode = CompositingMode.SourceOver; g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                float k = Math.Max(1f, Screen.Full.H / 1080f);
                using (var big = Look.Gdi(24 * k, true)) using (var small = Look.Gdi(17 * k, false)) using (var tab = Look.Gdi(18 * k, true)) {
                    string A = shot.film ? "Drag over what you want to film" : "Drag over what you want", B = shot.film ? "or click a window.  Page Up again films the whole screen.  Esc cancels." : "or click a window.  Page Up again takes the whole screen.  Esc cancels.";
                    var a = g.MeasureString(A, big); var b = g.MeasureString(B, small);
                    float bh = 46 * k, bw = 128 * k, w = Math.Max(a.Width, b.Width) + 64 * k, h = bh + a.Height + b.Height + 52 * k, x = (Width - w) / 2, y = 40 * k;
                    pillAt = Rectangle.Round(new RectangleF(x, y, w, h));
                    using (var br = new SolidBrush(Color.FromArgb(22, 22, 24))) Round(g, br, new RectangleF(x, y, w, h), 30 * k);
                    var all = new RectangleF(Width / 2f - bw - 4 * k, y + 16 * k, 2 * bw + 8 * k, bh); using (var br = new SolidBrush(Color.FromArgb(44, 44, 49))) Round(g, br, all, bh / 2);
                    picAt = Rectangle.Round(new RectangleF(all.X + 4 * k, all.Y + 4 * k, bw, bh - 8 * k)); vidAt = Rectangle.Round(new RectangleF(all.X + 4 * k + bw, all.Y + 4 * k, bw, bh - 8 * k));
                    using (var br = new SolidBrush(shot.film ? Red : Green)) Round(g, br, shot.film ? vidAt : picAt, (bh - 8 * k) / 2);
                    using (var dark = new SolidBrush(Ink)) using (var white = new SolidBrush(Color.White)) using (var soft = new SolidBrush(Grey)) using (var mid = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) {
                        g.DrawString("Picture", tab, shot.film ? white : dark, picAt, mid); g.DrawString("Video", tab, white, vidAt, mid);
                        g.DrawString(A, big, white, (Width - a.Width) / 2, all.Bottom + 12 * k); g.DrawString(B, small, soft, (Width - b.Width) / 2, all.Bottom + 14 * k + a.Height);
                    }
                }
            }
            static void Round(Graphics g, Brush b, RectangleF q, float r) {
                using (var p = new GraphicsPath()) { r = Math.Min(r, Math.Min(q.Width, q.Height) / 2) * 2; p.AddArc(q.X, q.Y, r, r, 180, 90); p.AddArc(q.Right - r, q.Y, r, r, 270, 90); p.AddArc(q.Right - r, q.Bottom - r, r, r, 0, 90); p.AddArc(q.X, q.Bottom - r, r, r, 90, 90); p.CloseFigure(); g.FillPath(b, p); }
            }
            protected override void Dispose(bool d) { if (d) { Picture.Dispose(); dim.Dispose(); } base.Dispose(d); }
        }

        // ---- after it's taken ----
        public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");

        public static void Copy(Bitmap b) {
            var d = new DataObject(); d.SetData(DataFormats.Bitmap, true, b);
            var png = new MemoryStream(); b.Save(png, ImageFormat.Png); d.SetData("PNG", false, png);
            Clipboard.SetDataObject(d, true, 10, 50);
        }

        /// Copies the file itself, the way File Explorer does.
        public static void CopyFile(string f) { var d = new DataObject(); d.SetFileDropList(new System.Collections.Specialized.StringCollection { f }); Clipboard.SetDataObject(d, true, 10, 50); }

        public static string Save(Bitmap b) {
            Directory.CreateDirectory(Folder);
            string stem = Path.Combine(Folder, "Screenshot " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss")), f = stem + ".png";
            for (int i = 2; File.Exists(f); i++) f = stem + " " + i + ".png";
            b.Save(f, ImageFormat.Png); return f;
        }
    }
}
