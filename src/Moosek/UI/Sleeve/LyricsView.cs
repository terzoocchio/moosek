using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Moosek.Online;

namespace Moosek.UI
{
    /// <summary>
    /// Il testo della canzone. Se è sincronizzato segue la musica, e un clic su una riga porta a quel punto. Se l'utente
    /// scorre da sé, per qualche secondo lo si lascia leggere.
    /// </summary>
    internal sealed class LyricsView : Grid
    {
        private readonly ScrollViewer _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
        private readonly StackPanel _lines = new StackPanel();
        private readonly StackPanel _message = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        private readonly DispatcherTimer _patience;
        private readonly List<TextBlock> _blocks = new List<TextBlock>();
        private Lyrics? _lyrics;
        private int _current = -2;
        private double _size = 17;

        private static readonly DependencyProperty OffsetProperty = DependencyProperty.Register("Offset", typeof(double), typeof(LyricsView),
            new PropertyMetadata(0.0, (d, e) => ((LyricsView)d)._scroll.ScrollToVerticalOffset((double)e.NewValue)));

        /// <summary>Di quanto il testo va mostrato prima della musica; negativo, dopo.</summary>
        public TimeSpan Lead { get; set; }
        public bool IsSynced => _lyrics?.IsSynced == true;

        /// <summary>L'utente ha scelto una riga: il momento in cui viene cantata.</summary>
        public event Action<TimeSpan>? Chosen;

        public LyricsView()
        {
            _scroll.Content = _lines;
            Children.Add(_scroll);
            Children.Add(_message);
            _patience = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(4) };
            _patience.Tick += (s, e) => { _patience.Stop(); Center(true); };
            _scroll.PreviewMouseWheel += (s, e) => LetRead();
            _scroll.PreviewTouchDown += (s, e) => LetRead();
            SizeChanged += (s, e) => { Pad(); Center(false); };
        }

        public double LineSize
        {
            get => _size;
            set
            {
                if (_size == value) return;
                _size = value;
                foreach (var block in _blocks) Dress(block);
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => Center(false)));
            }
        }

        public void Show(Lyrics lyrics)
        {
            Reset();
            _lyrics = lyrics;
            foreach (var line in lyrics.Lines)
            {
                var block = new TextBlock { Text = line.Text.Length > 0 ? line.Text : lyrics.IsSynced ? "…" : " ", TextWrapping = TextWrapping.Wrap };
                block.SetResourceReference(TextBlock.ForegroundProperty, lyrics.IsSynced ? "Dim" : "Ink");
                Dress(block);
                if (lyrics.IsSynced)
                {
                    block.Cursor = Cursors.Hand;
                    var time = line.Time;
                    block.MouseLeftButtonUp += (s, e) => { _patience.Stop(); Chosen?.Invoke(time > Lead ? time - Lead : TimeSpan.Zero); };
                }
                _blocks.Add(block);
                _lines.Children.Add(block);
            }
            Pad();
            _scroll.Visibility = Visibility.Visible;
            UpdateLayout(); // il testo può arrivare a canzone iniziata: per portare in vista la riga giusta bisogna sapere dove sta
        }

        public void ShowMessage(string text, string? action = null, Action? run = null)
        {
            Reset();
            var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = Math.Min(20, _size) };
            block.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            _message.Children.Add(block);
            if (action == null) return;
            var button = new Button { Content = action, Style = (Style)FindResource("QuietButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
            button.Click += (s, e) => run?.Invoke();
            _message.Children.Add(button);
        }

        private void Reset()
        {
            Release();
            _patience.Stop();
            _lyrics = null;
            _current = -2;
            _blocks.Clear();
            _lines.Children.Clear();
            _message.Children.Clear();
            _scroll.Visibility = Visibility.Collapsed;
            _scroll.ScrollToTop();
        }

        private void Dress(TextBlock block)
        {
            bool synced = _lyrics?.IsSynced == true;
            block.FontSize = synced ? _size : Math.Min(_size, 20); // un testo da leggere di seguito, a 36 punti, sarebbe solo faticoso
            block.FontWeight = synced ? FontWeights.SemiBold : FontWeights.Normal;
            block.LineHeight = Math.Round(block.FontSize * 1.3);
            block.Padding = new Thickness(0, 0, 0, synced ? Math.Round(_size * 0.42) : 2);
        }

        /// <summary>Spazio sopra e sotto, perché anche la prima e l'ultima riga possano stare al centro dell'attenzione.</summary>
        private void Pad() => _lines.Margin = _lyrics?.IsSynced == true && ActualHeight > 0 ? new Thickness(0, 0, 0, ActualHeight * 0.65) : new Thickness(0, 0, 0, 16);

        /// <summary>Evidenzia la riga di questo istante. Restituisce quando arriverà la prossima.</summary>
        public TimeSpan? Follow(TimeSpan position)
        {
            if (_lyrics == null || !_lyrics.IsSynced) return null;
            int now = _lyrics.LineAt(position + Lead);
            if (now != _current)
            {
                if (_current >= 0) _blocks[_current].SetResourceReference(TextBlock.ForegroundProperty, "Dim");
                if (now >= 0) _blocks[now].SetResourceReference(TextBlock.ForegroundProperty, "Ink");
                bool animate = _current >= -1 && Math.Abs(now - _current) < 6;
                _current = now;
                if (!_patience.IsEnabled) Center(animate);
            }
            return now + 1 < _lyrics.Lines.Count ? _lyrics.Lines[now + 1].Time - Lead : (TimeSpan?)null;
        }

        private void Center(bool animate)
        {
            if (_lyrics?.IsSynced != true || !IsVisible || _scroll.ViewportHeight <= 0) return;
            double target = 0;
            if (_current >= 0)
            {
                var block = _blocks[_current];
                target = Math.Max(0, block.TranslatePoint(new Point(0, block.ActualHeight / 2), _lines).Y - _scroll.ViewportHeight * 0.32);
            }
            target = Math.Min(target, _scroll.ScrollableHeight);
            if (!animate || !SystemParameters.ClientAreaAnimation) { Release(); _scroll.ScrollToVerticalOffset(target); return; }
            BeginAnimation(OffsetProperty, new DoubleAnimation(_scroll.VerticalOffset, target, TimeSpan.FromMilliseconds(380)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } });
        }

        /// <summary>L'utente scorre da sé: il testo torna a seguire la musica solo dopo qualche secondo.</summary>
        private void LetRead()
        {
            Release();
            _patience.Stop();
            _patience.Start();
        }

        /// <summary>Smette di guidare lo scorrimento e lo lascia dov'è.</summary>
        private void Release()
        {
            SetValue(OffsetProperty, _scroll.VerticalOffset);
            BeginAnimation(OffsetProperty, null);
        }
    }
}
