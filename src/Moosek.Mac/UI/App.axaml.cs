using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace Moosek.UI
{
    public partial class App : Application
    {
        public override void Initialize() => AvaloniaXamlLoader.Load(this);

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) Start(desktop);
            base.OnFrameworkInitializationCompleted();
        }

        private void Start(IClassicDesktopStyleApplicationLifetime desktop)
        {
            var core = new Core(action => Dispatcher.UIThread.Post(action));
            core.Start();
            var window = new MainWindow(core);
            desktop.MainWindow = window;
            NativeMenu.SetMenu(this, window.AppMenu());
            Dispatcher.UIThread.UnhandledException += (s, e) =>
            {
                Program.Log(e.Exception);
                window.Notify(new Notice { Text = "Qualcosa è andato storto. " + e.Exception.Message, IsError = true });
                e.Handled = true; // meglio un comando che non riesce di una musica che si interrompe
            };
            desktop.Exit += (s, e) => core.Dispose();
            if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime active)
                active.Activated += (s, e) =>
                {
                    if (e is FileActivatedEventArgs files) window.OpenFromOutside(files.Files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList());
                    else if (e.Kind == ActivationKind.Reopen) window.OpenFromOutside(Array.Empty<string>());
                };
            if (Program.Files.Count > 0) window.OpenFromOutside(Program.Files);
        }
    }
}
