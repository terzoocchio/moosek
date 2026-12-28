using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using Moosek.Tags;
using Xunit;

namespace Moosek.Tests
{
    /// <summary>
    /// Il vero Moosek.exe, da solo in una cartella come lo riceve chi lo usa: un file aperto da Esplora file, una seconda istanza,
    /// l'installazione, l'aggiornamento, la disinstallazione. Ha un profilo suo, quindi non tocca quello dell'utente.
    /// </summary>
    [Trait("Gruppo", "programma")]
    public sealed class ProgramTests : IDisposable
    {
        private readonly TempFolder _temp = new TempFolder();
        private readonly string _profile;

        public ProgramTests()
        {
            _profile = _temp.File("profilo");
            RealProgram.Prepare(_profile, Path.GetDirectoryName(Song(@"musica\1.mp3", "Cenere"))!);
        }

        public void Dispose()
        {
            RealProgram.CloseAll(_temp.Path); // la copia installata si apre da sola: se una prova si ferma a metà, resterebbe lì senza che nessuno la veda
            _temp.Dispose();
        }

        private string Song(string relative, string title)
        {
            string path = _temp.File(relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Copy(Signal.Sample("variabile" + Path.GetExtension(path)), path);
            TagWriter.Write(path, new TagEdit { Title = title, Artist = "Tizio" });
            return path;
        }

        private RealProgram Start(string exe, string arguments = "") => RealProgram.Start(exe, $"--profilo \"{_profile}\" {arguments}");

        private void AssertNoErrors()
        {
            string log = Path.Combine(_profile, "cache", "errori.txt");
            Assert.False(File.Exists(log), File.Exists(log) ? File.ReadAllText(log) : "");
        }

        [Fact]
        public void Suona_il_file_con_cui_si_apre_e_quelli_che_arrivano_dopo() => RealProgram.OnItsDesktop(() =>
        {
            // Il nome del file non dice il titolo: per saperlo Moosek deve trovare la TagLibSharp che porta dentro di sé.
            string exe = RealProgram.CopyTo(_temp.File("scaricati"), "Moosek.exe"), first = Song(@"altrove\a.mp3", "Alba"), second = Song(@"altrove\b.flac", "Brina");
            using (var open = Start(exe, $"\"{first}\""))
            {
                open.WaitForTitle("Alba, Tizio");
                using (var other = Start(exe, $"\"{second}\"")) Assert.Equal(0, other.WaitForExit()); // passa il suo file e si chiude
                open.WaitForTitle("Brina, Tizio");
                Assert.Equal(0, open.Close());
            }
            using (var again = Start(exe))
            {
                again.WaitForTitle("Brina, Tizio"); // da dove si era rimasti
                Assert.Equal(0, again.Close());
            }
            AssertNoErrors();
        });

        [Fact]
        public void Si_installa_si_aggiorna_mentre_e_aperto_e_si_toglie() => RealProgram.OnItsDesktop(() =>
        {
            // Si parte dalla versione consegnata, se c'è: è quella da cui aggiornerà chi usa Moosek.
            string built = RealProgram.CopyTo(_temp.File("nuovo"), "Moosek-Setup.exe"), delivered = Project.Delivered("Moosek-Setup.exe") ?? built;
            string program = Path.Combine(_profile, "programma", "Moosek.exe"), link = Path.Combine(_profile, "menu", "Moosek.lnk");
            string software = @"Software\Moosek-" + StableHash.Of(_profile.ToUpperInvariant());

            using (var setup = Start(delivered)) Assert.Equal(0, setup.WaitForExit());
            using var before = RealProgram.WaitFor(program);
            before.WaitForTitle("Moosek");
            Assert.Equal(File.ReadAllBytes(delivered), File.ReadAllBytes(program));
            Assert.Equal(program, Installation.Target(link), ignoreCase: true);

            using (var setup = Start(built)) Assert.Equal(0, setup.WaitForExit());
            Assert.True(before.HasExited, "La copia di prima è rimasta aperta");
            using var after = RealProgram.WaitFor(program);
            after.WaitForTitle("Moosek");
            Assert.Equal(File.ReadAllBytes(built), File.ReadAllBytes(program));
            AssertNoErrors(); // adesso, perché togliendo Moosek sparisce anche il registro degli errori

            using (var removal = Start(program, "--disinstalla --silenzioso")) Assert.Equal(0, removal.WaitForExit());
            Assert.True(after.HasExited, "Moosek è rimasto aperto");
            RealProgram.Until(() => !Directory.Exists(Path.GetDirectoryName(program)), "la cartella del programma sparisce");
            Assert.False(File.Exists(link));
            using (var key = Registry.CurrentUser.OpenSubKey(software)) Assert.Null(key);
            Assert.True(File.Exists(Path.Combine(_profile, "dati", "impostazioni.json"))); // playlist e impostazioni restano
        });
    }

    /// <summary>
    /// Un programma avviato su un desktop a parte: chi usa il PC non vede finestre e non perde ciò che scrive.
    /// Le finestre di quel desktop si possono vedere e chiudere solo da lì, quindi si usa dentro <see cref="OnItsDesktop"/>.
    /// </summary>
    internal sealed class RealProgram : IDisposable
    {
        private const string Place = "Moosek-programma";
        private const double Patience = 30;
        private static readonly IntPtr Desktop = CreateDesktop(Place, IntPtr.Zero, IntPtr.Zero, 0, 0x01FF, IntPtr.Zero);

        private RealProgram(Process process)
        {
            Process = process;
            _ = process.Handle; // finché lo si tiene, Windows ricorda il codice di uscita
        }

        public Process Process { get; }
        public bool HasExited => Process.HasExited;

        public static void OnItsDesktop(Action test)
        {
            ExceptionDispatchInfo? failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    if (Desktop == IntPtr.Zero || !SetThreadDesktop(Desktop)) throw new Win32Exception();
                    test();
                }
                catch (Exception e) { failure = ExceptionDispatchInfo.Capture(e); }
            });
            thread.Start();
            thread.Join();
            failure?.Throw();
        }

        /// <summary>Copia l'exe appena compilato, senza le DLL che ha accanto nella cartella di compilazione.</summary>
        public static string CopyTo(string folder, string name)
        {
            string exe = Path.Combine(Directory.CreateDirectory(folder).FullName, name);
            File.Copy(typeof(Core).Assembly.Location, exe);
            return exe;
        }

        /// <summary>Un profilo muto e che non va su internet.</summary>
        public static void Prepare(string profile, params string[] folders)
        {
            var settings = Settings.Load(Path.Combine(Directory.CreateDirectory(Path.Combine(profile, "dati")).FullName, "impostazioni.json"));
            settings.Folders = folders.ToList();
            (settings.Volume, settings.OnlineLyrics, settings.KeepPlaying, settings.Theme) = (0, false, false, "chiaro");
            settings.Save();
        }

        public static RealProgram Start(string exe, string arguments)
        {
            var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Desktop = @"WinSta0\" + Place };
            if (!CreateProcess(exe, new StringBuilder($"\"{exe}\" {arguments}"), IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, null, ref startup, out var started)) throw new Win32Exception();
            var program = new RealProgram(Process.GetProcessById(started.ProcessId));
            CloseHandle(started.Thread);
            CloseHandle(started.Process);
            return program;
        }

        /// <summary>Aspetta che si apra la copia che sta in questo percorso, avviata da altri.</summary>
        public static RealProgram WaitFor(string exe)
        {
            Process? found = null;
            Until(() => (found = Process.GetProcessesByName("Moosek").FirstOrDefault(p => IsFrom(p, exe))) != null, "si apre " + exe);
            return new RealProgram(found!);
        }

        /// <summary>Chiude i Moosek partiti da questa cartella, e nessun altro.</summary>
        public static void CloseAll(string folder)
        {
            foreach (var left in Process.GetProcessesByName("Moosek").Where(p => IsFrom(p, folder + "\\")))
            {
                left.Kill();
                left.WaitForExit(5000);
            }
        }

        private static bool IsFrom(Process process, string path)
        {
            try { return process.MainModule is ProcessModule module && module.FileName.StartsWith(path, StringComparison.OrdinalIgnoreCase); } // appena nato non ne ha ancora
            catch (Exception e) when (e is Win32Exception || e is InvalidOperationException) { return false; } // è di un altro utente, o è appena finito
        }

        /// <summary>La sua finestra; zero finché non si vede.</summary>
        public IntPtr Window
        {
            get
            {
                IntPtr found = IntPtr.Zero;
                EnumDesktopWindows(Desktop, (window, _) =>
                {
                    GetWindowThreadProcessId(window, out int owner);
                    if (owner != Process.Id || !IsWindowVisible(window) || !Title(window).EndsWith("Moosek", StringComparison.Ordinal)) return true;
                    found = window;
                    return false;
                }, IntPtr.Zero);
                return found;
            }
        }

        public void WaitForTitle(string start) => Until(() => Title(Window).StartsWith(start, StringComparison.Ordinal), $"il titolo «{start}»", () => $"il titolo è «{Title(Window)}», programma {(HasExited ? "chiuso" : "aperto")}");

        public int WaitForExit()
        {
            Assert.True(Process.WaitForExit((int)(Patience * 1000)), "Il programma non si è chiuso");
            return Process.ExitCode;
        }

        /// <summary>Lo chiude come farebbe l'utente.</summary>
        /// <returns>Il codice di uscita.</returns>
        public int Close()
        {
            PostMessage(Window, 0x10, IntPtr.Zero, IntPtr.Zero); // WM_CLOSE
            return WaitForExit();
        }

        public void Dispose()
        {
            if (!Process.HasExited) Process.Kill();
            Process.Dispose();
        }

        public static void Until(Func<bool> condition, string what, Func<string>? now = null)
        {
            for (var clock = Stopwatch.StartNew(); !condition(); Thread.Sleep(10))
                if (clock.Elapsed.TotalSeconds > Patience) throw new TimeoutException("Mai successo: " + what + (now == null ? "" : ". Adesso " + now()));
        }

        private static string Title(IntPtr window)
        {
            var text = new StringBuilder(500);
            GetWindowText(window, text, text.Capacity);
            return text.ToString();
        }

        private delegate bool EachWindow(IntPtr window, IntPtr data);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct StartupInfo
        {
            public int Size;
            public string? Reserved, Desktop, Title;
            public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
            public short Show, ReservedSize;
            public IntPtr ReservedData, Input, Output, Error;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ProcessInfo
        {
            public IntPtr Process, Thread;
            public int ProcessId, ThreadId;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, int flags, uint access, IntPtr security);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool SetThreadDesktop(IntPtr desktop);
        [DllImport("user32.dll")] private static extern bool EnumDesktopWindows(IntPtr desktop, EachWindow each, IntPtr data);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int length);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr a, IntPtr b);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateProcess(string application, StringBuilder command, IntPtr process, IntPtr thread, bool inherit, uint flags, IntPtr environment, string? folder, ref StartupInfo startup, out ProcessInfo started);
    }
}
