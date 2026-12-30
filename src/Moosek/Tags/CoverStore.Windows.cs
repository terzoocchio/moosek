using System;
using System.IO;
using System.Windows.Media.Imaging;

namespace Moosek.Tags
{
    /// <summary>La parte che cambia da un sistema all'altro: leggere e scrivere le immagini.</summary>
    internal sealed partial class CoverStore
    {
        /// <summary>Decodifica riducendo al volo alla larghezza indicata; mai oltre quella originale. Null se non è un'immagine.</summary>
        public static BitmapSource? Decode(byte[] bytes, int pixels)
        {
            try
            {
                int width = WidthOf(bytes);
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                if (pixels > 0 && pixels < width) image.DecodePixelWidth = pixels;
                image.StreamSource = new MemoryStream(bytes);
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch (Exception) { return null; } // i codec di Windows sollevano di tutto; anche "memoria esaurita" davanti a misure impossibili
        }

        /// <summary>I punti, uno dopo l'altro: blu, verde, rosso e un byte che non conta.</summary>
        internal static byte[] Points(BitmapSource image, out int width, out int height)
        {
            var points = new FormatConvertedBitmap(image, System.Windows.Media.PixelFormats.Bgr32, null, 0);
            width = points.PixelWidth;
            height = points.PixelHeight;
            var all = new byte[width * height * 4];
            points.CopyPixels(all, width * 4, 0);
            return all;
        }

        private static byte[] ToJpeg(BitmapSource image, int quality)
        {
            var encoder = new JpegBitmapEncoder { QualityLevel = quality };
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var bytes = new MemoryStream();
            encoder.Save(bytes);
            return bytes.ToArray();
        }

        /// <summary>La larghezza vera, senza decodificare i punti. Zero se non è un'immagine.</summary>
        public static int WidthOf(byte[] bytes)
        {
            try
            {
                using var stream = new MemoryStream(bytes);
                return BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0].PixelWidth;
            }
            catch (Exception) { return 0; }
        }

        /// <summary>
        /// Un'immagine scelta dall'utente, pronta per stare dentro un file musicale: JPEG o PNG, di misura ragionevole.
        /// Una foto da 10 MB in ognuno dei dodici brani di un album sarebbe solo spazio perso.
        /// </summary>
        public static byte[]? Prepare(byte[] image)
        {
            const int side = 1200, enough = 1500 * 1024;
            var full = Decode(image, 0);
            if (full == null) return null;
            bool common = image.Length > 3 && (image[0] == 0xFF && image[1] == 0xD8 || image[0] == 0x89 && image[1] == 'P');
            if (common && image.Length <= enough && Math.Max(full.PixelWidth, full.PixelHeight) <= side * 1.5) return image;
            double scale = Math.Min(1, side / (double)Math.Max(full.PixelWidth, full.PixelHeight));
            return ToJpeg(scale < 1 ? Decode(image, Math.Max(1, (int)(full.PixelWidth * scale))) ?? full : full, 92);
        }
    }
}
