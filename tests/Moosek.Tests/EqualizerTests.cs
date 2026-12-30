using System;
using System.Linq;
using Moosek.Audio;
using Xunit;

namespace Moosek.Tests
{
    public class EqualizerTests
    {
        private static double[] Only(int band, double gain) => Enumerable.Range(0, 10).Select(i => i == band ? gain : 0.0).ToArray();

        private static float[] Tone(double frequency, int rate, int frames, double level)
        {
            var sound = new float[frames * 2];
            for (int i = 0; i < frames; i++) sound[i * 2] = sound[i * 2 + 1] = (float)(level * Math.Sin(2 * Math.PI * frequency * i / rate));
            return sound;
        }

        private static double Rms(float[] sound, int from) => Math.Sqrt(sound.Skip(from).Average(s => (double)s * s));

        private static void RunInPieces(Equalizer equalizer, float[] sound, int piece)
        {
            for (int at = 0; at < sound.Length; at += piece * 2)
            {
                var part = sound.Skip(at).Take(piece * 2).ToArray();
                equalizer.Run(part, part.Length / 2);
                Array.Copy(part, 0, sound, at, part.Length);
            }
        }

        [Theory]
        [InlineData(44100, 1, 62.5, 6)]
        [InlineData(48000, 5, 1000, -9)]
        [InlineData(96000, 8, 8000, 12)]
        public void Ogni_banda_cambia_la_sua_frequenza_di_quanto_si_chiede(int rate, int band, double frequency, double gain)
        {
            var gains = Only(band, gain);
            var sound = Tone(frequency, rate, rate, 0.1);
            double before = Rms(sound, rate);
            new Equalizer(gains, rate).Run(sound, rate);
            Assert.Equal(gain + Equalizer.Preamp(gains, rate), 20 * Math.Log10(Rms(sound, rate) / before), 1);
        }

        [Fact]
        public void Le_frequenze_lontane_restano_come_sono()
        {
            Assert.InRange(Equalizer.Response(Only(1, 12), 4000), -0.1, 0.1);
        }

        [Fact]
        public void Tutto_a_zero_non_tocca_i_campioni()
        {
            var sound = Tone(440, 44100, 4410, 1);
            var copy = sound.ToArray();
            new Equalizer(new double[10], 44100).Run(sound, 4410);
            Assert.Equal(copy, sound);
            Assert.True(Equalizer.IsFlat(new double[10]));
        }

        [Fact]
        public void Anche_al_massimo_non_distorce()
        {
            var gains = Enumerable.Range(0, 10).Select(i => i % 2 == 0 ? 12.0 : -12.0).ToArray();
            var random = new Random(7);
            var sound = Enumerable.Range(0, 88200).Select(i => random.Next(2) == 0 ? -1f : 1f).ToArray(); // il segnale più forte che ci sia
            RunInPieces(new Equalizer(gains, 44100), sound, 4096);
            Assert.True(sound.Max(s => Math.Abs(s)) <= 0.9851f);
        }

        [Fact]
        public void Sotto_il_limite_i_blocchi_non_lasciano_segni()
        {
            var gains = Only(3, 8);
            var whole = Tone(250, 44100, 20000, 0.5);
            var pieces = whole.ToArray();
            new Equalizer(gains, 44100).Run(whole, 20000);
            RunInPieces(new Equalizer(gains, 44100), pieces, 777);
            for (int i = 0; i < whole.Length; i++) Assert.InRange(pieces[i], whole[i] - 1e-5f, whole[i] + 1e-5f);
        }

        [Fact]
        public void Una_curva_si_scrive_e_si_rilegge()
        {
            var gains = new double[] { -12, 0, 1.5, 0, 0, 0, 0, 0, 0, 12 };
            Assert.Equal(gains, EqualizerPresets.Parse(EqualizerPresets.Write(gains)));
            Assert.Equal(new double[10], EqualizerPresets.Parse(""));
            Assert.Equal(new double[] { 12, 0, 3, 0, 0, 0, 0, 0, 0, 0 }, EqualizerPresets.Parse("99 boh 3 NaN"));
            foreach (var preset in EqualizerPresets.All) Assert.Equal((10, preset.Name), (preset.Gains.Length, EqualizerPresets.NameOf(preset.Gains)));
        }

        [Fact]
        public void Le_bande_oltre_la_frequenza_del_file_si_saltano()
        {
            var sound = Tone(1000, 22050, 2205, 0.5);
            var copy = sound.ToArray();
            new Equalizer(Only(9, 12), 22050).Run(sound, 2205);
            Assert.Equal(copy, sound);
        }
    }
}
