using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Moosek.UI
{
    /// <summary>Un avviso in basso che se ne va da solo. Finché ci si passa sopra resta.</summary>
    internal sealed class Toast : Border
    {
        private readonly TextBlock _text = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 9, 0, 10) };
        private readonly Button _action = new Button { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, 0, 0) };
        private readonly DispatcherTimer _timer = new DispatcherTimer(DispatcherPriority.Background);
        private readonly TranslateTransform _slide = new TranslateTransform();
        private Notice? _notice;

        public Toast()
        {
            Visibility = Visibility.Collapsed;
            HorizontalAlignment = HorizontalAlignment.Center;
            VerticalAlignment = VerticalAlignment.Bottom;
            Margin = new Thickness(24, 0, 24, 20);
            Padding = new Thickness(18, 0, 18, 0);
            CornerRadius = new CornerRadius(20);
            MaxWidth = 620;
            RenderTransform = _slide;
            SetResourceReference(BackgroundProperty, "Ink");
            _text.SetResourceReference(TextBlock.ForegroundProperty, "Ground");
            _action.SetResourceReference(Control.StyleProperty, "ToastButton");
            var row = new DockPanel();
            DockPanel.SetDock(_action, Dock.Right);
            row.Children.Add(_action);
            row.Children.Add(_text);
            Child = row;
            AutomationProperties.SetLiveSetting(_text, AutomationLiveSetting.Polite);
            _action.Click += (s, e) => { var run = _notice?.Run; Hide(); run?.Invoke(); };
            _timer.Tick += (s, e) => { if (IsMouseOver || IsKeyboardFocusWithin) return; Hide(); };
        }

        public bool IsShown => _notice != null;

        public void Show(Notice notice)
        {
            bool fresh = _notice == null;
            _notice = notice;
            _text.Text = notice.Text;
            _action.Content = notice.Action;
            _action.Visibility = notice.Action == null ? Visibility.Collapsed : Visibility.Visible;
            Visibility = Visibility.Visible;
            _timer.Stop();
            if (!notice.Stays)
            {
                // Il tempo di leggerlo e, se c'è un'azione, di decidere.
                _timer.Interval = TimeSpan.FromSeconds((notice.Action == null ? 2.5 : 5) + notice.Text.Length / 28.0);
                _timer.Start();
            }
            if (fresh && SystemParameters.ClientAreaAnimation) _slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(64, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase() });
            (UIElementAutomationPeer.FromElement(_text) ?? UIElementAutomationPeer.CreatePeerForElement(_text))?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }

        public void Hide()
        {
            _timer.Stop();
            _notice = null;
            Visibility = Visibility.Collapsed;
        }
    }
}
