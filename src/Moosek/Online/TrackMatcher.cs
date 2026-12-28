using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Moosek.Library;

namespace Moosek.Online
{
    /// <summary>
    /// Decide quanto una risposta somiglia al brano cercato. È prudente: segna come sicure solo le corrispondenze in cui
    /// titolo, artista e durata vanno d'accordo, perché quelle si possono scrivere nei file senza chiedere.
    /// </summary>
    internal static class TrackMatcher
    {
        private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        private static readonly Regex Versions = new Regex(@"\b(live|dal vivo|remix|rmx|mix|acoustic|acustic[oa]|unplugged|demo|instrumental|strumentale|a ?cappella|reprise|session|orchestral|edit)\b", Options);
        private static readonly Regex Imitations = new Regex(@"karaoke|tribute|tributo|made famous|in the style of|originally performed|cover version|lullaby|8.?bit|ringtone|suoneria", Options);
        private static readonly Regex Collections = new Regex(@"greatest hits|best of|the best|\bhits\b|collection|anthology|antologia|raccolta|il meglio|essential|compilation|now that|platinum|soundtrack|\b\d{2,3} (hits|canzoni|successi)|\bgold\b|playlist|grandi successi", Options);
        private static readonly Regex Editions = new Regex(@"deluxe|expanded|anniversary|edition|remaster|bonus", Options);

        public static List<Candidate> Rank(Wanted wanted, IEnumerable<Candidate> candidates)
        {
            var scored = candidates.Select(c => Score(wanted, c)).ToList();
            return scored.OrderByDescending(c => Math.Round(c.Score, 2) + AlbumPreference(wanted, c)).ThenBy(c => c.Year == 0 ? int.MaxValue : c.Year).ToList();
        }

        public static Candidate Score(Wanted wanted, Candidate found)
        {
            string title = FileNameParser.CleanTitle(wanted.Title), foundTitle = FileNameParser.CleanTitle(found.Title);
            double titleScore = Likeness(title, foundTitle);
            double artistScore;
            bool artistKnown = wanted.Artist.Length > 0;
            if (artistKnown) artistScore = ArtistLikeness(wanted.Artist, found.Artist);
            else
            {
                // Senza etichetta l'artista può stare nel nome della cartella, o mescolato al titolo.
                double folder = wanted.FolderHints.Select(h => Likeness(h, found.Artist)).DefaultIfEmpty(0).Max();
                double mixed = Likeness(title, found.Artist + " " + foundTitle);
                if (folder > 0.85) { artistScore = folder; artistKnown = true; }
                else if (mixed > titleScore) { titleScore = mixed; artistScore = 0.8; }
                else artistScore = 0.5;
            }

            double gap = wanted.Duration > TimeSpan.Zero && found.Duration > TimeSpan.Zero ? Math.Abs((wanted.Duration - found.Duration).TotalSeconds) : -1;
            double durationScore = gap < 0 ? 0.6 : gap <= 3 ? 1 : gap <= 7 ? 0.85 : gap <= 15 ? 0.5 : gap <= 30 ? 0.2 : 0;

            double score = 0.45 * titleScore + 0.35 * artistScore + 0.2 * durationScore;
            if (titleScore < 0.6 || artistScore < 0.45) score *= 0.6;

            string wantedVersion = VersionOf(wanted.Title + " " + wanted.Album), foundVersion = VersionOf(found.Title);
            bool sameVersion = foundVersion.Length == 0 ? VersionOf(wanted.Title).Length == 0 : wantedVersion.Contains(foundVersion);
            if (!sameVersion) score -= 0.15;
            bool imitation = Imitations.IsMatch(found.Title + " " + found.Artist + " " + found.Album) && !Imitations.IsMatch(wanted.Title + " " + wanted.Artist + " " + wanted.Album);
            if (imitation) score -= 0.4;

            found.Score = Math.Max(0, Math.Min(1, score));
            found.IsSafe = artistKnown && sameVersion && !imitation && titleScore >= 0.85 && artistScore >= 0.85 && gap >= 0 && gap <= 6 && found.Score >= 0.85;
            return found;
        }

        /// <summary>Tra dischi che contengono lo stesso brano: quello già scritto nelle etichette, poi l'originale, poi le raccolte; per ultimi i dal vivo, se il brano non lo è.</summary>
        private static double AlbumPreference(Wanted wanted, Candidate found)
        {
            if (wanted.Album.Length > 0) return 0.3 * Likeness(wanted.Album, found.Album);
            double folder = wanted.FolderHints.Length > 0 && Likeness(wanted.FolderHints[0], found.Album) > 0.85 ? 0.3 : 0;
            bool otherVersion = VersionOf(found.Album).Length > 0 && VersionOf(wanted.Title).Length == 0;
            return folder - (otherVersion ? 0.08 : 0) - (Collections.IsMatch(found.Album) ? 0.06 : 0) - (Editions.IsMatch(found.Album) ? 0.02 : 0);
        }

        public static double AlbumScore(string artist, string album, Candidate found)
        {
            string clean = Regex.Replace(found.Album, @"\s*[\(\[][^\)\]]*[\)\]]", "");
            double title = Math.Max(Likeness(album, found.Album), Likeness(album, clean) - 0.02);
            double by = artist.Length == 0 || artist == Catalog.VariousArtists ? 0.75 : ArtistLikeness(artist, found.Artist);
            return 0.6 * title + 0.4 * by - (Imitations.IsMatch(found.Album + " " + found.Artist) && !Imitations.IsMatch(album) ? 0.4 : 0);
        }

        /// <summary>"Queen &amp; David Bowie" e "Queen" sono compatibili: basta che uno degli artisti coincida.</summary>
        internal static double ArtistLikeness(string a, string b)
        {
            double whole = Likeness(Text.MainArtist(a), Text.MainArtist(b));
            if (whole > 0.9) return whole;
            string[] Parts(string s) => Regex.Split(s, @"\s*(?:[,;/&+]|\bfeat\.?|\bft\.?|\bfeaturing\b|\band\b|\bcon\b|\be\b|\bx\b|\bvs\.?)\s*", Options).Where(p => p.Length > 1).ToArray();
            double best = 0;
            foreach (string x in Parts(a)) foreach (string y in Parts(b)) best = Math.Max(best, Likeness(x, y));
            return Math.Max(whole, best * 0.95);
        }

        private static string VersionOf(string title)
        {
            var match = Versions.Match(title);
            return match.Success ? Text.Fold(match.Value) : "";
        }

        /// <summary>Da 0 a 1: errori di battitura, parole in ordine diverso e punteggiatura contano poco.</summary>
        public static double Likeness(string a, string b)
        {
            a = Plain(a);
            b = Plain(b);
            if (a.Length == 0 || b.Length == 0) return 0;
            if (a == b) return 1;
            double edits = 1 - Distance(a, b) / (double)Math.Max(a.Length, b.Length);
            var x = new HashSet<string>(a.Split(' '));
            var y = new HashSet<string>(b.Split(' '));
            double shared = x.Count(y.Contains) / (double)Math.Max(x.Count, y.Count);
            return Math.Max(edits, shared * 0.97);
        }

        private static string Plain(string text)
        {
            var plain = new StringBuilder();
            foreach (char c in Text.Fold(text.Replace("&", " and ")))
            {
                if (char.IsLetterOrDigit(c)) plain.Append(c);
                else if (c == '\'' || c == '.') continue; // "don't" come "dont", "P.F.M." come "PFM"
                else if (plain.Length > 0 && plain[plain.Length - 1] != ' ') plain.Append(' ');
            }
            string result = plain.ToString().Trim();
            return result.StartsWith("the ", StringComparison.Ordinal) && result.Length > 4 ? result.Substring(4) : result;
        }

        private static int Distance(string a, string b)
        {
            var row = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) row[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                int diagonal = row[0];
                row[0] = i;
                for (int j = 1; j <= b.Length; j++)
                {
                    int above = row[j];
                    row[j] = Math.Min(Math.Min(above, row[j - 1]) + 1, diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
                    diagonal = above;
                }
            }
            return row[b.Length];
        }
    }
}
