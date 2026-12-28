using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Moosek.Library
{
    /// <summary>I generi così come si trovano nei file: scritti in tanti modi, a elenchi, a volte solo per riempire il campo.</summary>
    internal static class Genres
    {
        private static readonly char[] Separators = { ',', ';', '/', '|', '\\' };

        private static readonly HashSet<string> Empty = new HashSet<string>(StringComparer.Ordinal)
        {
            "other", "others", "otros", "autre", "autres", "andere", "altro", "altri", "altri generi", "misc", "misc.", "miscellaneous", "various", "vari", "whatever",
            "unknown", "unknown genre", "genre unknown", "sconosciuto", "genere sconosciuto", "genre", "genere", "none", "nessuno", "no genre", "n/a", "undefined", "default", "blank",
            "unclassifiable", "general unclassifiable", "senza genere"
        };

        /// <summary>Parole diverse per la stessa cosa. Confrontate senza accenti, spazi e trattini.</summary>
        private static readonly Dictionary<string, string> Synonyms = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["alt"] = "alternative", ["altern"] = "alternative", ["alternativa"] = "alternative", ["alternativo"] = "alternative",
            ["psychadelic"] = "psychedelic", ["psichedelico"] = "psychedelic", ["psichedelica"] = "psychedelic", ["prog"] = "progressive", ["progressivo"] = "progressive",
            ["elettronica"] = "electronic", ["electronica"] = "electronic", ["elettronico"] = "electronic", ["classica"] = "classical", ["indi"] = "indie",
            ["colonna sonora"] = "soundtrack", ["colonne sonore"] = "soundtrack", ["ost"] = "soundtrack", ["italiana"] = "italian", ["italiano"] = "italian", ["italia"] = "italian"
        };

        /// <summary>Il campo è riempito, ma non dice niente: "Other", "Sconosciuto", un numero.</summary>
        public static bool IsMeaningless(string genre)
        {
            string text = Text.Fold(genre);
            return Empty.Contains(text) || !text.Any(char.IsLetter);
        }

        /// <summary>"Folk/Rock, Pop" sono tre generi.</summary>
        public static IEnumerable<string> Split(string genre) =>
            genre.Split(Separators, StringSplitOptions.RemoveEmptyEntries).Select(part => part.Trim()).Where(part => part.Length > 0);

        /// <summary>Le parole che lo compongono: "Alt. Rock" è "alternative" e "rock".</summary>
        public static IEnumerable<string> Words(string genre)
        {
            string text = Text.Fold(genre);
            if (Synonyms.TryGetValue(text, out string whole)) return new[] { whole };
            text = Regex.Replace(text, @"^(alt(ern)?)\.?(?=rock|metal)", "alternative ");
            return Regex.Split(text, @"[^\p{L}\p{N}&]+").Where(word => word.Length > 0).Select(word => Synonyms.TryGetValue(word, out string same) ? same : word);
        }

        /// <summary>Uguale per tutti i modi di scrivere lo stesso genere: "Post-Rock", "post rock", "PostRock".</summary>
        public static string Key(string genre) => string.Concat(Words(genre));
    }
}
