using System;
using System.IO;
using System.Linq;
using Moosek.Audio;
using Xunit;
using Xunit.Abstractions;

namespace Moosek.Tests
{
    [Trait("Gruppo", "audio")]
    public class AudioDecoderTests
    {
        private readonly ITestOutputHelper _log;
        public AudioDecoderTests(ITestOutputHelper log) => _log = log;

        [Theory]
        [InlineData("tono.mp3")] [InlineData("tono.m4a")] [InlineData("tono-alac.m4a")] [InlineData("tono.flac")]
        [InlineData("tono-mono.wav")] [InlineData("tono.wma")]
        [InlineData("tono-96k.flac")]
        public void Decodifica_ogni_formato(string name)
        {
            using var decoder = AudioDecoder.Open(Signal.Sample(name));
            var left = Signal.ReadLeft(decoder);
            double rate = decoder.SampleRate;
            _log.WriteLine($"{name}: {rate} Hz, {left.Length / rate:0.000}s dichiarati {decoder.Duration.TotalSeconds:0.000}s, tono {Signal.Frequency(left, decoder.SampleRate):0.0}");
            Assert.InRange(left.Length / rate, 1.99, 2.01);
            Assert.InRange(decoder.Duration.TotalSeconds, 1.99, 2.01);
            Assert.InRange(Signal.Frequency(left, decoder.SampleRate), 439, 443);
        }

        [Theory]
        [InlineData("tono.mp3")] [InlineData("tono.m4a")] [InlineData("tono.flac")] [InlineData("tono-mono.wav")]
        public void Il_salto_arriva_nel_punto_esatto(string name)
        {
            int total = Signal.DecodeLeft(Signal.Sample(name)).Length;
            using var decoder = AudioDecoder.Open(Signal.Sample(name));
            decoder.Seek(TimeSpan.FromSeconds(1.5));
            int rest = Signal.ReadLeft(decoder).Length;
            _log.WriteLine($"{name}: totale {total}, dopo il salto {rest}, atteso {total - 66150}");
            Assert.InRange(rest, total - 66150 - 1200, total - 66150 + 1200);
        }

        /// <summary>Nel rumore ogni punto è unico: si vede dove si atterra davvero, anche dopo aver già letto e saltato.</summary>
        [Theory]
        [InlineData("rumore.flac", 0)] [InlineData("rumore.mp3", 0)] [InlineData("rumore.m4a", 2)]
#if MAC
        [InlineData("rumore.wma", 4500)] // lo legge FFmpeg, che nei WMA salta al blocco più vicino: un decimo di secondo
#else
        [InlineData("rumore.wma", 30)]
#endif
        [InlineData("variabile.flac", 0)] [InlineData("variabile.mp3", 0)]
        public void Salti_ripetuti_atterrano_sul_contenuto_giusto(string name, int tolerance)
        {
            var full = Signal.DecodeLeft(Signal.Sample(name));
            using var decoder = AudioDecoder.Open(Signal.Sample(name));
            var some = new float[3000];
            decoder.Read(some, 0, some.Length);
            foreach (double seconds in name.StartsWith("variabile") ? new[] { 7.0, 4.2, 13.9, 0.5, 10.01, 0.0 } : new[] { 2.5, 0.7, 3.1, 0.0, 1.234 })
            {
                decoder.Seek(TimeSpan.FromSeconds(seconds));
                decoder.Read(some, 0, some.Length);
                int expected = (int)Math.Round(seconds * 44100), landed = Signal.Locate(full, some, expected);
                _log.WriteLine($"{name} {seconds}s: scarto {landed - expected}");
                Assert.InRange(landed - expected, -tolerance, tolerance);
            }
        }

        [Theory]
        [InlineData("variabile.mp3")] [InlineData("variabile.flac")] [InlineData("rumore.flac")]
        public void Cambiate_le_etichette_i_salti_restano_esatti(string name)
        {
            using var temp = new TempFolder();
            string path = Signal.Copy(name, temp.Path);
            var full = Signal.DecodeLeft(path);
            using var decoder = AudioDecoder.Open(path);
            decoder.Seek(TimeSpan.FromSeconds(1)); // qui impara dove si trovano i blocchi
            var buffer = new float[2400];
            decoder.Read(buffer, 0, buffer.Length);

            decoder.Release(); // come fa il motore prima dello scambio
            var cover = new byte[400_000];
            new Random(3).NextBytes(cover);
            Moosek.Tags.TagWriter.Write(path, new Moosek.Tags.TagEdit { Cover = cover }); // tutto l'audio si sposta di 400 KB

            foreach (double seconds in new[] { 1.5, 0.4, 0 })
            {
                decoder.Seek(TimeSpan.FromSeconds(seconds));
                for (int done = 0, n; done < buffer.Length; done += n) if ((n = decoder.Read(buffer, done, buffer.Length - done)) == 0) break;
                Assert.Equal((int)Math.Round(seconds * decoder.SampleRate), Signal.Locate(full, buffer, (int)(seconds * decoder.SampleRate)));
            }
        }

        [Fact]
        public void Il_file_si_puo_sostituire_mentre_e_aperto()
        {
            using var temp = new TempFolder();
            string playing = Signal.Copy("tono.flac", temp.Path);
            string fresh = Signal.Copy("parte1.flac", temp.Path);
            using var decoder = AudioDecoder.Open(playing);
            var some = new float[2000];
            Assert.Equal(2000, decoder.Read(some, 0, 2000));
            File.Replace(fresh, playing, null);
            Assert.InRange(Signal.ReadLeft(decoder).Length + 1000, 88000, 88400); // continua a leggere il vecchio contenuto
        }

        [Fact]
        public void Un_file_che_non_e_audio_da_un_errore_chiaro()
        {
            using var temp = new TempFolder();
            string fake = temp.File("finto.mp3");
            File.WriteAllText(fake, "non sono musica");
            Assert.Throws<AudioFormatException>(() => AudioDecoder.Open(fake));
            Assert.ThrowsAny<IOException>(() => AudioDecoder.Open(temp.File("assente.mp3")));
        }

        [Theory]
        [InlineData("impulso.flac")] [InlineData("impulso.mp3")] [InlineData("impulso-vbr.mp3")] [InlineData("impulso.m4a")]
        public void Il_silenzio_degli_encoder_viene_tolto_al_campione(string name)
        {
            var left = Signal.DecodeLeft(Signal.Sample(name));
            Assert.Equal(22050, Signal.PeakIndex(left));
            Assert.Equal(44100, left.Length);
        }

        [Theory]
        [InlineData("parte1.flac", "parte2.flac")] [InlineData("parte1.mp3", "parte2.mp3")]
        public void Due_file_consecutivi_ricompongono_il_segnale_continuo(string first, string second)
        {
            var joined = Signal.DecodeLeft(Signal.Sample(first)).Concat(Signal.DecodeLeft(Signal.Sample(second))).ToArray();
            Assert.Equal(88200, joined.Length);
            double worst = 0;
            for (int i = 2000; i < 86000; i++) // il tono è perfetto: ogni salto di fase si vede subito
                worst = Math.Max(worst, Math.Abs(joined[i] - 0.125 / Math.Sqrt(2) * Math.Sin(2 * Math.PI * i / 100.0)));
            _log.WriteLine($"{first}: scarto massimo {worst:0.0000}");
            Assert.True(worst < 0.02, $"scarto {worst}");
        }

        [Theory]
        [InlineData("impulso.flac")] [InlineData("impulso.mp3")] [InlineData("impulso-vbr.mp3")] [InlineData("impulso.m4a")]
        public void Dopo_un_salto_le_posizioni_restano_corrette(string name)
        {
            using var decoder = AudioDecoder.Open(Signal.Sample(name));
            decoder.Seek(TimeSpan.FromSeconds(0.25));
            Assert.InRange(Signal.PeakIndex(Signal.ReadLeft(decoder)), 11025 - 2, 11025 + 2);
            decoder.Seek(TimeSpan.Zero);
            Assert.InRange(Signal.PeakIndex(Signal.ReadLeft(decoder)), 22050 - 2, 22050 + 2);
        }

        /// <summary>Formati che Windows non conosce. Senza FFmpeg installato questa prova non ha nulla da verificare.</summary>
        [Theory]
        [InlineData("rumore.ogg", 200)] [InlineData("rumore.opus", 200)] [InlineData("rumore.wv", 0)] [InlineData("rumore.tta", 0)]
        [InlineData("rumore.aiff", 0)] [InlineData("rumore-adpcm.wav", 0)]
        public void Gli_altri_formati_si_leggono_con_FFmpeg_e_saltano_esatti(string name, int tolerance)
        {
            if (!Ffmpeg.IsAvailable) { _log.WriteLine("FFmpeg non installato"); return; }
            using var decoder = AudioDecoder.Open(Signal.Sample(name));
#if MAC
            if (!name.EndsWith(".aiff")) // questo macOS lo conosce
#endif
            Assert.IsType<FfmpegDecoder>(decoder);
            var full = Signal.ReadLeft(decoder);
            double rate = decoder.SampleRate;
            Assert.InRange(decoder.Duration.TotalSeconds, full.Length / rate - 0.3, full.Length / rate + 0.3);
            var some = new float[3000];
            foreach (double seconds in new[] { 1.5, 0.4 })
            {
                decoder.Seek(TimeSpan.FromSeconds(seconds));
                Assert.Equal(some.Length, decoder.Read(some, 0, some.Length));
                int expected = (int)Math.Round(seconds * rate), landed = Signal.Locate(full, some, expected);
                _log.WriteLine($"{name} {seconds}s: scarto {landed - expected}");
                Assert.InRange(landed - expected, -tolerance, tolerance);
            }
        }

        [Theory]
        [InlineData("rumore.wv")] [InlineData("rumore.tta")]
        public void Il_file_si_puo_sostituire_a_meta_lettura_senza_perdere_un_campione(string name)
        {
            if (!Ffmpeg.IsAvailable) { _log.WriteLine("FFmpeg non installato"); return; }
            var expected = Signal.DecodeLeft(Signal.Sample(name));
            using var folder = new TempFolder();
            string path = Signal.Copy(name, folder.Path), other = folder.File("nuovo" + Path.GetExtension(name));
            File.Copy(path, other);
            using var decoder = AudioDecoder.Open(path);
            var heard = new System.Collections.Generic.List<float>();
            var chunk = new float[20000];
            Assert.Equal(chunk.Length, decoder.Read(chunk, 0, chunk.Length));
            for (int i = 0; i < chunk.Length; i += 2) heard.Add(chunk[i]);
            decoder.Release();
            File.Replace(other, path, null);
            heard.AddRange(Signal.ReadLeft(decoder));
            Assert.Equal(expected, heard);
        }

        [Theory]
        [InlineData(44100, 44100)] [InlineData(8000, 32000)] [InlineData(11025, 22050)] [InlineData(352800, 176400)]
        [InlineData(2822400, 176400)] [InlineData(192000, 192000)] [InlineData(0, 48000)]
        public void Le_frequenze_insolite_diventano_accettabili_per_la_scheda_audio(int source, int expected) =>
            Assert.Equal(expected, FfmpegDecoder.OutputRate(source));
    }
}
