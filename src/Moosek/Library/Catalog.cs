using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Moosek.Library
{
    internal sealed class Album
    {
        public string Key = "";
        public string Title { get; set; } = "";
        public string Artist { get; set; } = "";
        public int Year { get; set; }
        public bool IsCompilation { get; set; }
        /// <summary>In ordine di disco e traccia.</summary>
        public List<Track> Tracks { get; } = new List<Track>();
        public string TitleKey = "", ArtistKey = "";
        public long Added;

        /// <summary>Il brano da cui prendere la copertina.</summary>
        public Track CoverTrack => Tracks.FirstOrDefault(t => t.Cover == CoverSource.Embedded) ?? Tracks.FirstOrDefault(t => t.Cover != CoverSource.None) ?? Tracks[0];
        public TimeSpan Duration => TimeSpan.FromMilliseconds(Tracks.Sum(t => (long)t.DurationMs));
        public string YearText => Year > 0 ? Year.ToString() : "";
    }

    internal sealed class Artist
    {
        public string Key = "";
        public string Name { get; set; } = "";
        public string SortKey = "";
        public List<Track> Tracks { get; } = new List<Track>();
        public List<Album> Albums { get; } = new List<Album>();
        public string CountText => Text.Count(Tracks.Count, "brano", "brani");
    }

    /// <summary>Album e artisti ricavati dai brani.</summary>
    internal sealed class Catalog
    {
        public const string VariousArtists = "Artisti vari";
        private static readonly Regex DiscFolder = new Regex(@"^(cd|disc|disco|disk|dvd)\s*[-_#]?\s*[0-9]{1,2}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Digits = new Regex("[0-9]{1,2}", RegexOptions.CultureInvariant);

        /// <summary>In ordine alfabetico.</summary>
        public List<Album> Albums { get; private set; } = new List<Album>();
        public List<Artist> Artists { get; private set; } = new List<Artist>();
        /// <summary>L'ordine in cui di norma si aprono i brani, già pronto quando serve.</summary>
        public List<Track> ByTitle { get; private set; } = new List<Track>();

        /// <summary>Si può chiamare da qualunque thread: i brani non vengono toccati.</summary>
        public static Catalog Build(IReadOnlyCollection<Track> tracks)
        {
            var catalog = new Catalog();
            catalog.GroupAlbums(tracks);
            catalog.GroupArtists(tracks.Where(t => t.Album.Length == 0));
            catalog.ByTitle = Sorted(tracks, "titolo", false);
            return catalog;
        }

        /// <summary>Collega ogni brano al suo album. Dal thread dell'interfaccia.</summary>
        public void Attach(IEnumerable<Track> tracks)
        {
            foreach (var track in tracks) track.AlbumGroup = null;
            foreach (var album in Albums)
                foreach (var track in album.Tracks) track.AlbumGroup = album;
        }

        /// <summary>"CD1" e "CD2" sono lo stesso album: conta la cartella che li contiene.</summary>
        internal static string AlbumFolder(string folder)
        {
            int slash = folder.LastIndexOf(Here.Slash);
            return slash > 0 && DiscFolder.IsMatch(folder.Substring(slash + 1)) ? folder.Substring(0, slash) : folder;
        }

        /// <returns>Il numero di una cartella "CD2", o zero.</returns>
        internal static int DiscOfFolder(string folder)
        {
            string album = AlbumFolder(folder);
            return folder.Length > album.Length && int.TryParse(Digits.Match(folder.Substring(album.Length)).Value, out int disc) ? disc : 0;
        }

        /// <summary>Una cartella con dentro uno o più album.</summary>
        private sealed class Shelf
        {
            public string Name = "";
            public int Count;
        }

        private void GroupAlbums(IReadOnlyCollection<Track> tracks)
        {
            var shelves = new Dictionary<string, Shelf>(StringComparer.Ordinal); // per nome della cartella dell'album, in minuscolo
            var known = new Dictionary<string, Shelf>(StringComparer.Ordinal);   // per cartella così com'è scritta
            var together = new Dictionary<(Shelf Shelf, string Album), List<Track>>();
            string folder = "";
            Shelf? shelf = null;
            foreach (var track in tracks)
            {
                string raw = track.Folder;
                if (shelf == null || raw != folder) // i brani arrivano quasi sempre cartella per cartella
                {
                    folder = raw;
                    if (!known.TryGetValue(raw, out shelf))
                    {
                        string name = AlbumFolder(raw).ToLowerInvariant();
                        if (!shelves.TryGetValue(name, out shelf)) shelves[name] = shelf = new Shelf { Name = name };
                        known[raw] = shelf;
                    }
                }
                shelf.Count++;
                if (track.Album.Length == 0) continue;
                var key = (shelf, track.AlbumKey);
                if (!together.TryGetValue(key, out var list)) together[key] = list = new List<Track>();
                list.Add(track);
            }

            var albums = new Dictionary<string, Album>(StringComparer.Ordinal);
            var origins = new Dictionary<Album, Shelf>();
            var spread = new HashSet<Album>(); // hanno brani in più cartelle
            Album Get(string title, string artist, string key, bool compilation, Shelf from)
            {
                string full = title + "\n" + key;
                if (!albums.TryGetValue(full, out var album))
                {
                    albums[full] = album = new Album { Key = full, Artist = artist, IsCompilation = compilation };
                    origins[album] = from;
                }
                else if (origins[album] != from) spread.Add(album);
                return album;
            }

            foreach (var group in together)
            {
                var list = group.Value;
                string? shared = null; // l'artista dell'album, se le etichette che lo dicono sono d'accordo
                bool disagree = false, mixed = false;
                foreach (var track in list)
                {
                    if (track.ArtistKey != list[0].ArtistKey) mixed = true;
                    if (track.AlbumArtist.Length == 0) continue;
                    if (shared == null) shared = track.AlbumArtist;
                    else if (track.AlbumArtist != shared && Text.Fold(track.AlbumArtist) != Text.Fold(shared)) disagree = true;
                }
                if (shared == null && mixed && list.Count * 2 >= group.Key.Shelf.Count)
                {
                    // Artisti diversi, ma la cartella è quasi tutta di questo album: è una compilation.
                    Get(group.Key.Album, VariousArtists, group.Key.Shelf.Name, true, group.Key.Shelf).Tracks.AddRange(list);
                    continue;
                }
                if (disagree) shared = null;
                Album? album = null;
                string last = "";
                foreach (var track in list)
                {
                    string artist = track.AlbumArtist.Length > 0 ? track.AlbumArtist : shared ?? Text.MainArtist(track.KnownArtist);
                    if (album == null || artist != last) album = Get(group.Key.Album, artist, Text.SortKey(artist), IsVarious(artist), group.Key.Shelf);
                    last = artist;
                    album.Tracks.Add(track);
                }
            }

            foreach (var album in spread)
                foreach (var other in Records(album).Skip(1))
                {
                    var record = new Album { Key = album.Key + "\n" + AlbumFolder(other[0].Folder).ToLowerInvariant(), Artist = album.Artist, IsCompilation = album.IsCompilation };
                    record.Tracks.AddRange(other);
                    albums[record.Key] = record;
                    album.Tracks.RemoveAll(new HashSet<Track>(other).Contains);
                }

            foreach (var album in albums.Values)
            {
                album.Title = MostCommon(album.Tracks.Select(t => t.Album));
                if (!album.IsCompilation || album.Artist != VariousArtists)
                    album.Artist = album.IsCompilation ? VariousArtists : album.Artist.Length > 0 ? album.Artist : "Artista sconosciuto";
                album.Year = YearOf(album.Tracks);
                album.TitleKey = Text.SortKey(album.Title);
                album.ArtistKey = Text.SortKey(album.Artist);
                album.Added = album.Tracks.Max(t => t.Added);
                album.Tracks.Sort(InAlbumOrder);
            }
            Albums = albums.Values.OrderBy(a => a.TitleKey, StringComparer.Ordinal).ThenBy(a => a.ArtistKey, StringComparer.Ordinal).ToList();
        }

        /// <summary>
        /// Più dischi di un artista possono avere lo stesso nome: i Killing Joke ne hanno due che si chiamano "Killing Joke". Sono diversi se
        /// stanno in cartelle diverse, con un altro anno e, agli stessi numeri, altri titoli.
        /// </summary>
        private static List<List<Track>> Records(Album album)
        {
            var records = new List<List<Track>>();
            foreach (var place in album.Tracks.GroupBy(t => AlbumFolder(t.Folder), StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Select(g => g.ToList()).ToList())
            {
                int year = YearOf(place);
                var home = records.Where(r => !AreDifferent(r, place)).OrderBy(r => YearOf(r) == year ? 0 : 1).FirstOrDefault();
                if (home == null) records.Add(place); else home.AddRange(place);
            }
            return records;
        }

        private static bool AreDifferent(List<Track> a, List<Track> b)
        {
            int x = YearOf(a), y = YearOf(b);
            if (x == 0 || y == 0 || x == y) return false;
            var titles = a.Where(t => t.Number > 0).ToLookup(NumberKey, t => t.TitleKey);
            int same = 0, other = 0;
            foreach (var track in b)
                if (track.Number > 0 && titles.Contains(NumberKey(track)))
                    if (titles[NumberKey(track)].Contains(track.TitleKey)) same++; else other++;
            return other > 2 && other > same * 2;
        }

        private static int NumberKey(Track track) => Math.Max(1, track.Disc > 0 ? track.Disc : DiscOfFolder(track.Folder)) * 10000 + track.Number;

        private static int YearOf(List<Track> tracks) => tracks.Where(t => t.Year > 0).GroupBy(t => t.Year).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).FirstOrDefault()?.Key ?? 0;

        /// <summary>Scorre gli album dal più vecchio e dà a ogni artista i suoi brani, già in ordine; quelli senza album stanno in fondo.</summary>
        private void GroupArtists(IEnumerable<Track> loose)
        {
            var artists = new Dictionary<string, Artist>(StringComparer.Ordinal);
            Artist? Give(Track track)
            {
                if (track.KnownArtist.Length == 0) return null;
                if (!artists.TryGetValue(track.ArtistKey, out var artist))
                    artists[track.ArtistKey] = artist = new Artist { Key = track.ArtistKey, SortKey = track.ArtistKey };
                artist.Tracks.Add(track);
                return artist;
            }

            foreach (var album in Albums.OrderBy(a => a.Year == 0 ? int.MaxValue : a.Year))
                foreach (var track in album.Tracks)
                {
                    var artist = Give(track);
                    if (artist != null && (artist.Albums.Count == 0 || artist.Albums[artist.Albums.Count - 1] != album)) artist.Albums.Add(album);
                }
            var rest = loose.ToList();
            rest.Sort(InAlbumOrder);
            foreach (var track in rest) Give(track);

            foreach (var artist in artists.Values) artist.Name = MostCommon(artist.Tracks.Select(t => Text.MainArtist(t.KnownArtist)));
            Artists = artists.Values.OrderBy(a => a.SortKey, StringComparer.Ordinal).ToList();
        }

        /// <param name="tracks">I brani; non vengono toccati.</param>
        /// <param name="sort">titolo, artista, album, durata o aggiunti.</param>
        /// <param name="descending">Al contrario.</param>
        public static List<Track> Sorted(IReadOnlyCollection<Track> tracks, string sort, bool descending)
        {
            var list = tracks.ToList();
            Comparison<Track> compare;
            int ByTitle(Track a, Track b) { int c = string.CompareOrdinal(a.TitleKey, b.TitleKey); return c != 0 ? c : string.CompareOrdinal(a.ArtistKey, b.ArtistKey); }
            int last = descending ? -1 : 1;
            int Missing(string a, string b) => a.Length == 0 ? b.Length == 0 ? 0 : last : b.Length == 0 ? -last : string.CompareOrdinal(a, b); // chi non ha il dato va in fondo, in un verso e nell'altro
            int ByAlbum(Track a, Track b)
            {
                int c = Missing(a.AlbumKey, b.AlbumKey);
                if (c == 0 && a.AlbumGroup != b.AlbumGroup) c = string.CompareOrdinal(a.AlbumGroup?.Key ?? "", b.AlbumGroup?.Key ?? "");
                return c != 0 ? c : InAlbumOrder(a, b);
            }
            switch (sort)
            {
                case "artista": compare = (a, b) => { int c = Missing(a.ArtistKey, b.ArtistKey); return c != 0 ? c : ByAlbum(a, b); }; break;
                case "album": compare = ByAlbum; break;
                case "durata": compare = (a, b) => { int c = a.DurationMs.CompareTo(b.DurationMs); return c != 0 ? c : ByTitle(a, b); }; break;
                case "aggiunti": compare = (a, b) => { int c = b.Added.CompareTo(a.Added); return c != 0 ? c : ByAlbum(a, b); }; break;
                default: compare = ByTitle; break;
            }
            list.Sort(compare);
            if (descending) list.Reverse();
            return list;
        }

        internal static int InAlbumOrder(Track x, Track y)
        {
            int c = Math.Max(1, x.Disc).CompareTo(Math.Max(1, y.Disc));
            if (c == 0) c = (x.Number == 0 ? int.MaxValue : x.Number).CompareTo(y.Number == 0 ? int.MaxValue : y.Number);
            return c != 0 ? c : string.Compare(x.Path, y.Path, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsVarious(string artist)
        {
            string key = Text.Fold(artist);
            return key == "various artists" || key == "various" || key == "artisti vari" || key == "vari" || key == "aa.vv." || key == "aavv" || key == "va" || key == "v.a.";
        }

        private static string MostCommon(IEnumerable<string> names)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            string best = "";
            int most = 0;
            foreach (string name in names)
            {
                counts.TryGetValue(name, out int n);
                counts[name] = ++n;
                if (n > most) { most = n; best = name; }
            }
            return best;
        }
    }
}
