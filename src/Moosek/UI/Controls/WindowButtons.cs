using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shell;

namespace Moosek.UI
{
    /// <summary>Riduci, ingrandisci, chiudi. Prendono i colori di ciò su cui stanno.</summary>
    internal sealed class WindowButtons : StackPanel
    {
        private readonly Icon _size = Icon.Named("Maximize", 14);
        private readonly Button _resize;

        public WindowButtons()
        {
            Orientation = Orientation.Horizontal;
            VerticalAlignment = VerticalAlignment.Top;
            HorizontalAlignment = HorizontalAlignment.Right;
            WindowChrome.SetIsHitTestVisibleInChrome(this, true);
            Children.Add(Make(Icon.Named("Minimize", 14), "Riduci a icona", "WindowButton", w => w.WindowState = WindowState.Minimized));
            Children.Add(_resize = Make(_size, "Ingrandisci", "WindowButton", w => w.WindowState = w.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized));
            Children.Add(Make(Icon.Named("CloseWindow", 14), "Chiudi", "CloseButton", w => w.Close()));
            Loaded += (s, e) =>
            {
                if (!(Window.GetWindow(this) is Window window)) return;
                window.StateChanged -= OnState;
                window.StateChanged += OnState;
                OnState(window, EventArgs.Empty);
            };
        }

        private void OnState(object? sender, EventArgs e)
        {
            bool maximized = ((Window)sender!).WindowState == WindowState.Maximized;
            _size.Glyph = Icon.Find(maximized ? "Restore" : "Maximize");
            Hint.SetText(_resize, maximized ? "Ripristina" : "Ingrandisci");
        }

        private Button Make(Icon icon, string hint, string style, Action<Window> run)
        {
            var button = new Button { Content = icon, Style = (Style)Application.Current.FindResource(style) };
            Hint.SetText(button, hint);
            button.Click += (s, e) => { if (Window.GetWindow(this) is Window window) run(window); };
            return button;
        }
    }
}
