using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace Moosek.Audio
{
    /// <summary>Quello che si impara leggendo un brano da cima a fondo: la sua forma, quanto dura davvero, quanto suona forte.</summary>
    internal sealed class Analysis
    {
        public const int Buckets = 400;

        public Analysis(byte[] shape, TimeSpan duration, float loudness, float peak) { Shape = shape; Duration = duration; Loudness = loudness; Peak = peak; }

        /// <summary>400 altezze da 0 a 255: abbastanza per la finestra intera, meno di mezzo kilobyte su disco.</summary>
        public byte[] Shape { get; }
        /// <summary>Quella reale: i file troncati ne dichiarano una falsa.</summary>
        public TimeSpan Duration { get; }
        /// <summary>In LUFS; infinito negativo se è tutto silenzio.</summary>
        public float Loudness { get; }
        public float Peak { get; }
        /// <summary>Falso per le forme salvate dalla prima versione di Moosek, che non misurava altro.</summary>
        public bool IsMeasured => Duration > TimeSpan.Zero;

        /// <summary>
        /// Decodifica tutto il brano: circa mezzo secondo di processore per minuto di musica. Misurarne il volume ne prende una piccola parte.
        /// <paramref name="progress"/> riceve la forma parziale, così cresce sotto gli occhi.
        /// </summary>
        public static Analysis Of(string path, CancellationToken cancel, Action<byte[]>? progress = null)
        {
            using var decoder = AudioDecoder.Open(path);
            const int window = 2048;
            var meter = new LoudnessMeter(decoder.SampleRate);
            var energy = new List<float>((int)(decoder.Duration.TotalSeconds * decoder.SampleRate / window) + 16);
            int expected = Math.Max(1, energy.Capacity - 16), reportEvery = Math.Max(1, expected / 6);
            var buffer = new float[window * 2];
            long frames = 0;
            int n;
            while ((n = decoder.Read(buffer, 0, buffer.Length)) > 0)
            {
                cancel.ThrowIfCancellationRequested();
                double sum = 0;
                for (int i = 0; i + 1 < n; i += 8) // un istante su quattro basta per la forma
                {
                    double level = (buffer[i] + buffer[i + 1]) * 0.5;
                    sum += level * level;
                }
                energy.Add((float)(sum / (n / 8 + 1)));
                meter.Add(buffer, n);
                frames += n / 2;
                if (progress != null && energy.Count % reportEvery == 0 && energy.Count < expected)
                    progress(Distribute(energy, expected));
            }
            return new Analysis(Distribute(energy, energy.Count), TimeSpan.FromSeconds(frames / (double)decoder.SampleRate), meter.Loudness, meter.Peak);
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
        public static float[] Resample(byte[] shape, int bars)
        {
            var result = new float[Math.Max(0, bars)];
            for (int i = 0; i < bars; i++)
            {
                int from = (int)((long)i * shape.Length / bars), to = Math.Max(from + 1, (int)((long)(i + 1) * shape.Length / bars));
                int sum = 0;
                for (int j = from; j < to && j < shape.Length; j++) sum += shape[j];
                result[i] = sum / (float)((to - from) * 255);
            }
            return result;
        }
    }

    /// <summary>I brani già analizzati, un piccolo file per ciascuno. Si può usare da qualunque thread.</summary>
    internal sealed class AnalysisCache
    {
        private readonly string _folder;
        public AnalysisCache(string folder) => _folder = folder;

        public Analysis? TryGet(string path)
        {
            try
            {
                string name = NameFor(path);
                if (!File.Exists(name)) return null; // il caso di ogni brano mai ascoltato: non vale un'eccezione
                var data = File.ReadAllBytes(name);
                if (data.Length < Analysis.Buckets) return null;
                var shape = data;
                Array.Resize(ref shape, Analysis.Buckets);
                if (data.Length == Analysis.Buckets) return new Analysis(shape, TimeSpan.Zero, float.NaN, 0);
                if (data.Length != Analysis.Buckets + 12) return null;
                return new Analysis(shape, TimeSpan.FromMilliseconds(BitConverter.ToInt32(data, 400)), BitConverter.ToSingle(data, 404), BitConverter.ToSingle(data, 408));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return null; }
        }

        public void Store(string path, Analysis found)
        {
            try
            {
                Directory.CreateDirectory(_folder);
                using var file = new BinaryWriter(File.Create(NameFor(path)));
                file.Write(found.Shape);
                file.Write((int)found.Duration.TotalMilliseconds);
                file.Write(found.Loudness);
                file.Write(found.Peak);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } // è solo una cache
        }

        /// <summary>Il file ha cambiato posto: ciò che se ne sa vale ancora.</summary>
        public void Move(string from, string to)
        {
            try
            {
                string source = NameFor(from), target = NameFor(to);
                if (source == target || !File.Exists(source)) return;
                File.Delete(target);
                File.Move(source, target);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }

        /// <summary>Il nome dipende dal percorso, non dalla data: modificare i tag non cambia la musica.</summary>
        private string NameFor(string path) => Path.Combine(_folder, StableHash.Of(path.ToUpperInvariant()) + ".wave");
    }
}
