using System;
using System.Drawing;
using System.Drawing.Text;
using System.IO;
using System.Reflection;
using System.Windows;

namespace OneTap {
    /// Bamboo's lettering, carried inside the app.
    static class Look {
        static readonly string Dir = Path.Combine(Config.Dir, "fonts");
        static PrivateFontCollection gdi;
        public static void Apply(Window w) {
            try { Unpack(); w.FontFamily = new System.Windows.Media.FontFamily(new Uri(Dir + "\\"), "./#Figtree, Segoe UI Variable Display, Segoe UI"); }
            catch (Exception e) { Config.Log(e); } // the Windows font is fine too
        }
        static void Unpack() {
            Directory.CreateDirectory(Dir);
            foreach (var n in new[] { "Regular", "Bold", "ExtraBold" }) {
                string f = Path.Combine(Dir, "Figtree-" + n + ".ttf");
                if (File.Exists(f)) continue;
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Figtree-" + n + ".ttf")) using (var o = File.Create(f)) s.CopyTo(o);
            }
        }
        public static Font Gdi(float px, bool heavy) {
            try {
                if (gdi == null) { Unpack(); var c = new PrivateFontCollection(); c.AddFontFile(Path.Combine(Dir, "Figtree-Regular.ttf")); c.AddFontFile(Path.Combine(Dir, "Figtree-Bold.ttf")); gdi = c; }
                return new Font(gdi.Families[0], px, heavy ? System.Drawing.FontStyle.Bold : System.Drawing.FontStyle.Regular, GraphicsUnit.Pixel);
            } catch (Exception) { return new Font(System.Drawing.SystemFonts.MessageBoxFont.FontFamily, px, heavy ? System.Drawing.FontStyle.Bold : System.Drawing.FontStyle.Regular, GraphicsUnit.Pixel); }
        }
    }
}
