using System;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Moosek.UI;
using Xunit;

namespace Moosek.Tests
{
    public class PaletteTests
    {
        private static BitmapSource Image(int size, Func<int, int, Color> pixel)
        {
            var bytes = new byte[size * size * 4];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    var c = pixel(x, y);
                    int i = (y * size + x) * 4;
                    bytes[i] = c.B; bytes[i + 1] = c.G; bytes[i + 2] = c.R; bytes[i + 3] = 255;
                }
            return BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, bytes, size * 4);
        }

        private static void AssertReadable(SleeveColors c, string what)
        {
            Assert.True(Palette.Contrast(c.Ink, c.Ground) >= 7, $"{what}: testo {Palette.Contrast(c.Ink, c.Ground):0.0}");
            Assert.True(Palette.Contrast(c.Dim, c.Ground) >= 4.5, $"{what}: secondario {Palette.Contrast(c.Dim, c.Ground):0.0}");
            Assert.True(Palette.Contrast(c.AccentOnLight, Colors.White) >= 4.5, $"{what}: accento chiaro {Palette.Contrast(c.AccentOnLight, Colors.White):0.0}");
            Assert.True(Palette.Contrast(c.AccentOnDark, Color.FromRgb(0x18, 0x18, 0x18)) >= 4.5, $"{what}: accento scuro");
        }

        [Fact]
        public void Nessuna_copertina_rende_illeggibile_il_testo()
        {
            var random = new Random(7);
            for (int n = 0; n < 400; n++)
            {
                Color Any() => Color.FromRgb((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256));
                Color a = Any(), b = Any(), c = Any();
                int cut = random.Next(5, 60), edge = random.Next(5, 60);
                AssertReadable(Palette.FromCover(Image(64, (x, y) => x < cut ? a : y < edge ? b : c)), $"copertina {n}");
            }
        }

        [Theory]
        [InlineData(0, 0, 0)] [InlineData(255, 255, 255)] [InlineData(128, 128, 128)] [InlineData(255, 255, 0)] [InlineData(0, 0, 255)] [InlineData(255, 0, 0)] [InlineData(0, 255, 0)] [InlineData(119, 119, 119)]
        public void Anche_le_tinte_unite_estreme(byte r, byte g, byte b) => AssertReadable(Palette.FromCover(Image(32, (x, y) => Color.FromRgb(r, g, b))), $"{r},{g},{b}");

        [Fact]
        public void Un_disco_senza_copertina_ha_un_cartello_sempre_uguale_e_leggibile()
        {
            var grounds = Enumerable.Range(0, 200).Select(n => Palette.ForSign("album " + n)).ToList();
            foreach (var colors in grounds) AssertReadable(colors, "cartello " + colors.Ground);
            Assert.True(grounds.Select(c => c.Ground).Distinct().Count() >= 4, "i cartelli dovrebbero essere vari");
            Assert.Equal(Palette.ForSign("disco").Ground, Palette.ForSign("disco").Ground);
        }

        [Fact]
        public void Il_fondo_e_quello_del_disco()
        {
            // un blu dominante con un piccolo soggetto arancione
            var colors = Palette.FromCover(Image(64, (x, y) => x > 25 && x < 38 && y > 25 && y < 38 ? Color.FromRgb(240, 130, 20) : Color.FromRgb(20, 50, 120)));
            var hue = Oklab.From(colors.Ground);
            Assert.True(hue.B < -0.05, "il fondo dovrebbe restare blu");
        }

        [Fact]
        public void L_inchiostro_si_prende_dalla_copertina_quando_si_legge()
        {
            // rosso scuro con titolo crema, come una busta stampata a due colori
            var colors = Palette.FromCover(Image(64, (x, y) => y > 6 && y < 16 ? Color.FromRgb(250, 232, 190) : Color.FromRgb(110, 12, 20)));
            Assert.True(colors.Ink.R > colors.Ink.B + 25, $"inchiostro {colors.Ink}");
        }

        [Fact]
        public void A_riposo_e_il_cartello_stradale()
        {
            AssertReadable(SleeveColors.Idle, "riposo");
            Assert.Equal(Color.FromRgb(0xFF, 0xC7, 0x0F), SleeveColors.Idle.Ground);
        }

        [Fact]
        public void Oklab_va_e_torna()
        {
            foreach (var c in new[] { Colors.Red, Colors.Teal, Colors.White, Colors.Black, Color.FromRgb(12, 200, 99) })
            {
                var back = Oklab.From(c).ToColor();
                Assert.InRange(Math.Abs(back.R - c.R) + Math.Abs(back.G - c.G) + Math.Abs(back.B - c.B), 0, 3);
            }
        }
    }
}
