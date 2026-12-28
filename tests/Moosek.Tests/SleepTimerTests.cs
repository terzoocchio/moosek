using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Moosek.Audio;
using Moosek.Library;
using Moosek.Playback;
using Xunit;

namespace Moosek.Tests
{
    [Trait("Gruppo", "audio")]
    public class SleepTimerTests : IDisposable
    {
        private readonly FakeUi _ui = new FakeUi();
        private readonly List<float> _heard = new List<float>();
        private readonly List<string> _started = new List<string>();
        private readonly Player _player;
        private readonly SleepTimer _timer;
        private DateTime _clock = new DateTime(2026, 1, 1, 23, 0, 0, DateTimeKind.Utc); // va avanti solo quando lo dice la prova
        private FakeOutput? _output;

        public SleepTimerTests()
        {
            _player = new Player(new AudioEngine(rate => _output = new FakeOutput(rate, _heard)), _ui.Post);
            _player.TrackChanged += () => _started.Add(_player.Current?.Title ?? "-");
            _timer = new SleepTimer(_player, _ui.Post, () => _clock);
        }

        public void Dispose() { _timer.Dispose(); _player.Dispose(); }

        private static List<Track> Album(string name, params string[] samples)
        {
            var album = new Album { Title = name };
            foreach (string sample in samples) album.Tracks.Add(new Track(Signal.Sample(sample)) { Title = name + (album.Tracks.Count + 1), DurationMs = 1000, AlbumGroup = album });
            return album.Tracks;
        }

        [Fact]
        public void Allo_scadere_sfuma_e_mette_in_pausa_poi_il_volume_torna_quello_di_prima()
        {
            _player.Queue.Repeat = RepeatMode.One;
            _player.Play(Album("A", "variabile.flac"), 0, "Prova");
            _ui.Until(() => _player.Engine.Now.Playing && _output!.Gain > 0.99, "avvio");
            _timer.Start(TimeSpan.FromSeconds(12.2));
            Assert.True(_timer.IsOn);
            _clock = _clock.AddSeconds(5);
            _ui.Until(() => _output!.Gain < 0.6 && _output.Gain > 0.01, "sfuma");
            Assert.True(_player.IsPlaying); // si abbassa, non si ferma di colpo
            _clock = _clock.AddSeconds(8);
            _ui.Until(() => !_player.IsPlaying, "pausa");
            _ui.Until(() => _player.Engine.IsSettled && !_player.Engine.Now.Playing, "fermo");
            Assert.False(_timer.IsOn);
            Assert.Equal(0, _output!.Gain);
            _player.Play();
            _ui.Until(() => _output.Gain > 0.99, "volume pieno");
        }

        [Fact]
        public void Annullando_mentre_sfuma_la_musica_torna_su()
        {
            _player.Queue.Repeat = RepeatMode.One;
            _player.Play(Album("A", "variabile.flac"), 0, "Prova");
            _ui.Until(() => _player.Engine.Now.Playing && _output!.Gain > 0.99, "avvio");
            _timer.Start(TimeSpan.FromSeconds(12));
            _clock = _clock.AddSeconds(5);
            _ui.Until(() => _output!.Gain < 0.6, "sfuma");
            _timer.Cancel();
            _ui.Until(() => _output!.Gain > 0.99, "volume pieno");
            _clock = _clock.AddSeconds(30);
            Thread.Sleep(150); // un giro di timer è di 50 millisecondi
            _ui.Drain();
            Assert.True(_player.IsPlaying);
        }

        [Fact]
        public void Dice_quanto_manca_e_avvisa_a_ogni_minuto()
        {
            int told = 0;
            _timer.Changed += () => told++;
            _timer.Start(TimeSpan.FromMinutes(30));
            Assert.Equal((30, 1), (_timer.MinutesLeft, told));
            _clock = _clock.AddSeconds(20);
            Assert.Equal(30, _timer.MinutesLeft); // arrotondato per eccesso: "tra 30 minuti" finché non ne mancano 29
            _clock = _clock.AddSeconds(41);
            Assert.Equal(29, _timer.MinutesLeft);
            _timer.Start(TimeSpan.FromMinutes(15)); // un'altra scelta sostituisce la prima
            Assert.Equal((15, 2), (_timer.MinutesLeft, told));
            _timer.Cancel();
            Assert.Equal((0, 3, false), (_timer.MinutesLeft, told, _timer.IsOn));
        }

        [Fact]
        public void A_fine_brano_si_ferma_sul_successivo_pronto_a_ripartire()
        {
            _player.Play(Album("A", "parte1.flac", "parte2.flac", "tono.flac"), 0, "Prova");
            bool shown = false;
            _timer.Changed += () => shown = _timer.IsOn; // come la luna sulla Copertina
            _timer.StopAt(StopPoint.TrackEnd);
            Assert.True(_timer.IsOn && shown);
            _ui.Until(() => _started.Count == 2, "brano dopo");
            _ui.Until(() => _player.Engine.IsSettled, "motore in pari");
            Assert.Equal("A2", _player.Current!.Title);
            Assert.False(_player.IsPlaying);
            Assert.False(_timer.IsOn);
            Assert.False(shown);
            Thread.Sleep(100);
            lock (_heard) Assert.InRange(_heard.Count, 44000, 44200); // del secondo non si è sentito niente
            _player.Play();
            _ui.Until(() => _started.Count == 3, "e poi prosegue normalmente");
        }

        [Fact]
        public void A_fine_album_suona_l_album_e_poi_tace()
        {
            _player.Play(Album("A", "parte1.flac", "parte2.flac").Concat(Album("B", "tono.flac")).ToList(), 0, "Prova");
            _timer.StopAt(StopPoint.AlbumEnd);
            _ui.Until(() => _started.Count == 3, "altro album");
            _ui.Until(() => _player.Engine.IsSettled, "motore in pari");
            Assert.Equal(("B1", false, false), (_player.Current!.Title, _player.IsPlaying, _timer.IsOn));
            Thread.Sleep(100);
            lock (_heard) Assert.InRange(_heard.Count, 88100, 88300);
        }

        [Fact]
        public void Se_si_ripete_l_album_la_fine_e_l_ultimo_brano()
        {
            _player.Queue.Repeat = RepeatMode.All;
            _player.Play(Album("A", "parte1.flac", "parte2.flac"), 0, "Prova");
            _timer.StopAt(StopPoint.AlbumEnd);
            _ui.Until(() => _started.Count == 3, "di nuovo il primo");
            Assert.Equal(("A1", false), (_player.Current!.Title, _player.IsPlaying));
        }

        [Fact]
        public void Se_la_musica_finisce_da_sola_anche_il_timer_ha_finito()
        {
            _player.Play(Album("A", "parte1.flac"), 0, "Prova");
            _timer.StopAt(StopPoint.TrackEnd);
            _ui.Until(() => !_timer.IsOn, "fine");
            Assert.False(_player.IsPlaying);
        }
    }
}
