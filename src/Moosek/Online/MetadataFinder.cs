using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Moosek.Library;

namespace Moosek.Online
{
    /// <summary>Cerca titolo, album, anno e copertina su Deezer e iTunes, che non chiedono registrazione.</summary>
    internal sealed class MetadataFinder
    {
        private readonly IWeb _web;
        public MetadataFinder(IWeb web) => _web = web;

        /// <summary>Le proposte, dalla più probabile. Se un servizio cade risponde l'altro.</summary>
        /// <exception cref="OnlineException">Nessun servizio ha risposto.</exception>
        /// <param name="wanted">Il brano da cercare.</param>
        /// <param name="cancel">Per interrompere.</param>
        /// <param name="quick">Per i lavori in blocco: iTunes, che accetta poche richieste al minuto, si usa solo se Deezer non basta.</param>
        public async Task<List<Candidate>> Search(Wanted wanted, CancellationToken cancel, bool quick = false)
        {
            string title = FileNameParser.CleanTitle(wanted.Title), artist = Text.MainArtist(wanted.Artist);
            if (title.Length == 0 && wanted.FolderHints.Length == 0) return new List<Candidate>();
            var deezer = Deezer(title, artist, cancel);
            if (quick)
            {
                try
                {
                    var first = TrackMatcher.Rank(wanted, await deezer.ConfigureAwait(false));
                    if (first.Count > 0 && first[0].IsSafe) return first;
                }
                catch (OnlineException) { }
            }
            var answers = new[] { deezer, ITunes(title, artist, cancel) };
            var found = new List<Candidate>();
            OnlineException? error = null;
            int failed = 0;
            foreach (var answer in answers)
            {
                try { found.AddRange(await answer.ConfigureAwait(false)); }
                catch (OnlineException e) { error = e; failed++; }
            }
            if (failed == answers.Length) throw error!;
            return TrackMatcher.Rank(wanted, found).Where(c => c.Score > 0.35)
                .GroupBy(c => (Text.Fold(c.Title), Text.Fold(c.Artist), Text.Fold(c.Album))).Select(g => g.First()).Take(12).ToList();
        }

        private async Task<List<Candidate>> Deezer(string title, string artist, CancellationToken cancel)
        {
            string exact = artist.Length > 0 ? $"artist:\"{Quote(artist)}\" track:\"{Quote(title)}\"" : Quote(title);
            var found = Tracks(await DeezerJson("search?limit=15&q=" + WebText.Escape(exact), cancel).ConfigureAwait(false));
            if (found.Count == 0 && artist.Length > 0) // la ricerca per campi è rigida: un refuso basta a non trovare nulla
                found = Tracks(await DeezerJson("search?limit=15&q=" + WebText.Escape(Quote(artist + " " + title)), cancel).ConfigureAwait(false));
            return found;

            static List<Candidate> Tracks(Json reply) => reply["data"].Items.Select(t => new Candidate
            {
                Source = "Deezer", TrackId = (long)t["id"].Number, AlbumId = (long)t["album"]["id"].Number,
                Title = t["title"].Text, Artist = t["artist"]["name"].Text, Album = t["album"]["title"].Text, Duration = TimeSpan.FromSeconds(t["duration"].Number),
                CoverUrl = t["album"]["cover_xl"].Text, ThumbUrl = t["album"]["cover_medium"].Text
            }).Where(c => c.Title.Length > 0).ToList();
        }

        private async Task<Json> DeezerJson(string query, CancellationToken cancel)
        {
            for (int attempt = 0; ; attempt++)
            {
                var reply = await _web.GetJson("https://api.deezer.com/" + query, cancel).ConfigureAwait(false);
                if ((int)reply["error"]["code"].Number != 4) return reply; // 4: troppe richieste, detto con una risposta "riuscita"
                if (attempt == 2) throw new OnlineException("Deezer in questo momento non risponde.");
                await Task.Delay(3000, cancel).ConfigureAwait(false);
            }
        }

        private async Task<List<Candidate>> ITunes(string title, string artist, CancellationToken cancel)
        {
            var reply = await _web.GetJson("https://itunes.apple.com/search?entity=song&country=IT&limit=15&term=" + WebText.Escape((artist + " " + title).Trim()), cancel).ConfigureAwait(false);
            return reply["results"].Items.Select(t => new Candidate
            {
                Source = "iTunes", TrackId = (long)t["trackId"].Number, Title = t["trackName"].Text, Artist = t["artistName"].Text, Album = t["collectionName"].Text,
                AlbumArtist = t["collectionArtistName"].Text.Length > 0 ? t["collectionArtistName"].Text : t["artistName"].Text,
                Genre = t["primaryGenreName"].Text, Year = YearOf(t["releaseDate"].Text), Number = (int)t["trackNumber"].Number, Disc = (int)t["discNumber"].Number,
                Duration = TimeSpan.FromMilliseconds(t["trackTimeMillis"].Number), CoverUrl = Artwork(t["artworkUrl100"].Text, 600), ThumbUrl = t["artworkUrl100"].Text
            }).Where(c => c.Title.Length > 0).ToList();
        }

        /// <summary>Deezer dà traccia, anno e genere solo con due richieste in più: si fanno per la proposta scelta.</summary>
        public async Task<Candidate> Complete(Candidate candidate, CancellationToken cancel)
        {
            if (candidate.Source != "Deezer" || candidate.Number > 0) return candidate;
            var track = DeezerJson("track/" + candidate.TrackId, cancel);
            var album = DeezerJson("album/" + candidate.AlbumId, cancel);
            var t = await track.ConfigureAwait(false);
            var a = await album.ConfigureAwait(false);
            candidate.Number = (int)t["track_position"].Number;
            candidate.Disc = (int)t["disk_number"].Number;
            int year = YearOf(t["release_date"].Text), albumYear = YearOf(a["release_date"].Text);
            candidate.Year = year == 0 ? albumYear : albumYear == 0 ? year : Math.Min(year, albumYear); // le ristampe portano la data della ristampa
            candidate.AlbumArtist = a["artist"]["name"].Text;
            candidate.Genre = a["genres"]["data"][0]["name"].Text;
            return candidate;
        }

        /// <summary>Copertine per un album, dalla più probabile.</summary>
        public async Task<List<Candidate>> Covers(string artist, string album, CancellationToken cancel, bool quick = false)
        {
            string by = artist == Catalog.VariousArtists ? "" : Text.MainArtist(artist);
            var found = new List<Candidate>();
            OnlineException? error = null;
            int failed = 0;
            try
            {
                string exact = by.Length > 0 ? $"artist:\"{Quote(by)}\" album:\"{Quote(album)}\"" : Quote(album);
                var reply = await DeezerJson("search/album?limit=12&q=" + WebText.Escape(exact), cancel).ConfigureAwait(false);
                if (!reply["data"].Items.Any() && by.Length > 0) reply = await DeezerJson("search/album?limit=12&q=" + WebText.Escape(Quote(by + " " + album)), cancel).ConfigureAwait(false);
                found.AddRange(reply["data"].Items.Select(a => new Candidate { Source = "Deezer", Album = a["title"].Text, Artist = a["artist"]["name"].Text, CoverUrl = a["cover_xl"].Text, ThumbUrl = a["cover_medium"].Text }));
            }
            catch (OnlineException e) { error = e; failed++; }
            Grade();
            if (!quick || !found.Any(c => c.IsSafe))
            {
                try
                {
                    var reply = await _web.GetJson("https://itunes.apple.com/search?entity=album&country=IT&limit=12&term=" + WebText.Escape((by + " " + album).Trim()), cancel).ConfigureAwait(false);
                    found.AddRange(reply["results"].Items.Select(a => new Candidate { Source = "iTunes", Album = a["collectionName"].Text, Artist = a["artistName"].Text, CoverUrl = Artwork(a["artworkUrl100"].Text, 1000), ThumbUrl = Artwork(a["artworkUrl100"].Text, 200) }));
                }
                catch (OnlineException e) { error = e; failed++; }
                Grade();
            }
            if (failed == 2 || failed == 1 && quick && found.Count == 0) throw error!;
            return found.Where(c => c.CoverUrl.StartsWith("https://", StringComparison.Ordinal) && c.Score > 0.5).OrderByDescending(c => c.Score).Take(12).ToList();

            void Grade()
            {
                foreach (var c in found)
                {
                    c.Score = TrackMatcher.AlbumScore(artist, album, c);
                    c.IsSafe = c.Score >= 0.9 && by.Length > 0;
                }
            }
        }

        public async Task<byte[]?> DownloadImage(string url, CancellationToken cancel)
        {
            if (!url.StartsWith("https://", StringComparison.Ordinal)) return null;
            var bytes = await _web.Get(url, cancel).ConfigureAwait(false);
            bool image = bytes != null && bytes.Length > 100 && (bytes[0] == 0xFF && bytes[1] == 0xD8 || bytes[0] == 0x89 && bytes[1] == 'P');
            return image ? bytes : null;
        }

        private static string Quote(string text) => text.Replace('"', ' ').Trim();
        private static string Artwork(string url, int size) => url.Replace("100x100bb", size + "x" + size + "bb");
        private static int YearOf(string date) => date.Length >= 4 && int.TryParse(date.Substring(0, 4), out int year) && year > 1000 ? year : 0;
    }
}
