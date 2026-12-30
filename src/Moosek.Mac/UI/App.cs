using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Simple;

namespace Moosek.UI
{
    internal interface ISheet { Control View { get; } void OnClosing(); void TakeFocus(); }

    internal sealed class App : Application
    {
        public override void Initialize() => Styles.Add(new SimpleTheme());
        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.MainWindow = new Window { Title = "Moosek" };
            base.OnFrameworkInitializationCompleted();
        }
    }
}
