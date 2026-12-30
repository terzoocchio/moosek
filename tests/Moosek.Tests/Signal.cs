using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Moosek.Audio;

namespace Moosek.Tests
{
    /// <summary>Misure sui campioni decodificati e percorsi dei file di prova.</summary>
    internal static class Signal
    {
        /// <summary>
        /// I millisecondi di processore del tentativo più veloce, contati in cicli di questo thread: si misura quanto lavora il
        /// codice, non quanto è occupato il computer.
        /// </summary>
        /// <param name="times">Quante volte provare.</param>
        /// <param name="enough">Il limite da rispettare. Se non ci si sta si riprova per mezzo minuto: un altro programma può rallentare il computer, mai farlo andare più in fretta.</param>
        /// <param name="work">Ciò che si misura.</param>
        public static double Best(int times, double enough, System.Action work)
        {
#if MAC
            double Now() => clock_gettime_nsec_np(16) / 1e6; // CLOCK_THREAD_CPUTIME_ID
#else
            double mhz = Convert.ToDouble(Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "~MHz", 2000));
            double Now() { QueryThreadCycleTime(GetCurrentThread(), out ulong cycles); return cycles / mhz / 1000; }
#endif
            double best = double.MaxValue;
            var patience = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < times || best >= enough && patience.Elapsed.TotalSeconds < 30; i++)
            {
                if (i >= times) System.Threading.Thread.Sleep(100);
                double before = Now();
                work();
                best = Math.Min(best, Now() - before);
            }
            return best;
        }

#if MAC
        [System.Runtime.InteropServices.DllImport("libSystem.dylib")] private static extern ulong clock_gettime_nsec_np(int clock);
#else
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern IntPtr GetCurrentThread();
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern bool QueryThreadCycleTime(IntPtr thread, out ulong cycles);
#endif

        public static string Sample(string name)
        {
            for (var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory); dir != null; dir = dir.Parent)
            {
                string direct = Path.Combine(dir.FullName, "Samples", name);
                if (File.Exists(direct)) return direct;
            }
            throw new FileNotFoundException("Campione di prova mancante: " + name);
        }

        /// <summary>Copia un campione in una cartella temporanea, così la prova può modificarlo.</summary>
        public static string Copy(string name, string folder)
        {
            string target = Path.Combine(folder, name);
            File.Copy(Sample(name), target, true);
            return target;
        }

        /// <summary>Canale sinistro dell'intero file.</summary>
        public static float[] DecodeLeft(string path)
        {
            using var decoder = AudioDecoder.Open(path);
            return ReadLeft(decoder);
        }

        public static float[] ReadLeft(AudioDecoder decoder)
        {
            var all = new List<float>();
            var buffer = new float[4096];
            int n;
            while ((n = decoder.Read(buffer, 0, buffer.Length)) > 0)
                for (int i = 0; i < n; i += 2) all.Add(buffer[i]);
            return all.ToArray();
        }

        /// <summary>Frequenza stimata contando i passaggi per lo zero, ignorando bordi e silenzi.</summary>
        public static double Frequency(float[] samples, int rate)
        {
            int from = samples.Length / 4, to = samples.Length * 3 / 4, crossings = 0;
            for (int i = from + 1; i < to; i++)
                if (samples[i - 1] < 0 && samples[i] >= 0) crossings++;
            return crossings / ((to - from) / (double)rate);
        }

        /// <summary>Trova dove, vicino a un punto, il segnale completo coincide con un frammento stereo.</summary>
        public static int Locate(float[] full, float[] stereo, int near)
        {
            int best = -1;
            double lowest = double.MaxValue;
            for (int at = Math.Max(0, near - 12000); at < Math.Min(full.Length - 1200, near + 12000); at++)
            {
                double error = 0;
                for (int i = 0; i < 400 && error < lowest; i++)
                {
                    double d = full[at + i] - stereo[i * 2];
                    error += d * d;
                }
                if (error < lowest) { lowest = error; best = at; }
            }
            return best;
        }

        public static int PeakIndex(float[] samples)
        {
            int best = 0;
            for (int i = 1; i < samples.Length; i++)
                if (Math.Abs(samples[i]) > Math.Abs(samples[best])) best = i;
            return best;
        }
    }

    /// <summary>Dove sta il progetto, e dove finisce ciò che producono le prove a richiesta.</summary>
    internal static class Project
    {
        private static string Root([System.Runtime.CompilerServices.CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

        /// <summary>L'ultimo eseguibile consegnato, dalla cartella dist; null se non c'è.</summary>
        public static string? Delivered(string name)
        {
            string path = Path.Combine(Root(), "dist", name);
            return File.Exists(path) ? path : null;
        }

        /// <summary>Immagini e resoconti, accanto ai file di compilazione.</summary>
        public static string Results(string folder) => Directory.CreateDirectory(Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA")!, "Moosek-build", folder)).FullName;
    }

    /// <summary>Un'uscita muta che consuma i campioni in tempo reale, come una scheda sonora.</summary>
    internal sealed class SilentOutput : IAudioOutput
    {
        private readonly Stopwatch _clock = new Stopwatch();
        private long _written, _base;
        public SilentOutput(int rate) { SampleRate = rate; BufferFrames = rate; }
        public int SampleRate { get; }
        public int BufferFrames { get; }
        public string DeviceId => "";
        private long Played => Math.Min(_written, _base + (long)(_clock.Elapsed.TotalSeconds * SampleRate));
        public int QueuedFrames => (int)(_written - Played);
        public void Write(float[] stereo, int frames)
        {
            if (QueuedFrames == 0) { _base = _written; if (_clock.IsRunning) _clock.Restart(); }
            _written += frames;
        }
        public void Start() => _clock.Start();
        public void Stop() { _base = Played; _clock.Reset(); }
        public void Clear() => _base = _written;
        public void SetGain(float gain) { }
        public void Dispose() { }
    }

    /// <summary>Cartella temporanea che sparisce a fine prova.</summary>
    internal sealed class TempFolder : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "moosek-prova-" + Guid.NewGuid().ToString("N"));
        public TempFolder() => Directory.CreateDirectory(Path);
        public string File(string name) => System.IO.Path.Combine(Path, name);

        /// <summary>Ciò che un'altra volta è rimasto in giro perché le prove erano già finite.</summary>
        static TempFolder()
        {
            foreach (var old in new DirectoryInfo(System.IO.Path.GetTempPath()).GetDirectories("moosek-prova-*").Where(d => d.LastWriteTimeUtc < DateTime.UtcNow.AddMinutes(-10)))
                try { old.Delete(true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
        }

        public void Dispose()
        {
            Delete();
            System.Threading.Tasks.Task.Delay(1000).ContinueWith(_ => Delete()); // un lavoro in sottofondo può finire dopo la sua prova e ricreare la cartella
        }

        private void Delete()
        {
            try { if (Directory.Exists(Path)) Directory.Delete(Path, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
