using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AltScan
{
    public partial class DialogWindow : Window
    {
        Color glowColor = Colors.White;
        byte glowAlpha = 0x22;

        public DialogWindow()
        {
            InitializeComponent();
        }

        static Brush Br(string key) { return (Brush)Application.Current.FindResource(key); }
        static Color Col(string key) { return ((SolidColorBrush)Application.Current.FindResource(key)).Color; }

        static Brush Tint(string hex)
        {
            SolidColorBrush b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        // ---------- klocki wspolne ----------

        // Kafel z ikoną (34x34) używany w wierszach.
        static UIElement IconTile(string icon, Brush fg, Brush bg)
        {
            Border t = new Border();
            t.Width = 36; t.Height = 36;
            t.CornerRadius = new CornerRadius(12);
            t.Background = bg;
            t.VerticalAlignment = VerticalAlignment.Top;
            SvgIcon ic = new SvgIcon();
            ic.Data = (Geometry)Application.Current.FindResource(icon);
            ic.Width = 17; ic.Height = 17;
            ic.StrokeWidth = 2;
            ic.Foreground = fg;
            ic.HorizontalAlignment = HorizontalAlignment.Center;
            ic.VerticalAlignment = VerticalAlignment.Center;
            t.Child = ic;
            return t;
        }

        // Wiersz-karta: ikona, pogrubiony tytuł, opis, opcjonalnie dodatkowy element pod spodem.
        public static UIElement Item(string icon, string title, string text)
        {
            return Item(icon, title, text, null);
        }

        public static UIElement Item(string icon, string title, string text, UIElement extra)
        {
            Border card = new Border();
            card.Background = Tint("#0DFFFFFF");
            card.BorderBrush = Br("Line");
            card.BorderThickness = new Thickness(1);
            card.CornerRadius = new CornerRadius(16);
            card.Padding = new Thickness(14, 13, 16, 13);
            card.Margin = new Thickness(0, 0, 0, 8);

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            UIElement tile = IconTile(icon, Br("TextMain"), Tint("#14FFFFFF"));
            ((FrameworkElement)tile).Margin = new Thickness(0, 0, 14, 0);
            g.Children.Add(tile);

            StackPanel sp = new StackPanel();
            Grid.SetColumn(sp, 1);
            sp.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.Bold, FontSize = 13.5 });
            sp.Children.Add(new TextBlock
            {
                Text = text,
                Foreground = Br("TextDim"),
                FontSize = 12.5,
                LineHeight = 18,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 3, 0, 0)
            });
            if (extra != null)
            {
                ((FrameworkElement)extra).Margin = new Thickness(0, 10, 0, 0);
                sp.Children.Add(extra);
            }
            g.Children.Add(sp);
            card.Child = g;
            return card;
        }

        // Pole ze ścieżką (czcionka mono) z przyciskiem kopiowania.
        public static UIElement PathBox(string path)
        {
            Border b = new Border();
            b.Background = Br("Bg");
            b.BorderBrush = Br("Line2");
            b.BorderThickness = new Thickness(1);
            b.CornerRadius = new CornerRadius(12);
            b.Padding = new Thickness(12, 4, 4, 4);
            b.ToolTip = path;

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock tb = new TextBlock
            {
                Text = path,
                FontFamily = (FontFamily)Application.Current.FindResource("MonoFont"),
                FontSize = 11.5,
                Foreground = Br("TextDim"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            g.Children.Add(tb);

            Button copy = new Button();
            copy.Style = (Style)Application.Current.FindResource("SmallButton");
            copy.Padding = new Thickness(9, 7, 9, 7);
            copy.ToolTip = "Copy path";
            SvgIcon ci = new SvgIcon();
            ci.Data = (Geometry)Application.Current.FindResource("IcCopy");
            ci.Width = 14; ci.Height = 14;
            ci.StrokeWidth = 2;
            ci.Foreground = Br("TextDim");
            copy.Content = ci;
            copy.Margin = new Thickness(8, 0, 0, 0);
            copy.Click += delegate
            {
                try { Clipboard.SetText(path); ci.Data = (Geometry)Application.Current.FindResource("IcCheck"); }
                catch (Exception) { }
            };
            Grid.SetColumn(copy, 1);
            g.Children.Add(copy);

            b.Child = g;
            return b;
        }

        // Wiersz "etykieta ... wartość" do kart informacyjnych.
        public static UIElement Stat(string label, string value)
        {
            Grid g = new Grid();
            g.Margin = new Thickness(0, 0, 0, 7);
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(new TextBlock { Text = label, Foreground = Br("TextDim"), FontSize = 12.5 });
            TextBlock v = new TextBlock { Text = value, FontWeight = FontWeights.SemiBold, FontSize = 12.5 };
            Grid.SetColumn(v, 1);
            g.Children.Add(v);
            return g;
        }

        // Karta z kilkoma wierszami Stat i polem ze ścieżką.
        public static UIElement InfoCard(UIElement[] rows)
        {
            Border card = new Border();
            card.Background = Tint("#0DFFFFFF");
            card.BorderBrush = Br("Line");
            card.BorderThickness = new Thickness(1);
            card.CornerRadius = new CornerRadius(16);
            card.Padding = new Thickness(16, 14, 16, 8);
            card.Margin = new Thickness(0, 0, 0, 8);
            StackPanel sp = new StackPanel();
            foreach (UIElement r in rows) sp.Children.Add(r);
            card.Child = sp;
            return card;
        }

        // Pasek z krótką informacją (np. zgoda gracza). danger = koralowy.
        public static UIElement Callout(string icon, string text, bool danger)
        {
            Border b = new Border();
            b.CornerRadius = new CornerRadius(14);
            b.Padding = new Thickness(14, 11, 14, 11);
            b.Margin = new Thickness(0, 6, 0, 0);
            b.Background = danger ? Tint("#1FF0959A") : Tint("#0DFFFFFF");
            b.BorderThickness = new Thickness(1);
            b.BorderBrush = danger ? Tint("#33F0959A") : Br("Line");

            StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal };
            SvgIcon ic = new SvgIcon();
            ic.Data = (Geometry)Application.Current.FindResource(icon);
            ic.Width = 16; ic.Height = 16;
            ic.StrokeWidth = 2;
            ic.Foreground = danger ? Br("Coral") : Br("TextDim");
            ic.VerticalAlignment = VerticalAlignment.Center;
            ic.Margin = new Thickness(0, 0, 12, 0);
            sp.Children.Add(ic);
            sp.Children.Add(new TextBlock
            {
                Text = text,
                FontSize = 12.5,
                Foreground = danger ? Br("TextMain") : Br("TextDim"),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 440,
                VerticalAlignment = VerticalAlignment.Center
            });
            b.Child = sp;
            return b;
        }

        public static TextBlock Text(string s, bool dim)
        {
            return new TextBlock
            {
                Text = s,
                TextWrapping = TextWrapping.Wrap,
                Foreground = dim ? Br("TextDim") : Br("TextMain"),
                FontSize = 13,
                LineHeight = 19,
                Margin = new Thickness(2, 0, 2, 12)
            };
        }

        // ---------- wywołanie ----------

        // Zwraca true po kliknięciu przycisku głównego. secondary = null -> tylko jeden przycisk.
        public static bool Ask(Window owner, string icon, string title, string sub, UIElement[] body, string primary, string secondary)
        {
            return Ask(owner, icon, title, sub, body, primary, secondary, false);
        }

        // danger = true: koralowy akcent, przycisk główny w kolorze ostrzegawczym.
        public static bool Ask(Window owner, string icon, string title, string sub, UIElement[] body, string primary, string secondary, bool danger)
        {
            DialogWindow w = new DialogWindow();
            if (owner != null && owner.IsVisible) w.Owner = owner;

            w.HeadIcon.Data = (Geometry)Application.Current.FindResource(icon);
            w.HeadTitle.Text = title;
            if (string.IsNullOrEmpty(sub)) w.HeadSub.Visibility = Visibility.Collapsed; else w.HeadSub.Text = sub;
            foreach (UIElement u in body) w.Body.Children.Add(u);

            w.BtnPrimary.Content = primary;
            if (secondary == null)
            {
                w.BtnSecondary.Visibility = Visibility.Collapsed;
                w.HintText.Text = "Esc or Enter to close";
            }
            else w.BtnSecondary.Content = secondary;

            if (danger)
            {
                w.HeadIcon.Foreground = Br("Coral");
                w.HeadTile.Background = Tint("#26F0959A");
                w.HeadTile.BorderBrush = Tint("#40F0959A");
                w.BtnPrimary.Style = (Style)Application.Current.FindResource("DangerButton");
                w.BtnPrimary.Height = 40;
                w.BtnPrimary.MinWidth = 120;
                w.glowColor = Col("Coral");
                w.glowAlpha = 0x30;
            }
            else
            {
                w.HeadIcon.Foreground = Br("TextMain");
                // akcent trybu skanu (biały na stronie głównej) jako delikatna poświata
                w.glowColor = Col("Ice");
                w.glowAlpha = 0x26;
            }
            w.ApplyGlow();
            return w.ShowDialog() == true;
        }

        void ApplyGlow()
        {
            Color c = glowColor;
            RadialGradientBrush rg = new RadialGradientBrush();
            rg.Center = new Point(0.5, 0);
            rg.GradientOrigin = new Point(0.5, 0);
            rg.RadiusX = 0.8;
            rg.RadiusY = 1.0;
            rg.GradientStops.Add(new GradientStop(Color.FromArgb(glowAlpha, c.R, c.G, c.B), 0));
            rg.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(glowAlpha * 0.55), c.R, c.G, c.B), 0.4));
            rg.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(glowAlpha * 0.2), c.R, c.G, c.B), 0.7));
            rg.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1));
            Glow.Background = rg;
        }

        void Window_Loaded(object sender, RoutedEventArgs e)
        {
            Duration d = new Duration(TimeSpan.FromMilliseconds(210));
            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            DoubleAnimation ax = new DoubleAnimation(0.96, 1, d) { EasingFunction = ease };
            DoubleAnimation ay = new DoubleAnimation(0.96, 1, d) { EasingFunction = ease };
            Sc.BeginAnimation(ScaleTransform.ScaleXProperty, ax);
            Sc.BeginAnimation(ScaleTransform.ScaleYProperty, ay);
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, new Duration(TimeSpan.FromMilliseconds(170))));
        }

        void Primary_Click(object sender, RoutedEventArgs e) { DialogResult = true; }
        void Secondary_Click(object sender, RoutedEventArgs e) { DialogResult = false; }
        void Window_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) DialogResult = false; }
        void Drag_Down(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is Button || e.ButtonState != MouseButtonState.Pressed) return;
            try { DragMove(); } catch (InvalidOperationException) { }
        }
    }
}
