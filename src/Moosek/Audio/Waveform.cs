using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace Moosek.Audio
{
    /// <summary>
    /// La forma di un brano in 400 altezze da 0 a 255: abbastanza per la finestra intera, meno di mezzo kilobyte su disco.
    /// </summary>
    internal static class Waveform
    {
        public const int Buckets = 400;

        /// <summary>
        /// Decodifica tutto il brano (circa un decimo di secondo per minuto di musica) e ne misura l'energia.
        /// <paramref name="progress"/> riceve il lavoro parziale, così la forma d'onda cresce sotto gli occhi.
        /// Restituisce anche la durata reale: i file troncati ne dichiarano una falsa.
        /// </summary>
        public static (byte[] Peaks, TimeSpan Duration) Compute(string path, CancellationToken cancel, Action<byte[]>? progress = null)
        {
            using var decoder = AudioDecoder.Open(path);
            const int window = 2048;
            var energy = new List<float>((int)(decoder.Duration.TotalSeconds * decoder.SampleRate / window) + 16);
            int expected = Math.Max(1, energy.Capacity - 16), reportEvery = Math.Max(1, expected / 6);
            var buffer = new float[window * 2];
            long frames = 0;
            int n;
            while ((n = decoder.Read(buffer, 0, buffer.Length)) > 0)
            {
                cancel.ThrowIfCancellationRequested();
                double sum = 0;
                for (int i = 0; i + 1 < n; i += 8) // un istante su quattro basta per l'energia
                {
                    double level = (buffer[i] + buffer[i + 1]) * 0.5;
                    sum += level * level;
                }
                energy.Add((float)(sum / (n / 8 + 1)));
                frames += n / 2;
                if (progress != null && energy.Count % reportEvery == 0 && energy.Count < expected)
                    progress(Distribute(energy, expected));
            }
            return (Distribute(energy, energy.Count), TimeSpan.FromSeconds(frames / (double)decoder.SampleRate));
        }

        private static byte[] Distribute(List<float> energy, int total)
        {
            var levels = new double[Buckets];
            double top = 0;
            for (int i = 0; i < Buckets && total > 0; i++)
            {
                int from = (int)((long)i * total / Buckets), to = Math.Max(from + 1, (int)((long)(i + 1) * total / Buckets));
                double sum = 0;
                for (int j = from; j < to && j < energy.Count; j++) sum += energy[j];
                levels[i] = Math.Sqrt(sum / (to - from));
                top = Math.Max(top, levels[i]);
            }
            var result = new byte[Buckets];
            if (top <= 0.0001) return result;
            for (int i = 0; i < Buckets; i++)
                result[i] = (byte)Math.Round(255 * Math.Pow(levels[i] / top, 1.3)); // un po' di contrasto: la musica moderna è molto compressa
            return result;
        }

        /// <summary>Riduce le altezze al numero di barre che entrano nello spazio disponibile.</summary>
        public static float[] Resample(byte[] peaks, int bars)
        {
            var result = new float[Math.Max(0, bars)];
            for (int i = 0; i < bars; i++)
            {
                int from = (int)((long)i * peaks.Length / bars), to = Math.Max(from + 1, (int)((long)(i + 1) * peaks.Length / bars));
                int sum = 0;
                for (int j = from; j < to && j < peaks.Length; j++) sum += peaks[j];
                result[i] = sum / (float)((to - from) * 255);
            }
            return result;
        }
    }

    /// <summary>Forme d'onda già calcolate, un piccolo file per brano. Se il file musicale cambia, si ricalcola.</summary>
    internal sealed class WaveformCache
    {
        private readonly string _folder;
        public WaveformCache(string folder) => _folder = folder;

        public byte[]? TryGet(string path)
        {
            try
            {
                var data = File.ReadAllBytes(NameFor(path));
                return data.Length == Waveform.Buckets ? data : null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return null; }
        }

        public void Store(string path, byte[] peaks)
        {
            try
            {
                Directory.CreateDirectory(_folder);
                File.WriteAllBytes(NameFor(path), peaks);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } // è solo una cache
        }

        /// <summary>Il nome dipende dal percorso, non dalla data: modificare i tag non cambia la musica.</summary>
        private string NameFor(string path) => Path.Combine(_folder, StableHash.Of(path.ToUpperInvariant()) + ".wave");
    }
}
