using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using Moosek.Library;
#if MAC
using Picture = Avalonia.Media.Imaging.Bitmap;
#else
using Picture = System.Windows.Media.Imaging.BitmapSource;
#endif

namespace Moosek.Tags
{
    /// <summary>
    /// Le copertine. La prima volta si estraggono dal file e se ne salva una miniatura; poi si legge quella.
    /// Tutti i metodi si possono chiamare da qualunque thread.
    /// </summary>
    internal sealed partial class CoverStore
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
        public Picture? Thumb(Track source, int pixels)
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
                var bytes = ToJpeg(image, 88);
                try { AtomicFile.Write(file, bytes); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } // due richieste insieme per la stessa copertina
                return Decode(bytes, Math.Min(pixels, StoredSize));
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

        /// <summary>L'immagine ridotta a pochi punti, per confrontarla con altre. Null se non è un'immagine.</summary>
        public static OddCovers.Print? PrintOf(byte[] bytes)
        {
            var image = Decode(bytes, 96);
            if (image == null) return null;
            try
            {
                var all = Points(image, out int w, out int h);
                const int side = OddCovers.Side;
                var small = new byte[side * side * 3];
                for (int y = 0; y < side; y++)
                    for (int x = 0; x < side; x++)
                    {
                        int left = x * w / side, right = Math.Max(left + 1, (x + 1) * w / side), top = y * h / side, bottom = Math.Max(top + 1, (y + 1) * h / side);
                        for (int c = 0; c < 3; c++)
                        {
                            int sum = 0;
                            for (int v = top; v < bottom; v++) for (int u = left; u < right; u++) sum += all[(Math.Min(v, h - 1) * w + Math.Min(u, w - 1)) * 4 + c];
                            small[(y * side + x) * 3 + c] = (byte)(sum / ((right - left) * (bottom - top)));
                        }
                    }
                return new OddCovers.Print(small, bytes.Length);
            }
            catch (Exception e) when (!(e is OutOfMemoryException)) { return null; }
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
