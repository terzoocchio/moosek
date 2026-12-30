using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Moosek.Audio
{
    /// <summary>Ciò che FFmpeg sa dire di un file senza decodificarlo.</summary>
    internal sealed class MediaProbe
    {
        public string Format = "";
        public string Codec = "";
        public int SampleRate;
        public int SourceChannels;
        public TimeSpan Duration;
        public bool HasVideo;
        public bool HasCover;
        public Dictionary<string, string> Tags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Trova e avvia FFmpeg. Gira in un processo separato: un file rotto o malizioso non può far cadere Moosek,
    /// e per chi ascolta solo formati comuni non occupa né disco né memoria.
    /// </summary>
    internal static class Ffmpeg
    {
#if MAC
        public const string Tool = "ffmpeg", ProbeTool = "ffprobe";
#else
        public const string Tool = "ffmpeg.exe", ProbeTool = "ffprobe.exe";
#endif
        private static readonly object Gate = new object();
        private static string? _folder;
        private static DateTime _lastSearch;

        public static bool IsAvailable => Folder != null;

        /// <summary>Se manca, si ricontrolla ogni pochi secondi: l'utente può installarlo mentre Moosek è aperto.</summary>
        private static string? Folder
        {
            get
            {
                lock (Gate)
                {
                    if (_folder != null || (DateTime.UtcNow - _lastSearch).TotalSeconds < 5) return _folder;
                    _lastSearch = DateTime.UtcNow;
                    return _folder = Candidates().FirstOrDefault(f => IsFile(f, Tool) && IsFile(f, ProbeTool));
                }
            }
        }

        private static IEnumerable<string> Candidates()
        {
            yield return AppDomain.CurrentDomain.BaseDirectory;
#if MAC
            // Un'app aperta dal Finder non vede il PATH del Terminale: i posti in cui lo mettono Homebrew e MacPorts si guardano comunque.
            foreach (string part in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':'))
                if (part.Length > 0) yield return part;
            yield return "/opt/homebrew/bin";
            yield return "/usr/local/bin";
            yield return "/opt/local/bin";
#else
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            yield return Path.Combine(local, "Moosek", "ffmpeg");
            // Il PATH dell'utente si rilegge dal registro: quello del processo è fermo a quando Moosek è partito.
            string path = Environment.GetEnvironmentVariable("PATH") + ";" + Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User);
            foreach (string part in path.Split(';'))
                if (part.Trim().Length > 0) yield return part.Trim().Trim('"');
            yield return Path.Combine(local, "Microsoft", "WinGet", "Links");
#endif
        }

        private static bool IsFile(string folder, string name)
        {
            try { return Path.IsPathRooted(folder) && File.Exists(Path.Combine(folder, name)); }
            catch (ArgumentException) { return false; } // voci scritte male nel PATH
        }

        /// <summary>Avvia uno dei due programmi, senza finestra.</summary>
        public static Process Start(string tool, string arguments)
        {
            string folder = Folder ?? throw new FfmpegMissingException();
            var info = new ProcessStartInfo(Path.Combine(folder, tool), arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = folder
            };
            try { return Process.Start(info)!; }
            catch (System.ComponentModel.Win32Exception)
            {
                lock (Gate) _folder = null; // disinstallato nel frattempo
                throw new FfmpegMissingException();
            }
        }

        /// <summary>Un file rovinato, o un disco che non risponde, potrebbe tenerlo occupato per sempre: passato il limite si chiude.</summary>
        private static IDisposable StopAfter(Process process, int seconds) => new System.Threading.Timer(_ =>
        {
            try { process.Kill(); }
            catch (Exception e) when (e is InvalidOperationException || e is System.ComponentModel.Win32Exception) { } // già finito
        }, null, seconds * 1000, System.Threading.Timeout.Infinite);

        /// <summary>Il file come argomento. Solo file locali: un finto brano non deve poter aprire indirizzi di rete.</summary>
#if MAC
        public static string Input(string path) => "-protocol_whitelist file,pipe -i \"file:" + System.Text.RegularExpressions.Regex.Replace(path, "(\\\\*)\"", "$1$1\\\"") + "\""; // qui le virgolette nei nomi sono ammesse
#else
        public static string Input(string path) => "-protocol_whitelist file,pipe -i \"file:" + path + "\"";
#endif

        /// <exception cref="AudioFormatException">Dentro non c'è audio leggibile.</exception>
        public static MediaProbe Probe(string path)
        {
            using var process = Start(ProbeTool, "-v error -show_format -show_streams -of json " + Input(path));
            using var limit = StopAfter(process, 30);
            process.ErrorDataReceived += (s, e) => { };
            process.BeginErrorReadLine();
            string output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            Json root;
            try { root = Json.Parse(output); }
            catch (FormatException) { throw new AudioFormatException("Formato non riconosciuto."); }

            var audio = root["streams"].Items.FirstOrDefault(s => s["codec_type"].Text == "audio");
            if (audio == null) throw new AudioFormatException("Il file non contiene audio.");
            var probe = new MediaProbe
            {
                Format = root["format"]["format_name"].Text,
                Codec = audio["codec_name"].Text,
                SampleRate = ToInt(audio["sample_rate"].Text),
                SourceChannels = (int)audio["channels"].Number,
                Duration = ToDuration(audio["duration"].Text, root["format"]["duration"].Text)
            };
            foreach (var video in root["streams"].Items.Where(s => s["codec_type"].Text == "video"))
            {
                if (video["disposition"]["attached_pic"].Number == 1) probe.HasCover = true;
                else probe.HasVideo = true;
            }
            foreach (var tag in audio["tags"].Fields.Concat(root["format"]["tags"].Fields))
                probe.Tags[tag.Key] = tag.Value.Text;
            if (probe.Duration == TimeSpan.Zero) probe.Duration = Measure(path);
            return probe;
        }

        /// <summary>Alcuni formati non dichiarano la durata: si decodifica in bassa qualità e si conta.</summary>
        private static TimeSpan Measure(string path)
        {
            const int rate = 8000;
            using var process = Start(Tool, $"-v error -nostdin {Input(path)} -map 0:a:0 -ac 1 -ar {rate} -f u8 pipe:1");
            using var limit = StopAfter(process, 180);
            process.ErrorDataReceived += (s, e) => { };
            process.BeginErrorReadLine();
            var buffer = new byte[64 * 1024];
            long total = 0;
            int n;
            while ((n = process.StandardOutput.BaseStream.Read(buffer, 0, buffer.Length)) > 0) total += n;
            return TimeSpan.FromSeconds(total / (double)rate);
        }

        /// <summary>La copertina incorporata, per i formati che TagLib non conosce.</summary>
        public static byte[]? ReadCover(string path)
        {
            using var process = Start(Tool, $"-v error -nostdin {Input(path)} -an -map 0:v:0 -frames:v 1 -c copy -f image2pipe pipe:1");
            using var limit = StopAfter(process, 30);
            process.ErrorDataReceived += (s, e) => { };
            process.BeginErrorReadLine();
            var bytes = new MemoryStream();
            process.StandardOutput.BaseStream.CopyTo(bytes);
            return bytes.Length > 0 ? bytes.ToArray() : null;
        }

        private static int ToInt(string text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 0;

        private static TimeSpan ToDuration(params string[] candidates)
        {
            foreach (string text in candidates)
                if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds) && seconds > 0 && seconds < 1e7)
                    return TimeSpan.FromSeconds(seconds);
            return TimeSpan.Zero;
        }
    }

    /// <summary>Legge i campioni dall'uscita di un processo FFmpeg. Un salto riavvia il processo dal punto richiesto.</summary>
    internal sealed class FfmpegDecoder : AudioDecoder
    {
        private const int FrameBytes = Channels * sizeof(float);

        /// <summary>Formati in cui FFmpeg salta a stima, o non salta affatto: si decodifica dall'inizio fino al punto esatto.</summary>
        private static bool SeeksInexactly(MediaProbe probe) =>
            probe.Format == "shn" || probe.Format == "osq" || probe.Format == "mpc8" ||
            probe.Format == "wav" && !probe.Codec.StartsWith("pcm_", StringComparison.Ordinal);

        private string _path;
        private readonly string _mix;
        private readonly bool _decodeToSeek;
        private readonly byte[] _bytes = new byte[64 * 1024];
        private Process? _process;
        private int _start, _end;
        private string _error = "";
        private TimeSpan _origin;     // da dove è partito il processo
        private long _delivered;      // istanti consegnati da allora
        private bool _released;

        public override int SampleRate { get; }
        public override TimeSpan Duration { get; }
        public override bool KnowsLength { get; }

        public FfmpegDecoder(string path)
        {
            _path = path;
            if (!File.Exists(path)) throw new FileNotFoundException("Il file non c'è più.", path);
            var probe = Ffmpeg.Probe(path);
            SampleRate = OutputRate(probe.SampleRate);
            Duration = probe.Duration;
            KnowsLength = !AudioFormats.IsBareStream(path);
            _decodeToSeek = SeeksInexactly(probe);
            // Un brano mono va su entrambi i canali a volume pieno; la riduzione standard lo abbasserebbe di 3 dB.
            _mix = probe.SourceChannels == 1 ? "-af pan=stereo|c0=c0|c1=c0" : "-ac 2";
            try
            {
                Launch(TimeSpan.Zero);
                if (!Fill()) throw new AudioFormatException(_error.Length > 0 ? "FFmpeg non legge questo file: " + _error : "Il file non contiene audio.");
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        /// <summary>I DSD e i formati telefonici hanno frequenze che le schede audio non accettano: si va al multiplo più vicino.</summary>
        internal static int OutputRate(int source)
        {
            if (source <= 0) return 48000;
            while (source > 192000) source /= 2;
            while (source < 22050) source *= 2;
            return source;
        }

        public override int Read(float[] buffer, int offset, int count)
        {
            int written = 0;
            while (written < count)
            {
                if (_end - _start < FrameBytes && !Fill()) break;
                int n = Math.Min((count - written) * sizeof(float), (_end - _start) / FrameBytes * FrameBytes);
                Buffer.BlockCopy(_bytes, _start, buffer, (offset + written) * sizeof(float), n);
                _start += n;
                written += n / sizeof(float);
                _delivered += n / FrameBytes;
            }
            return written;
        }

        /// <summary>FFmpeg tiene il file bloccato: si chiude e si riparte dallo stesso punto alla prossima lettura.</summary>
        public override void Release()
        {
            if (_process == null) return;
            var position = _origin + TimeSpan.FromTicks(_delivered * TimeSpan.TicksPerSecond / SampleRate); // FromSeconds arrotonda al millisecondo
            Kill(wait: true);
            _origin = position;
            _delivered = 0;
            _released = true;
        }

        public override void Moved(string path) => _path = path;

        public override void Seek(TimeSpan position) => Launch(position < TimeSpan.Zero ? TimeSpan.Zero : position);

        /// <summary>Aspetta altri byte. Conserva l'eventuale campione a metà rimasto in fondo.</summary>
        private bool Fill()
        {
            if (_released) Launch(_origin);
            if (_process == null) return false;
            int rest = _end - _start;
            Buffer.BlockCopy(_bytes, _start, _bytes, 0, rest);
            _start = 0;
            _end = rest;
            while (_end < FrameBytes)
            {
                int n = _process.StandardOutput.BaseStream.Read(_bytes, _end, _bytes.Length - _end);
                if (n == 0) return false;
                _end += n;
            }
            return true;
        }

        private void Launch(TimeSpan position)
        {
            Kill();
            _origin = position;
            _delivered = 0;
            _released = false;
            string seek = position > TimeSpan.Zero ? "-ss " + position.TotalSeconds.ToString("0.######", CultureInfo.InvariantCulture) + " " : "";
            string input = _decodeToSeek ? Ffmpeg.Input(_path) + " " + seek : seek + Ffmpeg.Input(_path) + " ";
            _process = Ffmpeg.Start(Ffmpeg.Tool,
                $"-v error -nostdin {input}-map 0:a:0 -vn -sn -dn {_mix} -ar {SampleRate} -f f32le pipe:1");
            _process.ErrorDataReceived += (s, e) => { if (_error.Length == 0 && !string.IsNullOrWhiteSpace(e.Data)) _error = e.Data!; };
            _process.BeginErrorReadLine(); // se nessuno legge gli errori, FFmpeg si blocca
        }

        private void Kill(bool wait = false)
        {
            _start = _end = 0;
            if (_process == null) return;
            try
            {
                _process.Kill();
                if (wait) _process.WaitForExit(2000); // il file si libera solo quando il processo è davvero finito
            }
            catch (InvalidOperationException) { }               // già finito
            catch (System.ComponentModel.Win32Exception) { }    // sta finendo
            _process.Dispose();
            _process = null;
        }

        public override void Dispose() => Kill();
    }
}
