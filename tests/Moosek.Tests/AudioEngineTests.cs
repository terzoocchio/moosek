using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Moosek.Audio;
using Xunit;

namespace Moosek.Tests
{
    /// <summary>Uscita finta: consuma i campioni venti volte più in fretta del vero e ricorda tutto ciò che si sarebbe sentito.</summary>
    internal sealed class FakeOutput : IAudioOutput
    {
        /// <summary>Quante volte più del vero corre la musica. Con zero resta ferma sul primo istante.</summary>
        public int Speed = 20;
        private readonly object _gate = new object();
        private readonly Queue<float> _queue = new Queue<float>();
        private readonly List<float> _heard;
        private readonly Stopwatch _clock = new Stopwatch();
        private long _consumed;

        public FakeOutput(int rate, List<float> heard) { SampleRate = rate; BufferFrames = rate; _heard = heard; }
        public int SampleRate { get; }
        public int BufferFrames { get; }
        public string DeviceId { get; set; } = "";
        public bool Broken;
        public float Gain;
        /// <summary>Il volume quando la si è chiusa.</summary>
        public float LastGain = -1;

        private void Consume()
        {
            long due = (long)(_clock.Elapsed.TotalSeconds * SampleRate * Speed) - _consumed;
            for (; due > 0 && _queue.Count > 0; due--, _consumed++)
                lock (_heard) _heard.Add(_queue.Dequeue());
            if (_queue.Count == 0) _consumed = (long)(_clock.Elapsed.TotalSeconds * SampleRate * Speed);
        }

        private void Check() { if (Broken) throw new AudioDeviceException(-1); }
        public int QueuedFrames { get { Check(); lock (_gate) { Consume(); return _queue.Count; } } }
        public void Write(float[] stereo, int frames) { Check(); lock (_gate) { Consume(); for (int i = 0; i < frames; i++) _queue.Enqueue(stereo[i * 2]); } }
        public void Start() { Check(); lock (_gate) _clock.Start(); }
        public void Stop() { Check(); lock (_gate) { Consume(); _clock.Stop(); } }
        public void Clear() { Check(); lock (_gate) _queue.Clear(); }
        public void SetGain(float gain) { Check(); Gain = gain; }
        public void Dispose() => LastGain = Gain;
    }

    [Trait("Gruppo", "audio")]
    public class AudioEngineTests : IDisposable
    {
        private readonly List<float> _heard = new List<float>();
        private readonly List<FakeOutput> _outputs = new List<FakeOutput>();
        private readonly BlockingCollection<AudioEvent> _events = new BlockingCollection<AudioEvent>();
        private readonly AudioEngine _engine;
        private int _speed = 20;

        public AudioEngineTests()
        {
            _engine = new AudioEngine(rate => { var o = new FakeOutput(rate, _heard) { Speed = _speed }; _outputs.Add(o); return o; });
            _engine.Raised += e => _events.Add(e);
        }

        public void Dispose() => _engine.Dispose();

        private AudioEvent Wait(AudioEventKind kind)
        {
            var limit = Stopwatch.StartNew();
            while (limit.ElapsedMilliseconds < 60000) // a computer occupato FFmpeg può metterci molto a partire
                if (_events.TryTake(out var e, 200) && e.Kind == kind) return e;
            throw new TimeoutException("Evento non arrivato: " + kind);
        }

        private float[] Heard() { lock (_heard) return _heard.ToArray(); }

        [Fact]
        public void Due_brani_si_attaccano_senza_un_campione_di_silenzio()
        {
            _engine.Open(new AudioSource(Signal.Sample("parte1.flac"), "A"), TimeSpan.Zero, true);
            _engine.SetNext(new AudioSource(Signal.Sample("parte2.flac"), "B"));
            Assert.Equal("A", Wait(AudioEventKind.TrackStarted).Token);
            Assert.Equal("B", Wait(AudioEventKind.TrackStarted).Token);
            Wait(AudioEventKind.Finished);

            var heard = Heard();
            Assert.Equal(88200, heard.Length);
            for (int i = 1000; i < 88000; i++)
                Assert.True(Math.Abs(heard[i] - 0.125 / Math.Sqrt(2) * Math.Sin(2 * Math.PI * i / 100.0)) < 0.001, "discontinuità al campione " + i);
        }

        [Fact]
        public void Con_l_equalizzatore_i_brani_restano_attaccati()
        {
            _engine.Equalize(new double[] { 0, 0, 0, 6, 0, 0, 0, 0, 0, 0 });
            _engine.Open(new AudioSource(Signal.Sample("parte1.flac"), "A"), TimeSpan.Zero, true);
            _engine.SetNext(new AudioSource(Signal.Sample("parte2.flac"), "B"));
            Wait(AudioEventKind.Finished);

            var heard = Heard();
            Assert.Equal(88200, heard.Length);
            // Un tono resta un tono: ogni campione è legato ai due vicini. Uno schiocco tra i brani romperebbe la regola.
            double twice = 2 * Math.Cos(2 * Math.PI / 100);
            for (int i = 20000; i < 80000; i++) Assert.True(Math.Abs(heard[i + 1] + heard[i - 1] - twice * heard[i]) < 0.001, "discontinuità al campione " + i);
        }

        [Fact]
        public void Cambiare_l_equalizzatore_si_sente_subito_e_non_sposta_il_punto()
        {
            _speed = 1; // come dal vero: l'uscita resta piena, e quando si cambia c'è qualcosa da buttare
            _engine.Open(new AudioSource(Signal.Sample("variabile.flac"), "A"), TimeSpan.FromSeconds(5), true);
            Until(() => _engine.IsSettled && Heard().Length > 1000);
            _engine.Pause();
            Until(() => _engine.IsSettled);
            Assert.True(_outputs[0].QueuedFrames > 0);
            var before = _engine.Now.Position;
            _engine.Equalize(new double[] { -12, -12, -12, -12, -12, -12, -12, -12, -12, -12 });
            Until(() => _outputs[0].QueuedFrames == 0); // ciò che era pronto con i suoni di prima è stato buttato
            Assert.InRange((_engine.Now.Position - before).TotalMilliseconds, -1, 1);
            int heard = Heard().Length;
            _engine.Play();
            Until(() => Heard().Length > heard + 5000);
            var full = Signal.DecodeLeft(Signal.Sample("variabile.flac"));
            int at = (int)Math.Round(before.TotalSeconds * 44100);
            var expected = full.Skip(at).Take(5000).SelectMany(v => new[] { v, v }).ToArray();
            new Equalizer(Enumerable.Repeat(-12.0, 10).ToArray(), 44100).Run(expected, 5000);
            var played = Heard();
            for (int i = 3000; i < 5000; i++) Assert.InRange(played[heard + i] - expected[i * 2], -0.002, 0.002); // l'inizio no: lì la musica rientra piano
        }

        private static void Until(Func<bool> condition)
        {
            var limit = Stopwatch.StartNew();
            while (!condition()) { Assert.True(limit.ElapsedMilliseconds < 60000, "non è successo"); Thread.Sleep(5); }
        }

        /// <summary>Quello che si dovrebbe sentire: A dal secondo 12, B che entra negli ultimi due.</summary>
        private static float[] Blended(float[] a, float[] b, int from, int length, int blend)
        {
            var mix = new float[length - from - blend + b.Length];
            for (int i = 0; i < mix.Length; i++)
            {
                int inside = i - (length - blend - from);
                double angle = Math.PI / 2 * inside / blend;
                mix[i] = inside < 0 ? a[from + i] : inside >= blend ? b[inside] : (float)(a[from + i] * Math.Cos(angle) + b[inside] * Math.Sin(angle));
            }
            return mix;
        }

        [Fact]
        public void Con_la_dissolvenza_un_brano_entra_mentre_l_altro_si_spegne()
        {
            _speed = 4; // il brano dopo si apre per tempo anche a computer occupato
            string one = Signal.Sample("variabile.flac"), two = Signal.Sample("tono.flac");
            float[] a = Signal.DecodeLeft(one), b = Signal.DecodeLeft(two);
            int from = a.Length - 4 * 44100;
            _engine.Open(new AudioSource(one, "A"), TimeSpan.FromSeconds(from / 44100.0), false);
            _engine.SetNext(new AudioSource(two, "B", null, TimeSpan.FromSeconds(1)));
            Until(() => _engine.IsSettled);
            _engine.Play();
            Assert.Equal("A", Wait(AudioEventKind.TrackStarted).Token);
            Assert.Equal("B", Wait(AudioEventKind.TrackStarted).Token);
            Wait(AudioEventKind.Finished);
            var heard = Heard();
            var expected = Blended(a, b, from, a.Length, 44100);
            Assert.Equal(expected.Length, heard.Length);
            for (int i = 1000; i < heard.Length; i++) Assert.True(Math.Abs(heard[i] - expected[i]) < 0.002, $"campione {i}: {heard[i]} invece di {expected[i]}");
        }

        [Theory, InlineData(false), InlineData(true)]
        public void Se_la_durata_e_solo_una_stima_la_dissolvenza_non_taglia_la_fine(bool measured)
        {
            _speed = 4;
            string one = Signal.Sample("stima.mp3");
            int whole = Signal.DecodeLeft(one).Length, next = Signal.DecodeLeft(Signal.Sample("tono.flac")).Length;
#if MAC
            using (var decoder = AudioDecoder.Open(one)) if (decoder.KnowsLength) { Assert.InRange(decoder.Duration.TotalSeconds, whole / 44100.0 - 0.05, whole / 44100.0 + 0.05); return; } // macOS lo misura giusto
#endif
            using (var decoder = AudioDecoder.Open(one)) Assert.True(!decoder.KnowsLength && decoder.Duration.TotalSeconds < whole / 44100.0 - 1, "questo file deve sembrare più corto di quel che è: " + decoder.Duration);
            _engine.Open(new AudioSource(one, "A", length: () => measured ? TimeSpan.FromSeconds(whole / 44100.0) : (TimeSpan?)null), TimeSpan.Zero, false);
            _engine.SetNext(new AudioSource(Signal.Sample("tono.flac"), "B", null, TimeSpan.FromSeconds(1)));
            Until(() => _engine.IsSettled);
            _engine.Play();
            Wait(AudioEventKind.Finished);
            Assert.InRange(Heard().Length, whole + next - (measured ? 44100 : 0) - 50, whole + next - (measured ? 44100 : 0) + 50); // una durata si arrotonda al millesimo
        }

        [Fact]
        public void Un_salto_o_una_scelta_durante_la_dissolvenza_non_lasciano_residui()
        {
            _speed = 1;
            string one = Signal.Sample("variabile.flac");
            var length = TimeSpan.FromSeconds(Signal.DecodeLeft(one).Length / 44100.0);
            _engine.Open(new AudioSource(one, "A"), length - TimeSpan.FromSeconds(5), false);
            _engine.SetNext(new AudioSource(one, "B", null, TimeSpan.FromSeconds(4)));
            Until(() => _engine.IsSettled);
            _engine.Play();
            Assert.Equal("A", Wait(AudioEventKind.TrackStarted).Token);
            Assert.Equal("B", Wait(AudioEventKind.TrackStarted).Token); // A si sta ancora spegnendo
            int before = Heard().Length;
            _engine.Seek(TimeSpan.FromSeconds(3));
            Until(() => Heard().Length > before + 30000);
            _engine.Pause();
            Until(() => _engine.IsSettled);
            var full = Signal.DecodeLeft(one);
            var heard = Heard();
            var stereo = heard.Skip(heard.Length - 1500).Take(500).SelectMany(v => new[] { v, v }).ToArray();
            int near = (int)(_engine.Now.Position.TotalSeconds * 44100) - 1500;
            Assert.InRange(Signal.Locate(full, stereo, near), near - 100, near + 100); // si sente solo B, al punto giusto
        }

        [Fact]
        public void Con_frequenze_diverse_la_dissolvenza_non_c_e_e_il_secondo_brano_parte_comunque()
        {
            _engine.Open(new AudioSource(Signal.Sample("parte1.flac"), "A"), TimeSpan.Zero, true);
            _engine.SetNext(new AudioSource(Signal.Sample("tono-96k.flac"), "B", null, TimeSpan.FromSeconds(1)));
            Wait(AudioEventKind.Finished);
            Assert.Equal(44100 + 192000, Heard().Length);
        }

        [Fact]
        public void Con_frequenze_diverse_il_secondo_brano_parte_comunque()
        {
            _engine.Open(new AudioSource(Signal.Sample("parte1.flac"), "A"), TimeSpan.Zero, true);
            _engine.SetNext(new AudioSource(Signal.Sample("tono-96k.flac"), "B"));
            Assert.Equal("A", Wait(AudioEventKind.TrackStarted).Token);
            Assert.Equal("B", Wait(AudioEventKind.TrackStarted).Token);
            Wait(AudioEventKind.Finished);
            Assert.Equal(new[] { 44100, 96000 }, _outputs.Select(o => o.SampleRate));
            Assert.Equal(44100 + 192000, Heard().Length);
        }

        [Fact]
        public void La_pausa_non_perde_campioni_e_ferma_l_orologio()
        {
            _engine.Open(new AudioSource(Signal.Sample("tono.flac"), "A"), TimeSpan.Zero, true);
            Wait(AudioEventKind.TrackStarted);
            Thread.Sleep(20);
            _engine.Pause();
            Wait(AudioEventKind.StateChanged); // avvio
            Wait(AudioEventKind.StateChanged); // pausa
            Assert.False(_engine.Now.Playing);
            var stopped = _engine.Now.Position;
            Thread.Sleep(60);
            Assert.Equal(stopped, _engine.Now.Position);
            _engine.Play();
            Wait(AudioEventKind.Finished);
            Assert.Equal(88200, Heard().Length);
        }

        [Fact]
        public void Il_salto_riparte_dal_punto_giusto()
        {
            _engine.Open(new AudioSource(Signal.Sample("variabile.flac"), "A"), TimeSpan.Zero, false);
            Wait(AudioEventKind.TrackStarted);
            _engine.Seek(TimeSpan.FromSeconds(7));
            _engine.Play();
            Wait(AudioEventKind.StateChanged);
            Assert.InRange(_engine.Now.Position.TotalSeconds, 6.99, 9.5);
            while (Heard().Length < 5000) Thread.Sleep(5);
            var full = Signal.DecodeLeft(Signal.Sample("variabile.flac"));
            var stereo = Heard().Skip(1000).Take(500).SelectMany(v => new[] { v, v }).ToArray();
            Assert.Equal(7 * 44100 + 1000, Signal.Locate(full, stereo, 7 * 44100 + 1000));
        }

        [Fact]
        public void Dopo_un_salto_l_orologio_segna_subito_il_punto_nuovo()
        {
            _engine.Open(new AudioSource(Signal.Sample("variabile.flac"), "A"), TimeSpan.Zero, false);
            Wait(AudioEventKind.TrackStarted);
            _engine.Seek(TimeSpan.FromSeconds(7));
            Assert.Equal(7, _engine.Now.Position.TotalSeconds, 2);
            _engine.Seek(TimeSpan.FromSeconds(500)); // oltre la fine: si ferma poco prima
            Assert.InRange((_engine.Now.Duration - _engine.Now.Position).TotalSeconds, 0.1, 0.3);
            _engine.Seek(TimeSpan.FromSeconds(3));
            Thread.Sleep(150); // il motore ha eseguito: conta l'ultimo salto
            Assert.Equal(3, _engine.Now.Position.TotalSeconds, 2);
        }

        [Fact]
        public void Il_file_in_ascolto_si_puo_sostituire_senza_interrompere_la_musica()
        {
            if (!Ffmpeg.IsAvailable) return;
            using var temp = new TempFolder();
            string path = Signal.Copy("rumore.tta", temp.Path), other = temp.File("nuovo.tta");
            File.Copy(path, other);
            _engine.Open(new AudioSource(path, "A"), TimeSpan.Zero, true);
            Wait(AudioEventKind.TrackStarted);
            _engine.WhileReleased(path, () => File.Replace(other, path, null));
            Assert.False(File.Exists(other));
            Wait(AudioEventKind.Finished);
            var expected = Signal.DecodeLeft(path);
            Assert.Equal(expected.Skip(1000), Heard().Skip(1000));
            Assert.Throws<IOException>(() => _engine.WhileReleased(path, () => throw new IOException("prova")));
        }

        [Theory]
        [InlineData("variabile.flac")]
        [InlineData("variabile.mp3")]
        [InlineData("rumore.tta")] // lo legge FFmpeg, che tiene il file bloccato
        public void Il_file_in_ascolto_puo_cambiare_nome_e_la_musica_continua(string sample)
        {
            if (sample.EndsWith("tta") && !Ffmpeg.IsAvailable) return;
            using var temp = new TempFolder();
            string path = Signal.Copy(sample, temp.Path), renamed = temp.File("altro nome" + Path.GetExtension(sample));
            _engine.Open(new AudioSource(path, "A"), TimeSpan.Zero, true);
            Wait(AudioEventKind.TrackStarted);
            _engine.WhileReleased(path, () => File.Move(path, renamed), renamed);
            _engine.Seek(TimeSpan.FromSeconds(1)); // il file si cerca di nuovo: adesso è là
            Assert.Equal("A", Wait(AudioEventKind.Finished).Token);
            Assert.False(File.Exists(path));
            _engine.WhileReleased(renamed, () => File.Delete(renamed)); // e nessuno lo tiene più
            Assert.False(File.Exists(renamed));
        }

        [Fact]
        public void Lo_scambio_di_un_file_avviene_una_volta_sola_anche_se_il_motore_si_chiude()
        {
            int done = 0;
            using (var gate = new ManualResetEventSlim())
            {
                _engine.Raised += e => { if (e.Kind == AudioEventKind.TrackStarted) gate.Wait(); }; // il motore è occupato: l'ordine resta in fila
                _engine.Open(new AudioSource(Signal.Sample("parte1.flac"), "A"), TimeSpan.Zero, true);
                var swap = System.Threading.Tasks.Task.Run(() => _engine.WhileReleased(@"C:\x.mp3", () => Interlocked.Increment(ref done)));
                Assert.False(swap.Wait(200));
                var closing = System.Threading.Tasks.Task.Run(_engine.Dispose);
                Thread.Sleep(50);
                gate.Set();
                Assert.True(System.Threading.Tasks.Task.WaitAll(new[] { swap, closing }, 8000));
            }
            Assert.Equal(1, done);
            _engine.WhileReleased(@"C:\x.mp3", () => done++); // a motore chiuso
            Assert.Equal(2, done);
        }

        [Fact]
        public void Un_file_rotto_viene_segnalato_e_il_motore_continua()
        {
            using var temp = new TempFolder();
            string fake = temp.File("finto.mp3");
            File.WriteAllText(fake, "niente");
            _engine.Open(new AudioSource(fake, "rotto"), TimeSpan.Zero, true);
            Assert.Equal("rotto", Wait(AudioEventKind.Failed).Token);
            _engine.Open(new AudioSource(Signal.Sample("parte1.flac"), "buono"), TimeSpan.Zero, true);
            Assert.Equal("buono", Wait(AudioEventKind.TrackStarted).Token);
            Wait(AudioEventKind.Finished);
        }

        [Fact]
        public void Se_il_prossimo_e_rotto_lo_dice_e_finisce()
        {
            _engine.Open(new AudioSource(Signal.Sample("parte1.flac"), "A"), TimeSpan.Zero, true);
            _engine.SetNext(new AudioSource(@"C:\non\esiste.mp3", "B"));
            Assert.Equal("B", Wait(AudioEventKind.Failed).Token);
            Wait(AudioEventKind.Finished);
        }

        [Fact]
        public void Se_l_uscita_sparisce_va_in_pausa_e_riparte_dallo_stesso_punto()
        {
            _engine.Open(new AudioSource(Signal.Sample("variabile.flac"), "A"), TimeSpan.Zero, true);
            Wait(AudioEventKind.TrackStarted);
            Thread.Sleep(100);
            _outputs[0].Broken = true;
            Wait(AudioEventKind.DeviceLost);
            var position = _engine.Now.Position;
            Assert.False(_engine.Now.Playing);
            Assert.True(position > TimeSpan.Zero);
            _engine.Play();
            Wait(AudioEventKind.Finished);
            Assert.Equal(2, _outputs.Count);
        }

        [Fact]
        public void Senza_un_uscita_audio_lo_dice_e_appena_c_e_suona()
        {
            bool plugged = false;
            using var engine = new AudioEngine(rate => plugged ? new FakeOutput(rate, _heard) : throw new AudioDeviceException(-1));
            engine.Raised += e => _events.Add(e);
            engine.Open(new AudioSource(Signal.Sample("parte1.flac"), "A"), TimeSpan.Zero, true);
            Wait(AudioEventKind.DeviceLost);
            Assert.False(engine.Now.Playing);
            plugged = true;
            engine.Play();
            Assert.Equal("A", Wait(AudioEventKind.Finished).Token);
        }

        [Fact]
        public void Tornando_indietro_a_fine_brano_il_successivo_non_si_perde()
        {
            var whole = Signal.DecodeLeft(Signal.Sample("parte1.flac"));
            _engine.Open(new AudioSource(Signal.Sample("parte1.flac"), "A"), TimeSpan.FromSeconds(whole.Length / 44100.0 - 0.4), false);
            _engine.SetNext(new AudioSource(Signal.Sample("parte2.flac"), "B"));
            _engine.Play(); // qui il secondo entra già nell'uscita
            _engine.Seek(TimeSpan.Zero);
            Assert.Equal("A", Wait(AudioEventKind.TrackStarted).Token);
            Assert.Equal("B", Wait(AudioEventKind.TrackStarted).Token);
            Assert.Equal("B", Wait(AudioEventKind.Finished).Token);
        }

        private static double Loudest(float[] samples, int from, int count) => samples.Skip(from).Take(count).Max(v => Math.Abs(v));

        [Fact]
        public void Ogni_brano_suona_al_suo_livello_dal_primo_campione()
        {
            _engine.Open(new AudioSource(Signal.Sample("parte1.flac"), "A", () => 0.5f), TimeSpan.Zero, true);
            _engine.SetNext(new AudioSource(Signal.Sample("parte2.flac"), "B", () => 2f));
            Wait(AudioEventKind.Finished);
            var heard = Heard();
            double plain = Loudest(Signal.DecodeLeft(Signal.Sample("parte1.flac")), 1000, 40000);
            Assert.Equal(plain * 0.5, Loudest(heard, 1000, 43000), 3);
            Assert.Equal(plain * 0.5, Loudest(heard, 43900, 200), 3); // fino all'ultimo campione del primo
            Assert.Equal(plain * 2, Loudest(heard, 44100, 200), 2);   // e subito dopo, senza sfumare
        }

        [Fact]
        public void Un_livello_che_cambia_a_brano_iniziato_scivola_senza_scalini()
        {
            float level = 1;
            _engine.Open(new AudioSource(Signal.Sample("tono-96k.flac"), "A", () => level), TimeSpan.Zero, false);
            Wait(AudioEventKind.TrackStarted);
            level = 0.25f;
            _engine.Relevel();
            _engine.Play();
            Wait(AudioEventKind.Finished);
            var heard = Heard();
            var plain = Signal.DecodeLeft(Signal.Sample("tono-96k.flac"));
            // Il rapporto con l'originale, periodo per periodo: scende poco alla volta e arriva dove deve.
            var ratios = Enumerable.Range(1, heard.Length / 960 - 2).Select(i => Loudest(heard, i * 960, 960) / Loudest(plain, i * 960, 960)).ToList();
            Assert.InRange(ratios[0], 0.95, 1.01);
            for (int i = 1; i < ratios.Count; i++) Assert.InRange(ratios[i - 1] - ratios[i], -0.005, 0.03);
            Assert.InRange(ratios[ratios.Count - 1], 0.24, 0.3);
        }

        [Fact]
        public void Il_livello_resta_dopo_un_salto_e_se_non_cambia_nulla()
        {
            _engine.Open(new AudioSource(Signal.Sample("variabile.flac"), "A", () => 0.5f), TimeSpan.Zero, false);
            Wait(AudioEventKind.TrackStarted);
            _engine.Seek(TimeSpan.FromSeconds(3.5));
            _engine.Relevel();
            _engine.Play();
            while (Heard().Length < 60000) Thread.Sleep(5);
            var plain = Signal.DecodeLeft(Signal.Sample("variabile.flac"));
            Assert.Equal(Loudest(plain, (int)(3.5 * 44100) + 1000, 50000) * 0.5, Loudest(Heard(), 1000, 50000), 2);
        }

        [Fact]
        public void Cambiando_uscita_la_musica_continua_da_li()
        {
            using var engine = Choosing();
            engine.Open(new AudioSource(Signal.Sample("tono.flac"), "A"), TimeSpan.Zero, true);
            Wait(AudioEventKind.TrackStarted);
            while (Heard().Length < 5000) Thread.Sleep(5);
            engine.Device = "cuffie";
            engine.Device = "cuffie"; // la stessa: non si interrompe niente
            Wait(AudioEventKind.Finished);
            Assert.Equal(new[] { "", "cuffie" }, _outputs.Select(o => o.DeviceId));
            Assert.Equal(0, _outputs[0].LastGain); // si abbassa, poi si chiude: niente schiocchi
            Assert.InRange(Heard().Length, 88200 - 4410, 88200 + 4410); // riparte da dove si era arrivati ad ascoltare
        }

        /// <param name="busy">Un'uscita che c'è, ma non si lascia aprire.</param>
        private AudioEngine Choosing(string? busy = null)
        {
            var engine = new AudioEngine((rate, device) =>
            {
                if (device == busy) throw new AudioDeviceException(-1);
                var output = new FakeOutput(rate, _heard) { DeviceId = device };
                _outputs.Add(output);
                return output;
            });
            engine.Raised += e => _events.Add(e);
            return engine;
        }

        [Fact]
        public void Se_l_uscita_scelta_non_si_apre_si_usa_quella_di_Windows()
        {
            using var engine = Choosing(busy: "dac"); // un altro programma la tiene tutta per sé
            engine.Device = "dac";
            engine.Open(new AudioSource(Signal.Sample("parte1.flac"), "A"), TimeSpan.Zero, true);
            Wait(AudioEventKind.Finished);
            Assert.Equal(new[] { "" }, _outputs.Select(o => o.DeviceId));
        }

        [Fact]
        public void Se_quella_di_prima_e_appena_sparita_ci_si_ferma_invece_di_suonare_altrove()
        {
            using var engine = Choosing();
            engine.Open(new AudioSource(Signal.Sample("variabile.flac"), "A"), TimeSpan.Zero, true);
            Wait(AudioEventKind.TrackStarted);
            while (Heard().Length < 5000) Thread.Sleep(5);
            _outputs[0].Broken = true;
            engine.Device = "casse";
            Wait(AudioEventKind.DeviceLost);
            Assert.False(engine.Now.Playing);
            engine.Play();
            while (_outputs.Count < 2) Thread.Sleep(5);
            Assert.Equal("casse", _outputs[1].DeviceId);
        }

        [Fact]
        public void Un_uscita_scelta_da_fermi_si_usa_al_prossimo_avvio()
        {
            using var engine = Choosing();
            engine.Device = "casse";
            engine.Open(new AudioSource(Signal.Sample("parte1.flac"), "A"), TimeSpan.Zero, false);
            Wait(AudioEventKind.TrackStarted);
            Assert.Empty(_outputs);
            engine.Play();
            Wait(AudioEventKind.Finished);
            Assert.Equal(new[] { "casse" }, _outputs.Select(o => o.DeviceId));
        }

        [Fact]
        public void Scelte_rapide_contano_solo_l_ultima()
        {
            for (int i = 0; i < 20; i++) _engine.Open(new AudioSource(Signal.Sample("tono.flac"), i), TimeSpan.Zero, true);
            object? last;
            do last = Wait(AudioEventKind.TrackStarted).Token; while (!19.Equals(last));
            Assert.Equal(19, _engine.Now.Token);
        }
    }
}
