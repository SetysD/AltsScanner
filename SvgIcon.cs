using System;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace AltScan
{
    // Ikona liniowa (styl Lucide: siatka 24x24, zaokrąglone końce i łączenia).
    // Kolor bierze z Foreground rodzica, więc reaguje na hover przycisków.
    public class SvgIcon : FrameworkElement
    {
        public static readonly DependencyProperty DataProperty =
            DependencyProperty.Register("Data", typeof(Geometry), typeof(SvgIcon),
                new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty StrokeWidthProperty =
            DependencyProperty.Register("StrokeWidth", typeof(double), typeof(SvgIcon),
                new FrameworkPropertyMetadata(2.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty ForegroundProperty =
            System.Windows.Documents.TextElement.ForegroundProperty.AddOwner(typeof(SvgIcon),
                new FrameworkPropertyMetadata(Brushes.White,
                    FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.Inherits));

        public Geometry Data { get { return (Geometry)GetValue(DataProperty); } set { SetValue(DataProperty, value); } }
        public double StrokeWidth { get { return (double)GetValue(StrokeWidthProperty); } set { SetValue(StrokeWidthProperty, value); } }
        public Brush Foreground { get { return (Brush)GetValue(ForegroundProperty); } set { SetValue(ForegroundProperty, value); } }

        public SvgIcon()
        {
            SnapsToDevicePixels = false;
            IsHitTestVisible = false;
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            double w = double.IsNaN(Width) ? 18 : Width;
            double h = double.IsNaN(Height) ? 18 : Height;
            return new Size(w, h);
        }

        protected override void OnRender(DrawingContext dc)
        {
            Geometry g = Data;
            Brush b = Foreground;
            if (g == null || b == null) return;
            double s = Math.Min(ActualWidth, ActualHeight) / 24.0;
            if (s <= 0) return;
            Pen pen = new Pen(b, StrokeWidth);
            pen.StartLineCap = PenLineCap.Round;
            pen.EndLineCap = PenLineCap.Round;
            pen.LineJoin = PenLineJoin.Round;
            dc.PushTransform(new ScaleTransform(s, s));
            dc.DrawGeometry(null, pen, g);
            dc.Pop();
        }
    }
}
