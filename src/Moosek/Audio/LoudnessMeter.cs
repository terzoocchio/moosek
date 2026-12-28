using System;
using System.Collections.Generic;

namespace Moosek.Audio
{
    /// <summary>
    /// Quanto suona forte un brano all'orecchio, con la misura che usano radio e televisioni (ITU-R BS.1770, EBU R 128):
    /// due filtri imitano l'udito, e le parti quasi silenziose non contano.
    /// </summary>
    internal sealed class LoudnessMeter
    {
        private const double Offset = -0.691;                            // fa sì che un tono a 1000 Hz misuri il proprio livello
        private static readonly double Floor = Energy(-70);              // sotto, è silenzio

        private readonly double _b0, _b1, _b2, _a1, _a2;                 // la testa di chi ascolta: più acuti
        private readonly double _c1, _c2;                                // l'orecchio sente poco i bassi profondi
        private readonly int _stepFrames;
        private readonly List<double> _steps = new List<double>();       // l'energia di ogni decimo di secondo
        private double _l1, _l2, _l3, _l4, _r1, _r2, _r3, _r4;           // la memoria dei filtri, sinistra e destra
        private double _sum;
        private int _frames;

        public LoudnessMeter(int sampleRate)
        {
            _stepFrames = Math.Max(1, (sampleRate + 5) / 10);
            double k = Math.Tan(Math.PI * 1681.974450955533 / sampleRate), q = 0.7071752369554196;
            double high = Math.Pow(10, 3.999843853973347 / 20), band = Math.Pow(high, 0.4996667741545416), scale = 1 + k / q + k * k;
            _b0 = (high + band * k / q + k * k) / scale;
            _b1 = 2 * (k * k - high) / scale;
            _b2 = (high - band * k / q + k * k) / scale;
            _a1 = 2 * (k * k - 1) / scale;
            _a2 = (1 - k / q + k * k) / scale;
            k = Math.Tan(Math.PI * 38.13547087602444 / sampleRate);
            q = 0.5003270373238773;
            scale = 1 + k / q + k * k;
            _c1 = 2 * (k * k - 1) / scale;
            _c2 = (1 - k / q + k * k) / scale;
        }

        /// <summary>Il campione più alto, da 0 a 1; alcuni formati compressi vanno un po' oltre.</summary>
        public float Peak { get; private set; }

        /// <param name="stereo">Valori alternati, sinistra e destra.</param>
        /// <param name="count">Quanti valori.</param>
        public void Add(float[] stereo, int count)
        {
            double b0 = _b0, b1 = _b1, b2 = _b2, a1 = _a1, a2 = _a2, c1 = _c1, c2 = _c2;
            double l1 = _l1, l2 = _l2, l3 = _l3, l4 = _l4, r1 = _r1, r2 = _r2, r3 = _r3, r4 = _r4;
            float top = Peak, bottom = -Peak;
            for (int i = 0; i + 1 < count;)
            {
                int end = Math.Min(count - 1, i + (_stepFrames - _frames) * 2);
                _frames += (end - i + 1) / 2;
                double sum = 0;
                for (; i < end; i += 2)
                {
                    float left = stereo[i], right = stereo[i + 1];
                    if (left > top) top = left; else if (left < bottom) bottom = left;
                    if (right > top) top = right; else if (right < bottom) bottom = right;

                    double head = b0 * left + l1, ear = head + l3;
                    l1 = b1 * left - a1 * head + l2;
                    l2 = b2 * left - a2 * head;
                    l3 = -2 * head - c1 * ear + l4;
                    l4 = head - c2 * ear;
                    sum += ear * ear;

                    head = b0 * right + r1;
                    ear = head + r3;
                    r1 = b1 * right - a1 * head + r2;
                    r2 = b2 * right - a2 * head;
                    r3 = -2 * head - c1 * ear + r4;
                    r4 = head - c2 * ear;
                    sum += ear * ear;
                }
                _sum += sum;
                if (_frames < _stepFrames) break;
                _steps.Add(_sum / _stepFrames);
                if (_sum < 1e-20) l1 = l2 = l3 = l4 = r1 = r2 = r3 = r4 = 0; // nel silenzio i filtri scendono a numeri così piccoli da rallentare il processore
                _sum = 0;
                _frames = 0;
            }
            (_l1, _l2, _l3, _l4, _r1, _r2, _r3, _r4) = (l1, l2, l3, l4, r1, r2, r3, r4);
            Peak = Math.Max(top, -bottom);
        }

        /// <summary>In LUFS: più è vicino a zero, più è forte. Infinito negativo se non c'è nulla da sentire.</summary>
        public float Loudness
        {
            get
            {
                // Si guarda a finestre di 400 millisecondi, una ogni 100.
                var windows = new List<double>(_steps.Count);
                for (int i = 3; i < _steps.Count; i++) windows.Add((_steps[i] + _steps[i - 1] + _steps[i - 2] + _steps[i - 3]) / 4);
                double level = Average(windows, Floor);
                if (level > 0) level = Average(windows, Math.Max(Floor, level / 10)); // via anche ciò che sta 10 dB sotto la media
                return level > 0 ? (float)(Offset + 10 * Math.Log10(level)) : float.NegativeInfinity;
            }
        }

        private static double Average(List<double> windows, double above)
        {
            double sum = 0;
            int count = 0;
            foreach (double level in windows)
                if (level > above) { sum += level; count++; }
            return count == 0 ? 0 : sum / count;
        }

        private static double Energy(double loudness) => Math.Pow(10, (loudness - Offset) / 10);
    }
}
