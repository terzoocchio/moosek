using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Moosek.Library;

namespace Moosek.Online
{
    /// <summary>Cerca titolo, album, anno e copertina su Deezer e iTunes, che non chiedono registrazione.</summary>
    internal sealed class MetadataFinder
    {
        private readonly IWeb _web;
        private readonly Dictionary<string, List<Release>> _releases = new Dictionary<string, List<Release>>();
        private readonly SemaphoreSlim _askingYear = new SemaphoreSlim(1);
        private DateTime _yearsAgain;
        public MetadataFinder(IWeb web) => _web = web;

        /// <summary>Una delle uscite di un album.</summary>
        private sealed class Release
        {
            public long Id;
            public int Year;
            /// <summary>Le canzoni; null finché non è servito chiederle.</summary>
            public List<string>? Songs;
        }

        /// <summary>Le proposte, dalla più probabile. Se un servizio cade risponde l'altro.</summary>
        /// <exception cref="OnlineException">Nessun servizio ha risposto.</exception>
        /// <param name="wanted">Il brano da cercare.</param>
        /// <param name="cancel">Per interrompere.</param>
        /// <param name="quick">Per i lavori in blocco: iTunes, che accetta poche richieste al minuto, si usa solo se Deezer non basta.</param>
        public async Task<List<Candidate>> Search(Wanted wanted, CancellationToken cancel, bool quick = false)
        {
            string title = FileNameParser.CleanTitle(wanted.Title), artist = Text.MainArtist(wanted.Artist);
            if (title.Length == 0 && wanted.FolderHints.Length == 0) return new List<Candidate>();
            List<Candidate> Rank(IEnumerable<Candidate> all) => TrackMatcher.Rank(wanted, all.Select(c => Clean(c, keep: Reissue.Is(wanted.Title))));
            var deezer = Deezer(title, artist, cancel);
            if (quick)
            {
                try
                {
                    var first = Rank(await deezer.ConfigureAwait(false));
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
            return Rank(found).Where(c => c.Score > 0.35)
                .GroupBy(c => (Text.Fold(c.Title), Text.Fold(c.Artist), Text.Fold(c.Album))).Select(g => g.First()).Take(12).ToList();
        }

        /// <summary>Toglie le parole della ristampa, a meno che le abbia scritte l'utente.</summary>
        private static Candidate Clean(Candidate found, bool keep)
        {
            found.IsReissue |= Reissue.Is(found.Title) || Reissue.Is(found.Album);
            if (!keep) found.Title = Reissue.Strip(found.Title);
            found.Album = Reissue.Strip(found.Album);
            return found;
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
            var reply = await _web.GetJson("https://itunes.apple.com/search?entity=song&country=IT&lang=en_us&limit=15&term=" + WebText.Escape((artist + " " + title).Trim()), cancel).ConfigureAwait(false);
            return reply["results"].Items.Select(t => new Candidate
            {
                Source = "iTunes", TrackId = (long)t["trackId"].Number, Title = t["trackName"].Text, Artist = t["artistName"].Text, Album = t["collectionName"].Text,
                AlbumArtist = t["collectionArtistName"].Text.Length > 0 ? t["collectionArtistName"].Text : t["artistName"].Text,
                Genre = t["primaryGenreName"].Text == "Worldwide" ? "" : t["primaryGenreName"].Text, Year = YearOf(t["releaseDate"].Text), Number = (int)t["trackNumber"].Number, Disc = (int)t["discNumber"].Number,
                Duration = TimeSpan.FromMilliseconds(t["trackTimeMillis"].Number), CoverUrl = Artwork(t["artworkUrl100"].Text, 600), ThumbUrl = t["artworkUrl100"].Text
            }).Where(c => c.Title.Length > 0).ToList();
        }

        /// <summary>Ciò che costa altre richieste si chiede solo per la proposta scelta: a Deezer traccia e genere, a iTunes l'anno.</summary>
        /// <param name="candidate">La proposta da completare.</param>
        /// <param name="cancel">Per interrompere.</param>
        /// <param name="year">Serve anche l'anno.</param>
        public async Task<Candidate> Complete(Candidate candidate, CancellationToken cancel, bool year = true)
        {
            if (candidate.IsComplete) return candidate;
            if (candidate.Source == "Deezer")
            {
                var track = DeezerJson("track/" + candidate.TrackId, cancel);
                var album = DeezerJson("album/" + candidate.AlbumId, cancel);
                var t = await track.ConfigureAwait(false);
                var a = await album.ConfigureAwait(false);
                candidate.Number = (int)t["track_position"].Number;
                candidate.Disc = (int)t["disk_number"].Number;
                candidate.Year = Earliest(YearOf(t["release_date"].Text), YearOf(a["release_date"].Text));
                candidate.AlbumArtist = a["artist"]["name"].Text;
                candidate.Genre = a["genres"]["data"][0]["name"].Text;
            }
            if (year)
            {
                // Le date di Deezer sono spesso quelle della ristampa, e quelle di iTunes sono dei brani: conta quando è uscito l'album.
                int first = await FirstYear(candidate.AlbumArtist.Length > 0 ? candidate.AlbumArtist : candidate.Artist, candidate.Album, candidate.Title, cancel).ConfigureAwait(false);
                if (candidate.Source != "Deezer") candidate.Year = first > 0 ? first : candidate.Year;
                else candidate.Year = first > 0 ? Earliest(first, candidate.Year) : candidate.IsReissue ? 0 : candidate.Year;
            }
            candidate.IsComplete = true;
            return candidate;
        }

        private static int Earliest(int a, int b) => a == 0 ? b : b == 0 ? a : Math.Min(a, b);

        /// <summary>
        /// L'anno in cui l'album uscì la prima volta: iTunes lo conserva anche per le ristampe. Accetta poche richieste al minuto,
        /// perciò si chiede una volta per album; se non risponde lo si lascia in pace per un po'.
        /// </summary>
        /// <returns>Zero se non si sa.</returns>
        private async Task<int> FirstYear(string artist, string album, string title, CancellationToken cancel)
        {
            artist = Text.MainArtist(artist);
            string plain = WithoutEdition(album);
            if (plain.Length == 0 || artist.Length == 0) return 0;
            string key = Text.Fold(artist + "\n" + plain);
            await _askingYear.WaitAsync(cancel).ConfigureAwait(false);
            try
            {
                if (!_releases.TryGetValue(key, out var releases))
                {
                    if (DateTime.UtcNow < _yearsAgain) return 0;
                    var reply = await _web.GetJson("https://itunes.apple.com/search?entity=album&country=IT&limit=12&term=" + WebText.Escape(artist + " " + plain), cancel).ConfigureAwait(false);
                    _releases[key] = releases = reply["results"].Items
                        .Where(a => TrackMatcher.AlbumScore(artist, plain, new Candidate { Album = a["collectionName"].Text, Artist = a["artistName"].Text }) >= 0.95)
                        .Select(a => new Release { Id = (long)a["collectionId"].Number, Year = YearOf(a["releaseDate"].Text) }).Where(r => r.Year > 0).ToList();
                }
                // Un gruppo può dare il proprio nome a più di un disco: i Killing Joke nel 1980 e nel 2003. Quale sia lo dicono le canzoni.
                if (TrackMatcher.Likeness(artist, plain) > 0.95 && releases.Select(r => r.Year).Distinct().Skip(1).Any())
                {
                    if (releases[0].Songs == null)
                    {
                        if (DateTime.UtcNow < _yearsAgain) return 0;
                        var reply = await _web.GetJson("https://itunes.apple.com/lookup?id=" + string.Join(",", releases.Select(r => r.Id)) + "&entity=song&country=IT&limit=200", cancel).ConfigureAwait(false);
                        var songs = reply["results"].Items.Where(s => s["trackName"].Text.Length > 0).ToLookup(s => (long)s["collectionId"].Number, s => FileNameParser.CleanTitle(Reissue.Strip(s["trackName"].Text)));
                        foreach (var release in releases) release.Songs = songs[release.Id].ToList();
                    }
                    title = FileNameParser.CleanTitle(title);
                    releases = releases.Where(r => r.Songs!.Exists(s => TrackMatcher.Likeness(title, s) > 0.85)).ToList();
                }
                return releases.Select(r => r.Year).Aggregate(0, Earliest);
            }
            catch (OnlineException) { _yearsAgain = DateTime.UtcNow.AddMinutes(1); return 0; }
            finally { _askingYear.Release(); }
        }

        private static readonly Regex Brackets = new Regex(@"\s*[\(\[][^\(\)\[\]]*[\)\]]", RegexOptions.CultureInvariant);
        private static readonly Regex Edition = new Regex(@"\b(deluxe|expanded|edition|edizione|anniversary|anniversario|bonus|remaster|remastered|rimasterizzat[oa]|collector'?s?|legacy|complete|explicit|mono|stereo|reissue|ristampa|soundtrack|motion picture|colonna sonora)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex OtherRecord = new Regex(@"\b(live|dal vivo|unplugged|acoustic|demos?|sessions?)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>"The Queen Is Dead (Deluxe Edition)" e "The Queen Is Dead" sono usciti insieme; "Weezer (Green Album)" e "Weezer" no.</summary>
        private static string WithoutEdition(string album) => Brackets.Replace(album, m => Edition.IsMatch(m.Value) && !OtherRecord.IsMatch(m.Value) ? "" : m.Value).Trim();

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
        private static int YearOf(string date) => date.Length >= 4 && int.TryParse(date.Substring(0, 4), out int year) && year > 1900 ? year : 0; // "0000-00-00" e "1900-01-01" vogliono dire che non si sa
    }
}
