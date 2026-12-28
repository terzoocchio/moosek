using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Moosek.Library
{
    /// <summary>"Artista sconosciuto", "Track 3", "-": parole messe lì da un programma per non lasciare il campo vuoto. È come se non ci fossero.</summary>
    internal static class Placeholder
    {
        private static readonly HashSet<string> Anything = new HashSet<string>(StringComparer.Ordinal) { "unknown", "<unknown>", "sconosciuto", "sconosciuta", "n/a", "none", "null", "undefined", "no title", "nessun titolo" };
        private static readonly HashSet<string> Artists = new HashSet<string>(StringComparer.Ordinal) { "artista sconosciuto", "artisti sconosciuti", "unknown artist", "unknown artists", "no artist", "nessun artista" };
        private static readonly HashSet<string> Albums = new HashSet<string>(StringComparer.Ordinal) { "album sconosciuto", "unknown album", "no album", "nessun album", "unknown title" };
        private static readonly Regex Numbered = new Regex(@"^(audio ?track|track|traccia|pista|titolo|title|brano) ?[-#]? ?[0-9]+$", RegexOptions.CultureInvariant);

        public static bool IsTitle(string text) => Is(text, null) || text.Length < 20 && text.Any(char.IsDigit) && Numbered.IsMatch(Text.Fold(text));
        public static bool IsArtist(string text) => Is(text, Artists);
        public static bool IsAlbum(string text) => Is(text, Albums);

        private static bool Is(string text, HashSet<string>? own)
        {
            if (text.Length == 0) return true;
            if (text.Length > 24) return false;
            if (text.Trim(' ', '-', '_', '?', '.').Length == 0) return true;
            string key = Text.Fold(text);
            return Anything.Contains(key) || own != null && own.Contains(key);
        }
    }
}
