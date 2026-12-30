using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Moosek.Audio;
using Moosek.Library;
using Moosek.Playback;
using Xunit;

namespace Moosek.Tests
{
    public class LevelerTests
    {
        private static Analysis Found(double loudness, double peak = 0.5, double seconds = 200) => new Analysis(new byte[400], TimeSpan.FromSeconds(seconds), (float)loudness, (float)peak);
        private static double Decibels(params Analysis[] parts) => 20 * Math.Log10(Leveler.LevelFor(parts));

        [Fact]
        public void Chi_e_inciso_forte_si_abbassa_e_chi_e_inciso_piano_si_alza()
        {
            Assert.Equal(-7, Decibels(Found(-9, 1)), 2);
            Assert.Equal(0, Decibels(Found(-16)), 2);
            Assert.Equal(4, Decibels(Found(-20)), 2);
        }

        [Fact]
        public void Alzando_non_si_supera_mai_il_massimo_del_digitale()
        {
            Assert.Equal(3.08, Decibels(Found(-22, 0.625)), 2); // fino a un decibel sotto il massimo
            Assert.Equal(0, Decibels(Found(-22, 1)), 2);        // è già al massimo: resta com'è, non si abbassa
            Assert.Equal(12, Decibels(Found(-45, 0.01)), 2);    // e comunque non più di tanto
        }

        [Fact]
        public void Il_silenzio_resta_com_e() => Assert.Equal(1, Leveler.LevelFor(new[] { Found(double.NegativeInfinity, 0) }));

        [Fact]
        public void Un_album_si_misura_tutto_insieme()
        {
            Assert.Equal(-6, Decibels(Found(-10), Found(-10), Found(-10)), 2);
            // Un preludio quasi muto non sposta la misura: conta l'energia, e quanto dura ciascuno.
            Assert.Equal(-5.78, Decibels(Found(-10, seconds: 285), Found(-40, seconds: 15)), 2);
            // Il picco è quello del brano che ce l'ha più alto.
            Assert.Equal(3.08, Decibels(Found(-22, 0.625), Found(-22, 0.1)), 2);
        }
    }

    [Trait("Gruppo", "audio")]
    public class TrackAnalysisTests : IDisposable
    {
        private readonly TempFolder _temp = new TempFolder();
        private readonly FakeUi _ui = new FakeUi();
        private readonly List<string> _ready = new List<string>();
        private readonly TrackAnalysis _analysis;

        public TrackAnalysisTests()
        {
            _analysis = Make();
            _analysis.Ready += (path, found) => _ready.Add(Path.GetFileName(path));
        }

        private TrackAnalysis Make() => new TrackAnalysis(new AnalysisCache(_temp.File("forme")), _ui.Post, patience: 5);
        public void Dispose() { _analysis.Dispose(); _temp.Dispose(); }

        [Fact]
        public void Misura_i_brani_dal_piu_urgente_e_non_lo_fa_due_volte()
        {
            var wanted = new[] { Signal.Sample("tono.flac"), Signal.Sample("parte1.flac"), Signal.Sample("variabile.mp3") };
            _analysis.Want(wanted, start: true);
            _ui.Until(() => _ready.Count == 3, "tre misure");
            Assert.Equal(new[] { "tono.flac", "parte1.flac", "variabile.mp3" }, _ready);
            Assert.InRange(_analysis.Find(wanted[2])!.Loudness, -19.8, -19.6);

            using var tomorrow = Make(); // un'altra volta: si ritrova tutto su disco
            tomorrow.Ready += (path, found) => _ready.Add("di nuovo");
            Assert.Equal(_analysis.Find(wanted[0])!.Loudness, tomorrow.Find(wanted[0])!.Loudness);
            tomorrow.Want(wanted, start: true);
            Thread.Sleep(100);
            _ui.Drain();
            Assert.Equal(3, _ready.Count);
        }

        [Fact]
        public void Solo_il_brano_in_ascolto_ha_la_precedenza_normale()
        {
            var seen = new List<(string File, ThreadPriority Priority)>();
            using var analysis = new TrackAnalysis(new AnalysisCache(_temp.File("precedenze")), run => { lock (seen) seen.Add(("", Thread.CurrentThread.Priority)); _ui.Post(run); }, patience: 5);
            int ready = 0;
            analysis.Ready += (path, found) => ready++;
            analysis.Want(new[] { Signal.Sample("tono.flac") }, start: true); // chi avvisa è il thread che sta leggendo
            _ui.Until(() => ready == 1, "il primo");
            lock (seen) { Assert.All(seen, s => Assert.Equal(ThreadPriority.Normal, s.Priority)); seen.Clear(); }
            analysis.Want(new[] { Signal.Sample("tono.flac"), Signal.Sample("parte1.flac") }, start: true); // il primo si conosce già
            _ui.Until(() => ready == 2, "il secondo");
            lock (seen) Assert.All(seen, s => Assert.Equal(ThreadPriority.BelowNormal, s.Priority));
        }

        [Fact]
        public void Finche_non_si_ascolta_non_comincia()
        {
            _analysis.Want(new[] { Signal.Sample("tono.flac") }, start: false);
            Thread.Sleep(80);
            _ui.Drain();
            Assert.Empty(_ready);
            _analysis.Want(new[] { Signal.Sample("tono.flac") }, start: true);
            _ui.Until(() => _ready.Count == 1, "misura");
        }

        [Fact]
        public void Un_file_illeggibile_non_ferma_gli_altri_e_non_si_ritenta()
        {
            string broken = _temp.File("rotto.mp3");
            File.WriteAllText(broken, "non è musica");
            _analysis.Want(new[] { broken, Signal.Sample("tono.flac") }, start: true);
            _ui.Until(() => _ready.Count == 1, "l'altro");
            Assert.True(_analysis.HasGivenUp(broken));
            Assert.Null(_analysis.Find(broken));
        }

        [Fact]
        public void Chi_non_serve_piu_si_lascia_perdere()
        {
            _analysis.Want(new[] { Signal.Sample("variabile.flac"), Signal.Sample("variabile.mp3") }, start: true);
            _analysis.Want(new[] { Signal.Sample("tono.flac") }, start: true);
            _ui.Until(() => _ready.Contains("tono.flac"), "quello nuovo");
            Thread.Sleep(60);
            _ui.Drain();
            Assert.Equal("tono.flac", Assert.Single(_ready.Where(r => r != "variabile.flac")));
        }

        [Fact]
        public void La_forma_cresce_solo_se_non_si_vedeva_gia()
        {
            string path = Signal.Sample("variabile.flac");
            var growing = new List<byte[]>();
            _analysis.Growing += (p, shape) => growing.Add(shape);
            _analysis.Want(new[] { path }, start: true);
            _ui.Until(() => _ready.Count == 1, "misura");
            Assert.InRange(growing.Count, 1, 7);

            // Come nel profilo di chi usava la prima versione: la forma c'è, la misura no.
            string file = Directory.GetFiles(_temp.File("forme")).Single();
            File.WriteAllBytes(file, File.ReadAllBytes(file).Take(400).ToArray());
            growing.Clear();
            using var newer = Make();
            newer.Growing += (p, shape) => growing.Add(shape);
            newer.Ready += (p, found) => _ready.Add("misurato");
            Assert.False(newer.Find(path)!.IsMeasured);
            newer.Want(new[] { path }, start: true);
            _ui.Until(() => _ready.Count == 2, "misura mancante");
            Assert.Empty(growing);
            Assert.True(newer.Find(path)!.IsMeasured);
        }
    }

    [Trait("Gruppo", "audio")]
    public class LevelingTests : IDisposable
    {
        private readonly TempFolder _temp = new TempFolder();
        private readonly FakeUi _ui = new FakeUi();
        private readonly List<float> _heard = new List<float>();
        private readonly Player _player;
        private readonly TrackAnalysis _analysis;
        private readonly Leveler _leveler;

        public LevelingTests()
        {
            _player = new Player(new AudioEngine(rate => new FakeOutput(rate, _heard) { Speed = 0 }), _ui.Post); // la musica aspetta le misure, per quanto ci mettano
            _analysis = new TrackAnalysis(new AnalysisCache(_temp.File("forme")), _ui.Post, patience: 5);
            _leveler = new Leveler(_player, _analysis) { IsOn = true };
        }

        public void Dispose() { _player.Dispose(); _analysis.Dispose(); _temp.Dispose(); }

        private static List<Track> Album(params string[] samples)
        {
            var album = new Album { Title = "Album" };
            foreach (string sample in samples) album.Tracks.Add(new Track(Signal.Sample(sample)) { Title = sample, DurationMs = 1000, TagsRead = true, AlbumGroup = album });
            return album.Tracks;
        }

        private double Level(int index) => 20 * Math.Log10(_player.LevelOf!(index < 0 ? _player.Queue.Current! : _player.Queue.Upcoming[index])());
        private double LoudnessOf(string sample) => _analysis.Find(Signal.Sample(sample))!.Loudness;
        private bool Measured(params string[] samples) => samples.All(s => _analysis.Find(Signal.Sample(s))?.IsMeasured == true);

        [Fact]
        public void Brani_sparsi_ognuno_il_suo_livello()
        {
            var tracks = Album("rumore.flac").Concat(Album("tono.flac")).Concat(Album("variabile.mp3")).ToList();
            _player.Play(tracks, 0, "Prova");
            _ui.Until(() => Measured("rumore.flac", "tono.flac"), "misure");
            Assert.Equal(-16 - LoudnessOf("rumore.flac"), Level(-1), 2);
            Assert.Equal(-16 - LoudnessOf("tono.flac"), Level(0), 2);
        }

        [Fact]
        public void Un_album_in_ordine_ha_un_livello_solo_ma_a_caso_no()
        {
            string[] samples = { "variabile.flac", "rumore.flac", "tono.flac", "parte1.flac", "parte2.flac" };
            _player.Play(Album(samples), 0, "Album");
            _ui.Until(() => Measured(samples), "misure"); // anche chi è lontano in coda: serve al livello dell'album
            double together = Level(-1);
            for (int i = 0; i < 4; i++) Assert.Equal(together, Level(i), 5);

            _player.Queue.Shuffle = true;
            for (int i = 0; i < 4; i++)
            {
                double alone = 20 * Math.Log10(Leveler.LevelFor(new[] { _analysis.Find(_player.Queue.Upcoming[i].Track.Path)! }));
                Assert.Equal(alone, Level(i), 5);
                Assert.NotEqual(together, alone, 1);
            }
        }

        [Fact]
        public void Prima_della_misura_si_tira_a_indovinare_poi_ci_si_corregge()
        {
            _player.Queue.Start(Album("tono-96k.flac"), 0, "Prova");
            Assert.InRange(Level(-1), -8, -2); // la musica di oggi è quasi tutta incisa forte
            _player.Play();
            _ui.Until(() => Measured("tono-96k.flac"), "misura");
            Assert.Equal(-16 - LoudnessOf("tono-96k.flac"), Level(-1), 2);
        }

        [Fact]
        public void Spento_non_tocca_nulla()
        {
            _player.Play(Album("rumore.flac"), 0, "Prova");
            _ui.Until(() => Measured("rumore.flac"), "misura");
            _leveler.IsOn = false;
            Assert.Equal(0, Level(-1), 5);
        }
    }
}
