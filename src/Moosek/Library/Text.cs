using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Moosek.Library
{
    /// <summary>Confronti tra testi come li farebbe una persona.</summary>
    internal static class Text
    {
        private static readonly Regex Featuring = new Regex(@"\s*[\(\[]?\s*\b(feat\.?|ft\.?|featuring)\s.+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>Minuscole, senza accenti, spazi semplici, apostrofi e trattini uguali tra loro.</summary>
        public static string Fold(string text)
        {
            if (text.Length == 0) return "";
            bool plain = true, spaces = false, capitals = false;
            char before = ' ';
            foreach (char c in text)
            {
                if (c >= 0x80) { plain = false; break; }
                if (c < ' ' || c == ' ' && before == ' ') spaces = true;
                if (c >= 'A' && c <= 'Z') capitals = true;
                before = c;
            }
            if (plain && !spaces && before != ' ') // quasi sempre: al più c'è da togliere le maiuscole
            {
                if (!capitals) return text;
                var letters = text.ToCharArray();
                for (int i = 0; i < letters.Length; i++) if (letters[i] >= 'A' && letters[i] <= 'Z') letters[i] |= ' ';
                return new string(letters);
            }
            var result = new StringBuilder(text.Length);
            bool space = false;
            foreach (char c in plain ? text : text.Normalize(NormalizationForm.FormD))
            {
                if (c <= ' ' || c == 0xA0) { space = result.Length > 0; continue; }
                if (c >= 0x80 && CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                if (space) { result.Append(' '); space = false; }
                if (c < 0x80) { result.Append(c >= 'A' && c <= 'Z' ? (char)(c | 0x20) : c); continue; }
                switch (c)
                {
                    case 'ß': result.Append("ss"); break;
                    case 'æ': case 'Æ': result.Append("ae"); break;
                    case 'œ': case 'Œ': result.Append("oe"); break;
                    case 'ø': case 'Ø': result.Append('o'); break;
                    case 'đ': case 'Đ': case 'ð': result.Append('d'); break;
                    case 'ł': case 'Ł': result.Append('l'); break;
                    case 'ı': result.Append('i'); break;
                    case '‘': case '’': case '´': case 'ʼ': result.Append('\''); break;
                    case '“': case '”': case '„': case '«': case '»': result.Append('"'); break;
                    case '‐': case '‑': case '–': case '—': result.Append('-'); break;
                    case '…': result.Append("..."); break;
                    default: result.Append(char.ToLowerInvariant(c)); break;
                }
            }
            return result.ToString();
        }

        /// <summary>Chiave per mettere in ordine: "The Beatles" sta sotto la B, la punteggiatura iniziale non conta.</summary>
        public static string SortKey(string text)
        {
            string key = Fold(text);
            if (key.StartsWith("the ", StringComparison.Ordinal) && key.Length > 4) key = key.Substring(4);
            int start = 0;
            while (start < key.Length && !char.IsLetterOrDigit(key[start])) start++;
            return start == 0 || start == key.Length ? key : key.Substring(start);
        }

        public static string MainArtist(string artist)
        {
            if (artist.IndexOf('f') < 0 && artist.IndexOf('F') < 0) return artist; // i casi facili non devono costare
            if (artist.IndexOf("ft", StringComparison.OrdinalIgnoreCase) < 0 && artist.IndexOf("feat", StringComparison.OrdinalIgnoreCase) < 0) return artist;
            string main = Featuring.Replace(artist, "");
            return main.Length == 0 ? artist : main;
        }

        public static string Duration(TimeSpan time)
        {
            long seconds = (long)Math.Max(0, Math.Floor(time.TotalSeconds));
            return seconds >= 3600
                ? $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}"
                : $"{seconds / 60}:{seconds % 60:00}";
        }

        /// <summary>"1 brano", "1.240 brani".</summary>
        public static string Count(int n, string one, string many) => (n == 1 ? "1 " + one : n.ToString("N0", Italian) + " " + many);

        /// <summary>"3 minuti", "2 ore e 14 minuti".</summary>
        public static string LongDuration(TimeSpan time)
        {
            int minutes = (int)Math.Round(time.TotalMinutes);
            if (minutes < 1) return "meno di un minuto";
            if (minutes < 60) return Count(minutes, "minuto", "minuti");
            int hours = minutes / 60;
            minutes %= 60;
            return Count(hours, "ora", "ore") + (minutes == 0 || hours >= 24 ? "" : " e " + Count(minutes, "minuto", "minuti"));
        }

        public static readonly CultureInfo Italian = CultureInfo.GetCultureInfo("it-IT");
    }
}
