using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace Moosek
{
    /// <summary>
    /// Moosek si installa da solo: si copia tra i programmi dell'utente, va nel menu Start e si presenta a Windows come
    /// lettore musicale. Non servono i permessi di amministratore, e la disinstallazione toglie tutto ciò che ha messo.
    /// </summary>
    internal sealed class Installation
    {
        /// <summary>Come Windows chiama i file che Moosek sa aprire.</summary>
        private const string Kind = "Moosek.Audio";
        private const string Listing = @"Microsoft\Windows\CurrentVersion\Uninstall\Moosek"; // la voce in «App e funzionalità»

        /// <summary>
        /// I file per cui Moosek compare in «Apri con». Meno di quelli che sa leggere: alcune estensioni rare appartengono
        /// anche ad altri programmi, e i filmati non sono affar suo.
        /// </summary>
        private static readonly string[] Files =
        (
            ".mp3 .mp2 .m4a .m4b .aac .flac .wav .w64 .wma .ogg .oga .opus .spx .ape .wv .tta .tak .shn .mpc .aif .aiff .aifc .au .caf " +
            ".ac3 .eac3 .dts .thd .dsf .dff .amr .awb .mka .weba .m3u .m3u8 .pls"
        ).Split(' ');

        private readonly string _folder, _shortcut, _software;

        /// <param name="folder">Dove va il programma.</param>
        /// <param name="menu">La cartella del menu Start.</param>
        /// <param name="software">Dove scrive nel registro dell'utente: di norma "Software".</param>
        public Installation(string folder, string menu, string software)
        {
            _folder = folder;
            _shortcut = Path.Combine(menu, "Moosek.lnk");
            _software = software;
        }

        public static Installation ForUser => new Installation(AppPaths.Program, AppPaths.StartMenu, AppPaths.Software);
        public static string ThisExe => typeof(Installation).Assembly.Location;
        private static Version ThisVersion { get { var v = typeof(Installation).Assembly.GetName().Version; return new Version(v.Major, v.Minor, v.Build); } }

        public string Exe => Path.Combine(_folder, "Moosek.exe");

        /// <summary>La versione installata; null se non ce n'è.</summary>
        public Version? Version
        {
            get
            {
                using var listing = Registry.CurrentUser.OpenSubKey(_software + @"\" + Listing);
                return File.Exists(Exe) && Version.TryParse(listing?.GetValue("DisplayVersion") as string, out var version) ? version : null;
            }
        }

        /// <summary>C'è già, e non è più vecchia di questa.</summary>
        public bool IsCurrent => Version is Version version && version >= ThisVersion;

        public void Install(string source)
        {
            Copy(source);
            Register();
        }

        /// <summary>
        /// Copia il programma. Se c'è una versione precedente la sostituisce in un colpo solo; se è ancora aperta aspetta che
        /// si chiuda, e se non si chiude la lascia com'era.
        /// </summary>
        public void Copy(string source, int attempts = 20)
        {
            if (string.Equals(Path.GetFullPath(source), Exe, StringComparison.OrdinalIgnoreCase)) return;
            var program = File.ReadAllBytes(source); // solo il contenuto: il marchio «scaricato da internet» resta sull'originale
            while (true)
                try { AtomicFile.Write(Exe, program); return; }
                catch (IOException) when (--attempts > 0) { Thread.Sleep(250); }
                catch { File.Delete(Exe + ".tmp"); throw; }
        }

        /// <summary>Lo fa conoscere a Windows.</summary>
        public void Register()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_shortcut)!);
            OnShellThread(() => { var link = (IShellLinkW)new ShellLink(); link.SetPath(Exe); link.SetWorkingDirectory(_folder); link.SetDescription("Ascolta la tua musica"); ((IPersistFile)link).Save(_shortcut, true); });

            string open = $"\"{Exe}\" \"%1\"", icon = $"\"{Exe}\",0";
            Set(@"Classes\" + Kind, ("", "Musica"));
            Set($@"Classes\{Kind}\DefaultIcon", ("", icon));
            Set($@"Classes\{Kind}\shell\open\command", ("", open));
            Set(@"Classes\Applications\Moosek.exe", ("FriendlyAppName", "Moosek"));
            Set(@"Classes\Applications\Moosek.exe\shell\open\command", ("", open));
            Set(@"Classes\Applications\Moosek.exe\SupportedTypes", Files.Select(f => (f, (object)"")).ToArray());
            Set(@"Moosek\Capabilities", ("ApplicationName", "Moosek"), ("ApplicationDescription", "Lettore musicale leggero"), ("ApplicationIcon", icon));
            Set(@"Moosek\Capabilities\FileAssociations", Files.Select(f => (f, (object)Kind)).ToArray());
            Set("RegisteredApplications", ("Moosek", _software + @"\Moosek\Capabilities"));
            Set(Listing,
                ("DisplayName", "Moosek"), ("DisplayVersion", ThisVersion.ToString()), ("DisplayIcon", icon), ("Publisher", "Moosek"), ("InstallLocation", _folder),
                ("InstallDate", DateTime.Now.ToString("yyyyMMdd")), ("EstimatedSize", (int)(new FileInfo(Exe).Length / 1024)), ("NoModify", 1), ("NoRepair", 1),
                ("UninstallString", $"\"{Exe}\" --disinstalla"), ("QuietUninstallString", $"\"{Exe}\" --disinstalla --silenzioso"));
            Refresh();
        }

        /// <summary>Toglie il programma e tutto ciò che <see cref="Register"/> ha scritto. Playlist, impostazioni e musica restano.</summary>
        public void Uninstall()
        {
            if (File.Exists(_shortcut)) File.Delete(_shortcut);
            using (var software = Registry.CurrentUser.OpenSubKey(_software, true))
                if (software != null)
                {
                    foreach (string key in new[] { @"Classes\" + Kind, @"Classes\Applications\Moosek.exe", "Moosek", Listing }) software.DeleteSubKeyTree(key, false);
                    using var applications = software.OpenSubKey("RegisteredApplications", true);
                    applications?.DeleteValue("Moosek", false);
                }
            Refresh();
            if (!Directory.Exists(_folder)) return;
            try
            {
                File.Delete(Exe);
                if (!Directory.EnumerateFileSystemEntries(_folder).Any()) Directory.Delete(_folder);
            }
            catch (Exception e) when (e is UnauthorizedAccessException || e is IOException) { DeleteAfterExit(); }
        }

        /// <summary>Un programma non può cancellare sé stesso mentre gira: se ne occupa il prompt dei comandi, appena ha finito.</summary>
        private void DeleteAfterExit()
        {
            var cleaner = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                "/d /c for /l %i in (1,1,30) do (ping -n 2 127.0.0.1 >nul & del /q \"%MOOSEK%\\Moosek.exe\" & if not exist \"%MOOSEK%\\Moosek.exe\" (rd \"%MOOSEK%\" & exit))")
            { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() };
            cleaner.EnvironmentVariables["MOOSEK"] = _folder;
            Process.Start(cleaner)?.Dispose();
        }

        private void Set(string key, params (string Name, object Value)[] values)
        {
            using var opened = Registry.CurrentUser.CreateSubKey(_software + @"\" + key);
            foreach (var (name, value) in values) opened.SetValue(name, value);
        }

        /// <summary>Dove porta un collegamento.</summary>
        internal static string Target(string shortcut)
        {
            var path = new StringBuilder(1024);
            OnShellThread(() => { var link = (IShellLinkW)new ShellLink(); ((IPersistFile)link).Load(shortcut, 0); link.GetPath(path, path.Capacity, IntPtr.Zero, 0); });
            return path.ToString();
        }

        /// <summary>I collegamenti di Windows vogliono un thread STA, e da qui si passa anche fuori dall'interfaccia.</summary>
        private static void OnShellThread(Action action)
        {
            Exception? failure = null;
            var thread = new Thread(() => { try { action(); } catch (Exception e) { failure = e; } });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            if (failure != null) throw new IOException(failure.Message, failure);
        }

        /// <summary>I tipi di file sono cambiati: Esplora file aggiorna icone e menu.</summary>
        private static void Refresh() => SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);

        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(int what, int flags, IntPtr first, IntPtr second);

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLink { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        private interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, IntPtr data, uint flags);
            void GetIDList(out IntPtr list);
            void SetIDList(IntPtr list);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int size);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder folder, int size);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int size);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
            void GetHotkey(out short key);
            void SetHotkey(short key);
            void GetShowCmd(out int show);
            void SetShowCmd(int show);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int size, out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
            void Resolve(IntPtr window, uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
        }
    }
}
