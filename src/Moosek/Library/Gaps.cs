using System;
using System.Collections.Generic;
using System.Linq;

namespace Moosek.Library
{
    [Flags]
    internal enum Gap { None = 0, Title = 1, Artist = 2, Album = 4, Cover = 8, Genre = 16, Year = 32 }

    /// <summary>Una cosa da sistemare: un brano a cui mancano dei dati, oppure un album intero senza copertina.</summary>
    internal sealed class GapItem
    {
        public Gap Missing { get; }
        public Album? Album { get; }
        public IReadOnlyList<Track> Tracks { get; }
        public Track Track => Tracks[0];

        public GapItem(Gap missing, Album? album, IReadOnlyList<Track> tracks) { Missing = missing; Album = album; Tracks = tracks; }
    }

    /// <summary>Che cosa manca nella libreria.</summary>
    internal static class Gaps
    {
        /// <summary>Le copertine si cercano per album, il resto brano per brano. Prima gli album con più brani.</summary>
        public static List<GapItem> Find(IReadOnlyList<Track> tracks, Catalog catalog)
        {
            var items = new List<GapItem>();
            foreach (var album in catalog.Albums)
            {
                var known = album.Tracks.Where(IsKnown).ToList();
                if (known.Count > 0 && album.Tracks.All(t => t.Cover == CoverSource.None)) items.Add(new GapItem(Gap.Cover, album, album.Tracks));
            }
            items.Sort((a, b) => b.Tracks.Count.CompareTo(a.Tracks.Count));

            var alone = new List<GapItem>();
            foreach (var track in tracks)
            {
                if (!IsKnown(track)) continue;
                var missing = Of(track);
                if ((missing & ~Gap.Cover) != 0 || missing == Gap.Cover && track.AlbumGroup == null) alone.Add(new GapItem(missing, null, new[] { track }));
            }
            // Prima chi non si sa che cosa sia; genere e anno possono aspettare. I vicini di cartella restano vicini.
            alone.Sort((a, b) => IsMinor(a) != IsMinor(b) ? IsMinor(a).CompareTo(IsMinor(b)) : string.Compare(a.Track.Path, b.Track.Path, StringComparison.OrdinalIgnoreCase));
            items.AddRange(alone);
            return items;
        }

        private static bool IsMinor(GapItem item) => (item.Missing & ~(Gap.Genre | Gap.Year)) == 0;

        public static Gap Of(Track track) =>
            (Placeholder.IsTitle(track.Title) ? Gap.Title : 0) | (Placeholder.IsArtist(track.Artist) && Placeholder.IsArtist(track.AlbumArtist) ? Gap.Artist : 0) |
            (Placeholder.IsAlbum(track.Album) ? Gap.Album : 0) | (track.AlbumGroup == null && track.Cover == CoverSource.None ? Gap.Cover : 0) |
            (track.Genre.Length == 0 ? Gap.Genre : 0) | (track.Year == 0 ? Gap.Year : 0);

        /// <summary>Dei file che stanno solo nel cloud, o che non si aprono, non si sa che cosa manchi.</summary>
        private static bool IsKnown(Track track) => track.TagsRead && !track.Unreadable;
    }
}
