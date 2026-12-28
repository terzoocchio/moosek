using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Moosek.Audio
{
    /// <summary>
    /// Trova il punto del file da cui ripartire per arrivare a un campione preciso, in un MP3 o in un FLAC.
    /// Il salto di Windows va a stima sui byte: con blocchi di dimensioni diverse può sbagliare di secondi,
    /// e i testi sincronizzati andrebbero fuori tempo.
    /// </summary>
    internal abstract class FrameIndex
    {
        /// <summary>Byte da anteporre quando si riparte a metà file, perché il formato resti riconoscibile.</summary>
        public virtual byte[] Prefix => Array.Empty<byte>();

        /// <summary>Il blocco da cui ripartire e il primo campione che produrrà.</summary>
        public abstract (long Offset, long FirstSample) Find(long sample);

        /// <summary>Nullo se il formato non ne ha bisogno, o se il file è insolito: in quel caso si usa il salto di Windows.</summary>
        public static FrameIndex? For(string path)
        {
            try
            {
                if (path.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase)) return Mp3FrameIndex.Build(path);
                if (path.EndsWith(".flac", StringComparison.OrdinalIgnoreCase)) return FlacFrameIndex.Open(path);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            return null;
        }
    }

    /// <summary>Lettura casuale con un buffer: i blocchi si visitano quasi sempre in ordine.</summary>
    internal sealed class FileWindow : IDisposable
    {
        private readonly FileStream _file;
        private readonly byte[] _buffer = new byte[64 * 1024];
        private long _start;
        private int _count;

        public long Length { get; }

        public FileWindow(string path)
        {
            _file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
            Length = _file.Length;
        }

        /// <summary>Rende disponibili almeno <paramref name="count"/> byte e dice dove cominciano; -1 se il file finisce prima.</summary>
        public int Map(long position, int count, out byte[] buffer)
        {
            buffer = _buffer;
            if (position < 0 || position + count > Length) return -1;
            if (position < _start || position + count > _start + _count)
            {
                _file.Position = _start = position;
                _count = 0;
                int n;
                while (_count < _buffer.Length && (n = _file.Read(_buffer, _count, _buffer.Length - _count)) > 0) _count += n;
                if (_count < count) return -1;
            }
            return (int)(position - _start);
        }

        /// <summary>Copia di una parte del file, anche più grande del buffer; più corta se il file finisce prima.</summary>
        public byte[] Copy(long position, int count)
        {
            var copy = new byte[Math.Min(count, Math.Max(0, Length - position))];
            _file.Position = position;
            _count = 0; // il buffer non corrisponde più alla posizione del file
            int total = 0, n;
            while (total < copy.Length && (n = _file.Read(copy, total, copy.Length - total)) > 0) total += n;
            if (total < copy.Length) Array.Resize(ref copy, total);
            return copy;
        }

        /// <summary>Posizione dopo gli eventuali tag ID3v2 iniziali.</summary>
        public long SkipId3()
        {
            long position = 0;
            for (int i = 0; i < 4; i++) // qualche programma accoda più di un tag
            {
                int at = Map(position, 10, out var h);
                if (at < 0 || h[at] != 'I' || h[at + 1] != 'D' || h[at + 2] != '3') break;
                int size = (h[at + 6] & 0x7F) << 21 | (h[at + 7] & 0x7F) << 14 | (h[at + 8] & 0x7F) << 7 | (h[at + 9] & 0x7F);
                position += 10 + size + ((h[at + 5] & 0x10) != 0 ? 10 : 0);
            }
            return position;
        }

        public void Dispose() => _file.Dispose();
    }

    /// <summary>Un MP3 non dice dove stanno i suoi blocchi: si percorrono una volta le intestazioni (pochi millisecondi).</summary>
    internal sealed class Mp3FrameIndex : FrameIndex
    {
        /// <summary>I blocchi MP3 attingono ai precedenti: ne servono alcuni prima che l'audio sia completo.</summary>
        private const int WarmUp = 10;

        private readonly List<long> _offsets;
        public int SamplesPerFrame { get; }
        public int Count => _offsets.Count;

        private Mp3FrameIndex(List<long> offsets, int samplesPerFrame) { _offsets = offsets; SamplesPerFrame = samplesPerFrame; }

        public override (long, long) Find(long sample)
        {
            int frame = (int)Math.Min(_offsets.Count - 1, Math.Max(0, sample / SamplesPerFrame - WarmUp));
            return (_offsets[frame], (long)frame * SamplesPerFrame);
        }

        public static Mp3FrameIndex? Build(string path)
        {
            using var file = new FileWindow(path);
            long position = file.SkipId3(), searchLimit = position + 256 * 1024;
            var offsets = new List<long>();
            int signature = 0, samples = 0;
            while (true)
            {
                int at = file.Map(position, 4, out var b);
                if (at < 0) break;
                int header = b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3];
                int length = FrameLength(header, out int frameSamples);
                bool fits = length > 0 && (signature == 0 ? Follows(file, position + length, header) : (header & SignatureMask) == signature);
                if (fits)
                {
                    bool first = signature == 0;
                    if (first) { signature = header & SignatureMask; samples = frameSamples; }
                    if (!first || GaplessInfo.HeaderTag(file.Copy(position, 64), 0, out _, out _) < 0) offsets.Add(position);
                    position += length;
                    searchLimit = position + 256 * 1024;
                }
                else if (++position > searchLimit) break; // fine dell'audio: restano solo tag o dati estranei
            }
            return offsets.Count > WarmUp ? new Mp3FrameIndex(offsets, samples) : null;
        }

        private const int SignatureMask = unchecked((int)0xFFFE0C00); // versione, livello e frequenza non cambiano mai

        private static bool Follows(FileWindow file, long position, int first)
        {
            int at = file.Map(position, 4, out var b);
            if (at < 0) return false;
            int next = b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3];
            return (next & SignatureMask) == (first & SignatureMask) && FrameLength(next, out _) > 0;
        }

        private static readonly int[] Rates1 = { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 0 };
        private static readonly int[] Rates2 = { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160, 0 };
        private static readonly int[] Frequencies = { 44100, 48000, 32000, 0 };

        internal static int FrameLength(int header, out int samples)
        {
            samples = 0;
            if ((header & 0xFFE00000) != 0xFFE00000 || (header >> 17 & 3) != 1) return 0; // solo Layer III
            int version = header >> 19 & 3; // 3 = MPEG1, 2 = MPEG2, 0 = MPEG2.5
            if (version == 1) return 0;
            int bitrate = (version == 3 ? Rates1 : Rates2)[header >> 12 & 15] * 1000;
            int frequency = Frequencies[header >> 10 & 3] >> (version == 3 ? 0 : version == 2 ? 1 : 2);
            if (bitrate == 0 || frequency == 0) return 0;
            samples = version == 3 ? 1152 : 576;
            return samples / 8 * bitrate / frequency + (header >> 9 & 1);
        }
    }

    /// <summary>Ogni blocco FLAC dichiara la propria posizione: basta una ricerca binaria sul file.</summary>
    internal sealed class FlacFrameIndex : FrameIndex
    {
        private readonly string _path;
        private readonly long _audioStart;
        private readonly int _blockSize, _channels, _bits;
        private readonly long _total;
        private readonly byte[] _prefix;

        public override byte[] Prefix => _prefix;

        private FlacFrameIndex(string path, long audioStart, byte[] info)
        {
            _path = path;
            _audioStart = audioStart;
            _blockSize = info[0] << 8 | info[1];
            _channels = (info[12] >> 1 & 7) + 1;
            _bits = ((info[12] & 1) << 4 | info[13] >> 4) + 1;
            _total = (long)(info[13] & 15) << 32 | (uint)(info[14] << 24 | info[15] << 16 | info[16] << 8 | info[17]);
            _prefix = new byte[42];
            Encoding.ASCII.GetBytes("fLaC", 0, 4, _prefix, 0);
            _prefix[4] = 0x80; // STREAMINFO, ultimo blocco di metadati
            _prefix[7] = 34;
            Array.Copy(info, 0, _prefix, 8, 34);
        }

        public static FlacFrameIndex? Open(string path)
        {
            using var file = new FileWindow(path);
            long position = file.SkipId3();
            int at = file.Map(position, 42, out var b);
            if (at < 0 || Encoding.ASCII.GetString(b, at, 4) != "fLaC" || (b[at + 4] & 0x7F) != 0) return null;
            var info = new byte[34];
            Array.Copy(b, at + 8, info, 0, 34);
            position += 4;
            while (true)
            {
                at = file.Map(position, 4, out b);
                if (at < 0) return null;
                bool last = (b[at] & 0x80) != 0;
                position += 4 + (b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]);
                if (last) return new FlacFrameIndex(path, position, info);
            }
        }

        public override (long, long) Find(long sample)
        {
            using var file = new FileWindow(_path);
            long low = _audioStart, lowSample = 0, high = file.Length;
            while (high - low > 24 * 1024)
            {
                long middle = low + (high - low) / 2;
                if (!NextFrame(file, middle, high, out long offset, out long first)) { high = middle; continue; }
                if (first <= sample) { low = offset; lowSample = first; }
                else high = middle;
            }
            while (NextFrame(file, low + 1, file.Length, out long next, out long nextSample) && nextSample <= sample)
            {
                low = next;
                lowSample = nextSample;
            }
            return (low, lowSample);
        }

        private bool NextFrame(FileWindow file, long from, long limit, out long offset, out long first)
        {
            for (offset = from; offset < limit; offset++)
            {
                int at = file.Map(offset, 4, out var b);
                if (at < 0) break;
                if (b[at] == 0xFF && (b[at + 1] & 0xFE) == 0xF8 && ParseHeader(file, offset, out first)) return true;
            }
            first = 0;
            return false;
        }

        private bool ParseHeader(FileWindow file, long offset, out long first)
        {
            first = 0;
            int at = file.Map(offset, (int)Math.Min(16, file.Length - offset), out var b);
            if (at < 0 || file.Length - offset < 16) return false;
            int sizeCode = b[at + 2] >> 4, rateCode = b[at + 2] & 15, channelCode = b[at + 3] >> 4, bitCode = b[at + 3] >> 1 & 7;
            if (sizeCode == 0 || rateCode == 15 || channelCode > 10 || bitCode == 3 || (b[at + 3] & 1) != 0) return false;
            if ((channelCode > 7 ? 2 : channelCode + 1) != _channels) return false;
            int bits = bitCode switch { 1 => 8, 2 => 12, 4 => 16, 5 => 20, 6 => 24, 7 => 32, _ => _bits };
            if (bits != _bits) return false;

            int p = at + 4, lead = b[p++], extra = 0; // numero scritto come in UTF-8, fino a 36 bit
            long number;
            if (lead < 0x80) number = lead;
            else
            {
                while (extra < 7 && (lead & (0x80 >> extra)) != 0) extra++;
                if (extra < 2) return false;
                number = lead & (0x7F >> extra);
                for (int i = 1; i < extra; i++)
                {
                    if ((b[p] & 0xC0) != 0x80) return false;
                    number = number << 6 | (uint)(b[p++] & 0x3F);
                }
            }
            p += sizeCode == 6 ? 1 : sizeCode == 7 ? 2 : 0;
            p += rateCode == 12 ? 1 : rateCode > 12 ? 2 : 0;

            int crc = 0;
            for (int i = at; i < p; i++)
            {
                crc ^= b[i];
                for (int bit = 0; bit < 8; bit++) crc = (crc & 0x80) != 0 ? (crc << 1 ^ 0x07) & 0xFF : crc << 1;
            }
            if (crc != b[p]) return false;
            first = (b[at + 1] & 1) != 0 ? number : number * _blockSize;
            return _total == 0 || first < _total;
        }
    }
}
