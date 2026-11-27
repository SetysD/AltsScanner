using System;
using System.Windows;
using System.Windows.Media;

namespace AltScan
{
    // Akcent interfejsu podmieniany w czasie dzialania (tlo i reszta wygladu bez zmian):
    //   strona glowna  -> bialy/szary akcent
    //   0 Generic scan -> pomaranczowy
    //   1 Minecraft    -> zielony
    //   2 Discord      -> niebieski
    // Brushe w XAML sa podpiete przez DynamicResource, wiec wystarczy wstawic nowe do Application.Resources.
    static class Palette
    {
        public const int Home = -1;

        class Accent { public string Ice, Hover, Dim, Soft, Light, On, Glow; }

        static readonly Accent[] Accents =
        {
            new Accent { Ice = "#FFBE80", Hover = "#FFD0A0", Dim = "#8A5C30", Soft = "#33FFBE80", Light = "#FFD0A0", On = "#1A0F05", Glow = "#C27A38" },
            new Accent { Ice = "#9DEB84", Hover = "#B6F2A0", Dim = "#46763C", Soft = "#339DEB84", Light = "#B6F2A0", On = "#08140A", Glow = "#4FA044" },
            new Accent { Ice = "#9DB2FF", Hover = "#B8C7FF", Dim = "#43549A", Soft = "#339DB2FF", Light = "#B8C7FF", On = "#080B1A", Glow = "#5469D6" }
        };

        // strona glowna = dokladnie kolory z v19
        static readonly Accent HomeAccent = new Accent
        {
            Ice = "#FFFFFF", Hover = "#DADCDE", Dim = "#4A4D51", Soft = "#1FFFFFFF", Light = "#D0D2D4", On = "#0A0B0C", Glow = "#5A5F66"
        };

        static Color C(string hex) { return (Color)ColorConverter.ConvertFromString(hex); }

        static SolidColorBrush S(string hex)
        {
            SolidColorBrush b = new SolidColorBrush(C(hex));
            b.Freeze();
            return b;
        }

        public static Color AccentColor(int mode)
        {
            return C(mode >= 0 && mode < Accents.Length ? Accents[mode].Ice : HomeAccent.Ice);
        }

        public static void Apply(int mode)
        {
            if (Application.Current == null) return;
            Accent a = mode >= 0 && mode < Accents.Length ? Accents[mode] : HomeAccent;
            ResourceDictionary r = Application.Current.Resources;
            r["Ice"] = S(a.Ice); r["IceHover"] = S(a.Hover); r["IceDim"] = S(a.Dim); r["IceSoft"] = S(a.Soft);
            r["BlueLight"] = S(a.Light); r["OnIce"] = S(a.On);

            // tlo: ciemne z srebrna poswiata w rogu (statyczna, w Theme.xaml). Tu podmieniamy dwie warstwy:
            //  - BgGlow       : srebrna mgla u gory (w skanach lekko podbarwiona akcentem trybu)
            //  - BgGlowBottom : subtelny poblask w kolorze trybu przy dolnej krawedzi (na stronie glownej brak)
            Color mist = C("#AEB2BA");
            Color g0 = C(a.Glow);
            bool home = a == HomeAccent;
            double[] off = { 0.00, 0.20, 0.40, 0.60, 0.80, 1.00 };
            r["BgGlow"] = Radial(0.62, -0.05, 0.55, 0.60, home ? mist : MixC(mist, g0, 0.22),
                                 new byte[] { 0x66, 0x52, 0x34, 0x1A, 0x08, 0x00 }, off);
            r["BgGlowBottom"] = home
                ? Radial(0.56, 1.12, 0.60, 0.34, g0, new byte[] { 0, 0, 0, 0, 0, 0 }, off)
                : Radial(0.56, 1.12, 0.60, 0.34, g0, new byte[] { 0x3A, 0x2E, 0x1E, 0x10, 0x05, 0x00 }, off);
        }

        static Color MixC(Color a, Color b, double k)
        {
            return Color.FromRgb((byte)(a.R + (b.R - a.R) * k), (byte)(a.G + (b.G - a.G) * k), (byte)(a.B + (b.B - a.B) * k));
        }

        // radial glow with a smooth (gaussian-like) alpha falloff to zero
        static RadialGradientBrush Radial(double cx, double cy, double rx, double ry, Color c, byte[] alpha, double[] offsets)
        {
            RadialGradientBrush g = new RadialGradientBrush
            {
                Center = new Point(cx, cy), GradientOrigin = new Point(cx, cy), RadiusX = rx, RadiusY = ry
            };
            for (int i = 0; i < offsets.Length; i++)
                g.GradientStops.Add(new GradientStop(Color.FromArgb(alpha[i], c.R, c.G, c.B), offsets[i]));
            g.Freeze();
            return g;
        }

        public static Color Lighten(Color c, double amount)
        {
            return Color.FromRgb((byte)(c.R + (255 - c.R) * amount), (byte)(c.G + (255 - c.G) * amount), (byte)(c.B + (255 - c.B) * amount));
        }
    }
}
