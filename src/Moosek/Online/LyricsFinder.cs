using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Moosek.Library;
using Moosek.Tags;

namespace Moosek.Online
{
    /// <summary>
    /// Il testo di un brano. Prima ciò che l'utente ha già (quello scritto in Moosek, il file .lrc, le etichette), poi la
    /// copia locale, poi LRCLIB. Il testo semplice trovato nelle etichette vale solo se online non ce n'è uno.
    /// </summary>
    internal sealed class LyricsFinder
    {
        private static readonly TimeSpan RetryAfter = TimeSpan.FromDays(7);
        private readonly Func<IWeb> _web;
        private readonly string _cache;
        private readonly Func<string, string?> _written;

        /// <param name="web">Chiesta solo se il testo non è già in casa.</param>
        /// <param name="cacheFolder">Dove tenere ciò che si è trovato.</param>
        /// <param name="written">Il testo che l'utente ha scritto in Moosek per un file; nullo se non l'ha mai fatto.</param>
        public LyricsFinder(Func<IWeb> web, string cacheFolder, Func<string, string?>? written = null)
        {
            _web = web;
            _cache = cacheFolder;
            _written = written ?? (_ => null);
        }

        /// <param name="track">Il brano.</param>
        /// <param name="online">Falso se l'utente ha disattivato la ricerca su internet.</param>
        /// <param name="cancel">Per interrompere.</param>
        /// <param name="again">Ignora ciò che si era trovato (o non trovato) in passato.</param>
        /// <exception cref="OnlineException">Serviva internet e non ha risposto.</exception>
        public async Task<Lyrics> Find(Track track, bool online, CancellationToken cancel, bool again = false)
        {
            var (title, artist, seconds) = Song(track);
            var (own, plain) = await Task.Run(() => Local(track), cancel).ConfigureAwait(false);
            if (own != null) return Lrc.Parse(own);
            var fallback = plain == null ? Lyrics.NotFound : Lrc.Parse(plain);
            if (title.Length == 0) return fallback;

            string key = KeyOf(title, artist, seconds);
            Lyrics Answer(string? text) => text == null ? fallback : text.Length == 0 ? Lyrics.Instrumental : Lrc.Parse(text);
            if (!again && Cached(key, out string? saved)) return Answer(saved);
            if (!online) return fallback;

            try
            {
                string? text = await Download(FileNameParser.CleanTitle(title), artist, track.Album, seconds, cancel).ConfigureAwait(false);
                Remember(key, text);
                return Answer(text);
            }
            catch (OnlineException) when (fallback.State == LyricsState.Found && fallback.Lines.Count > 0) { return fallback; }
        }

        /// <summary>Il testo che si vede adesso, com'è scritto: è quello che l'utente vuole correggere. Non cerca online.</summary>
        public string Shown(Track track)
        {
            var (own, plain) = Local(track);
            var (title, artist, seconds) = Song(track);
            return own ?? (title.Length > 0 && Cached(KeyOf(title, artist, seconds), out string? saved) ? saved : null) ?? plain ?? "";
        }

        private static (string Title, string Artist, double Seconds) Song(Track track) =>
            (track.Title.Length > 0 ? track.Title : track.Guess.Title ?? "", Text.MainArtist(track.KnownArtist), Math.Round(track.Duration.TotalSeconds));

        private string KeyOf(string title, string artist, double seconds) => Path.Combine(_cache, StableHash.Of(Text.Fold(artist) + "\n" + Text.Fold(title) + "\n" + seconds));

        /// <summary>Ciò che l'utente ha già. Il primo testo vale più di quello che si trova online, il secondo meno.</summary>
        private (string? Own, string? Plain) Local(Track track)
        {
            bool inCloud = !track.TagsRead && track.Size > 0; // leggerlo lo scaricherebbe
            var (synced, plain) = inCloud ? default : TagReader.ReadLyrics(track.Path);
            // Scritto in Moosek: vince su tutto. Se però un altro programma ha poi cambiato le etichette, vale il file.
            if (_written(track.Path) is string mine && (!TagWriter.CanWrite(track.Path) || Plain(mine) == Plain(plain ?? "")))
                return mine.Length > 0 ? (mine, (string?)null) : default;
            try
            {
                string beside = Path.ChangeExtension(track.Path, ".lrc");
                if (File.Exists(beside) && ReadText(beside) is string text && Lrc.Parse(text).Lines.Count > 0) return (text, null);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { }
            if (synced != null) return (synced, null);
            if (plain == null) return default;
            return Lrc.Parse(plain).IsSynced ? (plain, (string?)null) : ((string?)null, plain);
        }

        private static string Plain(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').Trim();

        private static string ReadText(string path)
        {
            var bytes = File.ReadAllBytes(path);
            try { return new System.Text.UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF'); }
            catch (System.Text.DecoderFallbackException) { return System.Text.Encoding.GetEncoding(1252).GetString(bytes); }
        }

        /// <returns>Il testo; vuoto se il brano è strumentale; null se non si trova.</returns>
        private async Task<string?> Download(string title, string artist, string album, double seconds, CancellationToken cancel)
        {
            if (artist.Length > 0 && seconds > 0)
            {
                string exact = $"https://lrclib.net/api/get?artist_name={WebText.Escape(artist)}&track_name={WebText.Escape(title)}&album_name={WebText.Escape(album)}&duration={seconds:0}";
                var reply = await _web().GetJson(exact, cancel).ConfigureAwait(false);
                if (reply["instrumental"].True) return "";
                if (reply["syncedLyrics"].Text.Length > 0) return reply["syncedLyrics"].Text;
                if (reply["plainLyrics"].Text.Length > 0) return reply["plainLyrics"].Text;
            }
            var list = await _web().GetJson($"https://lrclib.net/api/search?track_name={WebText.Escape(title)}" + (artist.Length > 0 ? "&artist_name=" + WebText.Escape(artist) : ""), cancel).ConfigureAwait(false);
            var matches = list.Items
                .Where(i => TrackMatcher.Likeness(title, FileNameParser.CleanTitle(i["trackName"].Text)) > 0.85 && (artist.Length == 0 || TrackMatcher.ArtistLikeness(artist, i["artistName"].Text) > 0.8))
                .Select(i => (Item: i, Gap: seconds > 0 ? Math.Abs(i["duration"].Number - seconds) : 0)).OrderBy(i => i.Gap).ToList();
            foreach (var (item, gap) in matches) // i tempi valgono solo per la stessa registrazione
                if (gap <= 3 && item["syncedLyrics"].Text.Length > 0) return item["syncedLyrics"].Text;
            foreach (var (item, gap) in matches)
                if (artist.Length > 0 && item["plainLyrics"].Text.Length > 0) return item["plainLyrics"].Text;
            return matches.Any(m => m.Item["instrumental"].True && m.Gap <= 3) ? "" : null;
        }

        /// <summary>Se la ricerca è già stata fatta ne ridà l'esito, scritto come lo restituisce <see cref="Download"/>.</summary>
        private static bool Cached(string key, out string? text)
        {
            text = null;
            try
            {
                if (File.Exists(key + ".lrc")) { text = File.ReadAllText(key + ".lrc"); return true; }
                if (File.Exists(key + ".strumentale")) { text = ""; return true; }
                return File.Exists(key + ".assente") && DateTime.UtcNow - File.GetLastWriteTimeUtc(key + ".assente") < RetryAfter;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; }
        }

        private static void Remember(string key, string? text)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(key)!);
                foreach (string old in new[] { ".lrc", ".strumentale", ".assente" }) File.Delete(key + old);
                AtomicFile.Write(key + (text == null ? ".assente" : text.Length == 0 ? ".strumentale" : ".lrc"), text ?? "");
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } // è solo una copia
        }
    }
}
