using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Moosek.Library
{
    /// <summary>Quel che si può capire dal solo nome di un file.</summary>
    internal struct NameGuess
    {
        public string? Artist, Album, Title;
        public int Number;
    }

    internal static class FileNameParser
    {
        // Le cifre sono sempre [0-9]: per le espressioni regolari \d comprende anche quelle arabe o indiane, che int.Parse rifiuta.
        private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        private const string Junk = @"official|ufficiale|video|audio|lyrics?|testo|\bh[dq]\b|\b4k\b|[0-9]+\s*k(bps|bit|b\b)|\bmp3\b|visuali[sz]er|clip|sottotitol|subtitul|\bm/?v\b|high quality|full song|explicit";
        private const string Keep = @"mix|live|acusti|acoustic|unplugged|demo|cover|karaoke|instrumental|strumentale";

        private static readonly Regex Brackets = new Regex(@"\s*[\(\[\{]([^\)\]\}]*)[\)\]\}]", Options);
        private static readonly Regex JunkInside = new Regex(Junk, Options);
        private static readonly Regex KeepInside = new Regex(Keep, Options);
        private static readonly Regex JunkTail = new Regex(@"\s+(h[dq]|4k|official (music )?(video|audio)|(video|videoclip) ufficiale|official|lyrics?|con testo)$", Options);
        private static readonly Regex Website = new Regex(@"\bwww\.\S+|[\(\[][^\)\]]*\.(com|it|net|org|ru|me|to|biz|info)[\)\]]", Options);
        private static readonly Regex YouTubeId = new Regex(@"(?:-|\s*\[)([A-Za-z0-9_-]{11})\]?$", RegexOptions.CultureInvariant);
        private static readonly Regex CopyNumber = new Regex(@"\s*\([0-9]{1,2}\)$", Options);
        private static readonly Regex Separator = new Regex(@"\s+-+\s+|^-+\s+|\s+-+$", Options);
        private static readonly Regex NumberOnly = new Regex(@"^([0-9]{1,2}|0[0-9]{2})$", Options);
        private static readonly Regex NumberDot = new Regex(@"^([0-9]{1,3})\s*[\.\)\]]\s*(?=[^0-9])(.+)$", Options);
        private static readonly Regex NumberDisc = new Regex(@"^[\(\[]?[0-9]-([0-9]{2})[\)\]]?\s+(.+)$", Options);
        private static readonly Regex NumberZero = new Regex(@"^(0[0-9]{1,2})[\s-]+(?=[^0-9])(.+)$", Options);
        private static readonly Regex Generic = new Regex(@"^(audio ?track|track|traccia|pista|titolo|title|audio|untitled|senza titolo|registrazione|recording|new recording|brano)?\s*[-#]?\s*([0-9]*)$", Options);
        private static readonly Regex Version = new Regex(@"\b(live|remix|mix|version|versione|edit|remaster(ed)?|acoustic|acustic[oa]|unplugged|feat\.?|ft\.?|cover|demo|bonus)\b", Options);

        private static readonly Regex NoiseBrackets = new Regex(@"\s*[\(\[][^\)\]]*(remaster|\bfeat\b|\bft\b|featuring|radio edit|album version|single version|bonus track|explicit|original mix)[^\)\]]*[\)\]]", Options);
        private static readonly Regex NoiseTail = new Regex(@"\s+-\s+([^-]*remaster[^-]*|radio edit|single version|album version|mono|stereo|bonus track)$|\s+(feat\.?|ft\.?|featuring)\s.+$", Options);

        public static NameGuess Parse(string name)
        {
            var guess = new NameGuess();
            string text = name.Replace('_', ' ').Replace('–', '-').Replace('—', '-').Trim();
            text = Website.Replace(text, "").Trim();
            var id = YouTubeId.Match(text);
            if (id.Success && LooksLikeId(id.Groups[1].Value)) text = text.Substring(0, id.Index);
            text = StripJunk(CopyNumber.Replace(text.Trim(), ""));

            var parts = Separator.Split(text).Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
            if (parts.Count == 0) return guess;

            if (parts.Count > 1 && NumberOnly.IsMatch(parts[0]))
            {
                guess.Number = int.Parse(parts[0]);
                parts.RemoveAt(0);
            }
            else
                foreach (var pattern in new[] { NumberDisc, NumberDot, NumberZero })
                {
                    var match = pattern.Match(parts[0]);
                    if (!match.Success) continue;
                    guess.Number = int.Parse(match.Groups[1].Value);
                    parts[0] = match.Groups[2].Value.Trim();
                    break;
                }

            if (parts.Count == 1)
            {
                var generic = Generic.Match(parts[0]);
                if (generic.Success && (generic.Groups[1].Success || generic.Groups[2].Length < 3))
                {
                    if (guess.Number == 0) int.TryParse(generic.Groups[2].Value, out guess.Number);
                    return guess;
                }
                guess.Title = parts[0];
                return guess;
            }

            guess.Artist = parts[0];
            int number = guess.Number == 0 ? parts.FindIndex(1, NumberOnly.IsMatch) : -1;
            if (number > 0 && number < parts.Count - 1)
            {
                guess.Number = int.Parse(parts[number]);
                if (number > 1) guess.Album = string.Join(" - ", parts.Skip(1).Take(number - 1));
                guess.Title = string.Join(" - ", parts.Skip(number + 1));
            }
            else if (parts.Count == 3 && !Version.IsMatch(parts[2]))
            {
                guess.Album = parts[1];
                guess.Title = parts[2];
            }
            else guess.Title = string.Join(" - ", parts.Skip(1));
            return guess;
        }

        /// <summary>Il titolo come lo conoscono i servizi online: senza "Official Video", "Remastered", "feat."</summary>
        public static string CleanTitle(string title)
        {
            string text = StripJunk(title.Trim());
            text = NoiseBrackets.Replace(text, "");
            text = NoiseTail.Replace(text, "").Trim();
            return text.Length == 0 ? title.Trim() : text;
        }

        private static string StripJunk(string text)
        {
            string clean = Brackets.Replace(text, m => JunkInside.IsMatch(m.Groups[1].Value) && !KeepInside.IsMatch(m.Groups[1].Value) ? "" : m.Value);
            string before;
            do { before = clean; clean = JunkTail.Replace(clean, "").Trim(); } while (clean != before);
            return clean.Length == 0 ? text : clean;
        }

        private static bool LooksLikeId(string id)
        {
            for (int i = 0; i < id.Length; i++)
                if (char.IsDigit(id[i]) || id[i] == '_' || i > 0 && char.IsUpper(id[i]) && char.IsLower(id[i - 1])) return true;
            return false;
        }
    }
}
