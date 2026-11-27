using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace AltScan
{
    // Scan progress "hero": a huge percentage on the left, scan name + step counter next to it and a wide
    // segmented bar underneath. The bar keeps moving (a comet runs over the segments) even when a long
    // stage does not change the percentage, so the user always sees that the scan is alive.
    // (The class name is kept so the rest of the app does not need to change.)
    class ScanRingControl : FrameworkElement
    {
        const int Seg = 44;

        Color acc = Colors.White;
        readonly Brush txtMain, txtDim, txtFaint;
        DateTime last = DateTime.UtcNow;
        DateTime started = DateTime.UtcNow;
        double t, progress, shown;
        bool frozenClock;
        TimeSpan frozenElapsed;

        public string Label = "";    // scan name
        public string Sub = "";      // e.g. "2 / 6 steps"
        public string Caption = "";  // what is happening right now

        public double Progress
        {
            get { return progress; }
            set
            {
                progress = value < 0 ? 0 : (value > 1 ? 1 : value);
                if (progress >= 0.999 && !frozenClock) { frozenClock = true; frozenElapsed = DateTime.UtcNow - started; }
            }
        }

        public void Reset()
        {
            progress = 0; shown = 0;
            started = DateTime.UtcNow;
            frozenClock = false;
            Caption = ""; Sub = "";
        }

        public void SetAccent(Color c)
        {
            acc = c;
            InvalidateVisual();
        }

        public ScanRingControl()
        {
            SolidColorBrush tm = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF)); tm.Freeze(); txtMain = tm;
            SolidColorBrush td = new SolidColorBrush(Color.FromRgb(0xB4, 0xB7, 0xBC)); td.Freeze(); txtDim = td;
            SolidColorBrush tf = new SolidColorBrush(Color.FromRgb(0x7C, 0x80, 0x86)); tf.Freeze(); txtFaint = tf;
            SetAccent(Colors.White);

            IsVisibleChanged += delegate { Hook(); };
            Unloaded += delegate { CompositionTarget.Rendering -= Tick; };
        }

        void Hook()
        {
            CompositionTarget.Rendering -= Tick;
            if (IsVisible) { last = DateTime.UtcNow; CompositionTarget.Rendering += Tick; }
        }

        void Tick(object sender, EventArgs e)
        {
            DateTime now = DateTime.UtcNow;
            double dt = Math.Min(0.05, (now - last).TotalSeconds);
            last = now;
            t += dt;
            shown += (progress - shown) * Math.Min(1.0, dt * 2.6);
            InvalidateVisual();
        }

        static Color Mix(Color a, Color b, double k)
        {
            if (k < 0) k = 0; if (k > 1) k = 1;
            return Color.FromRgb((byte)(a.R + (b.R - a.R) * k), (byte)(a.G + (b.G - a.G) * k), (byte)(a.B + (b.B - a.B) * k));
        }

        static SolidColorBrush Fz(Color c, double a)
        {
            if (a < 0) a = 0; if (a > 255) a = 255;
            SolidColorBrush b = new SolidColorBrush(Color.FromArgb((byte)a, c.R, c.G, c.B));
            b.Freeze();
            return b;
        }

        FormattedText Txt(string s, double size, Brush br, Typeface tf, double dpi)
        {
            return new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, size, br, dpi);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 80 || h < 80) return;
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));

            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            FontFamily ff;
            try { ff = (FontFamily)Application.Current.FindResource("UiFont"); } catch (Exception) { ff = new FontFamily("Segoe UI"); }
            Typeface bold = new Typeface(ff, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            Typeface norm = new Typeface(ff, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            Typeface semi = new Typeface(ff, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

            bool running = shown < 0.995;
            int pct = shown > 0.985 ? 100 : (int)Math.Round(shown * 100);

            // layout of the block (centered both ways)
            double cw = Math.Min(w - 8, 860);
            double x0 = (w - cw) / 2;
            double bigSize = Math.Max(56, Math.Min(124, h * 0.46));
            FormattedText big = Txt(pct.ToString(CultureInfo.InvariantCulture), bigSize, txtMain, bold, dpi);
            FormattedText sign = Txt("%", bigSize * 0.48, Fz(acc, 255), bold, dpi);
            double barH = 44, gap1 = 14, gap2 = 16;
            FormattedText capLine = Txt(" ", 14, txtDim, norm, dpi);
            double blockH = big.Height * 0.86 + gap1 + barH + gap2 + capLine.Height;
            double y0 = Math.Max(0, (h - blockH) / 2 - 6);

            // soft breathing glow behind the number (radial, fades to 0 well before the edges)
            double gcx = x0 + big.Width / 2 + 40, gcy = y0 + big.Height * 0.43;
            double gr = Math.Max(cw * 0.55, 240);
            RadialGradientBrush gb = new RadialGradientBrush();
            double breathe = 0.5 + 0.5 * Math.Sin(t * 1.3);
            gb.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(0x36 + 0x16 * breathe), acc.R, acc.G, acc.B), 0));
            gb.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(0x22 + 0x0C * breathe), acc.R, acc.G, acc.B), 0.28));
            gb.GradientStops.Add(new GradientStop(Color.FromArgb(0x0C, acc.R, acc.G, acc.B), 0.62));
            gb.GradientStops.Add(new GradientStop(Color.FromArgb(0, acc.R, acc.G, acc.B), 1));
            gb.Freeze();
            dc.DrawEllipse(gb, null, new Point(gcx, gcy), gr, gr * 0.62);

            // percentage
            dc.DrawText(big, new Point(x0, y0));
            dc.DrawText(sign, new Point(x0 + big.Width + 4, y0 + big.Height * 0.86 - sign.Height * 0.98));

            // scan name + steps next to the number (right side, vertically aligned to the number)
            double rx = x0 + big.Width + sign.Width + 34;
            if (rx + 120 < x0 + cw)
            {
                double ry = y0 + big.Height * 0.30;
                if (!string.IsNullOrEmpty(Label))
                {
                    FormattedText l = Txt(Label, 24, txtMain, bold, dpi);
                    dc.DrawText(l, new Point(rx, ry));
                    ry += l.Height + 2;
                }
                if (!string.IsNullOrEmpty(Sub))
                {
                    FormattedText s = Txt(Sub, 14, txtDim, norm, dpi);
                    dc.DrawText(s, new Point(rx, ry));
                }
            }

            // elapsed time (top right of the block)
            TimeSpan el = frozenClock ? frozenElapsed : DateTime.UtcNow - started;
            string es = ((int)el.TotalMinutes).ToString("00") + ":" + el.Seconds.ToString("00");
            FormattedText elT = Txt(es, 18, txtFaint, semi, dpi);
            dc.DrawText(elT, new Point(x0 + cw - elT.Width, y0 + big.Height * 0.30));

            // segmented bar
            double by = y0 + big.Height * 0.86 + gap1;
            double sg = 5;
            double sw = (cw - sg * (Seg - 1)) / Seg;
            double pos = shown * Seg;
            double comet = running ? ((t * 0.42) % 1.25) * (Seg + 6) - 6 : -100;
            Color light = Mix(acc, Colors.White, 0.45);

            for (int k = 0; k < Seg; k++)
            {
                double sx = x0 + k * (sw + sg);
                double fill = pos - k; if (fill < 0) fill = 0; if (fill > 1) fill = 1;
                Rect rc = new Rect(sx, by, sw, barH);

                // dim base
                dc.DrawRoundedRectangle(Fz(Colors.White, 0x16), null, rc, 3, 3);

                // comet passing over the whole bar
                double d = comet - k;
                if (d > -0.5 && d < 7)
                {
                    double cv = Math.Exp(-Math.Max(0, d) * 0.55) * (d < 0 ? (1 + d * 2) : 1);
                    if (cv > 0.02) dc.DrawRoundedRectangle(Fz(light, 0x70 * cv), null, rc, 3, 3);
                }

                // lit part
                if (fill > 0)
                {
                    double wave = 0.5 + 0.5 * Math.Sin(t * 3.2 - k * 0.38);
                    Color c = Mix(acc, light, running ? wave * 0.5 : 0.15);
                    double lh = barH * (0.55 + 0.45 * fill);
                    Rect lr = new Rect(sx, by + barH - lh, sw, lh);
                    dc.DrawRoundedRectangle(Fz(c, 255 * (0.35 + 0.65 * fill)), null, lr, 3, 3);
                }
            }

            // glow at the head of the filled part
            if (pos > 0.2 && pos < Seg)
            {
                double hx = x0 + pos * (sw + sg) - sg / 2;
                RadialGradientBrush hb = new RadialGradientBrush();
                hb.GradientStops.Add(new GradientStop(Color.FromArgb(0x60, light.R, light.G, light.B), 0));
                hb.GradientStops.Add(new GradientStop(Color.FromArgb(0x1C, acc.R, acc.G, acc.B), 0.5));
                hb.GradientStops.Add(new GradientStop(Color.FromArgb(0, acc.R, acc.G, acc.B), 1));
                hb.Freeze();
                dc.DrawEllipse(hb, null, new Point(hx, by + barH / 2), 46, 46);
            }

            // current action under the bar, with animated dots
            double cy = by + barH + gap2;
            string cap = Caption ?? "";
            if (cap.Length > 0)
            {
                string tail = running ? new string('.', 1 + (int)(t * 2.2) % 3) : "";
                string clean = cap.TrimEnd('…', '.', ' ');
                if (clean.Length == 0) clean = cap;
                FormattedText c1 = Txt(clean + tail, 14, txtDim, norm, dpi);
                dc.DrawText(c1, new Point(x0, cy));
            }
        }
    }
}
