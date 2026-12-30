using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Moosek.Library
{
    /// <summary>Le regole di una playlist che si compila da sola. Ciò che è vuoto, o zero, non conta.</summary>
    internal sealed class PlaylistRules
    {
        public string Genre = "";
        public int From, To;
        /// <summary>mai, oppure qualche: almeno una volta.</summary>
        public string Heard = "";
        /// <summary>Entrati in libreria negli ultimi giorni.</summary>
        public int AddedDays;
        /// <summary>artista, aggiunti, ascolti o caso.</summary>
        public string Sort = "artista";
        public int Limit;

        public bool IsEmpty => Genre.Length == 0 && From == 0 && To == 0 && Heard.Length == 0 && AddedDays == 0;

        public List<Track> Apply(IReadOnlyCollection<Track> tracks, Func<Track, (int Times, DateTime Last)> heard, DateTime now)
        {
            var words = Genres.Words(Genre).ToList();
            long since = AddedDays > 0 ? now.AddDays(-AddedDays).Ticks : 0;
            // Un file scritto con i due anni al contrario non deve dare una playlist vuota.
            int from = To > 0 && From > To ? To : From, to = To > 0 && From > To ? From : To;
            bool Fits(Track track) =>
                (from == 0 || track.Year >= from) && (to == 0 || track.Year > 0 && track.Year <= to) && track.Added >= since &&
                (words.Count == 0 || track.Genre.Length > 0 && Genres.Split(track.Genre).Any(part => { var own = Genres.Words(part).ToList(); return words.All(own.Contains); })) &&
                (Heard.Length == 0 || heard(track).Times > 0 == (Heard == "qualche"));

            var found = tracks.Where(Fits).ToList();
            IEnumerable<Track> sorted = Sort switch
            {
                "aggiunti" => Catalog.Sorted(found, "aggiunti", false),
                "ascolti" => found.OrderByDescending(t => heard(t).Times).ThenByDescending(t => heard(t).Last),
                "caso" => found.OrderBy(t => StableHash.Of(now.ToLocalTime().ToString("yyyyMMdd", CultureInfo.InvariantCulture) + t.Path), StringComparer.Ordinal), // un altro ordine ogni giorno, non ogni volta che la si guarda
                _ => Catalog.Sorted(found, "artista", false)
            };
            return (Limit > 0 ? sorted.Take(Limit) : sorted).ToList();
        }

        /// <summary>I generi più presenti tra i brani, in ordine alfabetico. Anche quelli dei brani senza album.</summary>
        public static List<string> GenresIn(IEnumerable<Track> tracks) => tracks.Where(t => t.Genre.Length > 0 && !Genres.IsMeaningless(t.Genre))
            .SelectMany(t => Genres.Split(t.Genre)).GroupBy(Genres.Key, StringComparer.Ordinal).Where(g => g.Key.Length > 0).OrderByDescending(g => g.Count()).Take(24)
            .Select(g => g.GroupBy(name => name).OrderByDescending(n => n.Count()).First().Key).OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase).ToList();

        /// <summary>"Rock, anni 90, mai ascoltati".</summary>
        public string Describe()
        {
            var parts = new List<string>();
            if (Genre.Length > 0) parts.Add(Genre);
            if (From > 0 && To == From + 9 && From % 10 == 0) parts.Add(AlbumFilter.DecadeName(From).ToLower(Text.Italian));
            else if (From > 0 && From == To) parts.Add("del " + From);
            else if (From > 0 && To > 0) parts.Add("dal " + From + " al " + To);
            else if (From > 0) parts.Add("dal " + From);
            else if (To > 0) parts.Add("fino al " + To);
            if (Heard.Length > 0) parts.Add(Heard == "mai" ? "mai ascoltati" : "già ascoltati");
            if (AddedDays > 0) parts.Add("aggiunti da poco");
            string text = string.Join(", ", parts);
            return text.Length == 0 ? "Playlist con regole" : char.ToUpper(text[0], Text.Italian) + text.Substring(1);
        }

        public override string ToString() => string.Join(";", new[]
        {
            ("genere", Uri.EscapeDataString(Genre)), ("dal", Number(From)), ("al", Number(To)), ("ascolti", Heard), ("aggiunti", Number(AddedDays)), ("ordine", Sort), ("limite", Number(Limit))
        }.Where(f => f.Item2.Length > 0).Select(f => f.Item1 + "=" + f.Item2));

        /// <returns>Nullo se non sono regole.</returns>
        public static PlaylistRules? Parse(string text)
        {
            if (text.Length == 0) return null;
            var fields = text.Split(';').Select(f => f.Split(new[] { '=' }, 2)).Where(f => f.Length == 2).GroupBy(f => f[0].Trim()).ToDictionary(g => g.Key, g => g.First()[1].Trim());
            if (fields.Count == 0) return null;
            string Word(string name, params string[] known) => fields.TryGetValue(name, out string value) && known.Contains(value) ? value : "";
            int Count(string name) => fields.TryGetValue(name, out string value) && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? Math.Min(n, 100000) : 0;
            string sort = Word("ordine", "aggiunti", "ascolti", "caso");
            return new PlaylistRules
            {
                Genre = fields.TryGetValue("genere", out string genre) ? Uri.UnescapeDataString(genre) : "", From = Count("dal"), To = Count("al"), Heard = Word("ascolti", "mai", "qualche"),
                AddedDays = Count("aggiunti"), Limit = Count("limite"), Sort = sort.Length > 0 ? sort : "artista"
            };
        }

        private static string Number(int n) => n > 0 ? n.ToString(CultureInfo.InvariantCulture) : "";
    }
}
