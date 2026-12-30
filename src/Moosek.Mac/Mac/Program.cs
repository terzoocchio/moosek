using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;

namespace Moosek
{
    internal static class Program
    {
        /// <summary>I file con cui è stato aperto da un terminale. Quelli scelti nel Finder arrivano dopo, da un'altra strada.</summary>
        public static readonly List<string> Files = new List<string>();
        /// <summary>Dove mettere le immagini delle pagine, se si è chiesto solo quello.</summary>
        public static string? Photos;

        [STAThread]
        private static int Main(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Log(e.ExceptionObject as Exception);
            TaskScheduler.UnobservedTaskException += (s, e) => { Log(e.Exception); e.SetObserved(); };
            Prepare();
            for (int i = 0; i < args.Length; i++)
                switch (args[i])
                {
                    case "--profilo" when i + 1 < args.Length: AppPaths.UseFolder(Path.GetFullPath(args[++i])); break;
                    case "--foto" when i + 1 < args.Length: Photos = Path.GetFullPath(args[++i]); break;
                    default: if (!args[i].StartsWith("-", StringComparison.Ordinal)) Files.Add(Path.GetFullPath(args[i])); break;
                }
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(Array.Empty<string>(), ShutdownMode.OnMainWindowClose);
        }

        /// <summary>Ciò che su Windows c'è già: le codifiche delle vecchie etichette e numeri e date all'italiana.</summary>
        public static void Prepare()
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("it-IT");
        }

        public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<UI.App>().UsePlatformDetect()
            .With(new MacOSPlatformOptions { DisableDefaultApplicationMenuItems = true });

        /// <summary>Un errore inatteso si annota, senza fermare la musica.</summary>
        public static void Log(Exception? error)
        {
            if (error == null) return;
            try
            {
                Directory.CreateDirectory(AppPaths.Cache);
                if (File.Exists(AppPaths.Log) && new FileInfo(AppPaths.Log).Length > 1_000_000) File.Delete(AppPaths.Log);
                File.AppendAllText(AppPaths.Log, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + error + "\n\n");
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }
    }
}
