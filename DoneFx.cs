using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace AltScan
{
    // End-of-scan animation (same idea as the finish animation on the SwordSS site):
    // a circle draws itself, a tick follows, two rings expand and sparks burst out.
    class DoneFx : Grid
    {
        DispatcherTimer timer;

        public void Reset()
        {
            if (timer != null) { timer.Stop(); timer = null; }
            Children.Clear();
            Visibility = Visibility.Collapsed;
        }

        static Duration D(double s) { return new Duration(TimeSpan.FromSeconds(s)); }
        static TimeSpan T(double s) { return TimeSpan.FromSeconds(s); }

        public void Play(Color accent, Action completed)
        {
            Reset();
            Visibility = Visibility.Visible;
            Brush acc = new SolidColorBrush(accent);
            Color soft = Color.FromArgb(0x24, accent.R, accent.G, accent.B);
            Color softLine = Color.FromArgb(0x55, accent.R, accent.G, accent.B);

            Grid host = new Grid { Width = 300, Height = 300, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            Children.Add(host);

            // expanding rings
            for (int i = 0; i < 2; i++)
            {
                Ellipse w = new Ellipse { Width = 104, Height = 104, Stroke = acc, StrokeThickness = 1.2, Opacity = 0, RenderTransformOrigin = new Point(0.5, 0.5) };
                ScaleTransform st = new ScaleTransform(1, 1);
                w.RenderTransform = st;
                host.Children.Add(w);
                double begin = 0.4 + i * 0.35;
                DoubleAnimation sc = new DoubleAnimation(1, 3.2, D(1.4)) { BeginTime = T(begin), EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
                st.BeginAnimation(ScaleTransform.ScaleXProperty, sc);
                st.BeginAnimation(ScaleTransform.ScaleYProperty, sc);
                w.BeginAnimation(OpacityProperty, new DoubleAnimation(0.7, 0, D(1.4)) { BeginTime = T(begin) });
            }

            // icon disc
            Ellipse disc = new Ellipse { Width = 104, Height = 104, Fill = new SolidColorBrush(soft), Stroke = new SolidColorBrush(softLine), StrokeThickness = 1, Opacity = 0, RenderTransformOrigin = new Point(0.5, 0.5) };
            ScaleTransform dst = new ScaleTransform(0.4, 0.4);
            disc.RenderTransform = dst;
            host.Children.Add(disc);
            DoubleAnimation pop = new DoubleAnimation(0.4, 1, D(0.7)) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.6 } };
            dst.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
            dst.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
            disc.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, D(0.35)));

            // circle + tick (24x24 grid, drawn with dashes)
            Canvas cv = new Canvas { Width = 24, Height = 24 };
            Path circle = new Path
            {
                Data = Geometry.Parse("M22 12 A10 10 0 1 1 2 12 A10 10 0 1 1 22 12 Z"),
                Stroke = acc, StrokeThickness = 1.8, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                StrokeDashArray = new DoubleCollection { 35, 35 }, StrokeDashOffset = 35,
                RenderTransform = new RotateTransform(-90, 12, 12)
            };
            Path tick = new Path
            {
                Data = Geometry.Parse("M8.5 12.2 L10.9 14.6 L15.5 9.7"),
                Stroke = acc, StrokeThickness = 1.8, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                StrokeDashArray = new DoubleCollection { 6, 6 }, StrokeDashOffset = 6
            };
            cv.Children.Add(circle);
            cv.Children.Add(tick);
            Viewbox vb = new Viewbox { Width = 56, Height = 56, Child = cv, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            host.Children.Add(vb);
            circle.BeginAnimation(Shape.StrokeDashOffsetProperty, new DoubleAnimation(35, 0, D(0.6)) { BeginTime = T(0.15), EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
            tick.BeginAnimation(Shape.StrokeDashOffsetProperty, new DoubleAnimation(6, 0, D(0.4)) { BeginTime = T(0.6), EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });

            // sparks
            Random rnd = new Random();
            for (int i = 0; i < 18; i++)
            {
                Ellipse sp = new Ellipse { Width = 5, Height = 5, Fill = acc, Opacity = 0, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                TranslateTransform tt = new TranslateTransform();
                sp.RenderTransform = tt;
                host.Children.Add(sp);
                double ang = i / 18.0 * 6.2832 + rnd.NextDouble() * 0.4, dist = 70 + rnd.NextDouble() * 90;
                CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                tt.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, Math.Cos(ang) * dist, D(0.9)) { BeginTime = T(0.45), EasingFunction = ease });
                tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, Math.Sin(ang) * dist, D(0.9)) { BeginTime = T(0.45), EasingFunction = ease });
                DoubleAnimationUsingKeyFrames op = new DoubleAnimationUsingKeyFrames { BeginTime = T(0.45) };
                op.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(T(0))));
                op.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(T(0.9))));
                sp.BeginAnimation(OpacityProperty, op);
            }

            timer = new DispatcherTimer { Interval = T(1.9) };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                timer = null;
                if (completed != null) completed();
            };
            timer.Start();
        }
    }
}
