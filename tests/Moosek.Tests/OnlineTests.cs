using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Moosek.Library;
using Moosek.Online;
using Xunit;

namespace Moosek.Tests
{
    /// <summary>Internet finto: risponde in base a un pezzo dell'indirizzo e ricorda le richieste.</summary>
    internal sealed class FakeWeb : IWeb
    {
        private readonly List<(string Part, byte[]? Reply)> _replies = new List<(string, byte[]?)>();
        public readonly List<string> Asked = new List<string>();
        public bool Offline;
        /// <summary>Quanto si fa aspettare una risposta, secondo l'indirizzo.</summary>
        public Func<string, Task>? Delay;
        public FakeWeb On(string part, string reply) => On(part, Encoding.UTF8.GetBytes(reply));
        public FakeWeb On(string part, byte[] reply) { _replies.Add((part, reply)); return this; }
        public async Task<byte[]?> Get(string url, CancellationToken cancel)
        {
            lock (Asked) Asked.Add(Uri.UnescapeDataString(url));
            if (Delay != null) await Delay(url);
            if (Offline) throw new OnlineException("Nessuna connessione a internet.");
            var match = _replies.FirstOrDefault(r => Uri.UnescapeDataString(url).Contains(r.Part));
            return match.Reply;
        }
    }

    public class LrcTests
    {
        [Fact]
        public void Legge_tempi_ripetizioni_spostamento_e_ignora_le_intestazioni()
        {
            var lyrics = Lrc.Parse("[ar:Artista]\n[offset:500]\n[00:12.50]Prima\n[01:02]Terza\n[00:20.1][00:40:25]Ritornello\n[00:30.000]\nriga senza tempo");
            Assert.True(lyrics.IsSynced);
            Assert.Equal(new[] { (12000d, "Prima"), (19600d, "Ritornello"), (29500d, ""), (39750d, "Ritornello"), (61500d, "Terza") },
                lyrics.Lines.Select(l => (l.Time.TotalMilliseconds, l.Text)));
        }

        [Fact]
        public void Un_file_rovinato_non_da_errori()
        {
            Assert.False(Lrc.Parse("[\u0660\u0661:\u0660\u0662.00]Uno").IsSynced);
            Assert.True(Lrc.Parse("[offset:-" + new string('9', 400) + "]\n[999:99.999]Uno").IsSynced);
            var random = new Random(4);
            const string alphabet = "[]:.0129\u0663<>- offset\na";
            for (int i = 0; i < 20000; i++) Lrc.Parse(new string(Enumerable.Range(0, random.Next(40)).Select(_ => alphabet[random.Next(alphabet.Length)]).ToArray()));
        }

        [Fact]
        public void Un_testo_semplice_conserva_le_righe()
        {
            var lyrics = Lrc.Parse("Uno\r\n\r\nDue [bis]\r\n");
            Assert.False(lyrics.IsSynced);
            Assert.Equal(new[] { "Uno", "", "Due [bis]" }, lyrics.Lines.Select(l => l.Text));
            Assert.Empty(Lrc.Parse("  \n ").Lines);
        }

        [Fact]
        public void I_tempi_per_parola_spariscono() =>
            Assert.Equal("Ciao mondo", Lrc.Parse("[00:01.00] <00:01.00> Ciao <00:01.50> mondo").Lines[0].Text);

        [Theory]
        [InlineData(0, -1)] [InlineData(12.4, -1)] [InlineData(12.5, 0)] [InlineData(19.9, 0)] [InlineData(20, 1)] [InlineData(999, 2)]
        public void Trova_la_riga_cantata(double seconds, int expected) =>
            Assert.Equal(expected, Lrc.Parse("[00:12.50]a\n[00:20.00]b\n[00:40.00]c").LineAt(TimeSpan.FromSeconds(seconds)));
    }

    public class TrackMatcherTests
    {
        private static Wanted W(string title, string artist, double seconds = 355, string album = "") => new Wanted { Title = title, Artist = artist, Album = album, Duration = TimeSpan.FromSeconds(seconds) };
        private static Candidate C(string title, string artist, double seconds = 354, string album = "A") => new Candidate { Title = title, Artist = artist, Album = album, Duration = TimeSpan.FromSeconds(seconds) };

        [Theory]
        [InlineData("Bohemian Rhapsody", "Queen", "Bohemian Rhapsody", "Queen")]
        [InlineData("bohemian rapsody", "queen", "Bohemian Rhapsody", "Queen")]
        [InlineData("Heroes (2017 Remaster)", "David Bowie", "\"Heroes\" (2017 Remaster)", "David Bowie")]
        [InlineData("Under Pressure", "Queen & David Bowie", "Under Pressure (Remastered 2011)", "Queen")]
        [InlineData("Perche no", "Lucio Battisti", "Perché no", "Lucio Battisti")]
        [InlineData("Umbrella", "Rihanna", "Umbrella (feat. JAY-Z)", "Rihanna")]
        [InlineData("Yellow Submarine", "Beatles", "Yellow Submarine - Remastered 2009", "The Beatles")]
        public void Riconosce_lo_stesso_brano(string title, string artist, string foundTitle, string foundArtist)
        {
            var match = TrackMatcher.Score(W(title, artist), C(foundTitle, foundArtist));
            Assert.True(match.IsSafe, $"punteggio {match.Score:0.00}");
        }

        [Theory]
        [InlineData("Bohemian Rhapsody", "Queen", "Bohemian Rhapsody (Live Aid)", "Queen", 354)]
        [InlineData("Bohemian Rhapsody", "Queen", "Bohemian Rhapsody", "The Karaoke Crew", 354)]
        [InlineData("Bohemian Rhapsody", "Queen", "Bohemian Rhapsody (Karaoke Version)", "Queen", 354)]
        [InlineData("Bohemian Rhapsody", "Queen", "Bohemian Rhapsody", "Queen", 148)]
        [InlineData("Hallelujah", "Jeff Buckley", "Hallelujah", "Leonard Cohen", 354)]
        [InlineData("One", "U2", "One Tree Hill", "U2", 354)]
        [InlineData("Bohemian Rhapsody", "", "Bohemian Rhapsody", "Queen", 354)] // senza artista decide l'utente
        public void Nel_dubbio_non_e_sicuro(string title, string artist, string foundTitle, string foundArtist, double seconds)
        {
            var match = TrackMatcher.Score(W(title, artist), C(foundTitle, foundArtist, seconds));
            Assert.False(match.IsSafe, $"punteggio {match.Score:0.00}");
        }

        [Fact]
        public void A_parita_preferisce_l_album_giusto_e_poi_quello_originale()
        {
            var found = new[] { C("Bohemian Rhapsody", "Queen", 355, "Greatest Hits"), C("Bohemian Rhapsody", "Queen", 354, "A Night At The Opera"), C("Bohemian Rhapsody", "Queen", 354, "The Platinum Collection") };
            Assert.Equal("A Night At The Opera", TrackMatcher.Rank(W("Bohemian Rhapsody", "Queen"), found)[0].Album);
            Assert.Equal("The Platinum Collection", TrackMatcher.Rank(W("Bohemian Rhapsody", "Queen", 355, "Platinum collection"), found)[0].Album);
            var live = new[] { C("Bohemian Rhapsody", "Queen", 355, "Live At Wembley"), C("Bohemian Rhapsody", "Queen", 355, "Greatest Hits") };
            Assert.Equal("Greatest Hits", TrackMatcher.Rank(W("Bohemian Rhapsody", "Queen"), live)[0].Album);
        }

        [Fact]
        public void Un_nome_di_file_senza_separatori_basta_per_una_proposta()
        {
            var wanted = new Wanted { Title = "queen bohemian rhapsody", Duration = TimeSpan.FromSeconds(355) };
            var match = TrackMatcher.Score(wanted, C("Bohemian Rhapsody", "Queen"));
            Assert.InRange(match.Score, 0.6, 1);
        }
    }

    public class MetadataFinderTests
    {
        private const string DeezerSearch = "{\"data\":[{\"id\":11,\"title\":\"Bohemian Rhapsody\",\"duration\":354,\"artist\":{\"name\":\"Queen\"},\"album\":{\"id\":22,\"title\":\"A Night At The Opera\",\"cover_medium\":\"https://cdn-images.dzcdn.net/a/250x250.jpg\",\"cover_xl\":\"https://cdn-images.dzcdn.net/a/1000x1000.jpg\"}}],\"total\":1}";
        private const string DeezerTrack = "{\"id\":11,\"title\":\"Bohemian Rhapsody\",\"track_position\":11,\"disk_number\":1,\"release_date\":\"1975-11-21\"}";
        private const string DeezerAlbum = "{\"id\":22,\"title\":\"A Night At The Opera\",\"release_date\":\"2005-11-22\",\"artist\":{\"name\":\"Queen\"},\"genres\":{\"data\":[{\"name\":\"Rock\"}]}}";
        private const string ITunes = "{\"resultCount\":1,\"results\":[{\"trackId\":5,\"trackName\":\"Bohemian Rhapsody\",\"artistName\":\"Queen\",\"collectionName\":\"Greatest Hits\",\"releaseDate\":\"1975-10-31T12:00:00Z\",\"trackNumber\":1,\"discNumber\":1,\"primaryGenreName\":\"Rock\",\"trackTimeMillis\":355145,\"artworkUrl100\":\"https://is1-ssl.mzstatic.com/x/100x100bb.jpg\"}]}";

        [Fact]
        public async Task Unisce_i_servizi_e_completa_i_dettagli()
        {
            var web = new FakeWeb().On("api.deezer.com/search?", DeezerSearch).On("deezer.com/track/11", DeezerTrack).On("deezer.com/album/22", DeezerAlbum).On("itunes.apple.com/search", ITunes);
            var finder = new MetadataFinder(web);
            var found = await finder.Search(new Wanted { Title = "Bohemian Rhapsody", Artist = "Queen", Duration = TimeSpan.FromSeconds(355) }, CancellationToken.None);
            Assert.Equal(new[] { "A Night At The Opera", "Greatest Hits" }, found.Select(c => c.Album));
            Assert.Equal("https://is1-ssl.mzstatic.com/x/600x600bb.jpg", found[1].CoverUrl);
            var full = await finder.Complete(found[0], CancellationToken.None);
            Assert.Equal((11, 1, 1975, "Rock", "Queen"), (full.Number, full.Disc, full.Year, full.Genre, full.AlbumArtist));
        }

        [Fact]
        public async Task Se_un_servizio_cade_bastano_gli_altri_ma_se_cadono_tutti_lo_si_dice()
        {
            var web = new FakeWeb().On("api.deezer.com", "<html>errore</html>").On("itunes.apple.com/search", ITunes);
            var found = await new MetadataFinder(web).Search(new Wanted { Title = "Bohemian Rhapsody", Artist = "Queen" }, CancellationToken.None);
            Assert.Equal("Greatest Hits", Assert.Single(found).Album);
            await Assert.ThrowsAsync<OnlineException>(() => new MetadataFinder(new FakeWeb { Offline = true }).Search(new Wanted { Title = "x" }, CancellationToken.None));
        }

        [Fact]
        public async Task La_copertina_si_cerca_per_album_e_artista()
        {
            var web = new FakeWeb().On("deezer.com/search/album", "{\"data\":[{\"title\":\"A Night at the Opera (Deluxe)\",\"cover_xl\":\"https://cdn-images.dzcdn.net/d.jpg\",\"cover_medium\":\"https://cdn-images.dzcdn.net/dm.jpg\",\"artist\":{\"name\":\"Queen\"}},{\"title\":\"A Night At The Opera\",\"cover_xl\":\"https://cdn-images.dzcdn.net/o.jpg\",\"cover_medium\":\"https://cdn-images.dzcdn.net/om.jpg\",\"artist\":{\"name\":\"Queen\"}},{\"title\":\"A Night At The Opera\",\"cover_xl\":\"https://cdn-images.dzcdn.net/x.jpg\",\"artist\":{\"name\":\"Tribute Band\"}}]}");
            var covers = await new MetadataFinder(web).Covers("Queen", "A night at the opera", CancellationToken.None);
            Assert.Equal("https://cdn-images.dzcdn.net/o.jpg", covers[0].CoverUrl);
            Assert.True(covers[0].IsSafe);
            Assert.DoesNotContain(covers, c => c.IsSafe && c.Artist == "Tribute Band");
        }

        [Fact]
        public async Task Senza_artista_i_nomi_delle_cartelle_aiutano()
        {
            var track = new Track(@"C:\Musica\Queen\A Night At The Opera\11 - Bohemian Rhapsody.mp3") { DurationMs = 355000 };
            var wanted = Wanted.From(track);
            Assert.Equal(("Bohemian Rhapsody", "", "Queen"), (wanted.Title, wanted.Artist, wanted.FolderHints[1]));
            var web = new FakeWeb().On("api.deezer.com/search?", DeezerSearch);
            var found = await new MetadataFinder(web).Search(wanted, CancellationToken.None);
            Assert.True(found[0].IsSafe); // "Queen" è nel percorso, titolo e durata combaciano
        }

        [Fact]
        public void Si_propongono_solo_i_campi_vuoti()
        {
            var track = new Track(@"C:\x.mp3") { Title = "Bohemian Rhapsody", Artist = "queen", Number = 0, Year = 0, Genre = "Pop" };
            var edit = new Candidate { Title = "Bohemian Rhapsody", Artist = "Queen", Album = "A Night At The Opera", AlbumArtist = "Queen", Genre = "Rock", Year = 1975, Number = 11, Disc = 1 }.Fill(track);
            Assert.Equal((null, null, "A Night At The Opera", null, 1975, 11), (edit.Title, edit.Artist, edit.Album, edit.Genre, edit.Year, edit.Number));
        }

        [Fact]
        public void Numero_e_disco_non_si_mescolano_con_un_album_diverso()
        {
            var track = new Track(@"C:\x.mp3") { Title = "Bohemian Rhapsody", Artist = "Queen", Album = "Greatest Hits" };
            var edit = new Candidate { Title = "Bohemian Rhapsody", Artist = "Queen", Album = "A Night At The Opera", Year = 1975, Number = 11, Disc = 1, Genre = "Rock" }.Fill(track);
            Assert.Equal((null, null, null, "Rock"), (edit.Album, edit.Number, edit.Disc, edit.Genre));
        }
    }

    public class LyricsFinderTests : IDisposable
    {
        private readonly TempFolder _temp = new TempFolder();
        public void Dispose() => _temp.Dispose();
        private const string Reply = "{\"id\":1,\"trackName\":\"Canzone\",\"artistName\":\"Tizio\",\"duration\":200.0,\"instrumental\":false,\"plainLyrics\":\"Uno\\nDue\",\"syncedLyrics\":\"[00:01.00] Uno\\n[00:02.00] Due\"}";
        private Track Song(string sample = "tono.mp3") => new Track(Signal.Copy(sample, _temp.Path)) { Title = "Canzone", Artist = "Tizio", Album = "Disco", DurationMs = 200000 };
        private LyricsFinder Finder(IWeb web) => new LyricsFinder(() => web, _temp.File("testi"));

        [Fact]
        public async Task Il_file_lrc_accanto_al_brano_vince_su_tutto()
        {
            var track = Song();
            File.WriteAllText(Path.ChangeExtension(track.Path, ".lrc"), "[00:05.00]Dal file");
            var web = new FakeWeb().On("lrclib", Reply);
            var lyrics = await Finder(web).Find(track, true, CancellationToken.None);
            Assert.Equal("Dal file", lyrics.Lines[0].Text);
            Assert.Empty(web.Asked);
        }

        [Fact]
        public async Task Il_testo_scritto_in_Moosek_vince_anche_su_quello_online_finche_il_file_non_cambia()
        {
            var track = Song();
            var overrides = new Tags.Overrides(_temp.File("modifiche.json"));
            var web = new FakeWeb().On("lrclib", Reply);
            var finder = new LyricsFinder(() => web, _temp.File("testi"), overrides.Lyrics);
            Assert.True((await finder.Find(track, true, CancellationToken.None)).IsSynced);
            Assert.Contains("[00:01.00] Uno", finder.Shown(track)); // chi vuole correggere parte da ciò che vede

            Tags.TagWriter.Write(track.Path, new Tags.TagEdit { Lyrics = "Corretto\r\nda me" });
            overrides.KeepLyrics(track.Path, "Corretto\r\nda me");
            File.WriteAllText(Path.ChangeExtension(track.Path, ".lrc"), "[00:05.00]Dal file");
            Assert.Equal("Corretto", (await finder.Find(track, true, CancellationToken.None)).Lines[0].Text);
            Assert.Equal("Corretto\r\nda me", finder.Shown(track));
            File.Delete(Path.ChangeExtension(track.Path, ".lrc"));

            Tags.TagWriter.Write(track.Path, new Tags.TagEdit { Lyrics = "Cambiato da un altro programma" });
            Assert.True((await finder.Find(track, true, CancellationToken.None)).IsSynced);
            overrides.KeepLyrics(track.Path, null);
            Assert.Null(overrides.Lyrics(track.Path));
        }

        [Fact]
        public async Task Cerca_online_una_volta_sola_e_poi_usa_la_copia()
        {
            var web = new FakeWeb().On("lrclib.net/api/get", Reply);
            var track = Song();
            var lyrics = await Finder(web).Find(track, true, CancellationToken.None);
            Assert.True(lyrics.IsSynced);
            Assert.Equal(2, lyrics.Lines.Count);
            Assert.Contains("artist_name=Tizio&track_name=Canzone&album_name=Disco&duration=200", Assert.Single(web.Asked));
            web.Offline = true;
            Assert.True((await Finder(web).Find(track, true, CancellationToken.None)).IsSynced);
        }

        [Fact]
        public async Task Se_la_ricerca_esatta_fallisce_prova_quella_larga_e_scarta_gli_estranei()
        {
            string list = "[{\"trackName\":\"Altra\",\"artistName\":\"Tizio\",\"duration\":200,\"syncedLyrics\":\"[00:01.00]No\"},{\"trackName\":\"Canzone\",\"artistName\":\"Tizio\",\"duration\":260,\"syncedLyrics\":\"[00:01.00]Lunga\",\"plainLyrics\":\"Lunga\"},{\"trackName\":\"Canzone (Remastered)\",\"artistName\":\"Tizio\",\"duration\":201,\"syncedLyrics\":\"[00:01.00]Si\"}]";
            var lyrics = await Finder(new FakeWeb().On("lrclib.net/api/search", list)).Find(Song(), true, CancellationToken.None);
            Assert.Equal("Si", lyrics.Lines[0].Text);
        }

        [Fact]
        public async Task Con_una_durata_diversa_i_tempi_sarebbero_sbagliati_quindi_testo_semplice()
        {
            string list = "[{\"trackName\":\"Canzone\",\"artistName\":\"Tizio\",\"duration\":260,\"syncedLyrics\":\"[00:01.00]Lunga\",\"plainLyrics\":\"Lunga\"}]";
            var lyrics = await Finder(new FakeWeb().On("lrclib.net/api/search", list)).Find(Song(), true, CancellationToken.None);
            Assert.False(lyrics.IsSynced);
            Assert.Equal("Lunga", lyrics.Lines[0].Text);
        }

        [Fact]
        public async Task Non_trovato_strumentale_e_senza_rete_sono_risposte_diverse()
        {
            var web = new FakeWeb();
            var track = Song();
            Assert.Equal(LyricsState.NotFound, (await Finder(web).Find(track, true, CancellationToken.None)).State);
            int asked = web.Asked.Count;
            Assert.Equal(LyricsState.NotFound, (await Finder(web).Find(track, true, CancellationToken.None)).State); // non si richiede ogni volta
            Assert.Equal(asked, web.Asked.Count);
            await Finder(web).Find(track, true, CancellationToken.None, again: true);
            Assert.True(web.Asked.Count > asked);

            track.Title = "Altra";
            Assert.Equal(LyricsState.Instrumental, (await Finder(new FakeWeb().On("api/get", "{\"trackName\":\"Altra\",\"artistName\":\"Tizio\",\"instrumental\":true}")).Find(track, true, CancellationToken.None)).State);
            track.Title = "Terza";
            await Assert.ThrowsAsync<OnlineException>(() => Finder(new FakeWeb { Offline = true }).Find(track, true, CancellationToken.None));
            Assert.Equal(LyricsState.NotFound, (await Finder(new FakeWeb { Offline = true }).Find(track, false, CancellationToken.None)).State); // ricerca disattivata
        }

        [Fact]
        public async Task Il_testo_nelle_etichette_si_usa_se_online_non_c_e_niente()
        {
            var track = Song();
            Tags.TagWriter.Write(track.Path, new Tags.TagEdit { Lyrics = "Dalle etichette" });
            Assert.Equal("Dalle etichette", (await Finder(new FakeWeb()).Find(track, true, CancellationToken.None)).Lines[0].Text);
            Assert.Equal("Dalle etichette", (await Finder(new FakeWeb { Offline = true }).Find(track, true, CancellationToken.None, again: true)).Lines[0].Text);
        }
    }

    [Trait("Gruppo", "tempi")]
    public class ThrottleTests
    {
        [Fact]
        public async Task Oltre_il_limite_si_aspetta()
        {
            var throttle = new Throttle(3, TimeSpan.FromMilliseconds(300));
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 7; i++) await throttle.Wait(CancellationToken.None);
            Assert.InRange(watch.ElapsedMilliseconds, 590, 1500);
        }
    }

    public class WebTests
    {
        /// <summary>Un servizio finto su questo PC, che risponde come gli si dice.</summary>
        private static async Task<byte[]> Ask(Func<Stream, Task> answer, int patience, CancellationToken cancel = default)
        {
            var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            listener.Start();
            var serving = Task.Run(async () =>
            {
                using var client = await listener.AcceptTcpClientAsync();
                var stream = client.GetStream();
                await stream.ReadAsync(new byte[4096], 0, 4096);
                await answer(stream);
            });
            try
            {
                using var http = new System.Net.Http.HttpClient();
                using var response = await http.GetAsync("http://127.0.0.1:" + ((System.Net.IPEndPoint)listener.LocalEndpoint).Port + "/", System.Net.Http.HttpCompletionOption.ResponseHeadersRead);
                return await Web.ReadBody(response, TimeSpan.FromMilliseconds(patience), cancel);
            }
            finally { listener.Stop(); }
        }

        private static Task Send(Stream stream, string text) => stream.WriteAsync(Encoding.ASCII.GetBytes(text), 0, text.Length);

        [Fact]
        public async Task Una_risposta_lenta_si_aspetta_finche_arriva_qualcosa()
        {
            var body = await Ask(async s =>
            {
                await Send(s, "HTTP/1.1 200 OK\r\nContent-Length: 6\r\nConnection: close\r\n\r\n");
                for (int i = 0; i < 6; i++) { await Task.Delay(250); await Send(s, i.ToString()); }
            }, 1200);
            Assert.Equal("012345", Encoding.ASCII.GetString(body));
        }

        [Fact]
        public async Task Una_risposta_che_si_ferma_a_meta_non_lascia_nessuno_ad_aspettare()
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Ask(async s => { await Send(s, "HTTP/1.1 200 OK\r\nContent-Length: 100\r\n\r\nabc"); await Task.Delay(6000); }, 300));
            Assert.InRange(clock.ElapsedMilliseconds, 250, 5000);
        }

        [Fact]
        public async Task Chi_annulla_non_aspetta()
        {
            using var cancel = new CancellationTokenSource(400);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Ask(async s => { await Send(s, "HTTP/1.1 200 OK\r\nContent-Length: 100\r\n\r\nabc"); await Task.Delay(6000); }, 20000, cancel.Token));
            Assert.True(clock.ElapsedMilliseconds < 5000);
        }
    }

    [Trait("Gruppo", "rete")]
    public class RealServicesTests
    {
        [Fact]
        public async Task I_servizi_veri_rispondono()
        {
            var web = new Web();
            var finder = new MetadataFinder(web);
            var wanted = new Wanted { Title = "Bohemian Rhapsody", Artist = "Queen", Duration = TimeSpan.FromSeconds(355) };
            var found = await finder.Search(wanted, CancellationToken.None);
            Assert.True(found[0].IsSafe);
            Assert.Contains(found, c => c.Source == "Deezer");
            Assert.Contains(found, c => c.Source == "iTunes");
            var full = await finder.Complete(found.First(c => c.Source == "Deezer"), CancellationToken.None);
            Assert.True(full.Number > 0 && full.Year > 1970 && full.Genre.Length > 0);
            var cover = await finder.DownloadImage(full.CoverUrl, CancellationToken.None);
            Assert.True(cover!.Length > 20000);
            var covers = await finder.Covers("Pink Floyd", "The Dark Side of the Moon", CancellationToken.None);
            Assert.True(covers[0].IsSafe);

            using var temp = new TempFolder();
            var lyrics = await new LyricsFinder(() => web, temp.Path).Find(new Track(@"C:\x\y.mp3") { Title = "Bohemian Rhapsody", Artist = "Queen", Album = "A Night at the Opera", DurationMs = 355000 }, true, CancellationToken.None);
            Assert.True(lyrics.IsSynced);
            Assert.True(lyrics.Lines.Count > 30);
        }
    }
}
