using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Moosek.Audio;
using Moosek.Tags;

namespace Moosek.Library
{
    internal readonly struct FileEntry
    {
        public readonly string Path;
        public readonly long Size, Modified;
        /// <summary>Quando è arrivato su questo disco.</summary>
        public readonly long Created;
        /// <summary>Leggerlo lo scaricherebbe da internet.</summary>
        public readonly bool CloudOnly;
        public FileEntry(string path, long size, long modified, long created, bool cloudOnly) { Path = path; Size = size; Modified = modified; Created = created; CloudOnly = cloudOnly; }
    }

    /// <summary>
    /// Elenca le cartelle di musica. Dimensione e data arrivano insieme al nome, senza aprire i file:
    /// ricontrollare diecimila brani costa una frazione di secondo.
    /// </summary>
    internal sealed class FileWalker
    {
        public readonly List<FileEntry> Audio = new List<FileEntry>();
        public readonly List<string> Playlists = new List<string>();
        /// <summary>Copie di lavoro di Moosek: di un salvataggio in corso, o rimaste da uno interrotto.</summary>
        public readonly List<string> WorkCopies = new List<string>();
        /// <summary>Cartelle che non si sono potute leggere: di ciò che contengono non si sa nulla.</summary>
        public readonly List<string> Unreachable = new List<string>();

        private readonly Dictionary<string, (string Path, int Rank, int Count)> _images = new Dictionary<string, (string, int, int)>(StringComparer.OrdinalIgnoreCase);

        public static FileWalker Walk(IEnumerable<string> roots, CancellationToken cancel)
        {
            var walker = new FileWalker();
            foreach (string root in Outermost(roots)) walker.Visit(root, cancel);
            return walker;
        }

        /// <summary>Una cartella dentro un'altra già elencata si visita una volta sola.</summary>
        internal static List<string> Outermost(IEnumerable<string> roots)
        {
            var kept = new List<string>();
            foreach (string root in roots)
            {
                string clean;
                try { clean = System.IO.Path.GetFullPath(root.EndsWith(":", StringComparison.Ordinal) ? root + Here.SlashText : root).TrimEnd(Here.Slash); } // "D:" da solo sarebbe la cartella corrente di quel disco
                catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException) { continue; }
                if (kept.Exists(k => IsInside(clean, k))) continue;
                kept.RemoveAll(k => IsInside(k, clean));
                kept.Add(clean);
            }
            return kept;
        }

        public static bool IsInside(string path, string folder) =>
            path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && (path.Length == folder.Length || path[folder.Length] == Here.Slash);

        /// <summary>L'immagine che fa da copertina per i brani di questa cartella, se ce n'è una riconoscibile.</summary>
        public string? ImageFor(string folder)
        {
            if (Pick(folder) is string own) return own;
            string album = Catalog.AlbumFolder(folder);
            return album == folder ? null : Pick(album);
        }

        private string? Pick(string folder) =>
            _images.TryGetValue(folder, out var image) && (image.Rank < Anonymous || image.Count == 1) ? image.Path : null;

#if MAC
        private void Visit(string root, CancellationToken cancel)
        {
            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.Count > 0)
            {
                cancel.ThrowIfCancellationRequested();
                string folder = pending.Pop();
                try
                {
                    foreach (var item in new DirectoryInfo(folder.Length == 0 ? "/" : folder).EnumerateFileSystemInfos())
                    {
                        string name = item.Name, path = folder + Here.SlashText + name;
                        if ((item.Attributes & FileAttributes.Directory) != 0)
                        {
                            if (item.LinkTarget == null && !IsServiceFolder(name)) pending.Push(path); // i collegamenti possono girare in tondo
                        }
                        else if (item is FileInfo file)
                        {
                            if (IsMusic(folder, name, path)) Audio.Add(new FileEntry(path, file.Length, file.LastWriteTimeUtc.Ticks, file.CreationTimeUtc.Ticks, Mac.Files.IsCloudOnly(path)));
                        }
                    }
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException) { Unreachable.Add(folder); }
            }
        }
#else
        private void Visit(string root, CancellationToken cancel)
        {
            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.Count > 0)
            {
                cancel.ThrowIfCancellationRequested();
                string folder = pending.Pop();
                string pattern = (folder.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + folder.Substring(2) : @"\\?\" + folder) + @"\*";
                IntPtr handle = FindFirstFileEx(pattern, 1, out var data, 0, IntPtr.Zero, 2);
                if (handle == new IntPtr(-1))
                {
                    if (Marshal.GetLastWin32Error() != 2) Unreachable.Add(folder); // 2: cartella vuota
                    continue;
                }
                try
                {
                    do
                    {
                        string name = data.FileName, path = folder + "\\" + name;
                        if ((data.Attributes & 0x10) != 0)
                        {
                            bool link = (data.Attributes & 0x400) != 0 && (data.Reserved0 == 0xA0000003 || data.Reserved0 == 0xA000000C); // giunzioni: possono girare in tondo
                            if (name != "." && name != ".." && !link && (data.Attributes & 6) != 6 && !IsServiceFolder(name)) pending.Push(path);
                        }
                        else if (IsMusic(folder, name, path))
                            Audio.Add(new FileEntry(path.Length >= 260 && path[0] != '\\' ? @"\\?\" + path : path, ((long)data.SizeHigh << 32) | data.SizeLow,
                                Ticks(data.WriteHigh, data.WriteLow), Ticks(data.CreateHigh, data.CreateLow), IsCloudOnly(data.Attributes)));
                    } while (FindNextFile(handle, out data));
                }
                finally { FindClose(handle); }
            }
        }
#endif

        /// <summary>".git" e "$RECYCLE.BIN" non contengono musica da ascoltare; "...And Justice for All" e "$uicideboy$" sì.</summary>
        internal static bool IsServiceFolder(string name) => name[0] == '.' ? name.Length < 2 || char.IsLetter(name[1]) : name.StartsWith("$RECYCLE", StringComparison.OrdinalIgnoreCase) || name.StartsWith("$WINDOWS.", StringComparison.OrdinalIgnoreCase);

        /// <summary>Vero per un brano, che aggiunge chi chiama; playlist, immagini e copie di lavoro le mette da parte qui.</summary>
        private bool IsMusic(string folder, string name, string path)
        {
            if (name.StartsWith("._", StringComparison.Ordinal)) return false;
            if (name.StartsWith(TagFormat.TempPrefix, StringComparison.Ordinal)) { WorkCopies.Add(path); return false; }
            if (AudioFormats.IsAudio(name)) return true;
            if (PlaylistFile.IsPlaylist(name)) Playlists.Add(path);
            else if (ImageRank(name) is int rank)
            {
                _images.TryGetValue(folder, out var best);
                _images[folder] = best.Path == null || rank < best.Rank ? (path, rank, best.Count + 1) : (best.Path, best.Rank, best.Count + 1);
            }
            return false;
        }

#if !MAC
        private static long Ticks(uint high, uint low) => DateTime.FromFileTimeUtc(((long)high << 32) | low).Ticks;
#endif

        public static bool IsImage(string name) => ImageRank(name) != null;
        /// <summary>Un'immagine che di nome fa la copertina.</summary>
        public static bool IsCover(string name) => ImageRank(name) < Anonymous;

        private const int Anonymous = 100;

        private static int? ImageRank(string name)
        {
            string extension = System.IO.Path.GetExtension(name).ToLowerInvariant();
            if (extension != ".jpg" && extension != ".jpeg" && extension != ".png") return null;
            string title = System.IO.Path.GetFileNameWithoutExtension(name).ToLowerInvariant();
            switch (title)
            {
                case "cover": return 0;
                case "folder": return 1;
                case "front": return 2;
                case "album": case "artwork": case "copertina": return 3;
                case "albumart": return 4;
                case "albumartsmall": return 9;
            }
            if (title.StartsWith("albumart", StringComparison.Ordinal)) return title.EndsWith("small", StringComparison.Ordinal) ? 9 : 7;
            return title.Contains("front") ? 5 : title.Contains("cover") ? 6 : Anonymous;
        }

        /// <summary>RECALL_ON_DATA_ACCESS o OFFLINE: il segnaposto di OneDrive per un file non scaricato.</summary>
        internal static bool IsCloudOnly(uint attributes) => (attributes & (0x400000 | 0x1000)) != 0;

#if !MAC
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct FindData
        {
            public uint Attributes, CreateLow, CreateHigh, AccessLow, AccessHigh, WriteLow, WriteHigh, SizeHigh, SizeLow, Reserved0, Reserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string FileName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string ShortName;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr FindFirstFileEx(string name, int infoLevel, out FindData data, int search, IntPtr filter, int flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool FindNextFile(IntPtr handle, out FindData data);
        [DllImport("kernel32.dll")]
        private static extern bool FindClose(IntPtr handle);
#endif
    }
}
