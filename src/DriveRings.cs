using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace DiskRadar
{
    /// <summary>
    /// The drive ring around the widget's border, split into two halves.
    /// Right half: the Windows drive (C:). Left half: the computer's other internal drives together.
    /// Each half fills from the top middle (0%) down to the bottom middle (100%), showing used space.
    /// With no other internal drive, C: uses the whole ring (clockwise from the top middle).
    /// </summary>
    public sealed class DriveRings : FrameworkElement
    {
        public bool HasRing;
        public double RightFraction, LeftFraction;
        public Color RightColor, LeftColor;
        public bool HasLeft;
        public double Thickness = 2.6;
        public double Gap = 1.4;
        public Color TrackColor = Color.FromArgb(0x2A, 0xFF, 0xFF, 0xFF);

        /// <summary>Space the ring takes on each side.</summary>
        public double Inset { get { return HasRing ? Thickness + Gap : 0; } }

        public void Update() { InvalidateVisual(); }

        /// <summary>Colour of the bottom-middle dot (the 100% mark).</summary>
        public Color MarkColor = Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF);

        protected override void OnRender(DrawingContext dc)
        {
            double W = ActualWidth, H = ActualHeight;
            if (!HasRing || W <= 0 || H <= 0) return;
            double t = Thickness, x = t / 2, y = t / 2, w = W - t, h = H - t;
            double r = Math.Max(0, Math.Min(w, h) / 2);
            double g = Math.Max(1.6, t * 0.75);    // half of the small gap at the top middle: the 0% mark
            var track = Pen(TrackColor);

            if (HasLeft)
            {
                var right = Half(x, y, w, h, r, g, true);
                var left = Half(x, y, w, h, r, g, false);
                dc.DrawGeometry(null, track, right);
                dc.DrawGeometry(null, track, left);
                double half = (w - 2 * r - g) + (h - 2 * r) + Math.PI * r;
                Lit(dc, right, half, RightFraction, RightColor);
                Lit(dc, left, half, LeftFraction, LeftColor);
                // the 100% mark: a dot where the two halves meet at the bottom middle
                var dot = new SolidColorBrush(MarkColor); dot.Freeze();
                dc.DrawEllipse(dot, null, new Point(x + w / 2, y + h), t * 0.95, t * 0.95);
            }
            else
            {
                var full = Full(x, y, w, h, r, g);
                dc.DrawGeometry(null, track, full);
                double all = 2 * (w - 2 * r) + 2 * (h - 2 * r) + 2 * Math.PI * r - 2 * g;
                Lit(dc, full, all, RightFraction, RightColor);
            }
        }

        private Pen Pen(Color c)
        {
            var b = new SolidColorBrush(c); b.Freeze();
            var p = new Pen(b, Thickness) { StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat, DashCap = PenLineCap.Flat };
            p.Freeze();
            return p;
        }

        private void Lit(DrawingContext dc, Geometry path, double length, double fraction, Color color)
        {
            double f = Math.Max(0, Math.Min(1, fraction));
            if (f <= 0.002) return;
            double t = Thickness, done = f * length;
            var b = new SolidColorBrush(color); b.Freeze();
            var pen = new Pen(b, t) { StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat, DashCap = PenLineCap.Flat };
            if (f < 0.998)
                pen.DashStyle = new DashStyle(new[] { done / t, length * 2 / t }, 0);   // lengths in pen widths
            pen.Freeze();
            dc.DrawGeometry(null, pen, path);

            // A brighter tip at the leading end shows which way the nugget is filling.
            double tip = Math.Min(done, t * 2.2);
            if (f >= 0.998 || tip < 0.5) return;
            var hi = new SolidColorBrush(Mix(color, Colors.White, 0.55)); hi.Freeze();
            var tp = new Pen(hi, t) { StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat, DashCap = PenLineCap.Flat };
            tp.DashStyle = new DashStyle(new[] { 0, (done - tip) / t, tip / t, length * 2 / t }, 0);
            tp.Freeze();
            dc.DrawGeometry(null, tp, path);
        }

        private static Color Mix(Color a, Color b, double k)
        {
            return Color.FromArgb(a.A, (byte)(a.R + (b.R - a.R) * k), (byte)(a.G + (b.G - a.G) * k), (byte)(a.B + (b.B - a.B) * k));
        }

        /// <summary>From just beside the top middle down one side to the bottom middle (right side clockwise, left side anticlockwise).</summary>
        private static Geometry Half(double x, double y, double w, double h, double r, double gap, bool right)
        {
            double cx = x + w / 2;
            var sg = new StreamGeometry();
            using (var c = sg.Open())
            {
                var arc = new Size(r, r);
                c.BeginFigure(new Point(right ? cx + gap : cx - gap, y), false, false);
                if (right)
                {
                    c.LineTo(new Point(x + w - r, y), true, true);
                    c.ArcTo(new Point(x + w, y + r), arc, 0, false, SweepDirection.Clockwise, true, true);
                    c.LineTo(new Point(x + w, y + h - r), true, true);
                    c.ArcTo(new Point(x + w - r, y + h), arc, 0, false, SweepDirection.Clockwise, true, true);
                }
                else
                {
                    c.LineTo(new Point(x + r, y), true, true);
                    c.ArcTo(new Point(x, y + r), arc, 0, false, SweepDirection.Counterclockwise, true, true);
                    c.LineTo(new Point(x, y + h - r), true, true);
                    c.ArcTo(new Point(x + r, y + h), arc, 0, false, SweepDirection.Counterclockwise, true, true);
                }
                c.LineTo(new Point(cx, y + h), true, true);
            }
            sg.Freeze();
            return sg;
        }

        /// <summary>The whole outline, clockwise from just right of the top middle round to just left of it.</summary>
        private static Geometry Full(double x, double y, double w, double h, double r, double gap)
        {
            double cx = x + w / 2;
            var sg = new StreamGeometry();
            using (var c = sg.Open())
            {
                var arc = new Size(r, r);
                c.BeginFigure(new Point(cx + gap, y), false, false);
                c.LineTo(new Point(x + w - r, y), true, true);
                c.ArcTo(new Point(x + w, y + r), arc, 0, false, SweepDirection.Clockwise, true, true);
                c.LineTo(new Point(x + w, y + h - r), true, true);
                c.ArcTo(new Point(x + w - r, y + h), arc, 0, false, SweepDirection.Clockwise, true, true);
                c.LineTo(new Point(x + r, y + h), true, true);
                c.ArcTo(new Point(x, y + h - r), arc, 0, false, SweepDirection.Clockwise, true, true);
                c.LineTo(new Point(x, y + r), true, true);
                c.ArcTo(new Point(x + r, y), arc, 0, false, SweepDirection.Clockwise, true, true);
                c.LineTo(new Point(cx - gap, y), true, true);
            }
            sg.Freeze();
            return sg;
        }
    }


    /// <summary>Colours for the widget and its panel, following Windows' light/dark setting and accent colour.</summary>
    public sealed class WidgetPalette
    {
        public bool Light;
        public Color Text, Muted, Faint, Track, PillBg, FloatBg, PanelBg, CardBg, Border, Accent;

        public static readonly Color Amber = Color.FromRgb(0xF5, 0xA5, 0x24);
        public static readonly Color Red = Color.FromRgb(0xEF, 0x44, 0x44);

        public static WidgetPalette Current()
        {
            bool light = false;
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    var v = k == null ? null : k.GetValue("SystemUsesLightTheme");
                    light = v is int && (int)v == 1;
                }
            }
            catch { }
            var p = new WidgetPalette { Light = light, Accent = AccentColor() };
            if (light)
            {
                p.Text = Color.FromRgb(0x1B, 0x1B, 0x1F);
                p.Muted = Color.FromRgb(0x5C, 0x5C, 0x66);
                p.Faint = Color.FromRgb(0x8A, 0x8A, 0x94);
                p.Track = Color.FromArgb(0x26, 0x00, 0x00, 0x00);
                p.PillBg = Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF);
                p.FloatBg = Color.FromArgb(0xF2, 0xF6, 0xF6, 0xF8);
                p.PanelBg = Color.FromArgb(0xFF, 0xF3, 0xF3, 0xF5);
                p.CardBg = Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF);
                p.Border = Color.FromArgb(0x1F, 0x00, 0x00, 0x00);
            }
            else
            {
                p.Text = Color.FromRgb(0xF3, 0xF3, 0xF6);
                p.Muted = Color.FromRgb(0xA6, 0xA6, 0xB0);
                p.Faint = Color.FromRgb(0x78, 0x78, 0x84);
                p.Track = Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF);
                p.PillBg = Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF);
                p.FloatBg = Color.FromArgb(0xF0, 0x20, 0x20, 0x25);
                p.PanelBg = Color.FromArgb(0xFF, 0x20, 0x20, 0x25);
                p.CardBg = Color.FromArgb(0xFF, 0x2B, 0x2B, 0x31);
                p.Border = Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF);
            }
            return p;
        }

        private static Color AccentColor()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM"))
                {
                    var v = k == null ? null : k.GetValue("AccentColor");
                    if (v is int)
                    {
                        uint abgr = unchecked((uint)(int)v);
                        return Color.FromRgb((byte)(abgr & 0xFF), (byte)((abgr >> 8) & 0xFF), (byte)((abgr >> 16) & 0xFF));
                    }
                }
            }
            catch { }
            return Color.FromRgb(0x4C, 0x8D, 0xFF);
        }

        public static Color Parse(string hex)
        {
            try { return (Color)ColorConverter.ConvertFromString(hex); } catch { return Color.FromRgb(0x4C, 0x8D, 0xFF); }
        }

        /// <summary>The ring colour: the user's colour, amber past the warning level, red past the critical level.</summary>
        public static Color RingColor(string userColor, double usedPct, Settings s)
        {
            if (usedPct >= s.CritAt) return Red;
            if (usedPct >= s.WarnAt) return Amber;
            return Parse(userColor);
        }

        public static SolidColorBrush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    }
}
