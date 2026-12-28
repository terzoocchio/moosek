using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Moosek.Tags;

namespace Moosek.Library
{
    internal enum UntidyKind { Artist, Album, Genre, Title, Number }

    /// <summary>Un dato scritto male e come andrebbe scritto. Può riguardare un brano solo, o tutti quelli di un artista.</summary>
    internal sealed class UntidyItem
    {
        public UntidyItem(UntidyKind kind, string before, string after, string why, List<(Track Track, TagEdit Edit)> edits) { Kind = kind; Before = before; After = after; Why = why; Edits = edits; }
        public UntidyKind Kind { get; }
        public string Before { get; }
        /// <summary>Vuoto se il campo va svuotato.</summary>
        public string After { get; }
        public string Why { get; }
        public IReadOnlyList<(Track Track, TagEdit Edit)> Edits { get; }
    }

    /// <summary>
    /// Trova i dati che ci sono ma sono scritti male: il numero davanti al titolo, lo stesso artista in due modi, "(CD1)" nel
    /// nome dell'album, un brano con l'etichetta di un altro disco. Si guarda solo la libreria, senza internet. Nel dubbio tace:
    /// un titolo giusto cambiato per errore è peggio di uno brutto lasciato com'è.
    /// </summary>
    internal static class Untidy
    {
        private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        private static readonly Regex Extension = new Regex(@"(?<=\S)\.(mp3|m4a|flac|ogg|opus|wma|wav|aac|ape|mpc|aiff?)$", Options);
        private static readonly Regex DiscAndNumber = new Regex(@"^([1-5])-([0-9]{2})\s*[-._]+\s*(\S.*)$", Options);
        private static readonly Regex NumberFirst = new Regex(@"^([0-9]{1,3})(\s*[\)\.\-_][\s\-_\.]*)(\S.*)$", Options);
        private static readonly Regex ZeroFirst = new Regex(@"^(?!007\b)(0[0-9]{1,2})\s+(\S.*)$", Options);
        private static readonly Regex JustNumber = new Regex(@"^([1-9][0-9]?)\s+(\S.*)$", Options), LeadingNumber = new Regex(@"^[0-9]{1,3}(?=[\s_.\-]+\S)", Options);
        private static readonly Regex Prefix = new Regex(@"^(.{2,60}?)\s+[-–—]+\s+(\S.*)$", Options);
        private static readonly Regex TightPrefix = new Regex(@"^([^-\s]{2,40})-([^\s]+)$", Options);
        private static readonly Regex Version = new Regex(@"^(live|remix|mix|version|versione|edit|acoustic|acustic|unplugged|demo|bonus|reprise|intro\b.*\boutro|instrumental|strumentale|part\b|parte\b|pt\b)", Options);
        private static readonly Regex DiscInAlbum = new Regex(@"^(.*\S)\s*(?:[\(\[]\s*(?:cd|disc|disco|disk)\s*#?\s*([0-9]{1,2})\s*[\)\]]|\s-\s*(?:cd|disc|disco|disk)\s*([0-9]{1,2}))$", Options);
        private static readonly Regex LastBracket = new Regex(@"\s*[\(\[][^\(\)\[\]]*[\)\]]$", Options);
        private static readonly Regex Spaces = new Regex(@"\s+", Options), ListMark = new Regex(@"\s*([,;])\s*", Options), GenreNumber = new Regex(@"^\(?([0-9]{1,3})\)?$", Options);
        private static readonly Regex GenreName = new Regex(@"[^,;/|\\\s](?:[^,;/|\\]*[^,;/|\\\s])?", Options), Misspelt = new Regex("psychadelic", Options);

        /// <summary>Si può chiamare da qualunque thread: i brani non vengono toccati.</summary>
        public static List<UntidyItem> Find(IReadOnlyCollection<Track> tracks)
        {
            var known = tracks.Where(t => t.TagsRead && !t.Unreadable).ToList(); // degli altri non si sa che cosa ci sia scritto
            known.Sort((a, b) => string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase)); // i vicini di cartella restano vicini, e l'ordine è sempre lo stesso
            var artists = ArtistNames(known);
            var names = new AlbumNames();
            var items = Artists(artists).ToList();
            foreach (var folder in known.GroupBy(t => Catalog.AlbumFolder(t.Folder), StringComparer.OrdinalIgnoreCase))
            {
                var inside = folder.ToList();
                items.AddRange(Albums(inside, names));
                var record = FolderAlbum.Of(folder.Key, inside, album => names[album].Record);
                if (record != null) items.Add(Strays(record, names));
                items.AddRange(Numbers(inside, record, names));
            }
            items.AddRange(GenresIn(known));
            foreach (var album in known.GroupBy(t => (t.Folder, t.AlbumKey))) items.AddRange(Titles(album.ToList(), artists));
            return items;
        }

        // ---- Titoli

        private static IEnumerable<UntidyItem> Titles(List<Track> album, Dictionary<string, ArtistName> artists)
        {
            // Un numero senza trattino può far parte del titolo ("7 Days, 7 Weeks"). Se però ce l'hanno tutti, e tolto quello i titoli restano diversi, è la traccia.
            var plain = album.Select(t => (Track: t, Match: JustNumber.Match(t.Title))).Where(t => t.Match.Success && int.Parse(t.Match.Groups[1].Value) == t.Track.Number).ToList();
            var habits = Habits.None;
            if (plain.Count >= 3 && plain.Count * 3 >= album.Count * 2 && plain.Select(t => Text.Fold(t.Match.Groups[2].Value)).Distinct().Count() == plain.Count) habits |= Habits.Numbered;
            if (album.Count(t => t.Title.Length > 2 && t.Title[0] == '0' && char.IsDigit(t.Title[1])) >= 3) habits |= Habits.FileNames;
            if (plain.Count > 0 && album.Count >= 3 && album.TrueForAll(StartsWithItsNumber)) habits |= Habits.NumberedFiles;
            foreach (var track in album)
            {
                if (track.Title.Length == 0 || Placeholder.IsTitle(track.Title)) continue; // quello manca, non è scritto male
                var edit = new TagEdit();
                string why = "", clean = Clean(track, habits, artists, edit, ref why);
                if (clean == track.Title || !clean.Any(char.IsLetterOrDigit)) continue;
                edit.Title = clean;
                yield return new UntidyItem(UntidyKind.Title, track.Title, clean, why, new List<(Track, TagEdit)> { (track, edit) });
            }
        }

        /// <summary>Che cosa fanno i titoli dello stesso album, per capire che cos'è il numero di uno solo.</summary>
        [Flags] private enum Habits { None = 0, Numbered = 1, FileNames = 2, NumberedFiles = 4 }

        private static bool StartsWithItsNumber(Track track) => LeadingNumber.Match(track.FileName) is Match match && match.Success && int.Parse(match.Value) == track.Number;

        private static string Clean(Track track, Habits habits, Dictionary<string, ArtistName> artists, TagEdit edit, ref string why)
        {
            string text = track.Title;
            if (text.IndexOf("  ", StringComparison.Ordinal) >= 0 || char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[text.Length - 1]) || text.IndexOf('\t') >= 0) text = Spaces.Replace(text, " ").Trim();
            if (text != track.Title) why = "Spazi di troppo";

            string shorter = text.IndexOf('.') < 0 ? text : Extension.Replace(text, "");
            if (shorter != text) { text = shorter; why = "È il nome del file"; }

            shorter = WithoutNumber(track, text, habits, edit);
            if (shorter != text) { text = shorter; why = "Il numero ha già il suo posto"; }

            bool file = text.IndexOf(' ') < 0 && (text.IndexOf('_') >= 0 || TightPrefix.IsMatch(text)); // "laura-le_vent"
            shorter = WithoutArtist(track, text, artists, edit);
            if (shorter != text) { text = shorter; why = "L'artista ha già il suo posto"; } else file &= text.IndexOf('_') >= 0;

            if (file)
            {
                text = Spaces.Replace(text.Replace('_', ' '), " ").Trim();
                if (text.Length > 0 && !text.Any(char.IsUpper)) text = char.ToUpper(text[0], Text.Italian) + text.Substring(1);
                why = "È il nome del file";
            }

            shorter = Reissue.Strip(text);
            if (shorter != text) { text = shorter; why = "È il nome dell'edizione, non della canzone"; }
            return text;
        }

        private static string WithoutNumber(Track track, string text, Habits habits, TagEdit edit)
        {
            if (text.Length < 3 || !char.IsDigit(text[0])) return text;
            var match = DiscAndNumber.Match(text);
            if (match.Success)
            {
                int disc = int.Parse(match.Groups[1].Value), place = int.Parse(match.Groups[2].Value);
                if (track.Number == disc || track.Number == place || track.Number == 0 && track.FileName.StartsWith(match.Groups[1].Value + "-", StringComparison.Ordinal))
                {
                    if (track.Number != place) edit.Number = place;
                    if (track.Disc != disc) edit.Disc = disc;
                    return match.Groups[3].Value;
                }
            }
            match = NumberFirst.Match(text);
            string rest = match.Groups[3].Value;
            if (match.Success && char.IsDigit(rest[0]) && !match.Groups[2].Value.Any(char.IsWhiteSpace) && match.Groups[2].Value.IndexOf('_') < 0) match = Match.Empty; // "1.19", "20-20": è tutto titolo
            if (!match.Success) { match = ZeroFirst.Match(text); rest = match.Groups[2].Value; }
            if (!match.Success)
            {
                match = JustNumber.Match(text);
                rest = match.Groups[2].Value;
                // "14 Yeah" è la traccia 14 se il file si chiama così e anche gli altri cominciano col loro numero. "3 Libras" no: sarebbe "03".
                if (match.Success && (habits & (Habits.Numbered | Habits.FileNames)) == 0 && !((habits & Habits.NumberedFiles) != 0 && match.Groups[1].Length == 2
                    && track.FileName.Length > 5 && text.StartsWith(track.FileName.Substring(0, 6), StringComparison.OrdinalIgnoreCase))) return text;
            }
            if (!match.Success) return text;
            string digits = match.Groups[1].Value;
            int number = int.Parse(digits);
            if (number == 0 || number != track.Number && !(track.Number == 0 && (digits[0] == '0' || digits.Length == 2 && ((habits & Habits.FileNames) != 0 || number <= 30 && track.Guess.Number == number)))) return text;
            if (track.Number == 0) edit.Number = number;
            return rest;
        }

        private static string WithoutArtist(Track track, string text, Dictionary<string, ArtistName> artists, TagEdit edit)
        {
            if (text.IndexOf('-') < 0 && text.IndexOf('–') < 0 && text.IndexOf('—') < 0) return text;
            var match = Prefix.Match(text);
            if (!match.Success) match = TightPrefix.Match(text);
            if (!match.Success || Version.IsMatch(match.Groups[2].Value)) return text;
            string prefix = Letters(match.Groups[1].Value);
            if (Placeholder.IsArtist(track.Artist) && Placeholder.IsArtist(track.AlbumArtist))
            {
                if (!artists.TryGetValue(ArtistKey(match.Groups[1].Value), out var known)) return text; // potrebbe essere parte del titolo
                edit.Artist = known.Best;
                return match.Groups[2].Value;
            }
            return prefix.Length > 1 && (prefix == Letters(track.Artist) || prefix == Letters(Text.MainArtist(track.Artist)) || prefix == Letters(track.AlbumArtist)) ? match.Groups[2].Value : text;
        }

        private static string Letters(string text) => new string(Text.Fold(text).Where(char.IsLetterOrDigit).ToArray());

        // ---- Artisti

        /// <summary>Un artista e tutti i modi in cui è scritto.</summary>
        private sealed class ArtistName
        {
            public ArtistName(List<(string Form, List<Track> Tracks)> forms) { Forms = forms; Best = Untidy.Best(forms.Select(f => (f.Form, f.Tracks.Count))); }
            public List<(string Form, List<Track> Tracks)> Forms { get; }
            public string Best { get; }
        }

        private static Dictionary<string, ArtistName> ArtistNames(List<Track> tracks)
        {
            var forms = new Dictionary<string, List<Track>>(StringComparer.Ordinal);
            foreach (var track in tracks)
            {
                Add(track.Artist, track);
                if (track.AlbumArtist != track.Artist) Add(track.AlbumArtist, track);
            }
            void Add(string form, Track track)
            {
                if (form.Length == 0) return;
                if (!forms.TryGetValue(form, out var list)) forms[form] = list = new List<Track>();
                list.Add(track);
            }
            return forms.Where(f => !Placeholder.IsArtist(f.Key)).GroupBy(f => ArtistKey(f.Key)).ToDictionary(g => g.Key, g => new ArtistName(g.Select(f => (f.Key, f.Value)).ToList()));
        }

        private static IEnumerable<UntidyItem> Artists(Dictionary<string, ArtistName> names)
        {
            foreach (var name in names.Values.Where(n => n.Forms.Count > 1))
            {
                string best = name.Best;
                int right = name.Forms.First(f => f.Form == best).Tracks.Count;
                foreach (var form in name.Forms.Where(f => f.Form != best).OrderByDescending(f => f.Tracks.Count))
                    yield return new UntidyItem(UntidyKind.Artist, form.Form, best, (right == 1 ? "In un altro brano" : "Negli altri " + Text.Count(right, "brano", "brani")) + " è scritto così", form.Tracks.Select(t =>
                        (t, new TagEdit { Artist = t.Artist == form.Form ? best : null, AlbumArtist = t.AlbumArtist == form.Form ? best : null })).ToList());
            }
        }

        /// <summary>Le parole, senza accenti né punteggiatura. Gli spazi contano: "L'aura" non è "Laura".</summary>
        internal static string ArtistKey(string artist)
        {
            string fold = Text.Fold(artist), words = Spaces.Replace(new string(fold.Replace("&", " and ").Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray()), " ").Trim();
            return words.Length > 0 ? words : fold; // "!!!" e "+/-" sono due gruppi, non lo stesso
        }

        /// <summary>
        /// Il modo più usato. Tutto minuscolo, tutto maiuscolo o con gli accenti persi vale la metà: di solito è fretta, non una scelta.
        /// </summary>
        private static string Best(IEnumerable<(string Form, int Count)> forms)
        {
            var all = forms.ToList();
            if (all.Count == 1) return all[0].Form;
            bool accents = all.Any(f => HasAccents(f.Form));
            return all.OrderByDescending(f => f.Count * (IsFlat(f.Form) ? 1 : 2) * (accents && !HasAccents(f.Form) ? 1 : 2))
                .ThenBy(f => IsFlat(f.Form)).ThenByDescending(f => f.Form.Count(char.IsUpper)).ThenBy(f => f.Form, StringComparer.Ordinal).First().Form;
        }

        private static bool HasAccents(string text) => text.Any(c => c >= 0xC0 && char.IsLetter(c));

        private static bool IsFlat(string text) => !text.Any(char.IsUpper) || text.Length > 4 && !text.Any(char.IsLower);

        // ---- Album

        /// <summary>Il nome di un album in tre modi: ripulito, ridotto alle lettere, e senza nemmeno l'ultima parentesi. Lo stesso nome ricorre in molti brani, e si calcola una volta.</summary>
        private sealed class AlbumName
        {
            public readonly string Clean, Key, Record;
            public readonly int Disc;
            public AlbumName(string album)
            {
                string plain = Reissue.Strip(album);
                var disc = DiscInAlbum.Match(plain);
                Clean = disc.Success ? disc.Groups[1].Value : plain;
                Disc = disc.Success ? int.Parse(disc.Groups[2].Success ? disc.Groups[2].Value : disc.Groups[3].Value) : 0;
                Key = AlbumKey(Clean);
                Record = AlbumKey(LastBracket.Replace(Clean, ""));
            }
        }

        private sealed class AlbumNames
        {
            private readonly Dictionary<string, AlbumName> _names = new Dictionary<string, AlbumName>(StringComparer.Ordinal);
            public AlbumName this[string album] => _names.TryGetValue(album, out var name) ? name : _names[album] = new AlbumName(album);
        }

        private static IEnumerable<UntidyItem> Albums(List<Track> folder, AlbumNames names)
        {
            var forms = folder.Where(t => !Placeholder.IsAlbum(t.Album)).GroupBy(t => t.Album).Select(g => (Form: g.Key, names[g.Key].Clean, names[g.Key].Disc, Tracks: g.ToList())).ToList();
            if (forms.Count == 1 && forms[0].Clean == forms[0].Form) yield break; // quasi sempre

            var counts = forms.GroupBy(f => f.Clean).Select(g => (Clean: g.Key, Count: g.Sum(f => f.Tracks.Count))).ToList();
            var best = counts.GroupBy(c => AlbumKey(c.Clean)).ToDictionary(g => g.Key, g => (Form: Best(g), Count: g.Sum(c => c.Count)));
            foreach (var form in forms)
            {
                var target = best[AlbumKey(form.Clean)];
                // "Boys for Pele (Deluxe Edition)" su un brano solo, in mezzo agli altri diciotto. Se fossero metà e metà sarebbero due cose diverse.
                if (best.TryGetValue(AlbumKey(LastBracket.Replace(form.Clean, "")), out var wider) && wider.Form != target.Form && target.Count * 3 <= wider.Count) target = wider;
                if (target.Form == form.Form) continue;
                string why = form.Disc > 0 ? "Il disco ha già il suo posto" : Reissue.Is(form.Form) ? "È il nome dell'edizione, non dell'album" : "Nella stessa cartella " + Text.Count(target.Count - (AlbumKey(form.Clean) == AlbumKey(target.Form) ? form.Tracks.Count : 0), "brano lo scrive", "brani lo scrivono") + " così";
                yield return new UntidyItem(UntidyKind.Album, form.Form, target.Form, why, form.Tracks.Select(t => (t, new TagEdit { Album = target.Form, Disc = form.Disc > 0 && t.Disc == 0 ? form.Disc : (int?)null })).ToList());
            }
        }

        /// <summary>I brani di una cartella che hanno l'etichetta di un altro disco prendono quella dei vicini.</summary>
        private static UntidyItem Strays(FolderAlbum record, AlbumNames known)
        {
            string title = Best(record.Members.GroupBy(t => known[t.Album].Clean).Select(g => (g.Key, g.Count()))), albumArtist = FolderAlbum.MostCommon(record.Members, t => t.AlbumArtist);
            int year = FolderAlbum.MostCommon(record.Members, t => t.Year);
            var edits = record.Strays.OrderBy(t => t.Folder, StringComparer.OrdinalIgnoreCase).ThenBy(record.NumberOf).ThenBy(t => t.FileName, StringComparer.OrdinalIgnoreCase).Select(t =>
            {
                int disc = DiscFor(t, record.Members), number = record.NumberOf(t);
                bool loose = Placeholder.IsAlbum(t.Album); // a chi non ha album si aggiunge ciò che manca; chi ha quello di un altro disco ne ha anche anno e numero, e non valgono
                return (t, new TagEdit
                {
                    Album = title, AlbumArtist = albumArtist, Year = year > 0 && !(loose && t.Year > 0) ? year : (int?)null,
                    Number = loose && (t.Number > 0 || number == 0) ? (int?)null : number, Disc = loose && (t.Disc > 0 || disc == 0) ? (int?)null : disc
                }.Only(t));
            }).ToList();
            var names = record.Strays.Select(t => Placeholder.IsAlbum(t.Album) ? "" : t.Album).GroupBy(a => a).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase).Select(g => g.Key).ToList();
            string before = (names[0].Length == 0 ? "senza album" : names[0]) + (names.Count > 1 ? " e altri " + (names.Count - 1) : "");
            string why = record.IsSaid ? "È il nome della cartella" : "Nella stessa cartella " + Text.Count(record.Members.Count, "brano è", "brani sono") + " di questo album";
            return new UntidyItem(UntidyKind.Album, before, title, why, edits);
        }

        /// <summary>Il disco di chi sta in una cartella: lo dice il suo nome, "CD2", o quello dei vicini.</summary>
        private static int DiscFor(Track track, IReadOnlyList<Track> others)
        {
            int disc = Catalog.DiscOfFolder(track.Folder);
            if (disc > 0) return disc;
            var near = others.Where(t => string.Equals(t.Folder, track.Folder, StringComparison.OrdinalIgnoreCase)).ToList();
            return near.Count == 0 ? 0 : FolderAlbum.MostCommon(near, t => t.Disc);
        }

        // ---- Numeri

        /// <summary>Se nelle etichette i numeri mancano o si ripetono, e nei nomi dei file sono in fila, valgono quelli dei file.</summary>
        private static IEnumerable<UntidyItem> Numbers(List<Track> inside, FolderAlbum? record, AlbumNames names)
        {
            var strays = record == null ? null : new HashSet<Track>(record.Strays);
            string? title = record == null ? null : names[record.Members[0].Album].Key;
            foreach (var place in inside.GroupBy(t => t.Folder, StringComparer.OrdinalIgnoreCase))
            {
                Dictionary<Track, int>? files = null;
                foreach (var album in place.GroupBy(t => strays != null && strays.Contains(t) ? title! : names[t.Album].Key))
                {
                    var tracks = album.ToList();
                    if (tracks.Count < 3 || album.Key.Length == 0 || strays == null && IsInOrder(tracks.Select(t => (t.Disc, t.Number)), whole: true)) continue;
                    files ??= FolderAlbum.NumbersIn(place.ToList()) ?? new Dictionary<Track, int>();
                    if (files.Count == 0) break;
                    tracks.Sort((a, b) => files[a].CompareTo(files[b]));
                    if (files[tracks[0]] > 2 || files[tracks[tracks.Count - 1]] > tracks.Count * 2) continue; // è la seconda metà di qualcos'altro
                    var regular = strays == null ? tracks : tracks.Where(t => !strays.Contains(t)).ToList();
                    if (regular.Count == 0) continue;
                    int disc = FolderAlbum.MostCommon(regular, t => t.Disc);
                    var numbers = tracks.Select(t => strays != null && strays.Contains(t) && !(t.Number > 0 && Placeholder.IsAlbum(t.Album)) ? (disc, files[t]) : (t.Disc, t.Number)).ToList();
                    if (IsInOrder(numbers, whole: false) || IsInOrder(numbers, whole: true)) continue;
                    var edits = regular.Select(t => (t, new TagEdit { Number = files[t], Disc = Math.Max(1, t.Disc) == Math.Max(1, disc) ? (int?)null : disc }.Only(t))).Where(e => !e.Item2.IsEmpty).ToList();
                    if (edits.Count > 0) yield return new UntidyItem(UntidyKind.Number, "Numeri di «" + names[regular[0].Album].Clean + "»", "Da " + files[tracks[0]] + " a " + files[tracks[tracks.Count - 1]], "Come nei nomi dei file", edits);
                }
            }
        }

        /// <param name="numbers">Disco e numero.</param>
        /// <param name="whole">Vero: in ogni disco ci sono tutti, da uno in su, in qualunque ordine siano dati. Falso: basta che crescano.</param>
        private static bool IsInOrder(IEnumerable<(int Disc, int Number)> numbers, bool whole)
        {
            var all = numbers.Select(n => Math.Max(1, n.Disc) * 1000 + n.Number).ToList();
            if (whole) return all.GroupBy(n => n / 1000).All(d => d.Distinct().Count() == d.Count() && d.Min() % 1000 == 1 && d.Max() % 1000 == d.Count());
            for (int i = 0; i < all.Count; i++) if (all[i] % 1000 == 0 || i > 0 && all[i] <= all[i - 1]) return false;
            return true;
        }

        private static string AlbumKey(string album)
        {
            string key = Text.Fold(album);
            string letters = Letters(key.StartsWith("the ", StringComparison.Ordinal) ? key.Substring(4) : key);
            return letters.Length > 0 ? letters : key;
        }

        // ---- Generi

        private static IEnumerable<UntidyItem> GenresIn(List<Track> tracks)
        {
            var forms = tracks.Where(t => t.Genre.Length > 0).GroupBy(t => t.Genre).Select(g => (Form: g.Key, Clean: CleanGenre(g.Key), Tracks: g.ToList())).ToList();
            var best = forms.SelectMany(f => Genres.Split(f.Clean).Select(name => (Name: name, f.Tracks.Count))).GroupBy(g => Genres.Key(g.Name))
                .ToDictionary(g => g.Key, g => Best(g.GroupBy(n => n.Name).Select(n => (n.Key, n.Sum(x => x.Count)))));
            foreach (var form in forms.OrderByDescending(f => f.Tracks.Count))
            {
                string target = GenreName.Replace(form.Clean, m => m.Value.Length == 0 ? "" : best[Genres.Key(m.Value)]);
                if (target == form.Form) continue;
                yield return new UntidyItem(UntidyKind.Genre, form.Form, target, target.Length == 0 ? "Non dice niente: meglio vuoto" : "Ogni genere scritto in un modo solo", form.Tracks.Select(t => (t, new TagEdit { Genre = target })).ToList());
            }
        }

        private static string CleanGenre(string genre)
        {
            var number = GenreNumber.Match(genre.Trim());
            if (number.Success) return int.Parse(number.Groups[1].Value) is int id && id < 256 ? TagLib.Genres.IndexToAudio((byte)id) ?? "" : ""; // il vecchio modo: un posto in un elenco
            if (Genres.IsMeaningless(genre)) return "";
            string text = ListMark.Replace(Spaces.Replace(genre, " ").Trim(), "$1 ").Trim();
            return Misspelt.Replace(text, m => char.IsUpper(m.Value[0]) ? "Psychedelic" : "psychedelic");
        }
    }
}
