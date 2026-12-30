using System;
using System.Collections.Generic;
using System.Linq;

namespace Moosek.Audio
{
    /// <summary>
    /// Dieci bande, una per ottava. Ciò che si alza farebbe distorcere la musica già al massimo: tutto il resto scende di
    /// quanto serve, e un limitatore trattiene i picchi che restano. Senza regolazioni i campioni non si toccano.
    /// </summary>
    internal sealed class Equalizer
    {
        public const double MaxGain = 12;
        private const double Width = 1.41;          // il Q di un filtro largo un'ottava
        private const float Ceiling = 0.985f;       // un soffio sotto il massimo
        private const double Quiet = 1e-15;         // sotto, i numeri così piccoli rallentano il processore

        public static readonly IReadOnlyList<double> Frequencies = new double[] { 31.25, 62.5, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 };

        /// <summary>Un filtro a campana, con la sua memoria per sinistra e destra.</summary>
        private sealed class Band
        {
            private readonly double _b0, _b1, _b2, _a1, _a2;
            private double _l1, _l2, _r1, _r2;

            public Band(double frequency, double gain, int sampleRate)
            {
                double a = Math.Pow(10, gain / 40), w = 2 * Math.PI * frequency / sampleRate, alpha = Math.Sin(w) / (2 * Width), scale = 1 + alpha / a;
                _b0 = (1 + alpha * a) / scale;
                _b1 = _a1 = -2 * Math.Cos(w) / scale;
                _b2 = (1 - alpha * a) / scale;
                _a2 = (1 - alpha / a) / scale;
            }

            public void Run(float[] stereo, int frames)
            {
                double b0 = _b0, b1 = _b1, b2 = _b2, a1 = _a1, a2 = _a2, l1 = _l1, l2 = _l2, r1 = _r1, r2 = _r2;
                for (int i = 0; i < frames * 2; i += 2)
                {
                    double x = stereo[i], y = b0 * x + l1;
                    l1 = b1 * x - a1 * y + l2;
                    l2 = b2 * x - a2 * y;
                    stereo[i] = (float)y;
                    x = stereo[i + 1];
                    y = b0 * x + r1;
                    r1 = b1 * x - a1 * y + r2;
                    r2 = b2 * x - a2 * y;
                    stereo[i + 1] = (float)y;
                }
                (_l1, _l2, _r1, _r2) = (Settle(l1), Settle(l2), Settle(r1), Settle(r2));
            }

            private static double Settle(double value) => Math.Abs(value) < Quiet ? 0 : value;

            /// <summary>Di quanto cambia questa frequenza, in decibel.</summary>
            public double At(double frequency, int sampleRate)
            {
                double w = 2 * Math.PI * frequency / sampleRate, c1 = Math.Cos(w), s1 = Math.Sin(w), c2 = Math.Cos(2 * w), s2 = Math.Sin(2 * w);
                double Power(double x0, double x1, double x2) { double re = x0 + x1 * c1 + x2 * c2, im = x1 * s1 + x2 * s2; return re * re + im * im; }
                return 10 * Math.Log10(Power(_b0, _b1, _b2) / Power(1, _a1, _a2));
            }
        }

        private readonly Band[] _bands;
        private readonly float _preamp;
        private readonly float _release;
        private float[] _gains = new float[0];
        private float _held = 1;                    // quanto sta trattenendo il limitatore

        /// <param name="gains">I decibel di ogni banda, nell'ordine di <see cref="Frequencies"/>.</param>
        /// <param name="sampleRate">La frequenza dei campioni.</param>
        public Equalizer(IReadOnlyList<double> gains, int sampleRate)
        {
            _bands = Bands(gains, sampleRate);
            _preamp = (float)Math.Pow(10, Preamp(_bands, sampleRate) / 20);
            _release = (float)(1 - Math.Exp(-1 / (0.15 * sampleRate))); // torna su in un decimo e mezzo di secondo
        }

        /// <summary>Non cambia niente: conviene non usarlo.</summary>
        public static bool IsFlat(IReadOnlyList<double> gains) => gains.All(g => Math.Abs(g) < 0.05);

        /// <summary>Di quanti decibel scende tutto, perché ciò che si alza non distorca. Zero o meno.</summary>
        public static double Preamp(IReadOnlyList<double> gains, int sampleRate = 48000) => Preamp(Bands(gains, sampleRate), sampleRate);

        /// <summary>Di quanto cambia una frequenza, senza contare la discesa di tutto: è la curva da disegnare.</summary>
        public static double Response(IReadOnlyList<double> gains, double frequency, int sampleRate = 48000) => Bands(gains, sampleRate).Sum(b => b.At(frequency, sampleRate));

        private static Band[] Bands(IReadOnlyList<double> gains, int sampleRate) => Frequencies
            .Select((f, i) => (Frequency: f, Gain: i < gains.Count ? Math.Max(-MaxGain, Math.Min(MaxGain, gains[i])) : 0))
            .Where(b => Math.Abs(b.Gain) >= 0.05 && b.Frequency < sampleRate * 0.45) // oltre, in questo file non c'è suono
            .Select(b => new Band(b.Frequency, b.Gain, sampleRate)).ToArray();

        private static double Preamp(Band[] bands, int sampleRate)
        {
            if (bands.Length == 0) return 0;
            double top = 0;
            for (double f = 20; f < Math.Min(20000, sampleRate * 0.49); f *= 1.03) top = Math.Max(top, bands.Sum(b => b.At(f, sampleRate)));
            return -top;
        }

        /// <param name="stereo">Valori alternati, sinistra e destra; vengono sostituiti.</param>
        /// <param name="frames">Quanti istanti.</param>
        public void Run(float[] stereo, int frames)
        {
            if (_bands.Length == 0 || frames == 0) return;
            for (int i = 0; i < frames * 2; i++) stereo[i] *= _preamp;
            foreach (var band in _bands) band.Run(stereo, frames);
            Limit(stereo, frames);
        }

        /// <summary>Trattiene i picchi. Il blocco si conosce tutto, quindi si comincia a scendere un po' prima senza ritardare la musica.</summary>
        private void Limit(float[] stereo, int frames)
        {
            float top = 0;
            for (int i = 0; i < frames * 2; i++) top = Math.Max(top, Math.Abs(stereo[i]));
            if (top <= Ceiling && _held > 0.9999f) { _held = 1; return; }

            if (_gains.Length < frames) _gains = new float[frames];
            float held = _held;
            for (int i = 0; i < frames; i++)
            {
                float peak = Math.Max(Math.Abs(stereo[i * 2]), Math.Abs(stereo[i * 2 + 1])), needed = peak > Ceiling ? Ceiling / peak : 1;
                held = Math.Min(needed, held + (1 - held) * _release);
                _gains[i] = held;
            }
            _held = held;
            const float attack = 1 / 128f; // tre millesimi di secondo, all'indietro
            float ahead = 1;
            for (int i = frames - 1; i >= 0; i--)
            {
                ahead = Math.Min(_gains[i], ahead + attack);
                stereo[i * 2] *= ahead;
                stereo[i * 2 + 1] *= ahead;
            }
        }
    }
}
