using System.IO;
using System.Linq;
#if MAC
using Avalonia.Media;
using SkiaSharp;
using Picture = Avalonia.Media.Imaging.Bitmap;
#else
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Picture = System.Windows.Media.Imaging.BitmapSource;
#endif

namespace Moosek.Tests
{
    /// <summary>Immagini di un colore solo, fatte con ciò che offre il sistema.</summary>
    internal static class Images
    {
        private static byte[] Points(int width, int height, Color color) => Enumerable.Repeat(new[] { color.B, color.G, color.R, (byte)255 }, width * height).SelectMany(p => p).ToArray();

        public static byte[] Jpeg(int width, int height, Color color)
        {
            var points = Points(width, height, color);
#if MAC
            using var data = SKData.CreateCopy(points);
            using var image = SKImage.FromPixels(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque), data, width * 4);
            using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 90);
            return jpeg.ToArray();
#else
            var encoder = new JpegBitmapEncoder { QualityLevel = 90 };
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, points, width * 4)));
            var stream = new MemoryStream();
            encoder.Save(stream);
            return stream.ToArray();
#endif
        }

        /// <summary>Un BMP a 32 bit, scritto a mano: è lo stesso ovunque.</summary>
        public static byte[] Bmp(int width, int height, Color color)
        {
            var points = Points(width, height, color);
            var stream = new MemoryStream();
            var file = new BinaryWriter(stream);
            file.Write((byte)'B'); file.Write((byte)'M'); file.Write(54 + points.Length); file.Write(0); file.Write(54);
            file.Write(40); file.Write(width); file.Write(height); file.Write((short)1); file.Write((short)32); file.Write(0); file.Write(points.Length); file.Write(2835); file.Write(2835); file.Write(0); file.Write(0);
            file.Write(points);
            return stream.ToArray();
        }

#if MAC
        public static (int Width, int Height) Size(Picture image) => (image.PixelSize.Width, image.PixelSize.Height);
#else
        public static (int Width, int Height) Size(Picture image) => (image.PixelWidth, image.PixelHeight);
#endif
    }
}
