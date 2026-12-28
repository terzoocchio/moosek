using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace Moosek.Audio
{
    /// <summary>
    /// Quanti campioni di silenzio ha aggiunto l'encoder. MP3 e AAC lavorano a blocchi, quindi allungano sempre il brano
    /// in testa e in coda. Windows non toglie questi campioni: senza correzione ci sarebbe un buco tra due brani
    /// di un album dal vivo.
    /// </summary>
    internal readonly struct GaplessInfo
    {
        /// <summary>Campioni di silenzio prima della musica, a partire dal primo blocco vero.</summary>
        public readonly int Skip;
        /// <summary>Altri campioni di silenzio che Windows produce solo quando legge il file dall'inizio.</summary>
        public readonly int HeaderSkip;
        /// <summary>Lunghezza reale in campioni; zero se sconosciuta.</summary>
        public readonly long Length;

        public GaplessInfo(int skip, long length, int headerSkip = 0) { Skip = skip; Length = length; HeaderSkip = headerSkip; }

        public static GaplessInfo Read(string path)
        {
            try
            {
                using var file = new FileWindow(path);
                switch (Path.GetExtension(path).ToLowerInvariant())
                {
                    case ".mp3": return ReadMp3(file);
                    case ".m4a":
                    case ".m4b":
                    case ".m4r":
                    case ".mp4": return ReadMp4(file);
                    default: return default;
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is IndexOutOfRangeException)
            {
                return default; // è solo un perfezionamento: se fallisce il brano si ascolta lo stesso
            }
        }

        private static GaplessInfo ReadMp3(FileWindow file)
        {
            var head = file.Copy(file.SkipId3(), 4096);
            int f = FindFrame(head);
            if (f < 0) return default;
            int tag = HeaderTag(head, f, out bool variableRate, out int samplesPerFrame);
            if (tag < 0 || tag + 145 > head.Length) return default;

            // Windows salta da sé l'intestazione dei file a bitrate variabile; quella dei file a bitrate costante
            // invece la decodifica, come un blocco di silenzio.
            int headerSkip = variableRate ? 0 : samplesPerFrame;
            int flags = ReadInt32(head, tag + 4);
            int p = tag + 8;
            if ((flags & 1) == 0) return new GaplessInfo(0, 0, headerSkip);
            long frames = (uint)ReadInt32(head, p);
            p += 4;
            if ((flags & 2) != 0) p += 4;
            if ((flags & 4) != 0) p += 100;
            if ((flags & 8) != 0) p += 4;

            string encoder = Encoding.ASCII.GetString(head, p, 4);
            if (encoder == "LAME" || encoder == "Lavf" || encoder == "Lavc")
            {
                int delay = (head[p + 21] << 4) | (head[p + 22] >> 4);
                int padding = ((head[p + 22] & 0x0F) << 8) | head[p + 23];
                long length = frames * samplesPerFrame - delay - padding;
                if (delay > 0 && length > 0) return new GaplessInfo(delay + 1, length, headerSkip); // un campione è del decodificatore
            }
            return new GaplessInfo(0, frames * samplesPerFrame, headerSkip);
        }

        /// <summary>
        /// Posizione dell'etichetta Xing o Info dentro il primo blocco, oppure -1. Quel blocco non contiene musica.
        /// </summary>
        internal static int HeaderTag(byte[] b, int frame, out bool variableRate, out int samplesPerFrame)
        {
            bool mpeg1 = (b[frame + 1] & 0x18) == 0x18, mono = (b[frame + 3] & 0xC0) == 0xC0;
            samplesPerFrame = mpeg1 ? 1152 : 576;
            int tag = frame + 4 + (mpeg1 ? (mono ? 17 : 32) : (mono ? 9 : 17));
            string id = tag + 4 <= b.Length ? Encoding.ASCII.GetString(b, tag, 4) : "";
            variableRate = id == "Xing";
            return variableRate || id == "Info" ? tag : -1;
        }

        private static int FindFrame(byte[] b)
        {
            for (int i = 0; i + 4 < b.Length; i++)
                if (b[i] == 0xFF && Mp3FrameIndex.FrameLength(ReadInt32(b, i), out _) > 0) return i;
            return -1;
        }

        private static GaplessInfo ReadMp4(FileWindow file)
        {
            var moov = FindTopLevelBox(file, "moov");
            if (moov == null) return default;

            // iTunes scrive i valori esatti in un'etichetta di testo.
            int mark = IndexOf(moov, "iTunSMPB", 0);
            if (mark > 0)
            {
                int data = IndexOf(moov, "data", mark);
                if (data > 0 && data + 12 < moov.Length)
                {
                    string text = Encoding.ASCII.GetString(moov, data + 12, Math.Min(120, moov.Length - data - 12));
                    var parts = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 4 && Hex(parts[1], out long delay) && Hex(parts[3], out long length) && delay < 10000 && length > 0)
                        return new GaplessInfo((int)delay, length);
                }
            }

            // Gli altri encoder usano la lista di montaggio della traccia audio.
            int sound = IndexOf(moov, "soun", 0), edit = IndexOf(moov, "elst", 0), header = IndexOf(moov, "mdhd", 0);
            int movie = IndexOf(moov, "mvhd", 0);
            if (sound < 0 || edit < 0 || header < 0 || movie < 0 || moov[edit + 4] != 0 || moov[header + 4] != 0 || moov[movie + 4] != 0)
                return default;
            if (IndexOf(moov, "elst", edit + 4) > 0 || ReadInt32(moov, edit + 8) != 1) return default; // montaggi veri: non toccarli
            long movieScale = (uint)ReadInt32(moov, movie + 16), rate = (uint)ReadInt32(moov, header + 16);
            long duration = (uint)ReadInt32(moov, edit + 12);
            int skip = ReadInt32(moov, edit + 16);
            if (skip <= 0 || skip > 10000 || movieScale == 0 || duration == 0) return default;
            return new GaplessInfo(skip, duration * rate / movieScale);
        }

        private static byte[]? FindTopLevelBox(FileWindow file, string name)
        {
            long position = 0;
            while (position + 8 <= file.Length)
            {
                var h = file.Copy(position, 16);
                if (h.Length < 8) return null;
                long size = (uint)ReadInt32(h, 0);
                if (size == 1 && h.Length == 16) size = ((long)ReadInt32(h, 8) << 32) | (uint)ReadInt32(h, 12);
                if (size == 0) size = file.Length - position;
                if (size < 8) return null;
                if (Encoding.ASCII.GetString(h, 4, 4) == name)
                    return size > 32 * 1024 * 1024 ? null : file.Copy(position, (int)size);
                position += size;
            }
            return null;
        }

        private static bool Hex(string text, out long value) =>
            long.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);

        private static int ReadInt32(byte[] b, int i) => b[i] << 24 | b[i + 1] << 16 | b[i + 2] << 8 | b[i + 3];

        private static int IndexOf(byte[] data, string text, int from)
        {
            for (int i = from; i + text.Length <= data.Length; i++)
            {
                int j = 0;
                while (j < text.Length && data[i + j] == text[j]) j++;
                if (j == text.Length) return i;
            }
            return -1;
        }
    }
}
