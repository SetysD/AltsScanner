using System;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Media;

namespace AltScan
{
    // Jeden wiersz na listach wynikow. Wyglad wiersza jest w MainWindow.xaml (ItemTemplate).
    public class RowVm
    {
        static Brush Br(string key) { return (Brush)Application.Current.FindResource(key); }
        static FontFamily Ff(string key) { return (FontFamily)Application.Current.FindResource(key); }

        public string Title { get; set; }
        public string Sub { get; set; }
        public string Tag { get; set; }
        public string Tag2 { get; set; }
        public string CopyValue { get; set; }
        public Visibility CopyVis { get { return string.IsNullOrEmpty(CopyValue) ? Visibility.Collapsed : Visibility.Visible; } }
        public Brush Bar { get; set; }
        public Brush TitleBrush { get; set; }
        public Brush TagBrush { get; set; }
        public Brush LineBrush { get; set; }
        public FontFamily TitleFont { get; set; }
        public double TitleSize { get; set; }
        public FontWeight TitleWeight { get; set; }
        public Thickness Pad { get; set; }
        public string Tip { get; set; }
        internal Account Acct { get; set; } // konto Minecraft (menu pod prawym przyciskiem)
        public string LinkUrl { get; set; }
        public Visibility LinkVis { get { return string.IsNullOrEmpty(LinkUrl) ? Visibility.Collapsed : Visibility.Visible; } }

        // avatar: skin head (Minecraft) or Discord badge
        public Brush AvatarBrush { get; set; }
        public double AvatarRadius { get; set; }
        public bool HasAvatar { get; set; }
        public bool DiscordGlyph { get; set; }
        public Visibility AvatarVis { get { return HasAvatar ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility GlyphVis { get { return DiscordGlyph ? Visibility.Visible : Visibility.Collapsed; } }

        public void SetMinecraftAvatar(string nick)
        {
            HasAvatar = true;
            AvatarRadius = 10;
            AvatarBrush = Br("Raise");
            try
            {
                BitmapImage bi = new BitmapImage();
                bi.BeginInit();
                bi.UriSource = new Uri("https://mc-heads.net/avatar/" + Uri.EscapeDataString(nick) + "/64");
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.EndInit(); // downloads in the background; if it fails the grey tile stays
                ImageBrush ib = new ImageBrush(bi);
                ib.Stretch = Stretch.UniformToFill;
                AvatarBrush = ib;
            }
            catch (Exception) { }
        }

        public Brush AvatarOverlay { get; set; }

        // Discord: neutral dark tile with the logo underneath, real avatar (public Discord CDN) on top once it loads
        public void SetDiscordAvatar(string id, string avatarHash)
        {
            HasAvatar = true;
            DiscordGlyph = true;
            AvatarRadius = 21;
            AvatarBrush = Br("Raise"); // neutral base: no blue edge around the avatar
            try
            {
                string url;
                if (!string.IsNullOrEmpty(avatarHash))
                    url = "https://cdn.discordapp.com/avatars/" + id + "/" + avatarHash + ".png?size=128";
                else
                {
                    ulong n;
                    int idx = ulong.TryParse(id, out n) ? (int)((n >> 22) % 6) : 0;
                    url = "https://cdn.discordapp.com/embed/avatars/" + idx + ".png";
                }
                BitmapImage bi = new BitmapImage();
                bi.BeginInit();
                bi.UriSource = new Uri(url);
                bi.DecodePixelWidth = 96;
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.EndInit();
                ImageBrush ib = new ImageBrush(bi);
                ib.Stretch = Stretch.UniformToFill;
                AvatarOverlay = ib;
            }
            catch (Exception) { }
        }

        // kind: "acct" (regular account), "hit" (match), "gone" (bylo wczesniej)
        public static RowVm Item(string title, string sub, string tag, string kind, bool mono, bool compact)
        {
            RowVm r = new RowVm();
            r.Title = title;
            r.Sub = sub;
            r.Tag = tag;
            r.Bar = kind == "gone" ? Br("Coral") : null;
            r.TagBrush = kind == "hit" ? Br("Amber") : (kind == "gone" ? Br("Coral") : Br("TextFaint"));
            r.TitleBrush = Br("TextMain");
            r.LineBrush = Br("Line");
            r.TitleFont = mono ? Ff("MonoFont") : Ff("UiFont");
            r.TitleSize = mono ? 13.5 : 17;
            r.TitleWeight = mono ? FontWeights.Normal : FontWeights.Bold;
            r.Pad = compact ? new Thickness(0, 6, 0, 6) : new Thickness(0, 8, 0, 8);
            return r;
        }

        public static RowVm Note(string text, bool danger)
        {
            RowVm r = new RowVm();
            r.Title = text;
            r.TitleBrush = danger ? Br("Coral") : Br("TextDim");
            r.LineBrush = Brushes.Transparent;
            r.TitleFont = Ff("UiFont");
            r.TitleSize = 12.5;
            r.TitleWeight = FontWeights.Normal;
            r.Pad = new Thickness(0, 10, 0, 6);
            return r;
        }

        public static RowVm Section(string title)
        {
            RowVm r = Note(title, false);
            r.TitleSize = 13;
            r.TitleWeight = FontWeights.Bold;
            r.Pad = new Thickness(0, 18, 0, 4);
            return r;
        }

        public static RowVm MonoLine(string title, string sub)
        {
            RowVm r = new RowVm();
            r.Title = title;
            r.Sub = sub;
            r.TitleBrush = Br("TextMain");
            r.LineBrush = Br("Line");
            r.TitleFont = Ff("MonoFont");
            r.TitleSize = 12;
            r.TitleWeight = FontWeights.Normal;
            r.Pad = new Thickness(0, 7, 0, 7);
            return r;
        }
    }
}
