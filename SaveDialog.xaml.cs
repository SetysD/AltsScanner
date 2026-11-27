using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AltScan
{
    // Własne okno zapisu w stylu aplikacji (zamiast systemowego "Zapisywanie jako").
    public partial class SaveDialog : Window
    {
        static string lastDir;

        string dir;
        bool html = true;
        bool openAfter = true;
        bool ready;

        public string ResultPath;
        public bool ResultHtml;
        public bool ResultOpen;

        SaveDialog(string startDir, string baseName)
        {
            InitializeComponent();
            dir = startDir;
            NameBox.Text = baseName;
            NameBox.SelectAll();

            Color c = ((SolidColorBrush)Application.Current.FindResource("Ice")).Color;
            RadialGradientBrush rg = new RadialGradientBrush();
            rg.Center = new Point(0.5, 0);
            rg.GradientOrigin = new Point(0.5, 0);
            rg.RadiusX = 0.8; rg.RadiusY = 1.0;
            rg.GradientStops.Add(new GradientStop(Color.FromArgb(0x26, c.R, c.G, c.B), 0));
            rg.GradientStops.Add(new GradientStop(Color.FromArgb(0x14, c.R, c.G, c.B), 0.4));
            rg.GradientStops.Add(new GradientStop(Color.FromArgb(0x07, c.R, c.G, c.B), 0.7));
            rg.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1));
            Glow.Background = rg;

            BuildPlaces();
            BuildFormat();
            BuildOpenChip();
            ready = true;
            GoTo(dir);
            UpdateState();
        }

        static Brush Br(string key) { return (Brush)Application.Current.FindResource(key); }

        static Brush Tint(string hex)
        {
            SolidColorBrush b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        // Zwraca true, gdy użytkownik wybrał plik. path = pełna ścieżka z rozszerzeniem.
        public static bool Pick(Window owner, string baseName, out string path, out bool asHtml, out bool openAfterSave)
        {
            string start = lastDir;
            if (string.IsNullOrEmpty(start) || !Directory.Exists(start))
                start = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (string.IsNullOrEmpty(start) || !Directory.Exists(start))
                start = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

            SaveDialog w = new SaveDialog(start, baseName);
            if (owner != null && owner.IsVisible) w.Owner = owner;
            bool ok = w.ShowDialog() == true;
            path = ok ? w.ResultPath : null;
            asHtml = w.ResultHtml;
            openAfterSave = w.ResultOpen;
            return ok;
        }

        string Ext { get { return html ? ".html" : ".json"; } }

        // ---------- elementy interfejsu ----------

        UIElement Row(string icon, string text, string sub, bool selected, Action click)
        {
            Border b = new Border();
            b.CornerRadius = new CornerRadius(12);
            b.Padding = new Thickness(10, 8, 10, 8);
            b.Margin = new Thickness(0, 0, 0, 2);
            b.Cursor = Cursors.Hand;
            Brush normal = selected ? Tint("#1AFFFFFF") : Brushes.Transparent;
            b.Background = normal;

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            SvgIcon ic = new SvgIcon();
            ic.Data = (Geometry)Application.Current.FindResource(icon);
            ic.Width = 16; ic.Height = 16;
            ic.StrokeWidth = 2;
            ic.Foreground = selected ? Br("TextMain") : Br("TextDim");
            ic.VerticalAlignment = VerticalAlignment.Center;
            ic.Margin = new Thickness(0, 0, 11, 0);
            g.Children.Add(ic);

            TextBlock t = new TextBlock
            {
                Text = text,
                FontSize = 13,
                FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(t, 1);
            g.Children.Add(t);

            if (!string.IsNullOrEmpty(sub))
            {
                TextBlock s = new TextBlock { Text = sub, FontSize = 11.5, Foreground = Br("TextFaint"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
                Grid.SetColumn(s, 2);
                g.Children.Add(s);
            }
            b.Child = g;

            b.MouseEnter += delegate { b.Background = Tint("#12FFFFFF"); };
            b.MouseLeave += delegate { b.Background = normal; };
            b.MouseLeftButtonUp += delegate { if (click != null) click(); };
            return b;
        }

        void BuildPlaces()
        {
            PlacesPanel.Children.Clear();
            string up = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var places = new List<KeyValuePair<string[], string>>();
            places.Add(new KeyValuePair<string[], string>(new[] { "IcMonitor", "Desktop" }, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)));
            places.Add(new KeyValuePair<string[], string>(new[] { "IcFileText", "Documents" }, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)));
            places.Add(new KeyValuePair<string[], string>(new[] { "IcDownload", "Downloads" }, string.IsNullOrEmpty(up) ? "" : Path.Combine(up, "Downloads")));
            places.Add(new KeyValuePair<string[], string>(new[] { "IcImage", "Pictures" }, Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)));

            foreach (var p in places)
            {
                string target = p.Value;
                if (string.IsNullOrEmpty(target) || !Directory.Exists(target)) continue;
                bool sel = dir != null && string.Equals(dir.TrimEnd('\\'), target.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
                PlacesPanel.Children.Add(Row(p.Key[0], p.Key[1], null, sel, () => GoTo(target)));
            }

            try
            {
                foreach (DriveInfo d in DriveInfo.GetDrives())
                {
                    if (!d.IsReady) continue;
                    if (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable) continue;
                    string root = d.RootDirectory.FullName;
                    bool sel = dir != null && string.Equals(dir.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
                    PlacesPanel.Children.Add(Row("IcDrive", "Disk " + root.TrimEnd('\\'), null, sel, () => GoTo(root)));
                }
            }
            catch (Exception) { }
        }

        Border Chip(string icon, string title, string tag, bool on, Action click)
        {
            Border b = new Border();
            b.CornerRadius = new CornerRadius(12);
            b.Padding = new Thickness(14, 8, 14, 8);
            b.Margin = new Thickness(0, 0, 8, 0);
            b.Cursor = Cursors.Hand;
            if (on) b.SetResourceReference(Border.BackgroundProperty, "Ice");
            else b.Background = Tint("#14FFFFFF");

            StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal };
            SvgIcon ic = new SvgIcon();
            ic.Data = (Geometry)Application.Current.FindResource(icon);
            ic.Width = 15; ic.Height = 15;
            ic.StrokeWidth = 2;
            if (on) ic.SetResourceReference(SvgIcon.ForegroundProperty, "OnIce"); else ic.Foreground = Br("TextDim");
            ic.VerticalAlignment = VerticalAlignment.Center;
            ic.Margin = new Thickness(0, 0, 9, 0);
            sp.Children.Add(ic);

            TextBlock t = new TextBlock { Text = title, FontSize = 12.5, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
            if (on) t.SetResourceReference(TextBlock.ForegroundProperty, "OnIce"); else t.Foreground = Br("TextMain");
            sp.Children.Add(t);

            if (!string.IsNullOrEmpty(tag))
            {
                TextBlock g = new TextBlock { Text = tag, FontSize = 11.5, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 };
                if (on) g.SetResourceReference(TextBlock.ForegroundProperty, "OnIce"); else g.Foreground = Br("TextDim");
                sp.Children.Add(g);
            }
            b.Child = sp;
            if (click != null) b.MouseLeftButtonUp += delegate { click(); };
            return b;
        }

        void BuildFormat()
        {
            FormatPanel.Children.Clear();
            FormatPanel.Children.Add(Chip("IcFileText", "Report", ".html", html, () => { html = true; BuildFormat(); BuildOpenChip(); GoTo(dir); UpdateState(); }));
            FormatPanel.Children.Add(Chip("IcCode", "Data", ".json", !html, () => { html = false; BuildFormat(); BuildOpenChip(); GoTo(dir); UpdateState(); }));
            ExtText.Text = Ext;
        }

        void BuildOpenChip()
        {
            OpenPanel.Children.Clear();
            Border b = Chip("IcCheck", "Open after saving", null, openAfter, () => { openAfter = !openAfter; BuildOpenChip(); });
            b.Margin = new Thickness(0);
            OpenPanel.Children.Add(b);
        }

        // ---------- nawigacja ----------

        void GoTo(string path)
        {
            if (!ready) return;
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) { Warn("This folder does not exist."); return; }

            List<string> dirs = new List<string>();
            List<string> files = new List<string>();
            try
            {
                foreach (string d in Directory.GetDirectories(path))
                {
                    try
                    {
                        FileAttributes a = File.GetAttributes(d);
                        if ((a & FileAttributes.Hidden) != 0 || (a & FileAttributes.System) != 0) continue;
                    }
                    catch (Exception) { continue; }
                    dirs.Add(d);
                }
                foreach (string f in Directory.GetFiles(path, "*" + Ext))
                {
                    if (f.EndsWith(Ext, StringComparison.OrdinalIgnoreCase)) files.Add(f);
                }
            }
            catch (UnauthorizedAccessException) { Warn("No access to this folder."); return; }
            catch (IOException) { Warn("Could not read this folder."); return; }

            dir = path;
            PathBox.Text = path;
            ListPanel.Children.Clear();

            dirs = dirs.OrderBy(x => Path.GetFileName(x), StringComparer.OrdinalIgnoreCase).Take(300).ToList();
            files = files.OrderBy(x => Path.GetFileName(x), StringComparer.OrdinalIgnoreCase).Take(300).ToList();

            foreach (string d in dirs)
            {
                string target = d;
                ListPanel.Children.Add(Row("IcFolder", Path.GetFileName(d), null, false, () => GoTo(target)));
            }
            foreach (string f in files)
            {
                string full = f;
                string size = "";
                try { size = FormatSize(new FileInfo(f).Length); } catch (Exception) { }
                ListPanel.Children.Add(Row("IcFileText", Path.GetFileName(f), size, false, () =>
                {
                    NameBox.Text = Path.GetFileNameWithoutExtension(full);
                    NameBox.Focus();
                    NameBox.CaretIndex = NameBox.Text.Length;
                }));
            }
            if (dirs.Count == 0 && files.Count == 0)
                ListPanel.Children.Add(new TextBlock { Text = "This folder is empty.", Foreground = Br("TextFaint"), FontSize = 12.5, Margin = new Thickness(12, 14, 0, 0) });

            ListScroll.ScrollToTop();
            BtnUp.IsEnabled = Directory.GetParent(path) != null;
            BuildPlaces();
            UpdateState();
        }

        internal static string FormatSize(long n)
        {
            if (n < 1024) return n + " B";
            if (n < 1024 * 1024) return (n / 1024.0).ToString("0.#") + " KB";
            return (n / 1024.0 / 1024.0).ToString("0.#") + " MB";
        }

        void Up_Click(object sender, RoutedEventArgs e)
        {
            DirectoryInfo p = Directory.GetParent(dir);
            if (p != null) GoTo(p.FullName);
        }

        void PathBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            string typed = PathBox.Text.Trim().Trim('"');
            if (Directory.Exists(typed)) GoTo(typed);
            else { Warn("This folder does not exist."); PathBox.Text = dir; }
        }

        // ---------- stan i zapis ----------

        string FinalName()
        {
            string n = (NameBox.Text ?? "").Trim();
            if (n.Length == 0) return null;
            if (!n.EndsWith(Ext, StringComparison.OrdinalIgnoreCase)) n += Ext;
            return n;
        }

        void Warn(string msg)
        {
            if (string.IsNullOrEmpty(msg)) { WarnText.Visibility = Visibility.Collapsed; return; }
            WarnText.Text = msg;
            WarnText.Visibility = Visibility.Visible;
        }

        void UpdateState()
        {
            if (!ready) return;
            string n = FinalName();
            if (n == null) { BtnSave.IsEnabled = false; BtnSave.Content = "Save"; return; }
            if (n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                BtnSave.IsEnabled = false;
                BtnSave.Content = "Save";
                Warn("The file name contains characters that Windows does not allow.");
                return;
            }
            BtnSave.IsEnabled = true;
            bool exists = false;
            try { exists = File.Exists(Path.Combine(dir, n)); } catch (Exception) { }
            BtnSave.Content = exists ? "Replace" : "Save";
            Warn(exists ? "A file with this name already exists here. It will be replaced." : null);
        }

        void NameBox_TextChanged(object sender, TextChangedEventArgs e) { UpdateState(); }

        void Save_Click(object sender, RoutedEventArgs e)
        {
            string n = FinalName();
            if (n == null || n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return;
            ResultPath = Path.Combine(dir, n);
            ResultHtml = html;
            ResultOpen = openAfter;
            lastDir = dir;
            DialogResult = true;
        }

        void Cancel_Click(object sender, RoutedEventArgs e) { DialogResult = false; }

        void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) DialogResult = false;
        }

        void Drag_Down(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is Button || e.ButtonState != MouseButtonState.Pressed) return;
            if (e.OriginalSource is DependencyObject)
            {
                DependencyObject d = (DependencyObject)e.OriginalSource;
                while (d != null)
                {
                    if (d is TextBox || d is ScrollViewer) return;
                    d = (d is Visual) ? VisualTreeHelper.GetParent(d) : null;
                }
            }
            try { DragMove(); } catch (InvalidOperationException) { }
        }

        void Window_Loaded(object sender, RoutedEventArgs e)
        {
            Duration d = new Duration(TimeSpan.FromMilliseconds(210));
            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            Sc.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.96, 1, d) { EasingFunction = ease });
            Sc.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.96, 1, d) { EasingFunction = ease });
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, new Duration(TimeSpan.FromMilliseconds(170))));
            NameBox.Focus();
            NameBox.SelectAll();
        }
    }
}
