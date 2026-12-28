using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Moosek.Audio;

namespace Moosek.Library
{
    /// <summary>Canzoni che stanno sia in una cartella sia in un'altra. Si decide per tutte insieme quale cartella tenere.</summary>
    internal sealed class DuplicateSet
    {
        private readonly int _turnedRest;

        public DuplicateSet(string keep, string drop, List<(Track Drop, Track Keep)> pairs, int rest, int turnedRest) { Keep = keep; Drop = drop; Pairs = pairs; Rest = rest; _turnedRest = turnedRest; }
        /// <summary>La cartella che resta com'è. Può essere la stessa dell'altra.</summary>
        public string Keep { get; }
        /// <summary>La cartella da cui togliere i brani di troppo.</summary>
        public string Drop { get; }
        public IReadOnlyList<(Track Drop, Track Keep)> Pairs { get; }
        /// <summary>Quanti brani dell'album ci sono soltanto in <see cref="Drop"/>, e lì rimangono.</summary>
        public int Rest { get; }
        public bool SameFolder => string.Equals(Keep, Drop, StringComparison.OrdinalIgnoreCase);
        public long Size => Pairs.Sum(p => p.Drop.Size);
        /// <summary>La scelta opposta.</summary>
        public DuplicateSet Turned() => new DuplicateSet(Drop, Keep, Pairs.Select(p => (p.Keep, p.Drop)).ToList(), _turnedRest, Rest);
    }

    /// <summary>
    /// Trova gli album che stanno in due posti: la stessa canzone, dello stesso disco, in due file. Una canzone che sta in un
    /// disco e in una raccolta non è un doppione. Qui si guardano solo i dati; se l'audio è davvero identico lo dice
    /// <see cref="Tags.AudioShape"/>.
    /// </summary>
    internal static class Duplicates
    {
        private const int Tolerance = 2000; // millisecondi
        private static readonly Regex LastBracket = new Regex(@"\s*[\(\[][^\(\)\[\]]*[\)\]]$", RegexOptions.CultureInvariant);
        private static readonly Regex Copied = new Regex(@"(\((\d|copia|copy)\)|\bcopia\b|\bcopy\b|\bbackup\b|nuova cartella|new folder|download|\btemp\b|doppion)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private sealed class Place
        {
            public string Folder = "";
            public int Id, Count; // tutti i brani, di qualunque album
        }

        /// <summary>I brani di un album in una cartella. Le parti che risultano dello stesso disco si uniscono.</summary>
        private sealed class Part
        {
            private Part? _next;
            public Place Place = new Place();
            public int Count, Lossless, Completeness;
            public double Quality;
            public Part Head => _next == null ? this : _next = _next.Head;
            public void Join(Part other) { if (Head != other.Head) Head._next = other.Head; }
        }

        private sealed class Song
        {
            public Track Track = null!;
            public Part Part = null!;
            public string Album = "";
            public Copy Copy = null!;
            public List<Song>? Twins;
        }

        /// <summary>Un disco in una cartella: come sono messi, nell'insieme, i suoi brani.</summary>
        private sealed class Copy
        {
            public string Folder = "";
            public int Count, Lossless, Completeness, Dropped;
            public double Quality;
            public bool IsWhole;
        }

        /// <summary>Si può chiamare da qualunque thread: i brani non vengono toccati.</summary>
        public static List<DuplicateSet> Find(IReadOnlyCollection<Track> tracks)
        {
            var places = new Dictionary<string, Place>(StringComparer.OrdinalIgnoreCase);
            var parts = new Dictionary<(Place, string), Part>();
            var songs = new Dictionary<(string, string), List<Song>>();
            foreach (var track in tracks)
            {
                string folder = Catalog.AlbumFolder(track.Folder);
                if (!places.TryGetValue(folder, out var place)) places[folder] = place = new Place { Folder = folder, Id = places.Count };
                place.Count++;
                if (!track.TagsRead || track.Unreadable || track.DurationMs == 0 || Placeholder.IsTitle(track.Title) || Placeholder.IsArtist(track.KnownArtist)) continue;
                string album = Placeholder.IsAlbum(track.Album) ? "" : Letters(LastBracket.Replace(Reissue.Strip(track.Album), ""));
                if (!parts.TryGetValue((place, album), out var part)) parts[(place, album)] = part = new Part { Place = place };
                part.Count++;
                part.Quality += Kbps(track);
                part.Completeness += Completeness(track);
                if (IsLossless(track)) part.Lossless++;
                var song = (track.ArtistKey, Letters(Reissue.Strip(track.Title)));
                if (!songs.TryGetValue(song, out var list)) songs[song] = list = new List<Song>();
                list.Add(new Song { Track = track, Part = part, Album = album });
            }

            // Che cosa hanno in comune due cartelle.
            var common = new Dictionary<(Place, Place), List<(Song A, Song B)>>();
            foreach (var list in songs.Values)
                for (int i = 0; i < list.Count; i++)
                    for (int j = i + 1; j < list.Count; j++)
                    {
                        Song a = list[i], b = list[j];
                        if (!IsSame(a, b)) continue;
                        if (a.Part.Place.Id > b.Part.Place.Id) (a, b) = (b, a);
                        var key = (a.Part.Place, b.Part.Place);
                        if (!common.TryGetValue(key, out var pairs)) common[key] = pairs = new List<(Song, Song)>();
                        pairs.Add((a, b));
                    }

            // Sono due copie se una delle due è, per più di metà, contenuta nell'altra. Poche canzoni in comune sono una raccolta.
            foreach (var pair in common)
            {
                var (one, two) = pair.Key;
                if (one != two && pair.Value.Select(p => p.A).Distinct().Count() * 2 <= one.Count && pair.Value.Select(p => p.B).Distinct().Count() * 2 <= two.Count) continue;
                foreach (var (a, b) in pair.Value)
                {
                    a.Part.Join(pair.Value[0].A.Part);
                    b.Part.Join(pair.Value[0].A.Part);
                    (a.Twins ??= new List<Song>()).Add(b);
                    (b.Twins ??= new List<Song>()).Add(a);
                }
            }

            var copies = new Dictionary<(Part, Place), Copy>();
            foreach (var part in parts.Values)
            {
                if (!copies.TryGetValue((part.Head, part.Place), out var copy)) copies[(part.Head, part.Place)] = copy = new Copy { Folder = part.Place.Folder };
                copy.Count += part.Count; copy.Lossless += part.Lossless; copy.Quality += part.Quality; copy.Completeness += part.Completeness;
            }
            foreach (var disc in copies.GroupBy(c => c.Key.Item1))
            {
                int most = disc.Max(c => c.Value.Count);
                foreach (var copy in disc) copy.Value.IsWhole = copy.Value.Count * 10 >= most * 9;
            }

            var found = new Dictionary<(Copy From, Copy To), List<(Track Drop, Track Keep)>>();
            foreach (var list in songs.Values)
            {
                var left = list.Where(s => s.Twins != null).ToList();
                foreach (var song in left) song.Copy = copies[(song.Part.Head, song.Part.Place)];
                left.Sort(Compare);
                while (left.Count > 1)
                {
                    var best = left[0];
                    left.RemoveAt(0);
                    foreach (var twin in best.Twins!)
                    {
                        if (!left.Remove(twin)) continue; // ha già trovato una copia migliore
                        if (!found.TryGetValue((twin.Copy, best.Copy), out var pairs)) found[(twin.Copy, best.Copy)] = pairs = new List<(Track, Track)>();
                        pairs.Add((twin.Track, best.Track));
                        twin.Copy.Dropped++;
                    }
                }
            }
            return found.Select(f =>
                {
                    var (from, to) = f.Key;
                    f.Value.Sort((a, b) => Catalog.InAlbumOrder(a.Drop, b.Drop));
                    return new DuplicateSet(to.Folder, from.Folder, f.Value, from == to ? 0 : from.Count - from.Dropped, from == to ? 0 : to.Count - f.Value.Count);
                })
                .OrderBy(s => s.Pairs[0].Keep.ArtistKey, StringComparer.Ordinal).ThenBy(s => s.Pairs[0].Keep.AlbumKey, StringComparer.Ordinal).ThenBy(s => s.Drop, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static bool IsSame(Song a, Song b)
        {
            if (Math.Abs(a.Track.DurationMs - b.Track.DurationMs) > Tolerance) return false;
            if (a.Album != b.Album && a.Album.Length > 0 && b.Album.Length > 0) return false;
            if (a.Part.Place != b.Part.Place) return true;
            // Nello stesso posto due tracce con numeri diversi sono due tracce: due intermezzi con lo stesso titolo, per esempio.
            return DiscOf(a.Track) == DiscOf(b.Track) && (a.Track.Number == 0 || b.Track.Number == 0 || a.Track.Number == b.Track.Number);
        }

        private static int DiscOf(Track track) => Math.Max(1, track.Disc > 0 ? track.Disc : Catalog.DiscOfFolder(track.Folder));

        /// <summary>
        /// Prima chi va tenuto. Si guarda la cartella intera, così la scelta è la stessa per tutto il disco: il più completo, poi senza
        /// perdita, poi quello con più qualità.
        /// </summary>
        private static int Compare(Song a, Song b)
        {
            Copy x = a.Copy, y = b.Copy;
            int c;
            if (x != y)
            {
                if ((c = y.IsWhole.CompareTo(x.IsWhole)) != 0) return c;
                if ((c = (y.Lossless * 2 > y.Count).CompareTo(x.Lossless * 2 > x.Count)) != 0) return c;
                if ((c = Grade(y.Quality / y.Count).CompareTo(Grade(x.Quality / x.Count))) != 0) return c;
                if ((c = y.Count.CompareTo(x.Count)) != 0) return c;
                if ((c = Copied.IsMatch(x.Folder).CompareTo(Copied.IsMatch(y.Folder))) != 0) return c;
                if ((c = (y.Completeness * 4 / y.Count).CompareTo(x.Completeness * 4 / x.Count)) != 0) return c;
                return x.Folder == y.Folder ? Shorter(a.Track.Path, b.Track.Path) : Shorter(x.Folder, y.Folder);
            }
            if ((c = IsLossless(b.Track).CompareTo(IsLossless(a.Track))) != 0) return c;
            if ((c = Grade(Kbps(b.Track)).CompareTo(Grade(Kbps(a.Track)))) != 0) return c;
            if ((c = Copied.IsMatch(a.Track.FileName).CompareTo(Copied.IsMatch(b.Track.FileName))) != 0) return c;
            if ((c = Completeness(b.Track).CompareTo(Completeness(a.Track))) != 0) return c;
            return Shorter(a.Track.Path, b.Track.Path);
        }

        /// <summary>La qualità a gradini del 10%: sotto quella differenza non si sente.</summary>
        private static int Grade(double kbps) => (int)Math.Round(Math.Log(Math.Max(1, kbps) / 128) / Math.Log(1.1));

        private static int Shorter(string a, string b) => a.Length != b.Length ? a.Length.CompareTo(b.Length) : string.CompareOrdinal(a, b);

        private static int Completeness(Track t) =>
            (t.Artist.Length > 0 ? 1 : 0) + (t.Album.Length > 0 ? 1 : 0) + (t.Year > 0 ? 1 : 0) + (t.Number > 0 ? 1 : 0) + (t.Genre.Length > 0 ? 1 : 0) + (t.Cover != CoverSource.None ? 1 : 0);

        public static double Kbps(Track track) => track.DurationMs == 0 ? 0 : track.Size * 8.0 / track.DurationMs;
        public static bool IsLossless(Track track) => AudioFormats.IsLossless(track.Path, Kbps(track));

        private static string Letters(string text)
        {
            string fold = Text.Fold(text), letters = new string(fold.Where(char.IsLetterOrDigit).ToArray());
            return letters.Length > 0 ? letters : fold; // "(.)" e "!!!" sono titoli anche loro
        }
    }
}
