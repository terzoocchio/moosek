using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Moosek.Audio;
using Xunit;
using Xunit.Abstractions;

namespace Moosek.Tests
{
    /// <summary>I segnali di prova sono quelli di EBU Tech 3341, il documento con cui si collauda un misuratore.</summary>
    [Trait("Gruppo", "audio")]
    public class LoudnessTests
    {
        private readonly ITestOutputHelper _log;
        public LoudnessTests(ITestOutputHelper log) => _log = log;

        /// <summary>Un tono a 1000 Hz sui due canali, fatto di tratti con livelli diversi.</summary>
        private static LoudnessMeter Tone(int rate, params (double Decibels, double Seconds)[] parts)
        {
            var meter = new LoudnessMeter(rate);
            var buffer = new float[4096];
            int filled = 0;
            long at = 0;
            foreach (var (decibels, seconds) in parts)
            {
                double top = Math.Pow(10, decibels / 20);
                for (long i = 0; i < (long)(seconds * rate); i++, at++)
                {
                    buffer[filled] = buffer[filled + 1] = (float)(top * Math.Sin(2 * Math.PI * 1000 * at / rate));
                    if ((filled += 2) < buffer.Length) continue;
                    meter.Add(buffer, filled);
                    filled = 0;
                }
            }
            meter.Add(buffer, filled);
            return meter;
        }

        [Theory]
        [InlineData(44100)]
        [InlineData(48000)]
        [InlineData(96000)]
        [InlineData(22050)]
        public void Il_tono_di_riferimento_misura_meno_23(int rate)
        {
            var meter = Tone(rate, (-23, 20));
            Assert.Equal(-23, (double)meter.Loudness, 1);
            Assert.Equal(-23, 20 * Math.Log10(meter.Peak), 1);
        }

        [Fact]
        public void Le_parti_piano_non_abbassano_la_misura()
        {
            Assert.Equal(-23, (double)Tone(48000, (-36, 10), (-23, 60), (-36, 10)).Loudness, 1);
            Assert.Equal(-23, (double)Tone(48000, (-72, 10), (-36, 10), (-23, 60), (-36, 10), (-72, 10)).Loudness, 1);
            Assert.Equal(-23, (double)Tone(48000, (-26, 20), (-20, 20.1), (-26, 20)).Loudness, 1);
        }

        [Fact]
        public void Il_silenzio_non_ha_un_livello()
        {
            Assert.True(float.IsNegativeInfinity(Tone(44100, (-200, 3)).Loudness));
            Assert.True(float.IsNegativeInfinity(new LoudnessMeter(44100).Loudness));
            Assert.Equal(0, new LoudnessMeter(44100).Peak);
        }

        [Theory] // valori misurati con il filtro ebur128 di FFmpeg sugli stessi file
        [InlineData("variabile.flac", -19.6, -9.3)]
        [InlineData("variabile.mp3", -19.7, -9.0)]
        [InlineData("rumore.flac", -20.7, -11.0)]
        [InlineData("tono-96k.flac", -21.8, -21.1)]
        [InlineData("tono.flac", -21.8, -21.1)]
        public void Sui_file_dice_quello_che_dice_FFmpeg(string name, double loudness, double peak)
        {
            var found = Analysis.Of(Signal.Sample(name), CancellationToken.None);
            _log.WriteLine($"{name}: {found.Loudness:0.00} LUFS, picco {20 * Math.Log10(found.Peak):0.00} dB");
            Assert.InRange(found.Loudness, loudness - 0.11, loudness + 0.11);
            Assert.InRange(20 * Math.Log10(found.Peak), peak - 0.11, peak + 0.11);
        }

        [Fact]
        [Trait("Gruppo", "tempi")]
        public void Misurare_costa_poco_rispetto_a_decodificare()
        {
            var noise = new float[44100 * 2 * 2]; // pezzi corti e tante prove: così almeno una non viene interrotta da altri programmi
            var quiet = new float[noise.Length];
            var random = new Random(1);
            for (int i = 0; i < noise.Length; i++) noise[i] = (float)(random.NextDouble() - 0.5);
            double perMinute = Signal.Best(40, 100 / 30.0, () => new LoudnessMeter(44100).Add(noise, noise.Length)) * 30;
            double silence = Signal.Best(40, 100 / 30.0, () => new LoudnessMeter(44100).Add(quiet, quiet.Length)) * 30;
            _log.WriteLine($"{perMinute:0.0} ms per minuto di musica, {silence:0.0} di silenzio");
            Assert.True(perMinute < 100, perMinute + " ms"); // decodificarlo ne chiede da quattro a sette volte tanto
            Assert.True(silence < 100, silence + " ms");
        }
    }

    [Trait("Gruppo", "audio")]
    public class AnalysisTests
    {
        [Fact]
        public void La_forma_distingue_le_parti_piano_da_quelle_forti()
        {
            var found = Analysis.Of(Signal.Sample("variabile.mp3"), CancellationToken.None);
            Assert.InRange(found.Duration.TotalSeconds, 14.99, 15.01);
            Assert.Equal(Analysis.Buckets, found.Shape.Length);
            double At(double from, double to) => found.Shape.Skip((int)(from / 15 * 400)).Take((int)((to - from) / 15 * 400)).Average(b => (double)b);
            double quiet = At(0.5, 2.5), loud = At(3.5, 5.5); // 0-3 s quasi silenzio, 3-6 s forte
            Assert.True(loud > 60 && loud > quiet * 8, $"piano {quiet:0}, forte {loud:0}");
        }

        [Fact]
        public void La_forma_cresce_mentre_si_legge()
        {
            var partial = new List<byte[]>();
            Analysis.Of(Signal.Sample("variabile.flac"), CancellationToken.None, partial.Add);
            Assert.InRange(partial.Count, 3, 7);
            Assert.True(partial[0].Count(b => b > 0) < partial[partial.Count - 1].Count(b => b > 0));
        }

        [Fact]
        public void Riduce_le_barre_senza_perdere_i_livelli()
        {
            var shape = Enumerable.Repeat((byte)255, 200).Concat(Enumerable.Repeat((byte)0, 200)).ToArray();
            Assert.Equal(new[] { 1f, 1, 1, 1, 1, 0, 0, 0, 0, 0 }, Analysis.Resample(shape, 10));
            Assert.Empty(Analysis.Resample(shape, 0));
            Assert.Equal(800, Analysis.Resample(shape, 800).Length);
        }

        [Fact]
        public void Quello_che_si_sa_di_un_brano_si_ritrova()
        {
            using var temp = new TempFolder();
            var cache = new AnalysisCache(temp.File("forme"));
            Assert.Null(cache.TryGet(@"C:\Musica\uno.mp3"));
            var shape = Enumerable.Range(0, 400).Select(i => (byte)i).ToArray();
            cache.Store(@"C:\Musica\uno.mp3", new Analysis(shape, TimeSpan.FromMilliseconds(183250), -9.87f, 1.05f));
            var back = cache.TryGet(@"c:\musica\UNO.mp3")!;
            Assert.Equal(shape, back.Shape);
            Assert.Equal((183250, -9.87f, 1.05f, true), ((int)back.Duration.TotalMilliseconds, back.Loudness, back.Peak, back.IsMeasured));

            cache.Move(@"C:\Musica\uno.mp3", @"C:\Musica\Pop\01 - uno.mp3");
            Assert.Null(cache.TryGet(@"C:\Musica\uno.mp3"));
            Assert.Equal(-9.87f, cache.TryGet(@"C:\Musica\Pop\01 - uno.mp3")!.Loudness);
            cache.Move(@"C:\Musica\mai visto.mp3", @"C:\Musica\altro.mp3"); // non c'è: niente da fare
        }

        [Fact]
        public void Le_forme_salvate_dalla_prima_versione_valgono_ancora_ma_si_rimisurano()
        {
            using var temp = new TempFolder();
            var cache = new AnalysisCache(temp.Path);
            cache.Store(@"C:\Musica\uno.mp3", new Analysis(new byte[400], TimeSpan.FromSeconds(1), -9, 1));
            string file = Directory.GetFiles(temp.Path).Single();
            File.WriteAllBytes(file, Enumerable.Repeat((byte)7, 400).ToArray());
            var old = cache.TryGet(@"C:\Musica\uno.mp3")!;
            Assert.Equal(7, old.Shape[399]);
            Assert.False(old.IsMeasured);
            File.WriteAllBytes(file, new byte[123]);
            Assert.Null(cache.TryGet(@"C:\Musica\uno.mp3"));
        }
    }
}
