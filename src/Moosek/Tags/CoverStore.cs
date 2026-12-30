using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Windows.Media.Imaging;
using Moosek.Library;

namespace Moosek.Tags
{
    /// <summary>
    /// Le copertine. La prima volta si estraggono dal file e se ne salva una miniatura; poi si legge quella.
    /// Tutti i metodi si possono chiamare da qualunque thread.
    /// </summary>
    internal sealed class CoverStore
    {
        /// <summary>Abbastanza per la griglia degli album anche su schermi al 200%.</summary>
        public const int StoredSize = 360;
        private const long MaxCacheBytes = 250L * 1024 * 1024;

        private readonly string _folder;
        private readonly ConcurrentDictionary<string, bool> _missing = new ConcurrentDictionary<string, bool>();
        public CoverStore(string folder) => _folder = folder;

        /// <summary>Il brano da cui prendere l'immagine: lui stesso, o un compagno d'album che ce l'ha.</summary>
        public static Track? SourceFor(Track track)
        {
            var album = track.AlbumGroup;
            if (album != null)
            {
                var source = album.CoverTrack;
                // In un album tutti mostrano la stessa copertina, così se ne estrae una sola.
                if (source.Cover != CoverSource.None && (!album.IsCompilation || track.Cover != CoverSource.Embedded)) return source;
            }
            return track.Cover == CoverSource.None ? null : track;
        }

        public static string KeyOf(Track source) => StableHash.Of(source.Cover == CoverSource.Embedded
            ? source.Path.ToLowerInvariant() + "|" + source.Modified
            : source.CoverFile.ToLowerInvariant() + "|" + ImageDate(source.CoverFile));

        private static long ImageDate(string path)
        {
            try { return File.GetLastWriteTimeUtc(path).Ticks; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { return 0; }
        }

        /// <summary>La miniatura larga quanto serve, pronta per l'interfaccia. Null se non c'è una copertina leggibile.</summary>
        public BitmapSource? Thumb(Track source, int pixels)
        {
            if (source.Cover == CoverSource.None) return null;
            string key = KeyOf(source);
            if (_missing.ContainsKey(key)) return null;
            string file = Path.Combine(_folder, key + ".jpg");
            try
            {
                if (File.Exists(file)) return Decode(File.ReadAllBytes(file), Math.Min(pixels, StoredSize));
                var original = Original(source);
                var image = original == null ? null : Decode(original, StoredSize);
                if (image == null) { _missing[key] = true; return null; }
                var encoder = new JpegBitmapEncoder { QualityLevel = 88 };
                encoder.Frames.Add(BitmapFrame.Create(image));
                var bytes = new MemoryStream();
                encoder.Save(bytes);
                try { AtomicFile.Write(file, bytes.ToArray()); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } // due richieste insieme per la stessa copertina
                return Decode(bytes.ToArray(), Math.Min(pixels, StoredSize));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return null; }
        }

        /// <summary>L'immagine com'è nel file o nella cartella.</summary>
        public byte[]? Original(Track source)
        {
            if (source.Cover == CoverSource.Embedded) return TagReader.ReadCover(source.Path);
            if (source.Cover == CoverSource.None) return null;
            try { return File.ReadAllBytes(source.CoverFile); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { return null; }
        }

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

        /// <summary>L'immagine ridotta a pochi punti, per confrontarla con altre. Null se non è un'immagine.</summary>
        public static OddCovers.Print? PrintOf(byte[] bytes)
        {
            var image = Decode(bytes, 96);
            if (image == null) return null;
            try
            {
                var points = new FormatConvertedBitmap(image, System.Windows.Media.PixelFormats.Bgr24, null, 0);
                int w = points.PixelWidth, h = points.PixelHeight, stride = (w * 3 + 3) / 4 * 4;
                var all = new byte[stride * h];
                points.CopyPixels(all, stride, 0);
                const int side = OddCovers.Side;
                var small = new byte[side * side * 3];
                for (int y = 0; y < side; y++)
                    for (int x = 0; x < side; x++)
                    {
                        int left = x * w / side, right = Math.Max(left + 1, (x + 1) * w / side), top = y * h / side, bottom = Math.Max(top + 1, (y + 1) * h / side);
                        for (int c = 0; c < 3; c++)
                        {
                            int sum = 0;
                            for (int v = top; v < bottom; v++) for (int u = left; u < right; u++) sum += all[Math.Min(v, h - 1) * stride + Math.Min(u, w - 1) * 3 + c];
                            small[(y * side + x) * 3 + c] = (byte)(sum / ((right - left) * (bottom - top)));
                        }
                    }
                return new OddCovers.Print(small, bytes.Length);
            }
            catch (Exception e) when (!(e is OutOfMemoryException)) { return null; }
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
            var encoder = new JpegBitmapEncoder { QualityLevel = 92 };
            encoder.Frames.Add(BitmapFrame.Create(scale < 1 ? Decode(image, Math.Max(1, (int)(full.PixelWidth * scale))) ?? full : full));
            using var result = new MemoryStream();
            encoder.Save(result);
            return result.ToArray();
        }

        /// <summary>Le copertine di album che non ci sono più, o già sostituite, prima o poi se ne vanno.</summary>
        public void Trim()
        {
            try
            {
                if (!Directory.Exists(_folder)) return;
                var files = new DirectoryInfo(_folder).GetFiles("*.jpg").OrderByDescending(f => f.LastAccessTimeUtc).ToList();
                long total = 0;
                foreach (var file in files) if ((total += file.Length) > MaxCacheBytes) file.Delete();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }
    }
}
