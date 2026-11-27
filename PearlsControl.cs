using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace AltScan
{
    // Soft white pearls drifting slowly upward in the background.
    class PearlsControl : FrameworkElement
    {
        class Pearl { public double X, Y, Vy, Sway, SwayF, Ph, R, Base, Tw; }

        readonly List<Pearl> pearls = new List<Pearl>();
        readonly Brush glow;
        readonly Brush core;
        DateTime last = DateTime.UtcNow, lastDraw = DateTime.UtcNow;
        double t;

        public PearlsControl()
        {
            IsHitTestVisible = false;
            RadialGradientBrush g = new RadialGradientBrush();
            g.GradientStops.Add(new GradientStop(Color.FromArgb(255, 255, 255, 255), 0.0));
            g.GradientStops.Add(new GradientStop(Color.FromArgb(150, 255, 255, 255), 0.22));
            g.GradientStops.Add(new GradientStop(Color.FromArgb(40, 255, 255, 255), 0.55));
            g.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1.0));
            g.Freeze();
            glow = g;
            core = new SolidColorBrush(Color.FromArgb(255, 255, 255, 255));
            core.Freeze();

            Random rnd = new Random(7);
            for (int i = 0; i < 46; i++)
            {
                Pearl p = new Pearl();
                p.X = rnd.NextDouble();
                p.Y = rnd.NextDouble();
                p.Vy = 0.006 + rnd.NextDouble() * 0.016;      // share of the height per second
                p.Sway = 0.004 + rnd.NextDouble() * 0.012;
                p.SwayF = 0.15 + rnd.NextDouble() * 0.35;
                p.Ph = rnd.NextDouble() * 6.283;
                p.R = 1.1 + Math.Pow(rnd.NextDouble(), 2.2) * 3.4; // mostly small, a few big pearls
                p.Base = 0.25 + rnd.NextDouble() * 0.5;
                p.Tw = 0.4 + rnd.NextDouble() * 0.9;
                pearls.Add(p);
            }
            Loaded += (s, e) => CompositionTarget.Rendering += OnFrame;
            Unloaded += (s, e) => CompositionTarget.Rendering -= OnFrame;
        }

        void OnFrame(object sender, EventArgs e)
        {
            DateTime now = DateTime.UtcNow;
            if ((now - lastDraw).TotalMilliseconds < 33) return;
            lastDraw = now;
            double dt = Math.Min(0.1, (now - last).TotalSeconds);
            last = now;
            t += dt;
            foreach (Pearl p in pearls)
            {
                p.Y -= p.Vy * dt;
                if (p.Y < -0.03) { p.Y = 1.03; }
            }
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 10 || h < 10) return;
            foreach (Pearl p in pearls)
            {
                double x = (p.X + Math.Sin(t * p.SwayF + p.Ph) * p.Sway) * w;
                double y = p.Y * h;
                double tw = 0.6 + 0.4 * Math.Sin(t * p.Tw + p.Ph);
                // fade near the top and bottom edges
                double edge = Math.Min(1, Math.Min(p.Y, 1 - p.Y) * 8);
                if (edge <= 0) continue;
                double a = p.Base * tw * edge;
                dc.PushOpacity(a);
                double gr = p.R * 4.2;
                dc.DrawEllipse(glow, null, new Point(x, y), gr, gr);
                dc.DrawEllipse(core, null, new Point(x, y), p.R * 0.55, p.R * 0.55);
                dc.Pop();
            }
        }
    }
}
