using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Moosek.Library
{
    /// <summary>
    /// Di che disco è una cartella, quando si capisce: lo dice il suo nome, o quasi tutti i suoi brani. Serve a riconoscere chi ha
    /// l'etichetta di un altro disco: una raccolta o un concerto trovati in rete al posto di quello giusto.
    /// </summary>
    internal sealed class FolderAlbum
    {
        private const int Fewest = 4;
        private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        private static readonly Regex Leading = new Regex(@"^[0-9]{1,2}(?=[\s_]+\S)", Options), Year = new Regex(@"^(19|20)[0-9]{2}$", Options);
        private static readonly HashSet<string> Filler = new HashSet<string>(StringComparer.Ordinal)
        {
            "the", "a", "an", "of", "and", "in", "on", "to", "for", "il", "lo", "la", "i", "gli", "le", "l", "un", "una", "uno", "di", "da", "del", "della", "dei", "e", "ed", "con", "per",
            "cd", "disc", "disco", "vol", "volume", "album", "ep", "lp", "ost", "soundtrack", "mp3", "flac"
        };

        private readonly Dictionary<Track, int> _files;

        private FolderAlbum(List<Track> members, List<Track> strays, bool said, Dictionary<Track, int> files) { Members = members; Strays = strays; IsSaid = said; _files = files; }

        /// <summary>I brani che hanno già l'album giusto, comunque sia scritto.</summary>
        public IReadOnlyList<Track> Members { get; }
        /// <summary>Quelli che ne hanno un altro, o nessuno.</summary>
        public IReadOnlyList<Track> Strays { get; }
        /// <summary>Lo dice la cartella, e non la maggioranza dei brani.</summary>
        public bool IsSaid { get; }
        /// <returns>Il numero scritto nel nome del file, o zero.</returns>
        public int NumberOf(Track track) => _files.TryGetValue(track, out int number) ? number : 0;

        /// <param name="folder">La cartella.</param>
        /// <param name="tracks">Tutti i suoi brani.</param>
        /// <param name="key">Dal nome di un album, che disco è: lo stesso anche se è scritto in un altro modo.</param>
        /// <returns>Null se la cartella non è di un disco solo, se non si capisce quale o se è già tutto a posto.</returns>
        public static FolderAlbum? Of(string folder, IReadOnlyList<Track> tracks, Func<string, string> key)
        {
            if (tracks.Count < Fewest) return null;
            var records = tracks.Where(t => !Placeholder.IsAlbum(t.Album)).GroupBy(t => key(t.Album)).OrderByDescending(g => g.Count()).ToList();
            if (records.Count == 0 || records[0].Count() == tracks.Count) return null; // quasi sempre

            var files = new Dictionary<Track, int>();
            bool numbered = true;
            foreach (var place in tracks.GroupBy(t => t.Folder, StringComparer.OrdinalIgnoreCase))
            {
                if (NumbersIn(place.ToList()) is Dictionary<Track, int> all) { foreach (var pair in all) files[pair.Key] = pair.Value; continue; }
                numbered = false;
                var some = place.Where(t => t.Guess.Number > 0).ToList();
                if (some.Select(t => t.Guess.Number).Distinct().Count() < some.Count) return null; // due numerazioni: più dischi insieme
                foreach (var track in some) files[track] = track.Guess.Number;
            }

            var artist = new HashSet<string>(Words(MostCommon(records[0], t => Text.MainArtist(t.KnownArtist))));
            var name = Words(folder.Substring(folder.LastIndexOf(Here.Slash) + 1));
            var said = records.Where(r => r.Count() > 1).Select(r => (Record: r, Share: Shared(name, r.First().Album, artist))).Where(r => r.Share >= 0.5).OrderByDescending(r => r.Share).Select(r => r.Record).FirstOrDefault()
                ?? (IsNamesake(name, records[0].First().Album, artist) ? records[0] : null);
            if (said == null && !(numbered && records[0].Count() * 4 >= tracks.Count * 3)) return null;

            var right = said ?? records[0];
            var members = right.ToList();
            var artists = members.GroupBy(ArtistOf).OrderByDescending(g => g.Count()).ToList();
            string? one = artists[0].Count() * 3 >= members.Count * 2 ? artists[0].Key : null; // altrimenti è una raccolta
            // Chi non ha album può essere una canzone messa lì per caso. È di questo disco se i file sono numerati, e un posto ce l'ha;
            // se la suona uno di quelli del disco; o se non si sa chi la suona, ma la cartella porta il nome dell'album.
            var strays = tracks.Where(t => Placeholder.IsAlbum(t.Album) && (numbered || (Placeholder.IsArtist(t.KnownArtist) ? said != null : artists.Exists(a => a.Key == ArtistOf(t))))).ToList();
            foreach (var other in records.Where(r => r != right))
            {
                bool related = other.Key.Length > 4 && right.Key.Length > 4 && (other.Key.Contains(right.Key) || right.Key.Contains(other.Key));
                var some = other.Where(t => related || one != null && ArtistOf(t) == one).ToList();
                if (!HasOwnOrder(some, members, files)) strays.AddRange(some);
            }
            return strays.Count == 0 ? null : new FolderAlbum(members, strays, said != null && members.Count * 2 <= tracks.Count, files);
        }

        /// <summary>I numeri nei nomi dei file di una cartella. "12 Rammlied" è la traccia 12 solo se un numero ce l'hanno tutti.</summary>
        /// <returns>Null se a qualcuno manca, o se due hanno lo stesso.</returns>
        public static Dictionary<Track, int>? NumbersIn(IReadOnlyList<Track> tracks)
        {
            var numbers = new Dictionary<Track, int>();
            var used = new HashSet<int>();
            foreach (var track in tracks)
            {
                int number = track.Guess.Number;
                if (number == 0 && tracks.Count > 1 && Leading.Match(track.FileName) is Match match && match.Success && !track.Title.StartsWith(match.Value + " ", StringComparison.Ordinal)) number = int.Parse(match.Value);
                if (number == 0 || !used.Add(number)) return null;
                numbers[track] = number;
            }
            return numbers;
        }

        /// <summary>Tre brani o più che ricominciano da uno per conto loro: è un secondo disco nella stessa cartella.</summary>
        private static bool HasOwnOrder(List<Track> some, List<Track> members, Dictionary<Track, int> files)
        {
            if (some.Count < 3) return false;
            var order = some.OrderBy(t => files.TryGetValue(t, out int n) ? n : t.Number).Select(t => t.Number).ToList();
            if (!order.SequenceEqual(Enumerable.Range(1, some.Count))) return false;
            return some.Exists(t => files.TryGetValue(t, out int n) && n != t.Number) || members.Exists(m => m.Number > 0 && m.Number <= some.Count);
        }

        private static string ArtistOf(Track track) => Untidy.ArtistKey(Text.MainArtist(track.KnownArtist));

        /// <summary>Se un nome è quello dell'album: "Muse - Absolution (2003) [Deluxe]". Serve a sapere di chi è ciò che non è musica.</summary>
        /// <param name="name">Il nome di una cartella o di un file.</param>
        /// <param name="track">Un brano dell'album.</param>
        public static bool IsNamedAfter(string name, Track track)
        {
            if (Placeholder.IsAlbum(track.Album)) return false;
            HashSet<string> here = Words(name), album = Words(track.Album), artist = Words(track.KnownArtist);
            artist.UnionWith(Words(track.AlbumArtist));
            if (album.Count == 0) return Text.Fold(name).Contains(Text.Fold(track.Album)); // "÷"
            var own = album.Where(w => !artist.Contains(w) && !Filler.Contains(w) && !Edition.Contains(w) && !Year.IsMatch(w)).ToList();
            if (own.Count == 0 ? !album.All(here.Contains) : own.Count(here.Contains) * 2 <= own.Count) return false;
            // "The Fragile (Right)" sì, "Le mie canzoni dell'estate" non è l'album "Estate": quasi tutto il resto non si spiega.
            here.RemoveWhere(w => Filler.Contains(w) || Edition.Contains(w) || w.All(char.IsDigit));
            return here.Count(w => album.Contains(w) || artist.Contains(w)) * 2 >= here.Count;
        }

        private static readonly HashSet<string> Edition = new HashSet<string>(StringComparer.Ordinal)
        {
            "deluxe", "edition", "edizione", "expanded", "limited", "special", "anniversary", "remaster", "remastered", "bonus", "track", "tracks", "japan", "japanese", "reissue", "vinyl", "web", "kbps", "kbs", "cbr", "vbr", "v0",
            "m4a", "aac", "ogg", "alac", "ape", "hi", "res", "24bit", "16bit", "44khz", "320kbps", "copia", "copy"
        };

        /// <returns>Quanta parte del nome dell'album è scritta nella cartella, da zero a uno. L'anno e il nome dell'artista non contano.</returns>
        private static double Shared(HashSet<string> folder, string album, HashSet<string> artist)
        {
            var words = Words(album).Where(w => !artist.Contains(w) && !Filler.Contains(w) && !Year.IsMatch(w)).ToList();
            return words.Count == 0 ? 0 : (double)words.Count(folder.Contains) / words.Count;
        }

        /// <summary>"(1969) Lucio Battisti": un album che si chiama come chi lo suona. Senza l'anno può essere la cartella di tutti i suoi dischi.</summary>
        private static bool IsNamesake(HashSet<string> folder, string album, HashSet<string> artist) =>
            Words(album).All(w => artist.Contains(w) || Filler.Contains(w)) && folder.Any(w => Year.IsMatch(w)) && folder.All(w => artist.Contains(w) || Filler.Contains(w) || Year.IsMatch(w));

        private static HashSet<string> Words(string text) =>
            new HashSet<string>(new string(Text.Fold(text).Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray()).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);

        internal static T MostCommon<T>(IEnumerable<Track> tracks, Func<Track, T> value) => tracks.GroupBy(value).OrderByDescending(g => g.Count()).First().Key;
    }
}
