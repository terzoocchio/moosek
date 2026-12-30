using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Moosek.Audio
{
    /// <summary>
    /// Decodifica con i codec di macOS, nello stesso processo: MP3, AAC, ALAC, FLAC, WAV, AIFF e CAF. I salti sono al campione,
    /// e i silenzi aggiunti dagli encoder li toglie <see cref="GaplessInfo"/>.
    /// </summary>
    internal sealed unsafe class CoreAudioDecoder : AudioDecoder
    {
        private const int Block = 4096;
        private IntPtr _file;
        private readonly int _channels;
        private readonly double _step;      // istanti del file per ognuno in uscita
        private readonly long _frames;      // quanti ne escono in tutto; zero se non si sa
        private readonly float[]? _mix;     // quanto di ogni canale va a sinistra e a destra
        private readonly float[] _source;
        private long _left;

        public override int SampleRate { get; }
        public override TimeSpan Duration { get; }
        public override bool KnowsLength { get; }

        public CoreAudioDecoder(string path)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("Il file non c'è più.", path);
            try
            {
                var name = System.Text.Encoding.UTF8.GetBytes(path);
                IntPtr url = CFURLCreateFromFileSystemRepresentation(IntPtr.Zero, name, name.Length, 0);
                if (url == IntPtr.Zero) throw new AudioFormatException("Il file non si apre.");
                int status = ExtAudioFileOpenURL(url, out _file);
                Mac.ObjC.CFRelease(url);
                Check(status, "Formato non riconosciuto.");

                StreamFormat native = default;
                int size = sizeof(StreamFormat);
                Check(ExtAudioFileGetProperty(_file, FileFormat, ref size, &native), "Il file non contiene audio.");
                if (native.Channels < 1 || native.SampleRate < 1) throw new AudioFormatException("Il file non contiene audio.");
                _channels = native.Channels;
                SampleRate = FfmpegDecoder.OutputRate((int)Math.Round(native.SampleRate));
                _step = native.SampleRate / SampleRate;
                var client = new StreamFormat
                {
                    SampleRate = SampleRate, Format = 0x6C70636D, Flags = 1 | 8, BytesPerPacket = _channels * 4, FramesPerPacket = 1, BytesPerFrame = _channels * 4, Channels = _channels, Bits = 32
                };
                Check(ExtAudioFileSetProperty(_file, ClientFormat, sizeof(StreamFormat), &client), "A macOS manca il codec per questo formato.");
                if (_channels > 2) _mix = MixOf(_channels, Layout());
                _source = new float[Block * _channels];

                long length = 0;
                size = sizeof(long);
                if (ExtAudioFileGetProperty(_file, FileLength, ref size, &length) == 0 && length > 0) _frames = (long)Math.Round(length / _step);
                _left = _frames > 0 ? _frames : long.MaxValue;
                Duration = TimeSpan.FromTicks(_frames * TimeSpan.TicksPerSecond / SampleRate);
                KnowsLength = _frames > 0 && (!AudioFormats.IsBareStream(path) || GaplessInfo.Read(path).Length > 0);

                // Un file rotto si scopre subito, non a metà ascolto.
                if (Fill(Block) == 0) throw new AudioFormatException("Il file non contiene audio.");
                Check(ExtAudioFileSeek(_file, 0), "Errore di decodifica.");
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
            while (written < count && _left > 0)
            {
                int frames = Fill((int)Math.Min(Math.Min(Block, (count - written) / Channels), _left));
                if (frames == 0) break;
                int at = offset + written;
                if (_mix != null)
                    for (int i = 0; i < frames; i++)
                    {
                        float left = 0, right = 0;
                        for (int c = 0; c < _channels; c++) { float v = _source[i * _channels + c]; left += v * _mix[c * 2]; right += v * _mix[c * 2 + 1]; }
                        buffer[at + i * 2] = left;
                        buffer[at + i * 2 + 1] = right;
                    }
                else if (_channels == 1) for (int i = 0; i < frames; i++) buffer[at + i * 2] = buffer[at + i * 2 + 1] = _source[i];
                else Array.Copy(_source, 0, buffer, at, frames * 2);
                written += frames * Channels;
                _left -= frames;
            }
            return written;
        }

        private int Fill(int frames)
        {
            if (_file == IntPtr.Zero) throw new ObjectDisposedException(nameof(CoreAudioDecoder));
            if (frames <= 0) return 0;
            fixed (float* data = _source)
            {
                var list = new BufferList { Count = 1, Channels = _channels, Bytes = frames * _channels * 4, Data = data };
                Check(ExtAudioFileRead(_file, ref frames, &list), "Errore di decodifica.");
            }
            return frames;
        }

        public override void Seek(TimeSpan position)
        {
            if (_file == IntPtr.Zero) throw new ObjectDisposedException(nameof(CoreAudioDecoder));
            long frame = Math.Max(0, (long)Math.Round(position.Ticks * (double)SampleRate / TimeSpan.TicksPerSecond));
            if (_frames > 0) frame = Math.Min(frame, _frames);
            _left = _frames > 0 ? _frames - frame : long.MaxValue;
            if (_left > 0) Check(ExtAudioFileSeek(_file, (long)Math.Round(frame * _step)), "Errore di decodifica.");
        }

        public override void Dispose()
        {
            if (_file == IntPtr.Zero) return;
            ExtAudioFileDispose(_file);
            _file = IntPtr.Zero;
        }

        /// <summary>Quale altoparlante è ogni canale: 1 sinistro, 2 destro, 3 centro, 4 bassi, poi i posteriori.</summary>
        private int[] Layout()
        {
            var usual = new[] { 1, 2, 3, 4, 5, 6, 10, 11 };
            int size = 0;
            if (ExtAudioFileGetPropertyInfo(_file, FileLayout, out size, out _) != 0 || size < 12) return usual;
            var bytes = new byte[size];
            fixed (byte* data = bytes) if (ExtAudioFileGetProperty(_file, FileLayout, ref size, data) != 0) return usual;
            int tag = BitConverter.ToInt32(bytes, 0) >> 16, described = BitConverter.ToInt32(bytes, 8);
            if (described == _channels && bytes.Length >= 12 + described * 20)
            {
                var labels = new int[described];
                for (int i = 0; i < described; i++) labels[i] = BitConverter.ToInt32(bytes, 12 + i * 20);
                return labels;
            }
            switch (tag)
            {
                case 122: return new[] { 1, 2, 5, 6, 3, 4 };
                case 123: return new[] { 1, 3, 2, 5, 6, 4 };
                case 124: return new[] { 3, 1, 2, 5, 6, 4 };
                default: return usual;
            }
        }

        /// <summary>Il centro e i posteriori vanno a tre decibel in meno, i bassi no: così fanno tutti.</summary>
        internal static float[] MixOf(int channels, int[] layout)
        {
            var mix = new float[channels * 2];
            const float part = 0.7071f;
            float left = 0, right = 0;
            for (int c = 0; c < channels; c++)
            {
                int speaker = c < layout.Length ? layout[c] : 0;
                switch (speaker)
                {
                    case 1: mix[c * 2] = 1; break;
                    case 2: mix[c * 2 + 1] = 1; break;
                    case 3: mix[c * 2] = mix[c * 2 + 1] = part; break;
                    case 5: case 10: case 33: mix[c * 2] = part; break;
                    case 6: case 11: case 34: mix[c * 2 + 1] = part; break;
                }
                left += mix[c * 2];
                right += mix[c * 2 + 1];
            }
            float most = Math.Max(1, Math.Max(left, right)); // sommati non devono superare il massimo
            for (int i = 0; i < mix.Length; i++) mix[i] /= most;
            return mix;
        }

        private static void Check(int status, string message) { if (status != 0) throw new AudioFormatException(message, status); }

        private const uint FileFormat = 0x66666D74, ClientFormat = 0x63666D74, FileLength = 0x2366726D, FileLayout = 0x66636C6F; // 'ffmt', 'cfmt', '#frm', 'fclo'
        private const string Toolbox = "/System/Library/Frameworks/AudioToolbox.framework/AudioToolbox";

        [StructLayout(LayoutKind.Sequential)]
        private struct BufferList { public int Count, Unused; public int Channels, Bytes; public float* Data; }

        [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")] private static extern IntPtr CFURLCreateFromFileSystemRepresentation(IntPtr allocator, byte[] path, nint length, byte folder);
        [DllImport(Toolbox)] private static extern int ExtAudioFileOpenURL(IntPtr url, out IntPtr file);
        [DllImport(Toolbox)] private static extern int ExtAudioFileDispose(IntPtr file);
        [DllImport(Toolbox)] private static extern int ExtAudioFileRead(IntPtr file, ref int frames, BufferList* data);
        [DllImport(Toolbox)] private static extern int ExtAudioFileSeek(IntPtr file, long frame);
        [DllImport(Toolbox)] private static extern int ExtAudioFileGetProperty(IntPtr file, uint property, ref int size, void* value);
        [DllImport(Toolbox)] private static extern int ExtAudioFileGetPropertyInfo(IntPtr file, uint property, out int size, out byte writable);
        [DllImport(Toolbox)] private static extern int ExtAudioFileSetProperty(IntPtr file, uint property, int size, void* value);
    }

    /// <summary>Come Core Audio descrive un suono.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct StreamFormat
    {
        public double SampleRate;
        public int Format, Flags, BytesPerPacket, FramesPerPacket, BytesPerFrame, Channels, Bits, Reserved;
    }
}
