using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Moosek
{
    /// <summary>Dove Moosek tiene le sue cose. Le playlist e le impostazioni seguono l'utente; indice e cache si possono cancellare.</summary>
    internal static class AppPaths
    {
#if MAC
        private static string _data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "Moosek");
        private static string _cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Caches", "Moosek");
#else
        private static string _data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Moosek");
        private static string _cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Moosek");
#endif

        public static string Data => _data;
        public static string Settings => Path.Combine(_data, "impostazioni.json");
        public static string Session => Path.Combine(_data, "sessione.json");
        public static string Overrides => Path.Combine(_data, "modifiche.json");
        public static string Playlists => Path.Combine(_data, "Playlist");
        public static string Listening => Path.Combine(_data, "ascolti.txt");
        public static string Cache => _cache;
        public static string Index => Path.Combine(_cache, "libreria.bin");
        public static string Covers => Path.Combine(_cache, "copertine");
        public static string Lyrics => Path.Combine(_cache, "testi");
        public static string Waveforms => Path.Combine(_cache, "forme");
        public static string Log => Path.Combine(_cache, "errori.txt");
        public static string Licenses => Path.Combine(_cache, "licenze.txt");
        /// <summary>Gli appunti di Windows per partire più in fretta.</summary>
        public static string StartProfile => Path.Combine(_cache, "avvio.profilo");

        // Dove si installa.
        public static string Program { get; private set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Moosek");
        public static string StartMenu { get; private set; } = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        /// <summary>La chiave del registro, sotto quella dell'utente.</summary>
        public static string Software { get; private set; } = "Software";

        /// <summary>Un profilo separato: tutto dentro questa sola cartella. Serve alle prove e a chi vuole Moosek su una chiavetta.</summary>
        public static string? Profile { get; private set; }

        public static void UseFolder(string folder)
        {
            Profile = folder;
            _data = Path.Combine(folder, "dati");
            _cache = Path.Combine(folder, "cache");
            Program = Path.Combine(folder, "programma");
            StartMenu = Path.Combine(folder, "menu");
            Software = @"Software\Moosek-" + StableHash.Of(folder.ToUpperInvariant());
        }

        /// <summary>Toglie ciò che si può ricostruire. Se nella cartella c'è altro, resta.</summary>
        public static void DeleteCache() => Delete(_cache, Index, Covers, Lyrics, Waveforms, Log, Licenses, StartProfile);

        /// <summary>Toglie playlist, ascolti e impostazioni.</summary>
        public static void DeleteData() => Delete(_data, Settings, Session, Overrides, Playlists, Listening);

        private static void Delete(string folder, params string[] items)
        {
            try
            {
                foreach (string item in items)
                    if (Directory.Exists(item)) Directory.Delete(item, true);
                    else if (File.Exists(item)) File.Delete(item);
                if (Directory.Exists(folder) && Directory.GetFileSystemEntries(folder).Length == 0) Directory.Delete(folder);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } // un file ancora aperto non deve fermare il resto
        }
    }

    /// <summary>Scritture tutto-o-niente: se manca la corrente resta la versione precedente.</summary>
    internal static class AtomicFile
    {
        public static void Write(string path, byte[] content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + ".tmp";
            using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                file.Write(content, 0, content.Length);
                file.Flush(true);
            }
            Swap(temp, path);
        }

        public static void Write(string path, string text) => Write(path, new System.Text.UTF8Encoding(false).GetBytes(text));

        /// <summary>Mette <paramref name="source"/> al posto di <paramref name="target"/> in un colpo solo.</summary>
        public static void Swap(string source, string target)
        {
#if MAC
            File.Move(source, target, true);
#else
            if (MoveFileEx(source, target, 1 | 8)) return; // REPLACE_EXISTING | WRITE_THROUGH
            int error = Marshal.GetLastWin32Error();
            throw new IOException(new System.ComponentModel.Win32Exception(error).Message, unchecked((int)0x80070000) | error);
#endif
        }

#if !MAC
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool MoveFileEx(string existing, string replacement, int flags);
#endif
    }
}
