using System;
using System.Collections.Generic;
using System.IO;

namespace Moosek.Tags
{
    /// <summary>Quali formati TagLibSharp sa trattare, e come aprirli senza bloccarli agli altri.</summary>
    internal static class TagFormat
    {
        /// <summary>Le copie di lavoro cominciano così: la scansione le ignora.</summary>
        public const string TempPrefix = "~moosek-";
        private const string TempSuffix = ".tmp";

        private static readonly Dictionary<string, string> Mimes = Build(
            ("audio/mpeg", ".mp3 .mp2 .mp1 .mpa .m2a"), ("audio/mp4", ".m4a .m4b .m4r .mp4 .3gp .3g2 .3ga"), ("audio/aac", ".aac .adts"),
            ("audio/flac", ".flac"), ("audio/ogg", ".ogg .oga .opus .spx"), ("audio/wav", ".wav .wave .bwf"), ("audio/x-ms-wma", ".wma .asf"),
            ("audio/ape", ".ape .mac"), ("audio/x-wavpack", ".wv"), ("audio/x-musepack", ".mpc .mpp .mp+"), ("audio/aiff", ".aif .aiff .aifc"),
            ("audio/dsf", ".dsf"), ("taglib/mka", ".mka .weba .webm"));

        /// <summary>Contenitori in cui TagLibSharp legge soltanto, oppure riscrive in modo poco affidabile.</summary>
        private static readonly HashSet<string> ReadOnly = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".webm", ".weba", ".mka", ".aac", ".adts", ".bwf" };

        static TagFormat()
        {
            // ID3v2.3 con UTF-16 è la combinazione che leggono tutti, Esplora file compreso.
            TagLib.Id3v2.Tag.DefaultVersion = 3;
            TagLib.Id3v2.Tag.DefaultEncoding = TagLib.StringType.UTF16;
            TagLib.Id3v2.Tag.UseNumericGenres = false;
        }

        private static Dictionary<string, string> Build(params (string Mime, string Extensions)[] groups)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (mime, extensions) in groups)
                foreach (string extension in extensions.Split(' ')) map[extension] = mime;
            return map;
        }

        /// <summary>
        /// La copia di lavoro sta accanto al brano e ne porta il nome: se un'interruzione la lascia lì, si capisce che cos'è
        /// e il salvataggio successivo la riusa.
        /// </summary>
        public static string TempFor(string path)
        {
            string folder = Path.GetDirectoryName(path)!, name = TempPrefix + Path.GetFileName(path) + TempSuffix;
            if (name.Length > 255) name = TempPrefix + StableHash.Of(path.ToUpperInvariant()) + TempSuffix;
            string temp = Path.Combine(folder, name);
#if MAC
            return temp;
#else
            if (temp.Length < 260 || temp.StartsWith(@"\\?\", StringComparison.Ordinal)) return temp;
            return temp.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + temp.Substring(2) : @"\\?\" + temp;
#endif
        }

        /// <summary>Il brano di cui questo file è una copia di lavoro; nullo se è un file qualsiasi.</summary>
        public static string? OwnerOf(string temp)
        {
            string name = Path.GetFileName(temp);
            return name.Length > TempPrefix.Length + TempSuffix.Length && name.StartsWith(TempPrefix, StringComparison.Ordinal) && name.EndsWith(TempSuffix, StringComparison.Ordinal)
                ? Path.Combine(Path.GetDirectoryName(temp)!, name.Substring(TempPrefix.Length, name.Length - TempPrefix.Length - TempSuffix.Length)) : null;
        }

        public static bool CanRead(string path) => Mimes.ContainsKey(Path.GetExtension(path));
        public static bool CanWrite(string path) => CanRead(path) && !ReadOnly.Contains(Path.GetExtension(path));

        /// <param name="path">Il file da aprire.</param>
        /// <param name="like">Il file da cui dedurre il formato, se quello aperto è una copia con un altro nome.</param>
        public static TagLib.File Open(string path, string? like = null, bool lazyPictures = false)
        {
            string mime = Mimes[Path.GetExtension(like ?? path)];
            var style = lazyPictures ? TagLib.ReadStyle.Average | TagLib.ReadStyle.PictureLazy : TagLib.ReadStyle.Average;
            return TagLib.File.Create(new SharedFile(path), mime, style);
        }

        private sealed class SharedFile : TagLib.File.IFileAbstraction
        {
            public SharedFile(string path) => Name = path;
            public string Name { get; }
            public Stream ReadStream => new FileStream(Name, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 16 * 1024);
            public Stream WriteStream => new FileStream(Name, FileMode.Open, FileAccess.ReadWrite, FileShare.Read, 64 * 1024);
            public void CloseStream(Stream stream) => stream.Close();
        }
    }
}
