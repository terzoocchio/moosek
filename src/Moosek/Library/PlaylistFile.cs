using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace Moosek.Library
{
    /// <summary>Legge M3U, M3U8, PLS e WPL; scrive M3U8, che tutti i lettori capiscono.</summary>
    internal static class PlaylistFile
    {
        private static readonly Regex PlsEntry = new Regex(@"^File([0-9]{1,9})\s*=\s*(.+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static bool IsPlaylist(string path)
        {
            string extension = Path.GetExtension(path).ToLowerInvariant();
            return extension == ".m3u" || extension == ".m3u8" || extension == ".pls" || extension == ".wpl";
        }

        public static List<string> Read(string path) => Read(path, out _, out _, out _);

        /// <param name="path">Il file della playlist.</param>
        /// <param name="name">Il nome scritto dentro il file, se c'è.</param>
        /// <param name="origin">Il file di cui è la copia, se l'ha fatta Moosek.</param>
        /// <param name="rules">Le regole con cui si compila, se ne ha.</param>
        public static List<string> Read(string path, out string name, out string origin, out string rules)
        {
            string text = Decode(File.ReadAllBytes(path));
            name = Header(text, "#PLAYLIST:");
            origin = Header(text, OriginMark);
            rules = Header(text, RulesMark);
            return Parse(text, path);
        }

        private const string OriginMark = "#MOOSEK-DA:", RulesMark = "#MOOSEK-REGOLE:"; // per gli altri lettori, e per la 1.1, sono commenti

        private static string Header(string text, string mark)
        {
            int at = text.IndexOf(mark, StringComparison.OrdinalIgnoreCase);
            if (at < 0) return "";
            at += mark.Length;
            int end = text.IndexOfAny(new[] { '\r', '\n' }, at);
            return (end < 0 ? text.Substring(at) : text.Substring(at, end - at)).Trim();
        }

        /// <summary>I vecchi M3U sono nella codifica di Windows, quelli nuovi in UTF-8, spesso senza dirlo.</summary>
        private static string Decode(byte[] bytes)
        {
            try
            {
                int skip = bytes.Length > 2 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
                return new UTF8Encoding(false, true).GetString(bytes, skip, bytes.Length - skip);
            }
            catch (DecoderFallbackException) { return Encoding.GetEncoding(1252).GetString(bytes); }
        }

        internal static List<string> Parse(string text, string playlistPath)
        {
            string extension = Path.GetExtension(playlistPath).ToLowerInvariant();
            IEnumerable<string> entries;
            if (extension == ".wpl") entries = ParseWpl(text);
            else
            {
                var lines = text.Split('\n', '\r').Select(l => l.Trim()).Where(l => l.Length > 0);
                entries = extension == ".pls"
                    ? lines.Select(l => PlsEntry.Match(l)).Where(m => m.Success).OrderBy(m => int.Parse(m.Groups[1].Value)).Select(m => m.Groups[2].Value)
                    : lines.Where(l => l[0] != '#');
            }
            return entries.Select(e => Resolve(e.Trim(), playlistPath)).Where(p => p != null).Select(p => p!).ToList();
        }

        private static IEnumerable<string> ParseWpl(string text)
        {
            var found = new List<string>();
            try
            {
                using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
                while (reader.Read())
                    if (reader.NodeType == XmlNodeType.Element && reader.LocalName.Equals("media", StringComparison.OrdinalIgnoreCase) && reader.GetAttribute("src") is string source)
                        found.Add(source);
            }
            catch (XmlException) { } // si tiene quel che si è letto fin lì
            return found;
        }

        private static string? Resolve(string entry, string playlistPath)
        {
            try
            {
                if (entry.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return new Uri(entry).LocalPath;
                if (entry.Contains("://")) return null; // radio e altri indirizzi
#if MAC
                entry = entry.Replace('\\', '/'); // le playlist fatte su Windows
                if (entry.Length > 2 && entry[1] == ':') return null; // un disco di Windows, che qui non c'è
                return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(playlistPath)!, entry));
#else
                if (entry.Length > 0 && (entry[0] == '\\' || entry[0] == '/') && !entry.StartsWith(@"\\", StringComparison.Ordinal))
                    entry = Path.Combine(Path.GetPathRoot(playlistPath)!, entry.TrimStart('\\', '/'));
                return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(playlistPath)!, entry));
#endif
            }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException || e is UriFormatException) { return null; }
        }

        public static void Write(string path, IEnumerable<(string Path, Track? Track)> entries, string name = "", string origin = "", string rules = "")
        {
            var text = new StringBuilder("#EXTM3U\r\n");
            if (name.Length > 0) text.Append("#PLAYLIST:").Append(name).Append("\r\n");
            if (origin.Length > 0) text.Append(OriginMark).Append(origin).Append("\r\n");
            if (rules.Length > 0) text.Append(RulesMark).Append(rules).Append("\r\n");
            foreach (var (file, track) in entries)
            {
                if (track != null) text.Append("#EXTINF:").Append(track.DurationMs > 0 ? (track.DurationMs + 500) / 1000 : -1).Append(',').Append(track.Label.Replace('\n', ' ')).Append("\r\n");
                text.Append(file).Append("\r\n");
            }
            AtomicFile.Write(path, text.ToString());
        }

        /// <summary>Il nome della playlist come nome di file accettato da Windows.</summary>
        public static string SafeName(string name)
        {
            var text = new StringBuilder();
            foreach (char c in name.Trim())
                switch (c)
                {
                    case ':': text.Append(" -"); break;
                    case '/': case '\\': case '|': text.Append('-'); break;
                    case '?': case '*': case '"': case '<': case '>': break;
                    default: if (c >= ' ') text.Append(c); break;
                }
            string safe = text.ToString().Trim(' ', '.');
            if (safe.Length > 100) safe = safe.Substring(0, 100).Trim(' ', '.');
            if (safe.Length == 0) return "Playlist";
            return Regex.IsMatch(safe, @"^(con|prn|aux|nul|com\d|lpt\d)$", RegexOptions.IgnoreCase) ? safe + "_" : safe;
        }
    }
}
