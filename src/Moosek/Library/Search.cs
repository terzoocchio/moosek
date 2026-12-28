using System;
using System.Collections.Generic;
using System.Linq;

namespace Moosek.Library
{
    /// <summary>Ricerca a ogni tasto: tutte le parole devono comparire, in qualunque campo e ordine.</summary>
    internal static class Search
    {
        public static List<Track> Run(IReadOnlyList<Track> tracks, string query)
        {
            string whole = Text.Fold(query);
            var words = whole.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var ranked = new List<Track>[5];
            for (int i = 0; i < ranked.Length; i++) ranked[i] = new List<Track>();
            if (words.Length == 0) return ranked[0];
            string asField = "\n" + whole;
            foreach (var track in tracks)
            {
                string text = track.SearchText;
                bool all = true, starts = true;
                foreach (string word in words)
                {
                    int at = text.IndexOf(word, StringComparison.Ordinal);
                    if (at < 0) { all = false; break; }
                    while (at >= 0 && char.IsLetterOrDigit(text[at - 1])) at = text.IndexOf(word, at + 1, StringComparison.Ordinal);
                    if (at < 0) starts = false;
                }
                if (!all) continue;
                int rank = 4;
                if (starts)
                {
                    int field = text.IndexOf(asField, StringComparison.Ordinal);
                    rank = field < 0 ? 3 : field > 0 ? 2 : text.Length > asField.Length && text[asField.Length] == '\n' ? 0 : 1;
                }
                ranked[rank].Add(track);
            }
            var result = ranked[0];
            for (int i = 1; i < ranked.Length; i++) result.AddRange(ranked[i]);
            return result;
        }

        public static List<Album> Albums(Catalog catalog, string query, int limit) =>
            Best(catalog.Albums, a => a.TitleKey, a => a.ArtistKey, query, limit);

        public static List<Artist> Artists(Catalog catalog, string query, int limit) =>
            Best(catalog.Artists, a => a.SortKey, a => "", query, limit);

        private static List<T> Best<T>(List<T> items, Func<T, string> name, Func<T, string> extra, string query, int limit)
        {
            string key = Text.SortKey(query), whole = Text.Fold(query);
            var words = whole.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return new List<T>();
            var found = new List<(T Item, int Rank)>();
            foreach (var item in items)
            {
                string first = name(item), text = " " + first + " " + extra(item);
                bool all = true;
                foreach (string word in words) // qui conta l'inizio delle parole: "sting" non deve proporre "Billie Eilish - Everything"
                    if (text.IndexOf(" " + word, StringComparison.Ordinal) < 0 && !(word == "the")) { all = false; break; }
                if (!all) continue;
                found.Add((item, first == key ? 0 : first.StartsWith(key, StringComparison.Ordinal) ? 1 : (" " + first).IndexOf(" " + words[0], StringComparison.Ordinal) >= 0 ? 2 : 3));
            }
            return found.OrderBy(f => f.Rank).Take(limit).Select(f => f.Item).ToList();
        }
    }
}
