using System;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace Moosek.Tags
{
    /// <summary>La parte che cambia da un sistema all'altro: leggere e scrivere le immagini.</summary>
    internal sealed partial class CoverStore
    {
        /// <summary>Decodifica riducendo alla larghezza indicata; mai oltre quella originale. Null se non è un'immagine.</summary>
        public static Bitmap? Decode(byte[] bytes, int pixels)
        {
            try
            {
                int width = WidthOf(bytes);
                if (width <= 0) return null;
                using var stream = new MemoryStream(bytes);
                return pixels > 0 && pixels < width ? Bitmap.DecodeToWidth(stream, pixels, BitmapInterpolationQuality.HighQuality) : new Bitmap(stream);
            }
            catch (Exception) { return null; }
        }

        /// <summary>I punti, uno dopo l'altro: blu, verde, rosso e un byte che non conta.</summary>
        internal static byte[] Points(Bitmap image, out int width, out int height)
        {
            width = image.PixelSize.Width;
            height = image.PixelSize.Height;
            var all = new byte[width * height * 4];
            var held = GCHandle.Alloc(all, GCHandleType.Pinned);
            try { image.CopyPixels(new PixelRect(0, 0, width, height), held.AddrOfPinnedObject(), all.Length, width * 4); }
            finally { held.Free(); }
            if (image.Format == PixelFormat.Rgba8888) for (int i = 0; i < all.Length; i += 4) (all[i], all[i + 2]) = (all[i + 2], all[i]);
            return all;
        }

        internal static Bitmap Shrink(Bitmap image, int side)
        {
            int w = image.PixelSize.Width, h = image.PixelSize.Height;
            return w <= side && h <= side ? image : image.CreateScaledBitmap(new PixelSize(Math.Min(w, side), Math.Min(h, side)), BitmapInterpolationQuality.MediumQuality);
        }

        private static byte[] ToJpeg(Bitmap image, int quality)
        {
            var points = Points(image, out int width, out int height);
            using var data = SKData.CreateCopy(points);
            using var picture = SKImage.FromPixels(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque), data, width * 4);
            using var jpeg = picture.Encode(SKEncodedImageFormat.Jpeg, quality);
            return jpeg.ToArray();
        }

        /// <summary>La larghezza vera, senza decodificare i punti. Zero se non è un'immagine.</summary>
        public static int WidthOf(byte[] bytes)
        {
            using var data = SKData.CreateCopy(bytes);
            using var codec = SKCodec.Create(data);
            return codec?.Info.Width ?? 0;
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
            int most = Math.Max(full.PixelSize.Width, full.PixelSize.Height);
            if (common && image.Length <= enough && most <= side * 1.5) return image;
            double scale = Math.Min(1, side / (double)most);
            return ToJpeg(scale < 1 ? Decode(image, Math.Max(1, (int)(full.PixelSize.Width * scale))) ?? full : full, 92);
        }
    }
}
