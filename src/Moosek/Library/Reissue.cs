using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace Moosek.Library
{
    /// <summary>
    /// "(2011 Remaster)", "- Remastered 2009", "(Album Version)": dicono quale edizione vende un servizio online, non come si
    /// chiama la canzone. Il resto di una parentesi, come "Live" o "BBC Version", dice invece che è un'altra registrazione, e resta.
    /// </summary>
    internal static class Reissue
    {
        private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        private const string Year = @"(19|20)[0-9]{2}";
        private static readonly Regex Phrase = new Regex(
            @"\b((" + Year + @"|24[- ]bit)\s+)*(digital(ly)?\s+)?(re-?master\w*|rimasterizzat[oaie])(\s+(version|versione|edition|in))*(\s+(" + Year + @"|[0-9]{2}))?\b|\b" + Year + @"\s+master\b", Options);
        private static readonly Regex Usual = new Regex(@"^(the )?((explicit )?album version|versione (dell')?album|lp version)$", Options);
        private static readonly Regex Brackets = new Regex(@"\s*([\(\[])([^\(\)\[\]]*)([\)\]])", Options);
        private static readonly Regex Tail = new Regex(@"\s+-\s+([^-]+)$", Options);
        private static readonly Regex Parts = new Regex(@"\s*([;/,]|\s-\s)\s*", Options);

        /// <summary>Parla di una ristampa: di solito porta la data della ristampa, non quella del disco.</summary>
        public static bool Is(string text) => Phrase.IsMatch(text);

        public static string Strip(string text)
        {
            if (text.IndexOf('(') < 0 && text.IndexOf('[') < 0 && text.IndexOf('-') < 0 && text.IndexOf('–') < 0) return text.Trim() is string trimmed && trimmed.Length > 0 ? trimmed : text; // quasi sempre
            string clean = Brackets.Replace(text, m => Rest(m.Groups[2].Value) is string rest ? rest.Length == 0 ? "" : m.Value.Substring(0, m.Groups[2].Index - m.Index) + rest + m.Groups[3].Value : m.Value);
            clean = Tail.Replace(clean, m => Rest(m.Groups[1].Value) is string rest ? rest.Length == 0 ? "" : " - " + rest : m.Value).Trim();
            return clean.Length == 0 ? text : clean;
        }

        /// <returns>Ciò che resta di una parentesi, o null se non c'è niente da togliere.</returns>
        private static string? Rest(string inside)
        {
            if (Usual.IsMatch(inside.Trim())) return "";
            if (!Phrase.IsMatch(inside)) return null;
            var kept = Parts.Split(inside).Where((p, i) => i % 2 == 0).Select(p => Phrase.Replace(p, " ").Trim()).Where(p => p.Length > 0 && !Usual.IsMatch(p));
            return Regex.Replace(string.Join(", ", kept), @"\s+", " ");
        }
    }
}
