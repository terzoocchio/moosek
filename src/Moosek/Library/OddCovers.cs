using System;
using System.Collections.Generic;
using System.Linq;

namespace Moosek.Library
{
    /// <summary>Un album in cui alcuni brani portano un'altra copertina.</summary>
    internal sealed class OddCover
    {
        public OddCover(Album album, IReadOnlyList<Track> odd, IReadOnlyList<Track> right) { Album = album; Odd = odd; Right = right; }
        public Album Album { get; }
        /// <summary>I brani con la copertina diversa.</summary>
        public IReadOnlyList<Track> Odd { get; }
        /// <summary>Quelli con la copertina giusta: il primo ha l'immagine migliore.</summary>
        public IReadOnlyList<Track> Right { get; }
    }

    /// <summary>
    /// Trova, dentro un album, le copertine che non c'entrano. Si propone solo se quasi tutti gli altri brani sono d'accordo
    /// tra loro e l'immagine è un'altra davvero: la stessa, più piccola o compressa di più, va bene com'è.
    /// </summary>
    internal static class OddCovers
    {
        /// <summary>I punti per lato di un'impronta.</summary>
        public const int Side = 12;
        private const double Other = 26; // la differenza media, su 255, oltre la quale sono due immagini
        private const int Fewest = 3;

        /// <summary>Un'immagine ridotta a pochi punti, e quanto pesa l'originale.</summary>
        public sealed class Print
        {
            public Print(byte[] points, int size) { Points = points; Size = size; }
            public byte[] Points { get; }
            public int Size { get; }
        }

        /// <summary>Gli album in cui vale la pena guardare.</summary>
        public static bool IsWorthLooking(Album album) => !album.IsCompilation && album.Title.Length > 0 && album.Tracks.Count(HasOwn) > Fewest;

        public static bool HasOwn(Track track) => track.Cover == CoverSource.Embedded && track.TagsRead && !track.Unreadable;

        /// <param name="album">L'album.</param>
        /// <param name="printOf">L'impronta della copertina che sta nel file; nullo se non si legge.</param>
        /// <returns>Nullo se è tutto a posto, o se non si capisce quale sia quella giusta.</returns>
        public static OddCover? Judge(Album album, Func<Track, Print?> printOf)
        {
            if (!IsWorthLooking(album)) return null;
            var prints = album.Tracks.Where(HasOwn).Select(t => (Track: t, Print: printOf(t))).Where(p => p.Print != null).ToList();
            if (prints.Count <= Fewest) return null;
            var common = prints.Select(one => prints.Where(p => Distance(p.Print!, one.Print!) < Other).ToList()).OrderByDescending(g => g.Count).First();
            if (common.Count == prints.Count || common.Count < Fewest || common.Count * 3 < prints.Count * 2) return null;

            var right = new HashSet<Track>(common.Select(p => p.Track));
            var odd = prints.Where(p => !right.Contains(p.Track)).Select(p => p.Track).ToList();
            // Un disco intero con la sua copertina è fatto così: succede nei cofanetti.
            odd.RemoveAll(t => t.Disc > 0 && album.Tracks.Any(o => o.Disc != t.Disc) && !album.Tracks.Any(o => o.Disc == t.Disc && right.Contains(o)));
            return odd.Count == 0 ? null : new OddCover(album, odd, common.OrderByDescending(p => p.Print!.Size).Select(p => p.Track).ToList());
        }

        private static double Distance(Print a, Print b)
        {
            if (ReferenceEquals(a, b) || a.Points.Length != b.Points.Length) return a.Points.Length == b.Points.Length ? 0 : 255;
            long sum = 0;
            for (int i = 0; i < a.Points.Length; i++) sum += Math.Abs(a.Points[i] - b.Points[i]);
            return sum / (double)a.Points.Length;
        }
    }
}
