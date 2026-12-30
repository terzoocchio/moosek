using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
#if MAC
using Avalonia.Media;
using Picture = Avalonia.Media.Imaging.Bitmap;
#else
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Picture = System.Windows.Media.Imaging.BitmapSource;
#endif

namespace Moosek.UI
{
    /// <summary>Uno spazio di colore in cui la distanza corrisponde a quella percepita e la luminosità si sposta senza cambiare tinta.</summary>
    internal readonly struct Oklab
    {
        public readonly double L, A, B;
        public Oklab(double l, double a, double b) { L = l; A = a; B = b; }

        public double Chroma => Math.Sqrt(A * A + B * B);
        public Oklab WithLight(double l) => new Oklab(l, A, B);
        public Oklab WithChroma(double c) { double now = Chroma; return now < 1e-6 ? this : new Oklab(L, A * c / now, B * c / now); }
        public double DistanceTo(Oklab o) => Math.Sqrt((L - o.L) * (L - o.L) + (A - o.A) * (A - o.A) * 2 + (B - o.B) * (B - o.B) * 2);
        public Oklab Mix(Oklab o, double t) => new Oklab(L + (o.L - L) * t, A + (o.A - A) * t, B + (o.B - B) * t);

        public static double Linear(byte c) { double v = c / 255.0; return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }
        private static byte Encode(double v)
        {
            v = v <= 0.0031308 ? v * 12.92 : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055;
            return (byte)Math.Round(Math.Max(0, Math.Min(1, v)) * 255);
        }

        private static double Cube(double v) => v < 0 ? -Math.Pow(-v, 1 / 3.0) : Math.Pow(v, 1 / 3.0);

        public static Oklab From(Color c)
        {
            double r = Linear(c.R), g = Linear(c.G), b = Linear(c.B);
            double l = Cube(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
            double m = Cube(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
            double s = Cube(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
            return new Oklab(0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s, 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s, 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s);
        }

        /// <summary>Se la tinta non esiste sullo schermo a questa luminosità, la si smorza finché esiste.</summary>
        public Color ToColor()
        {
            for (double keep = 1; ; keep -= 0.05)
            {
                double a = A * Math.Max(0, keep), b = B * Math.Max(0, keep);
                double l = L + 0.3963377774 * a + 0.2158037573 * b, m = L - 0.1055613458 * a - 0.0638541728 * b, s = L - 0.0894841775 * a - 1.2914855480 * b;
                l = l * l * l; m = m * m * m; s = s * s * s;
                double red = 4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s, green = -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s, blue = -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s;
                const double slack = 0.002;
                if (keep <= 0 || red >= -slack && red <= 1 + slack && green >= -slack && green <= 1 + slack && blue >= -slack && blue <= 1 + slack)
                    return Color.FromRgb(Encode(red), Encode(green), Encode(blue));
            }
        }
    }

    /// <summary>I colori della Copertina, e l'accento che ne deriva per lo Scaffale nei due temi.</summary>
    internal sealed class SleeveColors
    {
        public Color Ground, Ink, Dim, AccentOnLight, AccentOnDark;

        /// <summary>Quando non suona nulla: il cartello "attenzione alci".</summary>
        public static readonly SleeveColors Idle = new SleeveColors
        {
            Ground = Color.FromRgb(0xFF, 0xC7, 0x0F), Ink = Color.FromRgb(0x1A, 0x18, 0x14), Dim = Color.FromRgb(0x55, 0x44, 0x0A),
            AccentOnLight = Color.FromRgb(0x7A, 0x5C, 0x00), AccentOnDark = Color.FromRgb(0xFF, 0xC7, 0x0F)
        };

        /// <summary>Una riga da tenere nelle preferenze: la volta dopo la finestra si apre già del colore del disco.</summary>
        public override string ToString() => string.Join(" ", new[] { Ground, Ink, Dim, AccentOnLight, AccentOnDark }.Select(c => $"{c.R:X2}{c.G:X2}{c.B:X2}"));

        public static SleeveColors? Parse(string line)
        {
            var colors = new List<Color>();
            foreach (string part in line.Split(' '))
            {
                if (part.Length != 6 || !int.TryParse(part, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int value)) return null;
                colors.Add(Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value));
            }
            return colors.Count == 5 ? new SleeveColors { Ground = colors[0], Ink = colors[1], Dim = colors[2], AccentOnLight = colors[3], AccentOnDark = colors[4] } : null;
        }
    }

    /// <summary>Ricava dalla copertina una coppia fondo e inchiostro sempre leggibile.</summary>
    internal static class Palette
    {
        private const double InkContrast = 7, DimContrast = 4.6, AccentContrast = 4.6;
        private static readonly Color LightCrate = Colors.White, DarkCrate = Color.FromRgb(0x18, 0x18, 0x18);

        public static double Luminance(Color c) => 0.2126 * Oklab.Linear(c.R) + 0.7152 * Oklab.Linear(c.G) + 0.0722 * Oklab.Linear(c.B);
        public static double Contrast(Color a, Color b)
        {
            double x = Luminance(a) + 0.05, y = Luminance(b) + 0.05;
            return x > y ? x / y : y / x;
        }

        private static readonly Color DarkInk = Color.FromRgb(0x1A, 0x18, 0x14), LightInk = Color.FromRgb(0xFF, 0xF9, 0xEE);
        private static readonly (Color Ground, Color Ink)[] Signs =
        {
            (Color.FromRgb(0xFF, 0xC7, 0x0F), DarkInk),  // attenzione
            (Color.FromRgb(0x6A, 0x40, 0x22), LightInk), // parchi
            (Color.FromRgb(0x0A, 0x5D, 0x3C), LightInk), // autostrada
            (Color.FromRgb(0x1D, 0x4F, 0x91), LightInk), // strada principale
            (Color.FromRgb(0xF5, 0x8A, 0x1F), DarkInk)   // lavori in corso
        };

        /// <summary>Un disco senza copertina prende i colori di un cartello stradale, sempre gli stessi per lo stesso album.</summary>
        public static SleeveColors ForSign(string key)
        {
            int sum = 0;
            foreach (char c in key) sum = unchecked(sum * 31 + c);
            var (ground, ink) = Signs[(sum & 0x7FFFFFFF) % Signs.Length];
            if (ground == SleeveColors.Idle.Ground) return SleeveColors.Idle;
            var color = Oklab.From(ground);
            return new SleeveColors { Ground = ground, Ink = ink, Dim = Fade(ink, ground, DimContrast), AccentOnLight = Until(color, LightCrate, darker: true), AccentOnDark = Until(color, DarkCrate, darker: false) };
        }

        private sealed class Cluster { public Oklab Color; public double Share; }

        public static SleeveColors FromCover(Picture cover)
        {
            var clusters = Clusters(Sample(cover));
            var ground = clusters.OrderByDescending(c => Math.Pow(c.Share, 0.6) * (0.35 + Math.Min(c.Color.Chroma, 0.15) / 0.15)).First();
            var (groundColor, ink) = Pair(ground.Color, clusters.Where(c => c != ground && c.Share > 0.015).Select(c => c.Color));
            var lively = ground.Color.Chroma > 0.045 ? ground : clusters.Where(c => c.Share > 0.01).OrderByDescending(c => c.Color.Chroma * Math.Pow(c.Share, 0.25)).First();
            return new SleeveColors
            {
                Ground = groundColor, Ink = ink, Dim = Fade(ink, groundColor, DimContrast),
                AccentOnLight = lively.Color.Chroma > 0.03 ? Until(lively.Color, LightCrate, darker: true) : Color.FromRgb(0x1A, 0x1A, 0x1A),
                AccentOnDark = lively.Color.Chroma > 0.03 ? Until(lively.Color, DarkCrate, darker: false) : Color.FromRgb(0xF2, 0xF2, 0xF2)
            };
        }

        /// <summary>Sceglie l'inchiostro tra i colori della copertina, se uno si legge bene; altrimenti un bianco o un nero appena tinti.</summary>
        private static (Color Ground, Color Ink) Pair(Oklab ground, IEnumerable<Oklab> others)
        {
            var color = ground.ToColor();
            var printed = others.Where(o => Contrast(o.ToColor(), color) >= InkContrast + 0.5).OrderByDescending(o => Contrast(o.ToColor(), color) * (1 + o.Chroma * 3)).Select(o => (Oklab?)o).FirstOrDefault();
            if (printed != null) return (color, printed.Value.ToColor());

            // Fondo di mezza luce: né bianco né nero ci stanno bene sopra. Si sposta verso l'estremo più vicino.
            bool light = Contrast(color, Colors.Black) >= Contrast(color, Colors.White);
            var ink = new Oklab(light ? 0.19 : 0.975, ground.A, ground.B).WithChroma(Math.Min(ground.Chroma, light ? 0.03 : 0.018)).ToColor();
            for (double l = ground.L; Contrast(color, ink) < InkContrast + 0.05 && l > 0 && l < 1; l += light ? 0.01 : -0.01) color = ground.WithLight(l).ToColor();
            return (color, ink);
        }

        /// <summary>L'inchiostro diluito nel fondo quanto più si può restando leggibile.</summary>
        internal static Color Fade(Color ink, Color ground, double contrast)
        {
            Oklab from = Oklab.From(ink), to = Oklab.From(ground);
            var best = ink;
            for (double t = 0.05; t < 0.6; t += 0.025)
            {
                var mixed = from.Mix(to, t).ToColor();
                if (Contrast(mixed, ground) < contrast) break;
                best = mixed;
            }
            return best;
        }

        private static Color Until(Oklab color, Color background, bool darker)
        {
            var result = color.ToColor();
            for (double l = color.L; Contrast(result, background) < AccentContrast && l > 0.05 && l < 1; l += darker ? -0.01 : 0.01) result = color.WithLight(l).ToColor();
            return Contrast(result, background) >= AccentContrast ? result : darker ? Color.FromRgb(0x1A, 0x1A, 0x1A) : Color.FromRgb(0xF2, 0xF2, 0xF2);
        }

        /// <summary>La copertina ridotta a poche decine di punti; il bordo conta di più, perché è ciò che tocca il fondo.</summary>
        private static List<(Oklab Color, double Weight)> Sample(Picture cover)
        {
            const int size = 40;
#if MAC
            var bytes = Tags.CoverStore.Points(Tags.CoverStore.Shrink(cover, size), out int w, out int h);
#else
            BitmapSource small = cover.PixelWidth <= size && cover.PixelHeight <= size ? cover
                : new TransformedBitmap(cover, new ScaleTransform(size / (double)cover.PixelWidth, size / (double)cover.PixelHeight));
            small = new FormatConvertedBitmap(small, PixelFormats.Bgr32, null, 0);
            int w = small.PixelWidth, h = small.PixelHeight;
            var bytes = new byte[w * h * 4];
            small.CopyPixels(bytes, w * 4, 0);
#endif
            var points = new List<(Oklab, double)>(w * h);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = (y * w + x) * 4;
                    bool edge = x < w / 10 || y < h / 10 || x >= w - w / 10 || y >= h - h / 10;
                    points.Add((Oklab.From(Color.FromRgb(bytes[i + 2], bytes[i + 1], bytes[i])), edge ? 2 : 1));
                }
            return points;
        }

        private static List<Cluster> Clusters(List<(Oklab Color, double Weight)> points)
        {
            // Primo centro: il punto medio. I successivi: ogni volta il punto più lontano da tutti. Nessun caso, stesso disco stesso colore.
            double total = points.Sum(p => p.Weight);
            var centers = new List<Oklab> { new Oklab(points.Sum(p => p.Color.L * p.Weight) / total, points.Sum(p => p.Color.A * p.Weight) / total, points.Sum(p => p.Color.B * p.Weight) / total) };
            while (centers.Count < 7)
            {
                var far = points.OrderByDescending(p => centers.Min(c => c.DistanceTo(p.Color))).First().Color;
                if (centers.Min(c => c.DistanceTo(far)) < 0.04) break;
                centers.Add(far);
            }
            var clusters = new List<Cluster>();
            for (int round = 0; round < 8; round++)
            {
                var sums = new (double L, double A, double B, double W)[centers.Count];
                foreach (var (color, weight) in points)
                {
                    int best = 0;
                    double nearest = double.MaxValue;
                    for (int i = 0; i < centers.Count; i++)
                    {
                        double d = centers[i].DistanceTo(color);
                        if (d < nearest) { nearest = d; best = i; }
                    }
                    sums[best].L += color.L * weight; sums[best].A += color.A * weight; sums[best].B += color.B * weight; sums[best].W += weight;
                }
                clusters = sums.Where(s => s.W > 0).Select(s => new Cluster { Color = new Oklab(s.L / s.W, s.A / s.W, s.B / s.W), Share = s.W / total }).ToList();
                centers = clusters.Select(c => c.Color).ToList();
            }
            return clusters;
        }
    }
}
