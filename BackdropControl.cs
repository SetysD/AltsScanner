using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace AltScan
{
    // Tlo w stylu Ocean: prawie czarna baza i voxelowa rzezba po prawej.
    class BackdropControl : FrameworkElement
    {
        struct Voxel
        {
            public int X, Y, Z;
            public byte Kind; // 0 dark, 1 blue, 2 light
        }

        readonly List<Voxel> voxels = new List<Voxel>();
        readonly Brush[] top = new Brush[3];
        readonly Brush[] left = new Brush[3];
        readonly Brush[] right = new Brush[3];
        readonly Brush mote;
        readonly double[] mx = new double[40], my = new double[40], ms = new double[40], mp = new double[40];
        DateTime last = DateTime.UtcNow;
        double t;

        public BackdropControl()
        {
            // top / left / right faces: dark, ocean-blue, light
            top[0] = FreezeSolid(0x22, 0x28, 0x34, 230);
            left[0] = FreezeSolid(0x14, 0x18, 0x22, 230);
            right[0] = FreezeSolid(0x0C, 0x0F, 0x16, 230);

            top[1] = FreezeSolid(0x4A, 0x72, 0xE8, 240);
            left[1] = FreezeSolid(0x35, 0x60, 0xD7, 240);
            right[1] = FreezeSolid(0x24, 0x42, 0xA8, 240);

            top[2] = FreezeSolid(0xD8, 0xDC, 0xE4, 235);
            left[2] = FreezeSolid(0x9A, 0xA2, 0xB2, 235);
            right[2] = FreezeSolid(0x5C, 0x64, 0x74, 235);

            mote = FreezeSolid(0x96, 0xAC, 0xEA, 40);

            BuildVoxels();
            Random rnd = new Random(3);
            for (int i = 0; i < mx.Length; i++)
            {
                mx[i] = 0.45 + rnd.NextDouble() * 0.55;
                my[i] = rnd.NextDouble();
                ms[i] = 0.4 + rnd.NextDouble();
                mp[i] = rnd.NextDouble() * 6.28;
            }
            IsVisibleChanged += delegate { Hook(); };
            Unloaded += delegate { CompositionTarget.Rendering -= Tick; };
        }

        static SolidColorBrush FreezeSolid(byte r, byte g, byte b, byte a)
        {
            SolidColorBrush br = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            br.Freeze();
            return br;
        }

        void BuildVoxels()
        {
            // Elipsoida z "pletwami" — podobna gestosc do rzezby na anticheat.ac
            Random rnd = new Random(21);
            for (int x = -8; x <= 8; x++)
            for (int y = -6; y <= 6; y++)
            for (int z = -5; z <= 7; z++)
            {
                double nx = x / 8.0, ny = y / 6.0, nz = (z - 1) / 6.5;
                double e = nx * nx * 0.85 + ny * ny * 1.15 + nz * nz * 0.95;
                double n = rnd.NextDouble();
                bool body = e < 0.82 && n > 0.22;
                bool fin = (Math.Abs(y) > 3 && z > 0 && z < 5 && Math.Abs(x) < 4 && n > 0.55);
                bool tail = x < -5 && Math.Abs(y) < 3 && z > -1 && z < 4 && n > 0.4;
                if (!(body || fin || tail)) continue;

                byte kind = 0;
                if (n > 0.78) kind = 1;
                else if (n > 0.62) kind = 2;
                else if (z > 3 && n > 0.45) kind = 1;

                voxels.Add(new Voxel { X = x, Y = y, Z = z, Kind = kind });
            }
            voxels.Sort((a, b) =>
            {
                int ka = a.X + a.Y + a.Z;
                int kb = b.X + b.Y + b.Z;
                return ka.CompareTo(kb);
            });
        }

        void Hook()
        {
            CompositionTarget.Rendering -= Tick;
            if (IsVisible) { last = DateTime.UtcNow; CompositionTarget.Rendering += Tick; }
        }

        void Tick(object sender, EventArgs e)
        {
            DateTime now = DateTime.UtcNow;
            t += Math.Min(0.05, (now - last).TotalSeconds);
            last = now;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 40 || h < 40) return;
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));

            for (int i = 0; i < mx.Length; i++)
            {
                double y = (((my[i] - t * ms[i] * 0.012) % 1.0) + 1.0) % 1.0 * h;
                double x = mx[i] * w + Math.Sin(t * 0.35 + mp[i]) * 8;
                dc.DrawEllipse(mote, null, new Point(x, y), 1.2, 1.2);
            }

            double size = Math.Max(10, Math.Min(w, h) * 0.028);
            double ox = w * 0.78 + Math.Sin(t * 0.22) * 6;
            double oy = h * 0.38 + Math.Cos(t * 0.18) * 8;

            foreach (Voxel v in voxels)
            {
                double sx = ox + (v.X - v.Y) * (size * 0.5);
                double sy = oy + (v.X + v.Y) * (size * 0.25) - v.Z * (size * 0.52);
                DrawCube(dc, sx, sy, size, v.Kind);
            }
        }

        void DrawCube(DrawingContext dc, double x, double y, double s, int kind)
        {
            double hx = s * 0.5, hy = s * 0.25, hz = s * 0.52;

            StreamGeometry topG = new StreamGeometry();
            using (StreamGeometryContext c = topG.Open())
            {
                c.BeginFigure(new Point(x, y - hz), true, true);
                c.LineTo(new Point(x + hx, y - hz + hy), true, false);
                c.LineTo(new Point(x, y - hz + hy * 2), true, false);
                c.LineTo(new Point(x - hx, y - hz + hy), true, false);
            }
            topG.Freeze();

            StreamGeometry leftG = new StreamGeometry();
            using (StreamGeometryContext c = leftG.Open())
            {
                c.BeginFigure(new Point(x - hx, y - hz + hy), true, true);
                c.LineTo(new Point(x, y - hz + hy * 2), true, false);
                c.LineTo(new Point(x, y + hy * 2), true, false);
                c.LineTo(new Point(x - hx, y + hy), true, false);
            }
            leftG.Freeze();

            StreamGeometry rightG = new StreamGeometry();
            using (StreamGeometryContext c = rightG.Open())
            {
                c.BeginFigure(new Point(x + hx, y - hz + hy), true, true);
                c.LineTo(new Point(x, y - hz + hy * 2), true, false);
                c.LineTo(new Point(x, y + hy * 2), true, false);
                c.LineTo(new Point(x + hx, y + hy), true, false);
            }
            rightG.Freeze();

            dc.DrawGeometry(right[kind], null, rightG);
            dc.DrawGeometry(left[kind], null, leftG);
            dc.DrawGeometry(top[kind], null, topG);
        }
    }
}
