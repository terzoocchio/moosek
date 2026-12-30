using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Moosek.UI;

namespace Moosek
{
    internal static class Program
    {
        private static readonly ConcurrentDictionary<string, Assembly?> Libraries = new ConcurrentDictionary<string, Assembly?>();

        [STAThread]
        private static int Main(string[] args)
        {
            // TagLibSharp sta dentro Moosek.exe. Il resto è in un altro metodo perché, quando viene compilato, deve già poterla trovare.
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) => Libraries.GetOrAdd(new AssemblyName(e.Name).Name, Embedded);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Log(e.ExceptionObject as Exception);

            var files = new List<string>();
            bool install = Path.GetFileName(Installation.ThisExe).IndexOf("setup", StringComparison.OrdinalIgnoreCase) >= 0; // Moosek-Setup.exe è Moosek con un altro nome
            bool uninstall = false, silent = false, installed = false, updated = false;
            for (int i = 0; i < args.Length; i++)
                switch (args[i])
                {
                    case "--profilo" when i + 1 < args.Length: AppPaths.UseFolder(Path.GetFullPath(args[++i])); break;
                    case "--installa": install = true; break;
                    case "--installato": installed = true; break;
                    case "--aggiornato": updated = true; break;
                    case "--disinstalla": uninstall = true; break;
                    case "--silenzioso": silent = true; break;
                    default: files.Add(FullPath(args[i])); break;
                }
            if (uninstall) return Uninstall(silent);
            string? problem = install ? Install() : null;
            if (install && problem == null) return 0;

            HeadStart.Graphics();
            return Run(files, updated ? "Moosek è aggiornato alla versione " + Installation.ThisVersion.ToString(Installation.ThisVersion.Build > 0 ? 3 : 2) + ". Playlist e impostazioni sono rimaste come le avevi." : installed ? "Moosek è installato. Lo trovi nel menu Start e in «Apri con»." : null, problem);
        }

        /// <summary>Dal prompt dei comandi arrivano anche percorsi relativi, e il Moosek già aperto parte da un'altra cartella.</summary>
        private static string FullPath(string path)
        {
            try { return Path.GetFullPath(path); }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException) { return path; }
        }

        /// <summary>Si installa e apre la copia installata. Se qualcosa lo impedisce dice che cosa, e si prosegue da qui: la musica si ascolta lo stesso.</summary>
        private static string? Install()
        {
            try
            {
                SingleInstance.CloseOther();
                var installation = Installation.ForUser;
                bool update = installation.Version is Version before && before < Installation.ThisVersion;
                installation.Install(Installation.ThisExe);
                string profile = AppPaths.Profile == null ? "" : $" --profilo \"{AppPaths.Profile}\\.\""; // il punto: una barra in fondo si mangerebbe le virgolette
                Process.Start(new ProcessStartInfo(installation.Exe, (update ? "--aggiornato" : "--installato") + profile) { UseShellExecute = false, WorkingDirectory = AppPaths.Program })?.Dispose();
                return null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is SecurityException || e is Win32Exception) { Log(e); return e.Message; }
        }

        /// <summary>Chiamata da «App e funzionalità», che ha già chiesto conferma.</summary>
        private static int Uninstall(bool silent)
        {
            try
            {
                SingleInstance.CloseOther();
                Installation.ForUser.Uninstall();
                if (AppPaths.Profile != null) Registry.CurrentUser.DeleteSubKeyTree(AppPaths.Software, false); // era tutta del profilo
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is SecurityException || e is Win32Exception)
            {
                Log(e);
                if (!silent) MessageBox(IntPtr.Zero, "Non riesco a togliere Moosek. " + e.Message, "Moosek", 0x10010); // errore, in primo piano
                return 1;
            }
            AppPaths.DeleteCache();
            const int YesNo = 4, Question = 0x20, NoIsDefault = 0x100, Foreground = 0x10000, Yes = 6;
            if (!silent && Directory.Exists(AppPaths.Data) &&
                MessageBox(IntPtr.Zero, "Moosek non è più su questo PC. La tua musica è rimasta dov'era.\n\nVuoi cancellare anche le playlist e le impostazioni di Moosek?", "Moosek", YesNo | Question | NoIsDefault | Foreground) == Yes)
                AppPaths.DeleteData();
            return 0;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int MessageBox(IntPtr owner, string text, string title, int kind);

        private static Assembly? Embedded(string name)
        {
            using var stream = typeof(Program).Assembly.GetManifestResourceStream("Moosek." + name + ".dll");
            if (stream == null) return null;
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            return Assembly.Load(memory.ToArray());
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int Run(List<string> files, string? welcome, string? problem)
        {
            TaskScheduler.UnobservedTaskException += (s, e) => Log(e.Exception);

            using var instance = SingleInstance.Claim(files);
            if (instance == null) return 0;
            StartProfile();
            HeadStart.Writing();

            var ui = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(ui)); // fino ad app.Run non lo fa nessuno, e ciò che aspetta riprenderebbe altrove
            var making = Task.Run(() =>
            {
                var made = new Core(action => ui.BeginInvoke(action));
                made.Library.Start(); // l'indice si legge mentre si costruisce la finestra
                return made;
            });
            var app = CreateApplication();
            var core = making.GetAwaiter().GetResult();
            core.Start();
            var window = new MainWindow(core);
            app.MainWindow = window;
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            var errors = new Queue<DateTime>();
            app.DispatcherUnhandledException += (s, e) =>
            {
                Log(e.Exception);
                var now = DateTime.UtcNow;
                errors.Enqueue(now);
                while (now - errors.Peek() > TimeSpan.FromSeconds(10)) errors.Dequeue();
                if (errors.Count > 10) { core.Save(); return; } // un errore che si ripete senza fine non si nasconde: si chiude
                window.Notify(new Notice { Text = "Qualcosa è andato storto. " + e.Exception.Message, IsError = true });
                e.Handled = true; // meglio un comando che non riesce di una musica che si interrompe
            };
            app.SessionEnding += (s, e) => { window.Remember(); core.Save(); core.Tags.Stop(TimeSpan.FromSeconds(3)); }; // Windows aspetta poco: si finisce il file che si sta scrivendo
            instance.Listen(paths => app.Dispatcher.BeginInvoke(new Action(() => { if (paths.Contains(SingleInstance.Quit)) window.CloseAtOnce(); else window.OpenFromOutside(paths); })));
            // Di norma l'indice è già qui: la finestra compare con i brani dentro, invece di riempirsi dopo.
            if (core.Library.WaitForSaved(TimeSpan.FromMilliseconds(400))) ui.Invoke(() => { }, DispatcherPriority.Normal);
            window.Show();
            HeadStart.Done();
            if (files.Count > 0) window.OpenFromOutside(files);
            if (welcome != null) window.Notify(new Notice { Text = welcome });
            if (problem != null) window.Notify(new Notice { Text = "Non riesco a installare Moosek, ma da qui funziona lo stesso. " + problem, IsError = true });
            int code = app.Run();
            core.Dispose();
            return code;
        }

        /// <summary>L'applicazione con il suo aspetto. Serve anche alle prove.</summary>
        internal static Application CreateApplication()
        {
            var app = new Application();
            foreach (string name in new[] { "Icons", "Styles", "Rows", "Tiles" }) // ognuno usa quelli prima
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Moosek;component/UI/Theme/" + name + ".xaml") });
            return app;
        }

        /// <summary>Windows annota quali metodi servono all'avvio e la volta dopo li prepara in parallelo.</summary>
        private static void StartProfile()
        {
            try
            {
                Directory.CreateDirectory(AppPaths.Cache);
                ProfileOptimization.SetProfileRoot(AppPaths.Cache);
                ProfileOptimization.StartProfile(Path.GetFileName(AppPaths.StartProfile));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } // si parte un po' più lenti
        }

        /// <summary>Ciò che non doveva succedere si annota in un file, per capire poi il perché. Da qualunque thread.</summary>
        internal static void Log(Exception? error)
        {
            if (error == null) return;
            try
            {
                Directory.CreateDirectory(AppPaths.Cache);
                if (File.Exists(AppPaths.Log) && new FileInfo(AppPaths.Log).Length > 512 * 1024) File.Delete(AppPaths.Log);
                File.AppendAllText(AppPaths.Log, DateTime.Now.ToString("s") + "\r\n" + error + "\r\n\r\n");
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }
    }
}
