using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Moosek.Online
{
    internal sealed class LyricLine
    {
        public TimeSpan Time { get; }
        public string Text { get; }
        public LyricLine(TimeSpan time, string text) { Time = time; Text = text; }
    }

    internal enum LyricsState { Found, Instrumental, NotFound }

    internal sealed class Lyrics
    {
        public static readonly Lyrics Instrumental = new Lyrics { State = LyricsState.Instrumental };
        public static readonly Lyrics NotFound = new Lyrics { State = LyricsState.NotFound };

        public LyricsState State { get; private set; }
        /// <summary>Ogni riga ha il momento in cui viene cantata.</summary>
        public bool IsSynced { get; set; }
        public IReadOnlyList<LyricLine> Lines { get; set; } = new LyricLine[0];

        /// <summary>L'indice della riga cantata in questo istante; -1 prima della prima.</summary>
        public int LineAt(TimeSpan position)
        {
            int low = 0, high = Lines.Count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (Lines[middle].Time <= position) low = middle + 1; else high = middle;
            }
            return low - 1;
        }
    }

    /// <summary>Il formato LRC: una riga di testo preceduta da uno o più [minuti:secondi].</summary>
    internal static class Lrc
    {
        private static readonly Regex Stamp = new Regex(@"\G\s*\[([0-9]{1,3}):([0-9]{1,2})(?:[.:]([0-9]{1,3}))?\]", RegexOptions.CultureInvariant);
        private static readonly Regex WordStamp = new Regex(@"\s*<[0-9]{1,3}:[0-9]{1,2}(?:[.:][0-9]{1,3})?>\s*", RegexOptions.CultureInvariant);
        private static readonly Regex Offset = new Regex(@"\[offset:\s*([+-]?[0-9]{1,7})[0-9]*\s*\]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static Lyrics Parse(string text)
        {
            var rows = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Select(r => r.Trim()).ToList();
            var offset = Offset.Match(text);
            double shift = offset.Success ? double.Parse(offset.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
            var timed = new List<LyricLine>();
            foreach (string row in rows)
            {
                var times = new List<double>();
                int at = 0;
                for (var match = Stamp.Match(row); match.Success; match = Stamp.Match(row, at))
                {
                    string fraction = match.Groups[3].Value;
                    double milliseconds = fraction.Length == 0 ? 0 : int.Parse(fraction, CultureInfo.InvariantCulture) * Math.Pow(10, 3 - fraction.Length);
                    times.Add(int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) * 60000.0 + int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) * 1000.0 + milliseconds);
                    at = match.Index + match.Length;
                }
                if (times.Count == 0) continue;
                string words = WordStamp.Replace(row.Substring(at), " ").Trim();
                foreach (double time in times) timed.Add(new LyricLine(TimeSpan.FromMilliseconds(Math.Max(0, time - shift)), words));
            }
            if (timed.Count > 0) return new Lyrics { IsSynced = true, Lines = timed.OrderBy(l => l.Time).ToList() };

            while (rows.Count > 0 && rows[rows.Count - 1].Length == 0) rows.RemoveAt(rows.Count - 1);
            while (rows.Count > 0 && rows[0].Length == 0) rows.RemoveAt(0);
            return new Lyrics { Lines = rows.Select(r => new LyricLine(TimeSpan.Zero, r)).ToList() };
        }
    }
}
