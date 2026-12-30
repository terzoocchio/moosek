using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Moosek.Audio
{
    /// <summary>
    /// Decodifica con i codec di Windows, nello stesso processo: per i formati più comuni è la strada più leggera.
    /// La musica comincia e finisce al campione giusto, e i salti sono esatti.
    /// </summary>
    internal sealed class WindowsDecoder : AudioDecoder
    {
        /// <summary>L'AAC ha bisogno di qualche blocco per ripartire pulito: si comincia un po' prima e si scarta l'eccesso.</summary>
        private static readonly long PreRoll = TimeSpan.FromMilliseconds(300).Ticks;

        private string _path;
        private readonly int _lead;          // campioni di silenzio aggiunti in testa dall'encoder
        private readonly long _totalFrames;  // lunghezza reale; zero se sconosciuta
        private ManagedStream? _file;
        private object? _byteStream;
        private IMFSourceReader? _reader;
        private FrameIndex? _index;
        private (long, long)? _indexed;      // il file per cui vale l'indice
        private bool _partial;               // aperto a metà: gli istanti dichiarati dai blocchi non sono quelli del brano

        private float[] _pending = new float[8192];
        private int _pendingStart;
        private int _pendingEnd;
        private long _firstTime = -1;        // istante dichiarato dal primo blocco del file: con l'AAC non è zero
        private long _skipTarget = -1;       // istante da raggiungere, finché non si conosce il tempo del primo blocco
        private long _skipFrames;            // campioni ancora da scartare
        private long _framesLeft = long.MaxValue;
        private bool _ended;

        public override int SampleRate { get; }
        public override TimeSpan Duration { get; }
        public override bool KnowsLength { get; }

        public WindowsDecoder(string path)
        {
            _path = path;
            MediaFoundation.EnsureStarted();
            try
            {
                Open(0, null);
                SampleRate = ReadNativeRate();
                Configure();
                var gapless = GaplessInfo.Read(path);
                _lead = gapless.Skip;
                _totalFrames = gapless.Length;
                if (_totalFrames > 0) _framesLeft = _totalFrames;
                Duration = _totalFrames > 0 ? ToTime(_totalFrames) : ReadDuration();
                KnowsLength = _totalFrames > 0 || !AudioFormats.IsBareStream(path);
                _skipFrames = _lead + gapless.HeaderSkip;
                DecodeMore(); // un file rotto si scopre subito, non a metà ascolto
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public override int Read(float[] buffer, int offset, int count)
        {
            int written = 0;
            while (written < count && _framesLeft > 0)
            {
                if (_pendingStart == _pendingEnd && !DecodeMore()) break;
                int n = Math.Min(count - written, _pendingEnd - _pendingStart);
                if (n / Channels > _framesLeft) n = (int)_framesLeft * Channels;
                Array.Copy(_pending, _pendingStart, buffer, offset + written, n);
                _pendingStart += n;
                _framesLeft -= n / Channels;
                written += n;
            }
            return written;
        }

        public override void Moved(string path)
        {
            _path = path;
            _indexed = null;
        }

        public override void Seek(TimeSpan position)
        {
            if (_reader == null) throw new ObjectDisposedException(nameof(WindowsDecoder));
            if (position < TimeSpan.Zero) position = TimeSpan.Zero;
            long frame = (long)Math.Round(position.Ticks * (double)SampleRate / TimeSpan.TicksPerSecond);
            _pendingStart = _pendingEnd = 0;
            _ended = false;
            _skipTarget = -1;
            if (_totalFrames > 0) _framesLeft = Math.Max(0, _totalFrames - frame);

            var version = VersionOf(_path);
            if (_indexed != version) // la prima volta, o dopo che qualcuno ha riscritto le etichette: l'audio può essersi spostato
            {
                _index = FrameIndex.For(_path);
                _indexed = version;
            }
            if (_index != null)
            {
                var (offset, first) = _index.Find(frame + _lead);
                _skipFrames = frame + _lead - first;
                Open(offset, _index.Prefix);
                Configure();
                return;
            }

            if (_partial) { Open(0, null); Configure(); }
            _skipFrames = 0;
            _skipTarget = position.Ticks + Math.Max(0, _firstTime) + ToTime(_lead).Ticks;
            var format = Guid.Empty;
            var value = new PropVariant { Type = PropVariant.VtI8, Long = Math.Max(0, _skipTarget - PreRoll) };
            if (_reader.SetCurrentPosition(ref format, ref value) >= 0) return;

            // File senza indice o troncati: si riparte dall'inizio e si decodifica fino al punto richiesto.
            _skipTarget = -1;
            _skipFrames = frame + _lead;
            Open(0, null);
            Configure();
        }

        private static (long, long) VersionOf(string path)
        {
            try { var info = new FileInfo(path); return info.Exists ? (info.Length, info.LastWriteTimeUtc.Ticks) : default; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return default; }
        }

        private bool DecodeMore()
        {
            if (_reader == null) throw new ObjectDisposedException(nameof(WindowsDecoder));
            while (!_ended)
            {
                Check(_reader.ReadSample(MediaFoundation.FirstAudioStream, 0, out _, out int flags, out long time, out var sample),
                    "Errore di decodifica.");
                if ((flags & MediaFoundation.FlagError) != 0) throw new AudioFormatException("Errore di decodifica.", 0);
                if ((flags & MediaFoundation.FlagEndOfStream) != 0) _ended = true;
                if (sample == null) continue;
                try { CopySample(sample); }
                finally { MediaFoundation.Release(sample); }

                if (_firstTime < 0) _firstTime = time;
                if (_skipTarget >= 0)
                {
                    // Solo il primo blocco dopo un salto dichiara il tempo giusto: da lì in poi si contano i campioni.
                    _skipFrames = (long)Math.Round((_skipTarget - time) * (double)SampleRate / TimeSpan.TicksPerSecond);
                    _skipTarget = -1;
                }
                if (_skipFrames > 0)
                {
                    int n = (int)Math.Min(_skipFrames, (_pendingEnd - _pendingStart) / Channels);
                    _pendingStart += n * Channels;
                    _skipFrames -= n;
                }
                if (_pendingEnd > _pendingStart) return true;
            }
            return false;
        }

        private void CopySample(IMFSample sample)
        {
            Check(sample.ConvertToContiguousBuffer(out var buffer), "Errore di decodifica.");
            try
            {
                Check(buffer.Lock(out IntPtr data, out _, out int bytes), "Errore di decodifica.");
                try
                {
                    int count = bytes / sizeof(float);
                    if (_pending.Length < count) _pending = new float[count];
                    Marshal.Copy(data, _pending, 0, count);
                    _pendingStart = 0;
                    _pendingEnd = count;
                }
                finally { buffer.Unlock(); }
            }
            finally { MediaFoundation.Release(buffer); }
        }

        private void Open(long start, byte[]? prefix)
        {
            Close();
            _partial = start > 0;
            _file = new ManagedStream(_path, start, prefix);
            Check(MediaFoundation.MFCreateMFByteStreamOnStream(_file, out _byteStream), "Il file non si apre.");
            DescribeContent(_byteStream, _path);
            Check(MediaFoundation.MFCreateSourceReaderFromByteStream(_byteStream, IntPtr.Zero, out _reader), "Formato non riconosciuto.");
            _reader.SetStreamSelection(MediaFoundation.AllStreams, false);
            Check(_reader.SetStreamSelection(MediaFoundation.FirstAudioStream, true), "Il file non contiene audio.");
        }

        private int ReadNativeRate()
        {
            Check(_reader!.GetNativeMediaType(MediaFoundation.FirstAudioStream, 0, out var native), "Il file non contiene audio.");
            var key = MediaFoundation.SamplesPerSecond;
            native.GetUINT32(ref key, out int rate);
            MediaFoundation.Release(native);
            return rate > 0 ? rate : 44100;
        }

        private void Configure()
        {
            Check(MediaFoundation.MFCreateMediaType(out var type), "Errore di decodifica.");
            try
            {
                Set(type, MediaFoundation.MajorType, MediaFoundation.AudioType);
                Set(type, MediaFoundation.Subtype, MediaFoundation.FloatFormat);
                Set(type, MediaFoundation.NumChannels, Channels);
                Set(type, MediaFoundation.SamplesPerSecond, SampleRate);
                Set(type, MediaFoundation.BitsPerSample, 32);
                Set(type, MediaFoundation.BlockAlignment, Channels * sizeof(float));
                Set(type, MediaFoundation.AvgBytesPerSecond, SampleRate * Channels * sizeof(float));
                Check(_reader!.SetCurrentMediaType(MediaFoundation.FirstAudioStream, IntPtr.Zero, type),
                    "A Windows manca il codec per questo formato.");
            }
            finally { MediaFoundation.Release(type); }
        }

        private TimeSpan ReadDuration()
        {
            var key = MediaFoundation.PresentationDuration;
            int hr = _reader!.GetPresentationAttribute(MediaFoundation.MediaSource, ref key, out var value);
            return hr >= 0 && value.Type == PropVariant.VtUI8 ? TimeSpan.FromTicks(value.Long) : TimeSpan.Zero;
        }

        /// <summary>Un flusso non ha un nome: senza il tipo dichiarato alcuni formati non verrebbero riconosciuti.</summary>
        private static void DescribeContent(object byteStream, string path)
        {
            string? type = Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".mp3" => "audio/mpeg",
                ".m4a" => "audio/mp4",
                ".m4b" => "audio/mp4",
                ".m4r" => "audio/mp4",
                ".mp4" => "audio/mp4",
                ".aac" => "audio/aac",
                ".flac" => "audio/flac",
                ".wav" => "audio/wav",
                ".wma" => "audio/x-ms-wma",
                _ => null
            };
            if (type == null || !(byteStream is IMFAttributes attributes)) return;
            var key = MediaFoundation.ContentType;
            attributes.SetString(ref key, type);
        }

        private TimeSpan ToTime(long frames) => TimeSpan.FromTicks(frames * TimeSpan.TicksPerSecond / SampleRate);

        private static void Set(IMFMediaType type, Guid key, int value) => type.SetUINT32(ref key, value);
        private static void Set(IMFMediaType type, Guid key, Guid value) => type.SetGUID(ref key, ref value);

        private static void Check(int hresult, string message)
        {
            if (hresult < 0) throw new AudioFormatException(message, hresult);
        }

        private void Close()
        {
            MediaFoundation.Release(_reader);
            _reader = null;
            MediaFoundation.Release(_byteStream);
            _byteStream = null;
            _file?.Dispose();
            _file = null;
        }

        public override void Dispose() => Close();
    }
}
