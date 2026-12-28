using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Moosek.Audio;
using Moosek.Library;
using Moosek.Playback;
using Xunit;
using Xunit.Abstractions;

namespace Moosek.Tests
{
    public class GenresTests
    {
        [Theory]
        [InlineData("Other")]
        [InlineData("Sconosciuto")]
        [InlineData("genre")]
        [InlineData("Genere sconosciuto")]
        [InlineData("Unknown")]
        [InlineData(" - ")]
        [InlineData("General Unclassifiable")]
        [InlineData("255")]
        public void Alcuni_generi_non_dicono_niente(string genre) => Assert.True(Genres.IsMeaningless(genre));

        [Theory]
        [InlineData("Rock")]
        [InlineData("R&B")]
        [InlineData("Vocal")]
        [InlineData("World")]
        public void Gli_altri_si(string genre) => Assert.False(Genres.IsMeaningless(genre));

        [Theory]
        [InlineData("Alt. Rock", "Alternative Rock")]
        [InlineData("Alt.Rock", "Alternative Rock")]
        [InlineData("AlternRock", "Alternative Rock")]
        [InlineData("Post-Rock", "Post Rock")]
        [InlineData("NeoFolk", "Neo Folk")]
        [InlineData("Hip-Hop", "Hip hop")]
        [InlineData("Dark Wave", "Darkwave")]
        [InlineData("Psychadelic Rock", "Psychedelic Rock")]
        [InlineData("Alternativa", "Alternative")]
        public void Lo_stesso_genere_scritto_in_due_modi(string one, string other) => Assert.Equal(Genres.Key(other), Genres.Key(one));

        [Theory]
        [InlineData("Pop", "Pop Rock")]
        [InlineData("Folk", "Neofolk")]
        [InlineData("Metal", "Nu Metal")]
        public void Generi_vicini_non_sono_uguali(string one, string other) => Assert.NotEqual(Genres.Key(other), Genres.Key(one));

        [Fact]
        public void Un_elenco_si_divide() => Assert.Equal(new[] { "Screamo", "Punk", "Folk", "Rock" }, Genres.Split("Screamo ,  Punk; Folk/Rock"));
    }

    public class SimilarTests
    {
        private readonly ITestOutputHelper _log;
        public SimilarTests(ITestOutputHelper log) => _log = log;
        private static int _next;

        private static Track T(string artist, string genre, int year, string? title = null) =>
            new Track($@"C:\M\{++_next}.mp3") { Title = title ?? "Brano " + _next, Artist = artist, Genre = genre, Year = year, DurationMs = 200000, TagsRead = true };

        private static List<Track> Pick(Track seed, IEnumerable<Track> library, int count, Func<Track, bool>? avoid = null) =>
            Similar.Pick(seed, library.ToList(), count, avoid ?? (t => false), t => 0, new Random(3));

        [Fact]
        public void Preferisce_genere_ed_epoca_vicini()
        {
            var library = new List<Track>();
            for (int i = 0; i < 40; i++)
            {
                library.Add(T("Grunge " + i % 8, "Grunge", 1990 + i % 5));
                library.Add(T("Jazz " + i % 8, "Jazz", 1960 + i % 5));
                library.Add(T("Dance " + i % 8, "Dance", 2015 + i % 5));
            }
            var picked = Pick(T("Nirvana", "Grunge, Alternative Rock", 1991), library, 15);
            Assert.Equal(15, picked.Count);
            Assert.True(picked.Count(t => t.Genre == "Grunge") >= 13, string.Join(" ", picked.Select(t => t.Genre)));
        }

        [Fact]
        public void Senza_genere_si_guarda_a_quello_che_fa_di_solito_l_artista()
        {
            var library = new List<Track> { T("Kyuss", "Stoner Rock", 1994), T("Kyuss", "Stoner Rock", 1992) };
            for (int i = 0; i < 20; i++) { library.Add(T("Stoner " + i, "Stoner Rock", 0)); library.Add(T("Pop " + i, "Pop", 0)); library.Add(T("Ignoto " + i, "Other", 0)); }
            var picked = Pick(T("Kyuss", "", 0), library, 10);
            Assert.True(picked.Count(t => t.Genre == "Stoner Rock") >= 9, string.Join(" ", picked.Select(t => t.Genre)));
        }

        [Fact]
        public void Mai_due_volte_di_fila_lo_stesso_artista_ne_la_stessa_canzone()
        {
            var library = new List<Track>();
            for (int i = 0; i < 60; i++) library.Add(T("Artista " + i % 5, "Rock", 1990, "Canzone " + i % 30));
            var seed = T("Artista 0", "Rock", 1990);
            var picked = Pick(seed, library, 20);
            Assert.Equal(20, picked.Count);
            Assert.NotEqual(seed.Artist, picked[0].Artist);
            for (int i = 1; i < picked.Count; i++) Assert.NotEqual(picked[i - 1].Artist, picked[i].Artist);
            Assert.Equal(picked.Count, picked.Select(t => t.Artist + t.Title).Distinct().Count());
        }

        [Fact]
        public void Scarta_cio_che_non_si_puo_o_non_si_vuole_sentire()
        {
            var good = T("A", "Rock", 1990);
            var library = new[]
            {
                good, T("B", "Rock", 1990, "già sentita"),
                new Track(@"C:\M\breve.mp3") { Title = "x", Artist = "C", Genre = "Rock", DurationMs = 20000, TagsRead = true },
                new Track(@"C:\M\cloud.mp3") { Title = "x", Artist = "D", Genre = "Rock", DurationMs = 200000 },
                new Track(@"C:\M\rotto.mp3") { Title = "x", Artist = "E", Genre = "Rock", DurationMs = 200000, TagsRead = true, Unreadable = true }
            };
            Assert.Same(good, Assert.Single(Pick(T("Z", "Rock", 1990), library, 10, t => t.Title == "già sentita")));
        }

        [Fact]
        [Trait("Gruppo", "tempi")]
        public void Su_diecimila_brani_e_un_attimo()
        {
            var random = new Random(5);
            string[] genres = { "Rock", "Pop", "", "Alternative Rock", "Metal, Industrial", "Jazz", "Folk/Rock", "Other" };
            var library = Enumerable.Range(0, 10000).Select(i => T("Artista " + i % 420, genres[random.Next(genres.Length)], random.Next(1960, 2024))).ToList();
            foreach (var track in library) { _ = track.ArtistKey; _ = track.TitleKey; } // come nella libreria vera, dove servono anche ad altro
            double cost = Signal.Best(5, 40, () => Similar.Pick(library[7], library, 15, t => false, t => 0, random));
            _log.WriteLine($"{cost:0.0} ms");
            Assert.True(cost < 40, cost + " ms");
        }
    }

    public class ContinuationTests : IDisposable
    {
        private readonly FakeUi _ui = new FakeUi();
        private readonly List<float> _heard = new List<float>();
        private readonly Player _player;
        private readonly List<Track> _library = new List<Track>();
        private readonly Continuation _more;

        public ContinuationTests()
        {
            for (int i = 0; i < 60; i++)
                _library.Add(new Track(Signal.Sample("parte1.flac")) { Title = "L" + i, Artist = "Artista " + i % 9, Genre = i % 2 == 0 ? "Rock" : "Jazz", DurationMs = 100000, TagsRead = true });
            _player = new Player(new AudioEngine(rate => new FakeOutput(rate, _heard)), _ui.Post);
            _more = new Continuation(_player, () => _library, t => 0) { IsOn = true };
        }

        public void Dispose() => _player.Dispose();

        [Fact]
        public void All_ultimo_brano_la_coda_si_allunga_e_la_musica_non_si_ferma()
        {
            _player.Play(_library.Take(2).ToList(), 0, "Album");
            Assert.Empty(_player.Queue.Similar); // manca ancora un brano: non serve
            _ui.Until(() => _player.Current == _library[1], "ultimo dell'album");
            Assert.InRange(_player.Queue.Similar.Count, 10, 20);
            Assert.DoesNotContain(_player.Queue.Similar, i => _library.IndexOf(i.Track) < 2);
            var first = _player.Queue.Similar[0];
            _ui.Until(() => _player.Queue.Current == first, "primo dei simili");
            Assert.True(_player.IsPlaying);
            for (int n = 0; n < 12; n++) _player.Next();
            Assert.True(_player.Queue.Similar.Count >= 5); // e continua ad allungarsi
            var heard = _player.Queue.Past.Select(i => i.Track).ToList();
            Assert.Equal(heard.Count, heard.Distinct().Count());
        }

        [Fact]
        public void Svuotando_la_coda_o_ripetendo_non_si_aggiunge_nulla()
        {
            _player.Play(_library.Take(1).ToList(), 0, "Album");
            Assert.NotEmpty(_player.Queue.Similar);
            _player.Queue.Clear();
            Assert.Empty(_player.Queue.Upcoming);
            _player.Pause();
            _player.Play();
            Assert.Empty(_player.Queue.Upcoming); // chi ha svuotato vuole il silenzio dopo questo brano

            _player.Play(_library.Take(1).ToList(), 0, "Un altro ascolto");
            Assert.NotEmpty(_player.Queue.Similar);
            _player.Queue.Repeat = RepeatMode.All;
            Assert.Empty(_player.Queue.Similar);
            _player.Queue.Repeat = RepeatMode.None;
            Assert.NotEmpty(_player.Queue.Similar);
            _more.IsOn = false;
            Assert.Empty(_player.Queue.Similar);
        }

        [Fact]
        public void Anche_da_fermi_avanti_porta_a_un_brano_simile()
        {
            _player.Queue.Start(_library.Take(1).ToList(), 0, "Album");
            _player.Resume(TimeSpan.Zero); // come appena riaperto
            Assert.Empty(_player.Queue.Similar); // finché non si ascolta non si sceglie niente
            _player.Next();
            Assert.NotSame(_library[0], _player.Current);
            _player.Pause();
            _more.IsOn = false;
            var last = _player.Current;
            _player.Next();
            Assert.Same(last, _player.Current); // chi non li vuole resta dov'è
        }

        [Fact]
        public void Dopo_aver_svuotato_si_puo_cambiare_idea()
        {
            _player.Play(_library.Take(1).ToList(), 0, "Album");
            _player.Queue.Clear();
            Assert.True(_player.Queue.Ends);
            _player.Queue.Ends = false;
            Assert.NotEmpty(_player.Queue.Similar);
        }

        [Fact]
        public void I_brani_aggiunti_a_mano_passano_davanti_ai_simili()
        {
            _player.Play(_library.Take(1).ToList(), 0, "Album");
            _player.Enqueue(new[] { _library[40] });
            Assert.Same(_library[40], _player.Queue.Peek()!.Track);
            Assert.NotEmpty(_player.Queue.Similar);
        }
    }
}
