using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Moosek.Tags
{
    /// <summary>L'audio di un file, senza le etichette: serve a dire se due file suonano esattamente la stessa cosa.</summary>
    internal sealed class AudioShape
    {
        private const int Block = 1 << 18, Sample = 4096;
        private readonly string _path;
        private readonly double _seconds;
        private readonly int _rate, _channels;
        private readonly long _start, _end;

        /// <param name="path">Il file da leggere.</param>
        /// <param name="like">Il file da cui dedurre il formato, se quello letto è una copia con un altro nome.</param>
        public AudioShape(string path, string? like = null)
        {
            _path = path;
            if (!TagFormat.CanRead(like ?? path)) return;
            using var file = TagFormat.Open(path, like ?? path, lazyPictures: true);
            _seconds = file.Properties?.Duration.TotalSeconds ?? 0;
            _rate = file.Properties?.AudioSampleRate ?? 0;
            _channels = file.Properties?.AudioChannels ?? 0;
            if (!(file is TagLib.NonContainer.File || file is TagLib.Mpeg4.File)) return; // altrove le etichette stanno in mezzo all'audio
            _start = file is TagLib.Flac.File ? AfterFlacMetadata(path, file.InvariantStartPosition) : file.InvariantStartPosition;
            _end = file.InvariantEndPosition;
        }

        /// <summary>Si sa dove comincia e dove finisce l'audio.</summary>
        public bool HasRegion => _end > _start;

        /// <summary>Durata, frequenza e canali coincidono; se si sa dov'è l'audio, coincide byte per byte.</summary>
        public bool SameAudioAs(AudioShape other)
        {
            if (Math.Abs(_seconds - other._seconds) > 0.05 || _rate != other._rate || _channels != other._channels) return false;
            return !HasRegion || SameBytes(_path, _start, _end - _start, other._path, other._start, other._end - other._start, whole: true);
        }

        /// <summary>Se due file contengono la stessa registrazione, identica. Dove non si sa separare l'audio dalle etichette, devono essere uguali per intero.</summary>
        /// <param name="whole">Confronta tutto. Altrimenti guarda solo qualche punto: basta per proporre, non per decidere.</param>
        public static bool IsSameMusic(string a, string b, bool whole)
        {
            AudioShape x = new AudioShape(a), y = new AudioShape(b);
            if (x.HasRegion && y.HasRegion) return x._rate == y._rate && SameBytes(a, x._start, x._end - x._start, b, y._start, y._end - y._start, whole);
            return SameBytes(a, 0, new FileInfo(a).Length, b, 0, new FileInfo(b).Length, whole);
        }

        /// <summary>Nei FLAC le etichette sono blocchi in testa al flusso: l'audio comincia dopo l'ultimo.</summary>
        private static long AfterFlacMetadata(string path, long start)
        {
            using var file = Open(path);
            file.Position = start + 4; // "fLaC"
            var head = new byte[4];
            do
            {
                if (!Fill(file, head, 4)) return start;
                file.Position += head[1] << 16 | head[2] << 8 | head[3];
            } while ((head[0] & 0x80) == 0);
            return file.Position;
        }

        private static bool SameBytes(string pathA, long startA, long lengthA, string pathB, long startB, long lengthB, bool whole)
        {
            if (lengthA != lengthB || lengthA <= 0) return false;
            using var a = Open(pathA);
            using var b = Open(pathB);
            byte[] x = new byte[whole ? Block : Sample], y = new byte[x.Length];
            bool Same(long at, int count)
            {
                a.Position = startA + at;
                b.Position = startB + at;
                return Fill(a, x, count) && Fill(b, y, count) && AreEqual(x, y, count);
            }
            if (!whole && lengthA > Sample * 4) return Same(0, Sample) && Same(lengthA / 2, Sample) && Same(lengthA - Sample, Sample);
            for (long at = 0; at < lengthA; at += x.Length)
                if (!Same(at, (int)Math.Min(x.Length, lengthA - at))) return false;
            return true;
        }

        private static FileStream Open(string path) => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);

        private static bool Fill(Stream stream, byte[] buffer, int count)
        {
            for (int done = 0; done < count;)
            {
                int n = stream.Read(buffer, done, count - done);
                if (n == 0) return false;
                done += n;
            }
            return true;
        }

#if MAC
        private static bool AreEqual(byte[] a, byte[] b, int count) => a.AsSpan(0, count).SequenceEqual(b.AsSpan(0, count));
#else
        private static bool AreEqual(byte[] a, byte[] b, int count) => memcmp(a, b, (UIntPtr)count) == 0;

        [DllImport("msvcrt.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int memcmp(byte[] a, byte[] b, UIntPtr count);
#endif
    }
}
