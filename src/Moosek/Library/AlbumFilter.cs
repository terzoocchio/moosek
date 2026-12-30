using System;
using System.Collections.Generic;
using System.Linq;

namespace Moosek.Library
{
    /// <summary>Un modo di restringere gli album: un genere o un decennio.</summary>
    internal sealed class AlbumFilter
    {
        private const int MostGenres = 24;
        private readonly HashSet<string> _albums;

        private AlbumFilter(string name, bool isDecade, IEnumerable<Album> albums)
        {
            Name = name;
            IsDecade = isDecade;
            _albums = new HashSet<string>(albums.Select(a => a.Key), StringComparer.Ordinal);
        }

        public string Name { get; }
        public bool IsDecade { get; }
        public int Count => _albums.Count;
        public bool Accepts(Album album) => _albums.Contains(album.Key);

        /// <summary>I decenni, dal più recente, poi i generi, dal più presente. Un genere scritto in più modi conta una volta.</summary>
        public static List<AlbumFilter> For(IReadOnlyCollection<Album> albums)
        {
            var filters = albums.Where(a => a.Year >= 1900).GroupBy(a => a.Year / 10 * 10).OrderByDescending(g => g.Key).Select(g => new AlbumFilter(DecadeName(g.Key), true, g)).ToList();
            var genres = albums.SelectMany(a => GenresOf(a).Select(g => (g.Key, g.Name, Album: a))).GroupBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new AlbumFilter(g.GroupBy(x => x.Name).OrderByDescending(n => n.Count()).First().Key, false, g.Select(x => x.Album)));
            filters.AddRange(genres.OrderByDescending(g => g.Count).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).Take(MostGenres).OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase));
            return filters;
        }

        public static string DecadeName(int decade) => decade >= 2000 ? "Anni " + decade : "Anni " + decade % 100;

        /// <summary>I generi di almeno metà dei brani: un ospite reggae non fa di un disco rock un disco reggae.</summary>
        private static IEnumerable<(string Key, string Name)> GenresOf(Album album)
        {
            var tagged = album.Tracks.Where(t => t.Genre.Length > 0 && !Genres.IsMeaningless(t.Genre)).ToList();
            return tagged.SelectMany(t => Genres.Split(t.Genre).Select(name => (Key: Genres.Key(name), Name: name)).GroupBy(g => g.Key).Select(g => g.First()))
                .Where(g => g.Key.Length > 0).GroupBy(g => g.Key, StringComparer.Ordinal).Where(g => g.Count() * 2 >= tagged.Count).Select(g => g.First());
        }
    }
}
