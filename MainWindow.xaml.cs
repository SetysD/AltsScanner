using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;

namespace AltScan
{
    public partial class MainWindow : Window
    {
        ScanResult result;
        bool scanning;
        bool isAdmin;
        int curTab;
        int scanMode; // 0 generic, 1 minecraft, 2 discord
        static readonly string[] ModeNames = { "Generic scan", "Minecraft scan", "Discord scan" };
        static readonly string[] ModeSubs =
        {
            "Reading launchers, alt managers, logs, process memory, Discord data and system traces.",
            "Reading launchers, alt managers, logs, process memory, bypass traces and USN Journal.",
            "Reading Discord app data."
        };
        readonly Border[] dot = new Border[6];
        readonly TextBlock[] stageText = new TextBlock[6];
        readonly TextBlock[] stageLabel = new TextBlock[6];
        readonly Border[] stagePill = new Border[6];
        readonly Border[] stageTile = new Border[6];
        readonly string[] segState = new string[6];

        static readonly string[] TabNames = { "Accounts", "Discord accounts", "Computer history", "Traces" };

        static Brush Br(string key) { return (Brush)Application.Current.FindResource(key); }

        // Ozdobny wykres w kartach (nie pokazuje danych, tylko nadaje wyglad).
        static FrameworkElement MakeSpark(string brushKey, int variant)
        {
            Brush b = Br(brushKey);
            double[][] shapes = new double[][]
            {
                new double[] { 32, 28, 30, 20, 23, 13, 11 },
                new double[] { 30, 31, 24, 27, 19, 21, 12 },
                new double[] { 26, 30, 22, 25, 18, 14, 16 }
            };
            double[] ys = shapes[variant % shapes.Length];
            PointCollection pts = new PointCollection();
            for (int i = 0; i < ys.Length; i++) pts.Add(new Point(i * 40, ys[i]));

            PointCollection areaPts = new PointCollection();
            for (int i = 0; i < ys.Length; i++) areaPts.Add(new Point(i * 40, ys[i]));
            areaPts.Add(new Point(240, 40));
            areaPts.Add(new Point(0, 40));

            System.Windows.Shapes.Polygon area = new System.Windows.Shapes.Polygon();
            area.Points = areaPts;
            area.Fill = b;
            area.Opacity = 0.14;

            System.Windows.Shapes.Polyline line = new System.Windows.Shapes.Polyline();
            line.Points = pts;
            line.Stroke = b;
            line.StrokeThickness = 2;
            line.StrokeLineJoin = PenLineJoin.Round;

            Canvas c = new Canvas();
            c.Width = 240;
            c.Height = 40;
            c.Children.Add(area);
            c.Children.Add(line);

            Viewbox vb = new Viewbox();
            vb.Stretch = Stretch.Fill;
            vb.Height = 34;
            vb.Child = c;
            return vb;
        }

        public MainWindow()
        {
            InitializeComponent();

            HistPathText.Text = Scanner.HistoryPath();

            BuildStages();

            isAdmin = Scanner.IsAdmin();
            ApplyPreset(0);
            SourceInitialized += (sender, e) =>
            {
                // pelny ekran: okno nie moze wchodzic pod pasek zadan (inaczej dolny pasek jest ucięty)
                HwndSource src = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
                if (src != null)
                {
                    DpiScale dpi = VisualTreeHelper.GetDpi(this);
                    Native.MinW = (int)Math.Round(MinWidth * dpi.DpiScaleX);
                    Native.MinH = (int)Math.Round(MinHeight * dpi.DpiScaleY);
                    src.AddHook(Native.MaximizeHook);
                }
            };
            ApplyTheme("home");
            SetupTiles();
            Loaded += (sender, e) => HomeIntro();
        }

        // ---------- animacje ----------
        static void SlideIn(FrameworkElement fe, TranslateTransform tt, double dx, double dy, int delayMs)
        {
            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            TimeSpan begin = TimeSpan.FromMilliseconds(delayMs);
            fe.Opacity = 0;
            fe.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(420)) { BeginTime = begin, EasingFunction = ease });
            tt.X = dx; tt.Y = dy;
            if (dx != 0) tt.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dx, 0, TimeSpan.FromMilliseconds(540)) { BeginTime = begin, EasingFunction = ease });
            if (dy != 0) tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(dy, 0, TimeSpan.FromMilliseconds(540)) { BeginTime = begin, EasingFunction = ease });
        }

        static void SlideIn(FrameworkElement fe, double dx, double dy, int delayMs)
        {
            TranslateTransform tt = new TranslateTransform();
            fe.RenderTransform = tt;
            SlideIn(fe, tt, dx, dy, delayMs);
        }

        static void ScaleTo(ScaleTransform sc, double v)
        {
            DoubleAnimation a = new DoubleAnimation(v, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            sc.BeginAnimation(ScaleTransform.ScaleXProperty, a);
            sc.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }

        // ---------- kafelki wyboru skanu ----------
        class TileFx
        {
            public Button Btn;
            public ScaleTransform Sc;            // skala calego kafla
            public TranslateTransform Tr;        // podniesienie / wejscie
            public ScaleTransform HaloSc;        // poswiata za ikona
            public ScaleTransform IconSc;        // ikona: powiekszenie
            public TranslateTransform IconFloat; // ikona: delikatne unoszenie
            public TranslateTransform IconPar;   // ikona: paralaksa za kursorem
            public TranslateTransform ChevTr;    // strzalka "Click to scan"
            public FrameworkElement Halo, Icon, Scrim;
            public Border Spot;                  // swiatlo podazajace za kursorem
            public RadialGradientBrush SpotBrush;
            public bool Hover;
        }

        readonly List<TileFx> tiles = new List<TileFx>();
        bool picking;

        static void To(IAnimatable target, DependencyProperty p, double v, int ms, IEasingFunction ease, int delayMs = 0)
        {
            target.BeginAnimation(p, new DoubleAnimation(v, TimeSpan.FromMilliseconds(ms))
            {
                EasingFunction = ease,
                BeginTime = TimeSpan.FromMilliseconds(delayMs)
            });
        }

        static void ToScale(ScaleTransform s, double v, int ms, IEasingFunction ease, int delayMs = 0)
        {
            To(s, ScaleTransform.ScaleXProperty, v, ms, ease, delayMs);
            To(s, ScaleTransform.ScaleYProperty, v, ms, ease, delayMs);
        }

        static void SetScale(ScaleTransform s, double v)
        {
            s.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            s.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            s.ScaleX = v; s.ScaleY = v;
        }

        static IEasingFunction EOut() { return new CubicEase { EasingMode = EasingMode.EaseOut }; }
        static IEasingFunction EQuint() { return new QuinticEase { EasingMode = EasingMode.EaseOut }; }
        static IEasingFunction ESpring(double amp) { return new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = amp }; }

        // hover: tile lifts with a small spring, the light follows the cursor, the icon grows and leans towards
        // the cursor, the arrow nudges. Press: tile dips. Intro: staggered rise + icon pop + text slide.
        void SetupTiles()
        {
            int idx = 0;
            foreach (UIElement u in TileGrid.Children)
            {
                Button b = u as Button;
                Grid content = b == null ? null : b.Content as Grid;
                if (content == null || content.Children.Count < 3) continue;
                TileFx fx = new TileFx();
                fx.Btn = b;
                fx.Halo = content.Children[0] as FrameworkElement;
                fx.Icon = content.Children[1] as FrameworkElement;
                fx.Scrim = content.Children[2] as FrameworkElement;
                if (fx.Halo == null || fx.Icon == null || fx.Scrim == null) continue;

                // tile transform
                fx.Sc = new ScaleTransform(1, 1);
                fx.Tr = new TranslateTransform();
                TransformGroup tg = new TransformGroup();
                tg.Children.Add(fx.Sc);
                tg.Children.Add(fx.Tr);
                b.RenderTransformOrigin = new Point(0.5, 0.5);
                b.RenderTransform = tg;

                // halo transform (scaled around the point where the icon sits)
                fx.HaloSc = new ScaleTransform(1, 1);
                fx.Halo.RenderTransformOrigin = new Point(0.5, 0.32);
                fx.Halo.RenderTransform = fx.HaloSc;

                // icon transform: scale + idle float + parallax
                fx.IconSc = new ScaleTransform(1, 1);
                fx.IconFloat = new TranslateTransform();
                fx.IconPar = new TranslateTransform();
                TransformGroup ig = new TransformGroup();
                ig.Children.Add(fx.IconSc);
                ig.Children.Add(fx.IconFloat);
                ig.Children.Add(fx.IconPar);
                fx.Icon.RenderTransformOrigin = new Point(0.5, 0.5);
                fx.Icon.RenderTransform = ig;
                fx.IconFloat.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -4, TimeSpan.FromSeconds(2.4))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
                    BeginTime = TimeSpan.FromMilliseconds(idx * 450)
                });

                // arrow next to "Click to scan"
                fx.ChevTr = new TranslateTransform();
                Border scrimB = fx.Scrim as Border;
                StackPanel sp = scrimB == null ? null : scrimB.Child as StackPanel;
                StackPanel row = sp == null || sp.Children.Count < 3 ? null : sp.Children[sp.Children.Count - 1] as StackPanel;
                FrameworkElement chev = row == null || row.Children.Count < 2 ? null : row.Children[1] as FrameworkElement;
                if (chev != null) chev.RenderTransform = fx.ChevTr;

                // light that follows the cursor
                fx.SpotBrush = new RadialGradientBrush { Center = new Point(0.5, 0.35), GradientOrigin = new Point(0.5, 0.35), RadiusX = 0.62, RadiusY = 0.62 };
                fx.SpotBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0x46, 255, 255, 255), 0));
                fx.SpotBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0x24, 255, 255, 255), 0.30));
                fx.SpotBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0x0C, 255, 255, 255), 0.62));
                fx.SpotBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 255, 255, 255), 1));
                fx.Spot = new Border { CornerRadius = new CornerRadius(19), Background = fx.SpotBrush, IsHitTestVisible = false, Opacity = 0 };
                Grid.SetRowSpan(fx.Spot, 2);
                content.Children.Insert(1, fx.Spot);

                TileFx f = fx;
                b.MouseEnter += (s, e) => TileEnter(f);
                b.MouseLeave += (s, e) => TileLeave(f);
                b.MouseMove += (s, e) => TileMove(f, e);
                b.PreviewMouseLeftButtonDown += (s, e) => { if (!picking) ToScale(f.Sc, 0.972, 110, EOut()); };
                b.PreviewMouseLeftButtonUp += (s, e) => { if (!picking) ToScale(f.Sc, f.Hover ? 1.03 : 1.0, 260, ESpring(0.5)); };
                tiles.Add(fx);
                idx++;
            }
        }

        void TileEnter(TileFx f)
        {
            if (picking) return;
            f.Hover = true;
            ToScale(f.Sc, 1.03, 420, ESpring(0.5));
            To(f.Tr, TranslateTransform.YProperty, -9, 420, ESpring(0.5));
            To(f.Spot, UIElement.OpacityProperty, 1, 240, EOut());
            ToScale(f.HaloSc, 1.16, 560, EOut());
            ToScale(f.IconSc, 1.10, 460, ESpring(0.7));
            To(f.ChevTr, TranslateTransform.XProperty, 6, 300, EOut());
        }

        void TileLeave(TileFx f)
        {
            if (picking) return;
            f.Hover = false;
            ToScale(f.Sc, 1.0, 380, EOut());
            To(f.Tr, TranslateTransform.YProperty, 0, 380, EOut());
            To(f.Spot, UIElement.OpacityProperty, 0, 320, EOut());
            ToScale(f.HaloSc, 1.0, 480, EOut());
            ToScale(f.IconSc, 1.0, 380, EOut());
            To(f.IconPar, TranslateTransform.XProperty, 0, 380, EOut());
            To(f.IconPar, TranslateTransform.YProperty, 0, 380, EOut());
            To(f.ChevTr, TranslateTransform.XProperty, 0, 300, EOut());
        }

        void TileMove(TileFx f, System.Windows.Input.MouseEventArgs e)
        {
            if (picking) return;
            double w = f.Btn.ActualWidth, h = f.Btn.ActualHeight;
            if (w < 10 || h < 10) return;
            Point p = e.GetPosition(f.Btn);
            double nx = Math.Max(0, Math.Min(1, p.X / w)), ny = Math.Max(0, Math.Min(1, p.Y / h));
            f.SpotBrush.Center = new Point(nx, ny);
            f.SpotBrush.GradientOrigin = new Point(nx, ny);
            To(f.IconPar, TranslateTransform.XProperty, (nx - 0.5) * 14, 160, EOut());
            To(f.IconPar, TranslateTransform.YProperty, (ny - 0.5) * 10, 160, EOut());
        }

        // click on a tile: the chosen one swells and glows, the others sink and fade; then the scan starts
        async Task PlayPick(Button chosen)
        {
            picking = true;
            foreach (TileFx f in tiles)
            {
                if (f.Btn == chosen)
                {
                    f.SpotBrush.Center = new Point(0.5, 0.32);
                    f.SpotBrush.GradientOrigin = new Point(0.5, 0.32);
                    To(f.Spot, UIElement.OpacityProperty, 1, 200, EOut());
                    ToScale(f.Sc, 1.06, 340, EOut());
                    To(f.Tr, TranslateTransform.YProperty, -14, 340, EOut());
                    ToScale(f.HaloSc, 1.55, 420, EOut());
                    ToScale(f.IconSc, 1.28, 360, ESpring(0.8));
                    To(f.IconPar, TranslateTransform.XProperty, 0, 200, EOut());
                    To(f.IconPar, TranslateTransform.YProperty, 0, 200, EOut());
                    To(f.ChevTr, TranslateTransform.XProperty, 12, 300, EOut());
                }
                else
                {
                    To(f.Btn, UIElement.OpacityProperty, 0.14, 300, EOut());
                    ToScale(f.Sc, 0.93, 340, EOut());
                    To(f.Tr, TranslateTransform.YProperty, 10, 340, EOut());
                    To(f.Spot, UIElement.OpacityProperty, 0, 200, EOut());
                }
            }
            await Task.Delay(380);
        }

        void HomeIntro()
        {
            if (TileGrid == null) return;
            for (int i = 0; i < tiles.Count; i++)
            {
                TileFx f = tiles[i];
                int d = 70 + i * 120;

                // reset everything that hover / pick could have left behind
                f.Hover = false;
                f.Spot.BeginAnimation(UIElement.OpacityProperty, null); f.Spot.Opacity = 0;
                SetScale(f.HaloSc, 1.0);
                f.IconPar.BeginAnimation(TranslateTransform.XProperty, null); f.IconPar.X = 0;
                f.IconPar.BeginAnimation(TranslateTransform.YProperty, null); f.IconPar.Y = 0;
                f.ChevTr.BeginAnimation(TranslateTransform.XProperty, null); f.ChevTr.X = 0;

                // tile rises, grows from 93 %, fades in
                f.Btn.Opacity = 0;
                To(f.Btn, UIElement.OpacityProperty, 1, 520, EOut(), d);
                f.Tr.BeginAnimation(TranslateTransform.YProperty, null); f.Tr.Y = 64;
                To(f.Tr, TranslateTransform.YProperty, 0, 900, EQuint(), d);
                SetScale(f.Sc, 0.93);
                ToScale(f.Sc, 1.0, 900, EQuint(), d);

                // icon pops in with a little overshoot
                f.Icon.Opacity = 0;
                To(f.Icon, UIElement.OpacityProperty, 1, 360, EOut(), d + 160);
                SetScale(f.IconSc, 0.45);
                ToScale(f.IconSc, 1.0, 760, ESpring(0.9), d + 160);

                // text block slides up
                SlideIn(f.Scrim, 0, 18, d + 260);
            }
        }

        // scan page: title and hero fade in, then the stage tiles slide up one by one
        void PlayScanIntro()
        {
            SlideIn(ScanPageTitle, -24, 0, 60);
            SlideIn(ScanPageSub, -24, 0, 140);
            Orb.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(700)));
            for (int i = 0; i < StageList.Children.Count; i++)
            {
                FrameworkElement r = StageList.Children[i] as FrameworkElement;
                if (r != null) SlideIn(r, 0, 26, 260 + i * 80);
            }
        }

        // Strona glowna: wyglad jak dotychczas (czern + szary/bialy akcent).
        // Skanowanie i wyniki: akcent zalezy od skanu (Generic = pomaranczowy, Minecraft = zielony, Discord = niebieski).
        void ApplyTheme(string page)
        {
            int mode = page == "home" ? Palette.Home : scanMode;
            Palette.Apply(mode);
            if (mode != Palette.Home) Orb.SetAccent(Palette.AccentColor(mode));
            else Orb.SetAccent(Colors.White);
        }

        // ---------- strony ----------
        static void Reveal(FrameworkElement fe)
        {
            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            TranslateTransform tt = new TranslateTransform(0, 18);
            fe.RenderTransform = tt;
            fe.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(380)) { EasingFunction = ease });
            tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(18, 0, TimeSpan.FromMilliseconds(440)) { EasingFunction = ease });
        }

        void ShowPage(string name)
        {
            if (PageHome == null || PageScan == null || PageResults == null) return;
            ApplyTheme(name);
            PageHome.Visibility = name == "home" ? Visibility.Visible : Visibility.Collapsed;
            PageScan.Visibility = name == "scan" ? Visibility.Visible : Visibility.Collapsed;
            PageResults.Visibility = name == "results" ? Visibility.Visible : Visibility.Collapsed;
            if (name != "scan" || scanning)
            {
                // clear the finish animation
                Fx.Reset();
                Orb.BeginAnimation(OpacityProperty, null);
                Orb.Opacity = 1;
            }
            Reveal(name == "home" ? (FrameworkElement)PageHome : name == "scan" ? (FrameworkElement)PageScan : PageResults);
            if (name == "home") HomeIntro();
        }

        void BtnBack_Click(object sender, RoutedEventArgs e)
        {
            ShowPage("home");
        }

        void BtnMin_Click(object sender, RoutedEventArgs e) { WindowState = WindowState.Minimized; }

        void BtnMax_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }

        void BtnClose_Click(object sender, RoutedEventArgs e) { Close(); }

        void BtnNavBack_Click(object sender, RoutedEventArgs e) { ShowPage("home"); }

        void BtnNavFwd_Click(object sender, RoutedEventArgs e)
        {
            if (result != null) ShowPage("results");
        }

        void Window_StateChanged(object sender, EventArgs e)
        {
            bool max = WindowState == WindowState.Maximized;
            MaxIcon.Data = (Geometry)FindResource(max ? "IcRestore" : "IcMaximize");
            UpdateRoundedClip();
        }

        // Zaokrąglone rogi całego okna (okno jest przezroczyste, treść przycinamy do zaokrąglonego prostokąta).
        const double WindowRadius = 16;

        void RootGrid_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdateRoundedClip();
        }

        void UpdateRoundedClip()
        {
            double w = RootGrid.ActualWidth, h = RootGrid.ActualHeight;
            if (w <= 0 || h <= 0) return;
            double r = WindowState == WindowState.Maximized ? 0 : WindowRadius;
            RectangleGeometry g = new RectangleGeometry(new Rect(0, 0, w, h), r, r);
            g.Freeze();
            RootGrid.Clip = g;
        }

        void BtnHome_Click(object sender, RoutedEventArgs e)
        {
            ShowPage("home");
        }

        void BtnRescan_Click(object sender, RoutedEventArgs e)
        {
            ShowPage("home");
        }

        void BtnRules_Click(object sender, RoutedEventArgs e)
        {
            DialogWindow.Ask(this, "IcHelp", "Scan rules", "How AltScan works and what it does with data.",
                new UIElement[]
                {
                    DialogWindow.Item("IcEye", "Read-only", "The scan reads files. It never deletes or changes anything."),
                    DialogWindow.Item("IcShield", "What it collects", "Nicknames, Minecraft UUIDs and Discord IDs. It never reads tokens, passwords or emails."),
                    DialogWindow.Item("IcFolder", "Where results stay", "On this computer. Only UUIDs are sent to Mojang."),
                    DialogWindow.Item("IcHistory", "Account history", "Saved in a file the player can delete at any time:", DialogWindow.PathBox(Scanner.HistoryPath())),
                    DialogWindow.Callout("IcShieldCheck", "Use only with the player's consent.", false)
                },
                "Got it", null);
        }

        // ---------- typ skanu ----------
        void ScanType_Checked(object sender, RoutedEventArgs e)
        {
            RadioButton rb = sender as RadioButton;
            if (rb == null) return;
            int idx;
            if (!int.TryParse(rb.Tag as string, out idx)) return;
            ApplyPreset(idx);
        }

        void ApplyPreset(int idx)
        {
            scanMode = idx < 0 || idx > 2 ? 0 : idx;
            if (CbMojang == null || CbDiscord == null || CbHistory == null || CbUsn == null) return;
            switch (scanMode)
            {
                case 1: // Minecraft scan
                    CbMojang.IsChecked = true; CbDiscord.IsChecked = false; CbHistory.IsChecked = true; CbUsn.IsChecked = isAdmin;
                    break;
                case 2: // Discord scan
                    CbMojang.IsChecked = false; CbDiscord.IsChecked = true; CbHistory.IsChecked = false; CbUsn.IsChecked = false;
                    break;
                default: // Generic scan
                    CbMojang.IsChecked = true; CbDiscord.IsChecked = true; CbHistory.IsChecked = true; CbUsn.IsChecked = isAdmin;
                    break;
            }
        }

        // ---------- lista etapow ----------
        void BuildStages()
        {
            for (int i = 0; i < dot.Length; i++)
            {
                // kafelek etapu: gora = kolko stanu + pigulka, dol = nazwa etapu
                Border tile = new Border();
                tile.Padding = new Thickness(16, 14, 16, 14);
                tile.Margin = new Thickness(0, 0, (i % 3) < 2 ? 12 : 0, 12);
                tile.CornerRadius = new CornerRadius(16);
                tile.BorderThickness = new Thickness(1);
                tile.Background = Br("CardFill");
                tile.BorderBrush = Br("Line");

                StackPanel col = new StackPanel();

                Grid top = new Grid();
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                Border d = new Border();
                d.Width = 26;
                d.Height = 26;
                d.CornerRadius = new CornerRadius(13);
                d.BorderThickness = new Thickness(1.5);
                d.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(d, 0);

                TextBlock num = new TextBlock();
                num.Text = (i + 1).ToString();
                num.FontSize = 12;
                num.FontWeight = FontWeights.Bold;
                num.Foreground = Br("TextFaint");
                num.Margin = new Thickness(10, 0, 0, 0);
                num.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(num, 1);

                Border pill = new Border();
                pill.CornerRadius = new CornerRadius(8);
                pill.Padding = new Thickness(9, 3, 9, 3);
                pill.VerticalAlignment = VerticalAlignment.Center;
                TextBlock st = new TextBlock();
                st.FontSize = 11.5;
                st.FontWeight = FontWeights.SemiBold;
                pill.Child = st;
                Grid.SetColumn(pill, 2);

                top.Children.Add(d);
                top.Children.Add(num);
                top.Children.Add(pill);

                TextBlock label = new TextBlock();
                label.Text = Scanner.StageLabels[i];
                label.FontSize = 13.5;
                label.FontWeight = FontWeights.Medium;
                label.TextWrapping = TextWrapping.Wrap;
                label.TextTrimming = TextTrimming.CharacterEllipsis;
                label.MinHeight = 36;
                label.MaxHeight = 38;
                label.Margin = new Thickness(0, 12, 0, 0);

                col.Children.Add(top);
                col.Children.Add(label);
                tile.Child = col;
                StageList.Children.Add(tile);

                dot[i] = d;
                stageText[i] = st;
                stageLabel[i] = label;
                stagePill[i] = pill;
                stageTile[i] = tile;
                segState[i] = "wait";
                SetStage(i, "wait");
            }
        }

        static Brush Tint(string hex, byte alpha)
        {
            Color c = (Color)ColorConverter.ConvertFromString(hex);
            return new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
        }

        // spinner for the running stage: a short bright arc circling a dim ring
        static UIElement Spinner()
        {
            Grid g = new Grid { Width = 16, Height = 16 };
            g.Children.Add(new System.Windows.Shapes.Ellipse { Stroke = Br("Line2"), StrokeThickness = 2 });
            System.Windows.Shapes.Ellipse arc = new System.Windows.Shapes.Ellipse
            {
                Stroke = Br("Ice"),
                StrokeThickness = 2,
                StrokeDashArray = new DoubleCollection { 5, 17 },
                StrokeDashCap = PenLineCap.Round,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            RotateTransform rt = new RotateTransform(0);
            arc.RenderTransform = rt;
            rt.BeginAnimation(RotateTransform.AngleProperty,
                new DoubleAnimation(0, 360, new Duration(TimeSpan.FromSeconds(0.9))) { RepeatBehavior = RepeatBehavior.Forever });
            g.Children.Add(arc);
            return g;
        }

        // ---------- zgoda ----------
        void ConsentBox_Changed(object sender, RoutedEventArgs e)
        {
            ConsentGo.IsEnabled = ConsentBox.IsChecked == true;
        }

        void ConsentGo_Click(object sender, RoutedEventArgs e)
        {
            ConsentOverlay.Visibility = Visibility.Collapsed;
        }

        // ---------- skan ----------
        void SetStage(int idx, string state)
        {
            segState[idx] = state;
            Border b = dot[idx];
            TextBlock t = stageText[idx];
            Border pill = stagePill[idx];
            TextBlock lb = stageLabel[idx];
            b.Child = null;
            b.Opacity = 1.0;
            Border tile = stageTile[idx];
            tile.Opacity = 1.0;
            tile.Background = Br("CardFill");
            tile.BorderBrush = Br("Line");
            ScaleTransform pop = new ScaleTransform(1, 1);
            b.RenderTransformOrigin = new Point(0.5, 0.5);
            b.RenderTransform = pop;
            pill.BeginAnimation(UIElement.OpacityProperty, null);
            pill.Opacity = 1.0;
            switch (state)
            {
                case "done":
                    b.Background = Tint("#34D399", 0x33); b.BorderBrush = Tint("#34D399", 0xB0);
                    b.Child = new SvgIcon { Data = (Geometry)FindResource("IcCheck"), Width = 12, Height = 12, StrokeWidth = 3, Foreground = Br("Green"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                    t.Text = "Done"; t.Foreground = Br("Green"); pill.Background = Tint("#34D399", 0x2E);
                    DoubleAnimation popAnim = new DoubleAnimation(0.3, 1, TimeSpan.FromMilliseconds(420)) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.6 } };
                    pop.BeginAnimation(ScaleTransform.ScaleXProperty, popAnim);
                    pop.BeginAnimation(ScaleTransform.ScaleYProperty, popAnim);
                    lb.Foreground = Br("TextDim");
                    tile.BorderBrush = Tint("#34D399", 0x8C); tile.Background = Tint("#34D399", 0x14);
                    break;
                case "run":
                    b.Background = Brushes.Transparent; b.BorderBrush = Brushes.Transparent;
                    b.Child = Spinner();
                    t.Text = "Running"; t.Foreground = Brushes.White; pill.Background = Tint("#FFFFFF", 0x1F);
                    pill.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, 0.5, TimeSpan.FromMilliseconds(750)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() });
                    lb.Foreground = Br("TextMain");
                    RailText.Text = Scanner.StageLabels[idx] + "…";
                    Orb.Caption = Scanner.StageLabels[idx];
                    tile.Background = Br("IceSoft");
                    tile.BorderBrush = Br("Ice");
                    break;
                case "skip":
                    b.Background = Brushes.Transparent; b.BorderBrush = Br("Line2"); b.Opacity = 0.6;
                    t.Text = "Skipped"; t.Foreground = Br("TextFaint"); pill.Background = Brushes.Transparent;
                    lb.Foreground = Br("TextFaint");
                    tile.Opacity = 0.55;
                    break;
                case "err":
                    b.Background = Tint("#FF7A80", 0x26); b.BorderBrush = Tint("#FF7A80", 0x66);
                    b.Child = new TextBlock { Text = "!", FontWeight = FontWeights.Bold, FontSize = 13, Foreground = Br("Coral"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                    t.Text = "Error"; t.Foreground = Br("Coral"); pill.Background = Tint("#FF7A80", 0x1A);
                    lb.Foreground = Br("TextDim");
                    break;
                default:
                    b.Background = Brushes.Transparent; b.BorderBrush = Br("Line2");
                    t.Text = "Waiting"; t.Foreground = Br("TextFaint"); pill.Background = Brushes.Transparent;
                    lb.Foreground = Br("TextFaint");
                    break;
            }
            int finished = 0;
            for (int i = 0; i < segState.Length; i++)
                if (segState[i] == "done" || segState[i] == "skip" || segState[i] == "err") finished++;
            if (Orb != null) Orb.Progress = finished / (double)segState.Length;
            if (Orb != null) Orb.Sub = finished + " / " + segState.Length + " steps";
        }

        // Kliknięcie kafla = wybór trybu i od razu start skanu.
        async void ModeTile_Click(object sender, RoutedEventArgs e)
        {
            Button b = sender as Button;
            int idx;
            if (b == null || !int.TryParse(b.Tag as string, out idx)) return;
            if (scanning || picking) return;
            ApplyPreset(idx);
            try { await PlayPick(b); }
            finally { picking = false; }
            await StartScan();
        }

        async Task StartScan()
        {
            if (scanning) return;
            ScanOptions o = new ScanOptions();
            o.Mojang = CbMojang.IsChecked == true;
            o.Discord = CbDiscord.IsChecked == true;
            o.History = CbHistory.IsChecked == true;
            o.Usn = CbUsn.IsChecked == true;
            o.Minecraft = scanMode != 2;

            scanning = true;
            BtnExport.IsEnabled = false;
            for (int i = 0; i < dot.Length; i++) SetStage(i, "wait");
            RailText.Text = "";
            ScanPageTitle.Text = ModeNames[scanMode];
            ScanPageSub.Text = ModeSubs[scanMode];
            Orb.Reset();
            Orb.Label = ModeNames[scanMode];
            Orb.Sub = "0 / " + segState.Length + " steps";
            Orb.Caption = "Starting";
            BtnBack.Visibility = Visibility.Collapsed;
            ShowPage("scan");
            PlayScanIntro();

            Stopwatch sw = Stopwatch.StartNew();
            Action<int, string> progress = (idx, state) =>
                Dispatcher.BeginInvoke(new Action(() => SetStage(idx, state)));

            ScanResult res = null;
            string err = null;
            try
            {
                res = await Task.Run(() => Scanner.Run(o, progress));
            }
            catch (Exception ex)
            {
                err = ex.Message;
            }

            scanning = false;
            ScanDone(res, err, sw.Elapsed);
        }

        void ScanDone(ScanResult res, string err, TimeSpan el)
        {
            if (res == null)
            {
                RailText.Text = "Scan failed: " + err + ". Try again.";
                ScanPageTitle.Text = "Scan failed";
                ScanPageSub.Text = "Check that the program can access the files and try again.";
                BtnBack.Visibility = Visibility.Visible;
                return;
            }
            result = res;
            RailText.Text = "Done in " + el.TotalSeconds.ToString("0.0") + " s";

            int n = res.Accounts.Count;
            int gone = res.HistoryEnabled && res.HistoryWarning == null ? res.HistoryPast.Count : 0;
            List<string> parts = new List<string>();
            parts.Add(res.Discord.Count > 0 ? res.Discord.Count + " Discord ID(s)." : "No Discord data.");
            if (res.HistoryEnabled && res.HistoryWarning == null)
                parts.Add(gone > 0 ? "Missing since the last scan: " + gone + "." : "Nothing went missing since the last scan.");
            ScanTitle.Text = n > 0 ? "Found " + n + (n == 1 ? " account" : " accounts") : "No accounts found";
            ScanSub.Text = string.Join(" ", parts.ToArray());

            Account hit = res.Accounts.FirstOrDefault(a => a.Match != null);
            if (hit != null)
            {
                ScanAccent.Text = "Matches the given nickname: " + hit.Nick + " (" + (hit.Match == "exact" ? "exact" : "similar to " + hit.Targets[0]) + ").";
            }
            else
            {
                int strongTraces = res.Traces.Count(t => t.Level >= 2);
                ScanAccent.Text = strongTraces > 0 ? "Bypass indicators found: " + strongTraces + " (see Traces)." : "";
            }

            CntAccounts.Text = res.Accounts.Count.ToString();
            CntDiscord.Text = res.Discord.Count.ToString();
            CntHistory.Text = gone.ToString();
            CntTraces.Text = (res.UsnHits.Count + res.Traces.Count(t => t.Level >= 1)).ToString();

            BtnExport.IsEnabled = true;
            ApplyTabs();

            // finish animation on the scan page, then the results
                        ScanPageTitle.Text = "Scan complete";
            Orb.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0.12, new Duration(TimeSpan.FromSeconds(0.5))));
            Fx.Play(Palette.AccentColor(scanMode), () =>
            {
                if (PageScan.Visibility == Visibility.Visible && !scanning) ShowPage("results");
            });
        }

        // ---------- zakladki ----------
        void ApplyTabs()
        {
            bool dc = scanMode == 2, mc = scanMode == 1;
            TabAccounts.Visibility = dc ? Visibility.Collapsed : Visibility.Visible;
            TabDiscord.Visibility = mc ? Visibility.Collapsed : Visibility.Visible;
            TabHistory.Visibility = dc ? Visibility.Collapsed : Visibility.Visible;
            TabTraces.Visibility = dc ? Visibility.Collapsed : Visibility.Visible;
            TabGrid.Columns = dc ? 1 : (mc ? 3 : 4);
            curTab = dc ? 1 : 0;
            if (dc) TabDiscord.IsChecked = true; else TabAccounts.IsChecked = true;
            ShowTab();
        }

        void Tab_Checked(object sender, RoutedEventArgs e)
        {
            RadioButton rb = sender as RadioButton;
            if (rb == null) return;
            int idx;
            if (!int.TryParse(rb.Tag as string, out idx)) return;
            curTab = idx;
            if (result != null) ShowTab();
        }

        void ShowTab()
        {
            List<RowVm> rows = BuildRows(curTab);
            ListTitle.Text = TabNames[curTab];
            ResultList.ItemsSource = rows;
            if (rows.Count > 0) ResultList.ScrollIntoView(rows[0]);
        }

        List<RowVm> BuildRows(int tab)
        {
            List<RowVm> rows = new List<RowVm>();
            ScanResult r = result;

            if (tab == 0)
            {
                if (r.Accounts.Count == 0) rows.Add(RowVm.Note("No accounts found in known launchers and logs.", false));
                foreach (Account a in r.Accounts)
                {
                    string tag = a.Match == null ? "" : (a.Match == "exact" ? "exact" : "similar to " + a.Targets[0]);
                    if (a.Match == "similar" && a.Score > 0) tag += " (" + (int)Math.Round(a.Score * 100) + "%)";
                    string sub = "Minecraft Java";
                    if (a.Kind == "offline") sub += "  ·  no license (offline UUID)";
                    else if (a.Kind == "premium") sub += "  ·  premium";
                    if (a.Aliases.Count > 0) sub += "  ·  previously " + string.Join(", ", a.Aliases.ToArray());
                    if (a.NameHistory.Count > 1) sub += "  ·  right-click: name history";
                    RowVm row = RowVm.Item(a.Nick, sub, tag, a.Match != null ? "hit" : "acct", false, false);
                    row.Acct = a;
                    row.SetMinecraftAvatar(a.Nick);
                    row.LinkUrl = "https://crafty.gg/players/" + Uri.EscapeDataString(a.Nick);
                    row.Tip = string.Join("\n", a.Sources.ToArray()) + (a.Uuid.Length > 0 ? "\nUUID " + a.Uuid : "");
                    rows.Add(row);
                }
                if (r.OldNicksHidden.Count > 0)
                    rows.Add(RowVm.Note("Hidden " + r.OldNicksHidden.Count + " account(s) that were only old nicknames of premium accounts: " + string.Join(", ", r.OldNicksHidden.ToArray()) + ".", false));
                if (r.Unresolved.Count > 0)
                {
                    rows.Add(RowVm.Section("UUIDs without a resolved nickname"));
                    foreach (UnresolvedUuid u in r.Unresolved)
                        rows.Add(RowVm.MonoLine(u.Uuid, string.Join(", ", u.Sources.ToArray())));
                }
                if (r.MojangNote.Length > 0) rows.Add(RowVm.Note(r.MojangNote, true));
            }
            else if (tab == 1)
            {
                if (r.Discord.Count == 0) rows.Add(RowVm.Note(string.IsNullOrEmpty(r.DiscordNote) ? "No Discord data found, or the check is disabled." : r.DiscordNote, false));
                else if (!string.IsNullOrEmpty(r.DiscordNote)) rows.Add(RowVm.Note(r.DiscordNote, true));
                foreach (string[] d in r.Discord)
                {
                    bool named = d.Length > 2 && !string.IsNullOrEmpty(d[2]);
                    string made = d.Length > 4 && d[4].Length > 0 ? "  ·  created " + d[4] : "";
                    RowVm row = RowVm.Item(named ? d[2] : d[1], (named ? d[0] + "  ·  ID " + d[1] : d[0]) + made, "", "acct", false, false);
                    row.SetDiscordAvatar(d[1], d.Length > 3 ? d[3] : "");
                    row.CopyValue = d[1];
                    rows.Add(row);
                }
            }
            else if (tab == 2)
            {
                if (!r.HistoryEnabled) rows.Add(RowVm.Note("Computer history is disabled.", false));
                else if (r.HistoryWarning != null) rows.Add(RowVm.Note(r.HistoryWarning, true));
                else
                {
                    rows.Add(RowVm.Note("Visible now: " + r.HistoryPresent.Count + ". History file: " + r.HistoryPath, false));
                    if (r.HistoryPast.Count == 0)
                        rows.Add(RowVm.Note("Nothing went missing since previous scans. The first scan saves the baseline.", false));
                    foreach (PastEntry p in r.HistoryPast)
                    {
                        string kind = p.Kind == "nick" ? "nick" : (p.Kind == "uuid" ? "UUID" : "Discord");
                        RowVm row = RowVm.Item(p.Value, kind, "seen before", "gone", p.Kind != "nick", false);
                        row.Tag2 = "last seen " + p.Last;
                        rows.Add(row);
                    }
                    if (r.HistoryPast.Count > 0)
                        rows.Add(RowVm.Note("A missing account may mean deletion, but also routine cleanup or a reinstall. It is a hint, not proof.", false));
                }
            }
            else if (tab == 3)
            {
                AddTraceSection(rows, r, "Bypass and tampering indicators", new string[] { "bypass", "tamper" },
                    "Nothing suspicious found (known bypass files, folder-mounted volumes, cleared event logs, Prefetch).");
                AddTraceSection(rows, r, "Alt managers and cheat clients", new string[] { "altmanager", "cheat" },
                    "No alt manager files or known cheat client folders found.");
                AddTraceSection(rows, r, "Running Minecraft sessions", new string[] { "session" }, "No running Minecraft process found.");
                AddTraceSection(rows, r, "Launchers and Minecraft recently run (Prefetch)", new string[] { "executed" }, "No Prefetch entries found (or the folder is not readable).");
                rows.Add(RowVm.Section("USN Journal"));
                if (!r.UsnEnabled) rows.Add(RowVm.Note("Disabled.", false));
                else if (r.UsnError != null) rows.Add(RowVm.Note(r.UsnError, true));
                else if (r.UsnHits.Count == 0) rows.Add(RowVm.Note("No deleted or renamed Minecraft-related files.", false));
                else
                {
                    foreach (string[] h in r.UsnHits) rows.Add(RowVm.MonoLine(h[1], h[0] + "  " + h[2]));
                    rows.Add(RowVm.Note("A deleted file is not proof of guilt.", false));
                }
            }
            return rows;
        }

        static void AddTraceSection(List<RowVm> rows, ScanResult r, string title, string[] kinds, string emptyNote)
        {
            rows.Add(RowVm.Section(title));
            List<TraceHit> hits = r.Traces.Where(t => Array.IndexOf(kinds, t.Kind) >= 0).OrderByDescending(t => t.Level).ToList();
            if (hits.Count == 0) { rows.Add(RowVm.Note(emptyNote, false)); return; }
            foreach (TraceHit t in hits)
            {
                string tag = t.Level >= 2 ? "strong signal" : (t.Level == 1 ? "hint" : "");
                string kind = t.Level >= 2 ? "gone" : (t.Level == 1 ? "hit" : "acct");
                rows.Add(RowVm.Item(t.Title, t.Detail, tag, kind, false, true));
            }
        }

        // ---------- akcje ----------
        void LinkBtn_Click(object sender, RoutedEventArgs e)
        {
            FrameworkElement fe = sender as FrameworkElement;
            RowVm row = fe == null ? null : fe.DataContext as RowVm;
            if (row == null || string.IsNullOrEmpty(row.LinkUrl) || !row.LinkUrl.StartsWith("https://crafty.gg/")) return;
            try
            {
                Process.Start(new ProcessStartInfo(row.LinkUrl) { UseShellExecute = true });
            }
            catch (Exception)
            {
                RailText.Text = "Could not open the browser.";
            }
        }

        // prawy przycisk na koncie premium: pelna historia nickow
        void Row_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            FrameworkElement fe = sender as FrameworkElement;
            RowVm row = fe == null ? null : fe.DataContext as RowVm;
            ContextMenu cm = fe == null ? null : fe.ContextMenu;
            if (row == null || row.Acct == null || row.Acct.Kind != "premium" || cm == null) { e.Handled = true; return; }
            Account a = row.Acct;
            cm.Items.Clear();
            cm.Items.Add(MenuLabel("Name history  ·  " + a.Nick, true));
            if (a.NameHistory.Count == 0)
                cm.Items.Add(MenuLabel("History unavailable (no connection, or the service did not answer).", false));
            else
            {
                for (int i = a.NameHistory.Count - 1; i >= 0; i--)
                {
                    string nm = a.NameHistory[i][0], date = a.NameHistory[i][1];
                    bool current = string.Equals(nm, a.Nick, StringComparison.OrdinalIgnoreCase);
                    bool merged = a.MergedNicks.Any(x => string.Equals(x, nm, StringComparison.OrdinalIgnoreCase));
                    string note = current ? "current" : (merged ? "found separately, merged into this account" : "");
                    cm.Items.Add(MenuName(nm, date, note, current));
                }
            }
            if (a.Uuid.Length > 0)
            {
                string uuid = a.Uuid;
                cm.Items.Add(MenuAction("Copy UUID", () => CopyText(uuid, "UUID")));
            }
            string url = row.LinkUrl;
            if (!string.IsNullOrEmpty(url) && url.StartsWith("https://crafty.gg/"))
                cm.Items.Add(MenuAction("Open on crafty.gg", () => { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (Exception) { RailText.Text = "Could not open the browser."; } }));
        }

        static MenuItem MenuLabel(string text, bool bold)
        {
            MenuItem mi = new MenuItem { IsEnabled = false, Cursor = Cursors.Arrow };
            mi.Header = new TextBlock
            {
                Text = text, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, FontSize = bold ? 13 : 12,
                Foreground = (Brush)Application.Current.FindResource("TextDim"), TextWrapping = TextWrapping.Wrap, MaxWidth = 320
            };
            return mi;
        }

        MenuItem MenuName(string name, string date, string note, bool current)
        {
            MenuItem mi = new MenuItem();
            StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock
            {
                Text = name, FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = (Brush)Application.Current.FindResource(current ? "Ice" : "TextMain"), MinWidth = 110
            });
            string tail = (date.Length > 0 ? date : (current ? "" : "original name")) + (note.Length > 0 ? (date.Length > 0 || !current ? "  ·  " : "") + note : "");
            sp.Children.Add(new TextBlock { Text = tail, Margin = new Thickness(16, 0, 0, 0), FontSize = 12, Foreground = (Brush)Application.Current.FindResource("TextFaint") });
            mi.Header = sp;
            mi.ToolTip = "Click to copy the nickname";
            mi.Click += (s, e) => CopyText(name, "nickname");
            return mi;
        }

        MenuItem MenuAction(string text, Action act)
        {
            MenuItem mi = new MenuItem { Header = text };
            mi.Click += (s, e) => act();
            return mi;
        }

        void CopyText(string text, string what)
        {
            try
            {
                Clipboard.SetText(text);
                RailText.Text = "Copied " + what + ": " + text;
            }
            catch (Exception)
            {
                RailText.Text = "Could not copy to the clipboard.";
            }
        }

        void CopyBtn_Click(object sender, RoutedEventArgs e)
        {
            FrameworkElement fe = sender as FrameworkElement;
            RowVm row = fe == null ? null : fe.DataContext as RowVm;
            if (row == null || string.IsNullOrEmpty(row.CopyValue)) return;
            try
            {
                Clipboard.SetText(row.CopyValue);
                RailText.Text = "Copied ID: " + row.CopyValue;
            }
            catch (Exception)
            {
                RailText.Text = "Could not copy to the clipboard.";
            }
        }

        string BuildReport()
        {
            ScanResult r = result;
            var rep = new Dictionary<string, object>();
            rep["program"] = "AltScan";
            rep["generated"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            rep["mode"] = ModeNames[scanMode];

            var accounts = new List<object>();
            foreach (Account a in r.Accounts)
            {
                var d = new Dictionary<string, object>();
                d["nick"] = a.Nick;
                d["match"] = a.Match == null ? null : (a.Match == "exact" ? "exact" : "similar");
                d["similarTo"] = a.Match == null ? new List<string>() : a.Targets;
                d["sources"] = a.Sources;
                d["uuid"] = a.Uuid;
                d["type"] = a.Kind;
                d["previousNicks"] = a.Aliases;
                d["score"] = Math.Round(a.Score, 2);
                accounts.Add(d);
            }
            rep["accounts"] = accounts;

            var discord = new List<object>();
            foreach (string[] d in r.Discord) discord.Add(new Dictionary<string, object> { { "id", d[1] }, { "username", d.Length > 2 ? d[2] : "" }, { "created", d.Length > 4 ? d[4] : "" }, { "source", d[0] } });
            rep["discord"] = discord;


            var hist = new Dictionary<string, object>();
            hist["enabled"] = r.HistoryEnabled && r.HistoryWarning == null;
            var past = new List<object>();
            if (r.HistoryEnabled && r.HistoryWarning == null)
                foreach (PastEntry p in r.HistoryPast)
                    past.Add(new Dictionary<string, object> { { "kind", p.Kind }, { "value", p.Value }, { "firstSeen", p.First }, { "lastSeen", p.Last } });
            hist["missingNow"] = past;
            rep["history"] = hist;

            var usn = new Dictionary<string, object>();
            usn["enabled"] = r.UsnEnabled;
            usn["error"] = r.UsnError;
            var hits = new List<object>();
            if (r.UsnEnabled && r.UsnError == null)
                foreach (string[] h in r.UsnHits)
                    hits.Add(new Dictionary<string, object> { { "time", h[0] }, { "file", h[1] }, { "reason", h[2] } });
            usn["hits"] = hits;
            rep["usnJournal"] = usn;

            var traces = new List<object>();
            foreach (TraceHit t in r.Traces)
                traces.Add(new Dictionary<string, object> { { "kind", t.Kind }, { "level", t.Level }, { "title", t.Title }, { "detail", t.Detail } });
            rep["traces"] = traces;

            rep["note"] = "These are hints for a moderator, not proof.";
            return PrettyJson(Scanner.Json().Serialize(rep));
        }

        // Prosty formater JSON (JavaScriptSerializer nie wcina).
        static string PrettyJson(string json)
        {
            StringBuilder sb = new StringBuilder();
            int ind = 0; bool str = false;
            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (str)
                {
                    sb.Append(c);
                    if (c == '\\' && i + 1 < json.Length) { sb.Append(json[++i]); }
                    else if (c == '"') str = false;
                    continue;
                }
                switch (c)
                {
                    case '"': str = true; sb.Append(c); break;
                    case '{':
                    case '[':
                        if (i + 1 < json.Length && (json[i + 1] == '}' || json[i + 1] == ']')) { sb.Append(c).Append(json[++i]); break; }
                        sb.Append(c).Append('\n').Append(' ', ++ind * 2); break;
                    case '}':
                    case ']': sb.Append('\n').Append(' ', --ind * 2).Append(c); break;
                    case ',': sb.Append(c).Append('\n').Append(' ', ind * 2); break;
                    case ':': sb.Append(": "); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }

        void BtnExport_Click(object sender, RoutedEventArgs e)
        {
            if (result == null) return;
            string path;
            bool asHtml, openAfter;
            string baseName = "altscan-report-" + DateTime.Now.ToString("yyyyMMdd-HHmm");
            if (!SaveDialog.Pick(this, baseName, out path, out asHtml, out openAfter)) return;
            try
            {
                string content = asHtml
                    ? ReportBuilder.Build(result, scanMode, ModeNames[scanMode], DateTime.Now)
                    : BuildReport();
                File.WriteAllText(path, content, new UTF8Encoding(false));
                RailText.Text = "Report saved: " + Path.GetFileName(path);
                if (openAfter)
                {
                    try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
                    catch (Exception) { RailText.Text = "Report saved, but it could not be opened."; }
                }
            }
            catch (Exception ex)
            {
                RailText.Text = "Could not save the report: " + ex.Message;
            }
        }

        void BtnForget_Click(object sender, RoutedEventArgs e)
        {
            string hp = Scanner.HistoryPath();
            if (!File.Exists(hp))
            {
                DialogWindow.Ask(this, "IcHistory", "No history yet", "There is nothing to delete.",
                    new UIElement[]
                    {
                        DialogWindow.Text("The history file is created by the first scan that has Computer history enabled.", true),
                        DialogWindow.PathBox(hp)
                    },
                    "OK", null);
                return;
            }

            string size = "", modified = "";
            try
            {
                FileInfo fi = new FileInfo(hp);
                size = SaveDialog.FormatSize(fi.Length);
                modified = fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm");
            }
            catch (Exception) { }

            List<UIElement> body = new List<UIElement>();
            body.Add(DialogWindow.Text("This computer's history file will be deleted.", true));
            if (size.Length > 0)
                body.Add(DialogWindow.InfoCard(new UIElement[] { DialogWindow.Stat("Size", size), DialogWindow.Stat("Last updated", modified) }));
            body.Add(DialogWindow.PathBox(hp));
            body.Add(DialogWindow.Callout("IcAlert", "The next scan will start the history from scratch.", true));

            bool yes = DialogWindow.Ask(this, "IcTrash", "Delete history?", "This cannot be undone.", body.ToArray(), "Delete", "Cancel", true);
            if (!yes) return;
            try
            {
                RailText.Text = Scanner.ForgetHistory() ? "History deleted." : "There was no history file.";
            }
            catch (Exception ex)
            {
                RailText.Text = "Could not delete history: " + ex.Message;
            }
        }
    }
}
