using System;
using System.Collections.Generic;
using System.IO;

namespace Moosek.Audio
{
    /// <summary>Quali file sono musica, e chi li sa leggere.</summary>
    internal static class AudioFormats
    {
#if MAC
        private static readonly HashSet<string> BySystem = Set(".mp3 .mp2 .m4a .m4b .m4r .aac .adts .flac .wav .wave .aif .aiff .aifc .caf .au .snd .mp4");
#else
        private static readonly HashSet<string> BySystem = Set(".mp3 .m4a .m4b .m4r .aac .flac .wav .wma .mp4");
#endif

        /// <summary>Estensioni usate soltanto per l'audio.</summary>
        private static readonly HashSet<string> Known = Set(
            ".mp3 .mp2 .mp1 .mpa .m2a .m4a .m4b .m4r .aac .adts .loas .flac .wav .wave .bwf .w64 .rf64 .wma .xwma " +
            ".ogg .oga .opus .spx .ape .mac .wv .tta .tak .shn .mpc .mpp .mp+ .aif .aiff .aifc .au .snd .caf " +
            ".ac3 .eac3 .ec3 .ac4 .dts .dtshd .thd .truehd .mlp .dsf .dff .wsd .ra .amr .awb .3ga .mka .weba " +
            ".gsm .voc .vqf .oma .aa3 .at3 .at9 .aa .aea .qcp .adx .hca .brstm .bfstm .bcstm .aptx .g722 .mmf .qoa .osq .rka " +
            ".xm .s3m .mptm .mo3 .669 .mtm .ult .stm .nsf .nsfe .spc .gbs .vgm .vgz .hes .kss .ay .gym .sap");

        /// <summary>Estensioni condivise con video o altri tipi di file: si accettano solo se dentro c'è audio e non c'è un filmato.</summary>
        private static readonly HashSet<string> Uncertain = Set(
            ".mp4 .webm .3gp .3g2 .asf .rm .mod .it .med .okt .iff .8svx .svx .sf .paf .pvf .nist .sph .sds .ircam .act .dss .sol .xa .vag .fsb .genh .ast .str .c2 .sln .tco .rco");

        private static HashSet<string> Set(string list) => new HashSet<string>(list.Split(' '), StringComparer.OrdinalIgnoreCase);

        public static bool IsAudio(string path) => Known.Contains(Path.GetExtension(path)) || Uncertain.Contains(Path.GetExtension(path));

        private static readonly HashSet<string> Lossless = Set(".flac .wav .wave .bwf .w64 .rf64 .aif .aiff .aifc .ape .mac .wv .tta .tak .shn .dsf .dff .wsd .mlp .thd .truehd .osq .au .snd .caf");

        /// <summary>Conserva tutto il suono del disco. Un M4A può essere in un modo o nell'altro: lo dice quanto pesa.</summary>
        public static bool IsLossless(string path, double kbps) => Lossless.Contains(Path.GetExtension(path)) || kbps > 420 && path.EndsWith(".m4a", StringComparison.OrdinalIgnoreCase);

        private static readonly HashSet<string> Bare = Set(".mp3 .mp2 .mp1 .mpa .m2a .aac .adts .loas .ac3 .eac3 .ec3 .ac4 .dts .dtshd .thd .truehd .mlp .amr .awb .gsm .g722");

        /// <summary>Un flusso senza contenitore: niente dice quanto dura, e lo si stima dal peso.</summary>
        public static bool IsBareStream(string path) => Bare.Contains(Path.GetExtension(path));

        /// <summary>L'estensione non basta: prima di accettarlo bisogna guardare dentro.</summary>
        public static bool NeedsInspection(string path) => Uncertain.Contains(Path.GetExtension(path));

        /// <summary>C'è audio e non è un filmato. La copertina non conta come filmato.</summary>
        public static bool ContainsOnlyAudio(string path)
        {
            try
            {
                if (Tags.TagFormat.CanRead(path))
                {
                    using var file = Tags.TagFormat.Open(path, lazyPictures: true);
                    var types = file.Properties?.MediaTypes ?? TagLib.MediaTypes.None;
                    if (types != TagLib.MediaTypes.None) return (types & TagLib.MediaTypes.Audio) != 0 && (types & TagLib.MediaTypes.Video) == 0;
                }
            }
            catch (Exception e) when (!(e is OutOfMemoryException)) { }
            if (!Ffmpeg.IsAvailable) return false;
            try { return !Ffmpeg.Probe(path).HasVideo; }
            catch (Exception e) when (e is AudioFormatException || e is IOException) { return false; }
        }

        public static bool PlayedBySystem(string path) =>
            BySystem.Contains(Path.GetExtension(path)) && !(path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) && IsCompressedWave(path));

        /// <summary>Dentro un WAV può esserci di tutto. Con quelli compressi (ADPCM, ATRAC...) Windows sbaglia durata e salti.</summary>
        private static bool IsCompressedWave(string path)
        {
            try
            {
                using var file = new FileWindow(path);
                var head = file.Copy(0, 4096);
                for (int i = 12; i + 10 <= head.Length;)
                {
                    int size = BitConverter.ToInt32(head, i + 4);
                    if (head[i] == 'f' && head[i + 1] == 'm' && head[i + 2] == 't')
                    {
                        int tag = BitConverter.ToUInt16(head, i + 8);
                        return tag != 1 && tag != 3 && tag != 0xFFFE;
                    }
                    if (size < 0 || size > head.Length) break;
                    i += 8 + size + (size & 1);
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            return false;
        }
    }
}
