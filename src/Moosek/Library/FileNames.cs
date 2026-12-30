using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Moosek.Library
{
    /// <summary>I file di una cartella che avrebbero un nome diverso, e dove andrebbero.</summary>
    internal sealed class NamingGroup
    {
        public NamingGroup(string from, string to, List<(Track Track, string To)> moves, int parts) { From = from; To = to; Moves = moves; Parts = parts; }
        /// <summary>La cartella dell'album adesso, e come si chiamerebbe. Uguali se cambiano solo i nomi dei file.</summary>
        public string From { get; }
        public string To { get; }
        public IReadOnlyList<(Track Track, string To)> Moves { get; }
        /// <summary>In quanti album si divide la cartella di partenza. Più di uno: forse qualche etichetta non è giusta.</summary>
        public int Parts { get; }
    }

    /// <summary>I nomi nuovi, e quanti brani restano com'erano perché non si può decidere.</summary>
    internal sealed class NamingPlan
    {
        public List<NamingGroup> Groups = new List<NamingGroup>();
        /// <summary>Senza titolo, artista o album.</summary>
        public int WithoutData;
        /// <summary>Seconde copie di un album: prima si sceglie quale tenere.</summary>
        public int Copies;
    }

    /// <summary>
    /// I nomi che file e cartelle avrebbero se venissero dalle etichette: "Artista\Album (Anno)\01 - Titolo". È un'anteprima:
    /// qui non si sposta niente. Un nome che dice già le stesse cose, con altra punteggiatura, va bene com'è.
    /// </summary>
    internal static class FileNames
    {
        private const int Longest = 240;
        private const string Forbidden = "\":/\\|*<>?";
        private static readonly Regex Reserved = new Regex(@"^(con|prn|aux|nul|com[0-9]|lpt[0-9])(\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <param name="catalog">Gli album; i brani non vengono toccati.</param>
        /// <param name="tracks">Tutti i brani.</param>
        /// <param name="roots">Le cartelle della libreria: tutto resta lì dentro.</param>
        /// <param name="folders">Anche le cartelle, o solo i file dove sono.</param>
        /// <param name="copies">I brani di troppo, che aspettano di finire nel Cestino.</param>
        public static NamingPlan Plan(Catalog catalog, IReadOnlyCollection<Track> tracks, IReadOnlyList<string> roots, bool folders, ISet<Track>? copies = null)
        {
            var plan = new NamingPlan();
            var wanted = new List<(string From, string To, Track Track, string Path)>();
            var together = tracks.GroupBy(t => t.Folder, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
            var inFiles = new Dictionary<string, Dictionary<Track, int>?>(StringComparer.OrdinalIgnoreCase);
            var shelves = new Dictionary<string, ILookup<string, string>>(StringComparer.OrdinalIgnoreCase);
            var chosen = new Dictionary<(string Root, string Artist), string>();
            ILookup<string, string>? spellings = null;

            int NumberInName(Track track)
            {
                if (!inFiles.TryGetValue(track.Folder, out var files)) inFiles[track.Folder] = files = FolderAlbum.NumbersIn(together[track.Folder]);
                return files != null ? files[track] : track.Guess.Number;
            }
            // Se nell'etichetta il numero non c'è, vale quello del nome che il file ha adesso: non deve perdersi.
            int NumberOf(Track track) => track.Number > 0 ? track.Number : NumberInName(track);
            // Canzoni di dischi e artisti diversi: "03 - Time" non direbbe più di chi è, e il tre è di un disco che qui non c'è.
            bool IsMixed(string folder, Album album)
            {
                var all = together[folder];
                return album.Tracks.Count(t => string.Equals(t.Folder, folder, StringComparison.OrdinalIgnoreCase)) * 2 <= all.Count && all.Select(t => Text.Fold(Text.MainArtist(t.KnownArtist))).Distinct().Skip(1).Any();
            }
            // Il nome di una canzone sciolta: chi la suona, se non lo dice già la cartella, e il titolo. Quando il titolo basta, il nome di adesso va bene anche senza.
            string LooseName(Track track, int number, bool titleIsEnough)
            {
                string first = number > 0 ? number.ToString("00") + " - " : "";
                int room = Longest - track.Folder.Length - 1 - Path.GetExtension(track.Path).Length;
                bool said = IsSameFolder(Path.GetFileName(track.Folder), Component(Text.MainArtist(track.Artist), 80));
                if (said || titleIsEnough && NameOf(track, first, track.Artist, room) == track.FileName) return NameOf(track, first, track.Artist, room);
                return NameOf(track, first + Component(track.Artist, 80) + " - ", "", room);
            }
            bool IsReady(Track track) => track.TagsRead && !track.Unreadable && (copies == null || !copies.Contains(track));

            // La cartella di un artista: se ne ha già una, è quella, comunque sia scritta. Si sceglie una volta sola per tutti i suoi album,
            // anche se le etichette non sono d'accordo tra loro: altrimenti ogni album la vorrebbe a modo suo.
            string ShelfOf(string root, string name)
            {
                string key = Letters(Text.Fold(name));
                if (key.Length == 0) return root + Here.SlashText + name;
                if (chosen.TryGetValue((root, key), out string shelf)) return shelf;
                if (!shelves.TryGetValue(root, out var known))
                    shelves[root] = known = together.Where(f => f.Key.Length > root.Length + 1 && FileWalker.IsInside(f.Key, root))
                        .GroupBy(f => f.Key.Substring(root.Length + 1).Split(Here.Slash)[0], StringComparer.OrdinalIgnoreCase)
                        .Select(g => (Name: g.Key, Count: g.Sum(f => f.Value.Count))).OrderByDescending(s => s.Count).ToLookup(s => Letters(Text.Fold(s.Name)), s => s.Name);
                spellings ??= catalog.Albums.GroupBy(a => ShelfName(a)).Select(g => (Name: g.Key, Count: g.Sum(a => a.Tracks.Count))).OrderByDescending(s => s.Count).ToLookup(s => Letters(Text.Fold(s.Name)), s => s.Name);
                var written = spellings[key].ToList();
                return chosen[(root, key)] = root + Here.SlashText + (known[key].FirstOrDefault(s => written.Any(w => IsSameFolder(s, w))) ?? written.FirstOrDefault() ?? name);
            }

            foreach (var album in catalog.Albums)
            {
                if (Placeholder.IsAlbum(album.Title)) continue;
                bool nameless = !album.IsCompilation && Placeholder.IsArtist(album.Artist) || album.Artist == "Artista sconosciuto", discs = HasMany(album.Tracks.Select(DiscOf));
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var places = album.Tracks.Where(IsReady).GroupBy(t => Catalog.AlbumFolder(t.Folder), StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase).ToList();
                foreach (var place in places)
                {
                    if (!(RootOf(place.Key, roots) is string root)) continue;
                    bool move = folders && !nameless;
                    string target = move ? HomeOf(album, ShelfOf(root, ShelfName(album)), places.Select(p => p.Key)) : place.Key;
                    var files = new List<(Track Track, string Name, string Path)>();
                    foreach (var near in place.GroupBy(t => t.Folder, StringComparer.OrdinalIgnoreCase))
                    {
                        var known = near.Select(DiscOf).Where(d => d > 0).Distinct().ToList(); // chi non dice il disco sta con i suoi vicini, se loro sono d'accordo
                        bool mixed = !move && IsMixed(near.Key, album);
                        foreach (var track in near)
                        {
                            int disc = DiscOf(track) is int own && own > 0 ? own : known.Count == 1 ? known[0] : 0;
                            string folder = !move ? track.Folder : InItsPlace(track.Folder, target, disc, known.Count) ? target + track.Folder.Substring(target.Length) : discs && disc > 0 ? target + Here.SlashText + "CD" + disc : target, extension = Path.GetExtension(track.Path);
                            int number = NumberOf(track);
                            string before = number == 0 ? "" : (!move && known.Count > 1 && disc > 0 ? disc + "-" : "") + number.ToString("00") + " - ";
                            string name = Placeholder.IsTitle(track.Title) || mixed && Placeholder.IsArtist(track.Artist) ? track.FileName
                                : mixed ? LooseName(track, NumberInName(track), titleIsEnough: true) : NameOf(track, before, album.IsCompilation ? track.Artist : "", Longest - folder.Length - 1 - extension.Length);
                            files.Add((track, folder.Substring(folders ? root.Length : 0) + Here.SlashText + name, name.Length == 0 ? track.Path : folder + Here.SlashText + name + extension));
                        }
                    }
                    // Un'altra copia dello stesso album: mescolarla alla prima farebbe confusione. Se ne occupano i doppioni.
                    if (move && files.Any(f => names.Contains(f.Name))) { plan.Copies += files.Count; continue; }
                    foreach (var file in files) { names.Add(file.Name); wanted.Add((place.Key, target, file.Track, file.Path)); }
                }
            }

            // Canzoni sciolte: niente album, niente numero. Restano nella loro cartella e prendono il nome di chi le suona, se non lo dice già la cartella.
            foreach (var track in tracks.Where(t => IsReady(t) && t.Album.Length == 0 && !Placeholder.IsTitle(t.Title) && !Placeholder.IsArtist(t.Artist)))
            {
                string folder = track.Folder;
                var near = together[folder];
                if (near.Count(t => t.Album.Length == 0) * 2 < near.Count || RootOf(folder, roots) == null || NumberOf(track) > 0) continue;
                string name = LooseName(track, 0, titleIsEnough: false);
                if (name.Length > 0) wanted.Add((folder, folder, track, folder + Here.SlashText + name + Path.GetExtension(track.Path)));
            }
            plan.WithoutData = tracks.Count(t => t.TagsRead) - wanted.Count - plan.Copies - (copies?.Count ?? 0);

            // Il posto di una copia di troppo si libera quando la si toglie: intanto si aspetta.
            if (copies != null)
            {
                var kept = new HashSet<string>(copies.Select(t => t.Path), StringComparer.OrdinalIgnoreCase);
                plan.Copies += copies.Count + wanted.RemoveAll(w => kept.Contains(w.Path));
            }
            // Due file non possono avere lo stesso nome: al secondo si aggiunge un numero.
            var moving = new HashSet<Track>(wanted.Where(w => w.Path != w.Track.Path).Select(w => w.Track));
            var taken = new HashSet<string>(tracks.Where(t => !moving.Contains(t)).Select(t => t.Path), StringComparer.OrdinalIgnoreCase);
            var groups = new Dictionary<(string, string), List<(Track, string)>>();
            foreach (var (from, to, track, path) in wanted.OrderBy(w => Path.GetFileName(w.Path) == Path.GetFileName(w.Track.Path) ? 0 : 1)) // prima chi il nome giusto ce l'ha già
            {
                if (!moving.Contains(track)) continue;
                string free = path;
                for (int i = 2; !taken.Add(free); i++) free = path.Substring(0, path.Length - Path.GetExtension(path).Length) + " (" + i + ")" + Path.GetExtension(path);
                if (free == track.Path) continue;
                if (!groups.TryGetValue((from, to), out var list)) groups[(from, to)] = list = new List<(Track, string)>();
                list.Add((track, free));
            }
            var parts = groups.Keys.GroupBy(k => k.Item1, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
            plan.Groups = groups.Select(g => new NamingGroup(g.Key.Item1, g.Key.Item2, g.Value.OrderBy(m => m.Item2, StringComparer.OrdinalIgnoreCase).ToList(), parts[g.Key.Item1]))
                .OrderBy(g => g.From, StringComparer.CurrentCultureIgnoreCase).ThenByDescending(g => g.Moves.Count).ToList();
            return plan;
        }

        private static string ShelfName(Album album) => Component(album.IsCompilation ? Catalog.VariousArtists : Text.MainArtist(album.Artist), 80);

        /// <summary>La cartella di un album. Se ne ha già una che dice le stesse cose, è quella.</summary>
        /// <param name="album">L'album.</param>
        /// <param name="shelf">La cartella dell'artista.</param>
        /// <param name="places">Le cartelle in cui l'album sta adesso.</param>
        private static string HomeOf(Album album, string shelf, IEnumerable<string> places)
        {
            var years = album.Tracks.Where(t => t.Year > 0).GroupBy(t => t.Year).ToList();
            int most = years.Count == 0 ? 0 : years.Max(y => y.Count()); // a pari merito, ogni anno è buono come gli altri
            var good = years.Where(y => y.Count() == most).Select(y => WithYear(Component(album.Title, Longest), album.Title, y.Key)).DefaultIfEmpty(Component(album.Title, Longest)).ToList();
            foreach (string place in places)
                if (place.Length > shelf.Length + 1 && FileWalker.IsInside(place, shelf) && place.Substring(shelf.Length + 1) is string name && name.IndexOf(Here.Slash) < 0 && good.Any(g => IsSameFolder(name, g)))
                    return shelf + Here.SlashText + name;
            return shelf + Here.SlashText + WithYear(Component(album.Title, 93), album.Title, album.Year);
        }

        private static string WithYear(string name, string title, int year) => year == 0 || title.Contains("(" + year + ")") ? name : name + " (" + year + ")";

        /// <summary>È già nell'album, e anche il disco è al suo posto: in una cartella col suo numero o, se è il primo, da solo fuori dalle altre.</summary>
        private static bool InItsPlace(string folder, string album, int disc, int discsHere) =>
            disc > 0 && string.Equals(Catalog.AlbumFolder(folder), album, StringComparison.OrdinalIgnoreCase) &&
            (Catalog.DiscOfFolder(folder) == disc || disc == 1 && discsHere == 1 && folder.Length == album.Length);

        /// <summary>Il nome di un file, senza estensione. È quello di adesso, se dice già le stesse cose; vuoto se non c'è posto.</summary>
        /// <param name="track">Il brano.</param>
        /// <param name="before">Quello che sta davanti al titolo, e che dev'essere proprio così.</param>
        /// <param name="artist">Chi suona, se il nome può dirlo ma non è tenuto a farlo.</param>
        /// <param name="room">Quanti caratteri ci stanno.</param>
        private static string NameOf(Track track, string before, string artist, int room)
        {
            string now = track.FileName, title = track.Title;
            // Le vecchie etichette tagliano i titoli a trenta lettere. Se il nome del file lo dice per intero, non deve accorciarsi.
            if ((title.Length == 29 || title.Length == 30) && track.Guess.Title is string whole && whole.Length > title.Length && whole.StartsWith(title, StringComparison.OrdinalIgnoreCase)) title = whole;
            string name = Fit(before + Component(title, 120, isFile: true), room);
            if (now == name || now.Length > room || name.Length == 0 || !now.StartsWith(before, StringComparison.Ordinal)) return name;
            string rest = now.Substring(before.Length), shown = name.Substring(before.Length);
            return Says(rest, title, shown) || artist.Length > 0 && Says(rest, artist + " - " + title, shown) ? now : name;
        }

        /// <summary>Un nome dice già quel titolo se lettere e cifre sono le stesse. Il resto dipende da come si toglie ciò che Windows non ammette.</summary>
        /// <param name="name">Il nome di adesso.</param>
        /// <param name="title">Il titolo per intero.</param>
        /// <param name="shown">Il titolo come lo scriverebbe Moosek, che se è lunghissimo lo taglia.</param>
        private static bool Says(string name, string title, string shown)
        {
            string mine = Letters(name), all = Letters(title), cut = Letters(shown);
            if (mine.Length == 0) return false;
            if (mine != all) return cut.Length < all.Length && mine.Length >= cut.Length && all.StartsWith(mine, StringComparison.Ordinal);
            int changed = title.Count(c => Forbidden.IndexOf(c) >= 0);
            return name.Count(c => c == '_') <= title.Count(c => c == '_') + changed && Math.Abs(Words(name) - Words(title)) <= changed;
        }

        /// <summary>
        /// Lo stesso nome per una cartella: non contano né le maiuscole né gli accenti, che cambiano da un album all'altro dello stesso
        /// artista. Fa eccezione quella scritta tutta in minuscolo, o tutta in maiuscolo, quando le etichette sono più curate.
        /// </summary>
        private static bool IsSameFolder(string now, string right)
        {
            if (now == right) return true;
            string letters = Letters(Text.Fold(now));
            return letters.Length > 0 && letters == Letters(Text.Fold(right)) && (HasBothCases(now) || !HasBothCases(right));
        }

        private static bool HasBothCases(string text) => text.Any(char.IsUpper) && text.Any(char.IsLower);

        private static string Letters(string text) => new string(text.Normalize().Where(char.IsLetterOrDigit).ToArray());
        private static int Words(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Count(w => w.Any(char.IsLetterOrDigit));

        /// <summary>Il disco: dall'etichetta o, se manca, dalla cartella "CD2" in cui sta il brano.</summary>
        private static int DiscOf(Track track) => track.Disc > 0 ? track.Disc : Catalog.DiscOfFolder(track.Folder);

        private static bool HasMany(IEnumerable<int> discs) => discs.Where(d => d > 0).Distinct().Skip(1).Any();

        /// <returns>La cartella della libreria che contiene quella data, scritta come la scrive quest'ultima.</returns>
        private static string? RootOf(string folder, IReadOnlyList<string> roots)
        {
            string? root = roots.FirstOrDefault(r => FileWalker.IsInside(folder, r));
            return root == null ? null : folder.Substring(0, root.Length);
        }

        /// <summary>Accorcia il titolo, mai il numero. Vuoto se non c'è proprio posto.</summary>
        private static string Fit(string name, int room) => name.Length <= room ? name : room < 24 ? "" : name.Substring(0, room).TrimEnd(' ', '.');

        /// <summary>Un testo qualsiasi come nome di file o di cartella: senza ciò che Windows non ammette, ma ancora leggibile.</summary>
        /// <param name="text">Il testo.</param>
        /// <param name="longest">Quanti caratteri al massimo.</param>
        /// <param name="isFile">È la fine del nome di un file: segue l'estensione, e i puntini in fondo al titolo possono restare.</param>
        internal static string Component(string text, int longest, bool isFile = false)
        {
            text = Regex.Replace(text.Normalize(), @"\s*:\s+", " - ");
            var name = new System.Text.StringBuilder(text.Length);
            foreach (char c in text)
                switch (c)
                {
                    case '"': name.Append('\''); break;
                    case ':': case '/': case '\\': case '|': case '*': case '<': case '>': name.Append('-'); break;
                    case '?': break;
                    default: if (c >= ' ') name.Append(c); break;
                }
            string clean = Regex.Replace(name.ToString(), @"\s+", " ").Trim();
            if (clean.Length > longest) clean = clean.Substring(0, char.IsHighSurrogate(clean[longest - 1]) ? longest - 1 : longest);
            clean = isFile ? clean.TrimEnd() : clean.TrimEnd(' ', '.'); // Windows li toglierebbe da solo, e la cartella risulterebbe un'altra
            return clean.Length == 0 ? "_" : Reserved.IsMatch(clean) ? clean + "_" : clean;
        }
    }
}
