using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Moosek.Online;

namespace Moosek.UI
{
    /// <summary>
    /// Il testo della canzone. Se è sincronizzato segue la musica, e un clic su una riga porta a quel punto. Se l'utente
    /// scorre da sé, per qualche secondo lo si lascia leggere.
    /// </summary>
    internal sealed class LyricsView : Panel
    {
        private const double Size = 17;
        private readonly ScrollViewer _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        private readonly StackPanel _lines = new StackPanel(), _message = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        private readonly DispatcherTimer _patience = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        private readonly List<TextBlock> _blocks = new List<TextBlock>();
        private Lyrics? _lyrics;
        private Motion? _moving;
        private int _current = -2;

        /// <summary>Di quanto il testo va mostrato prima della musica; negativo, dopo.</summary>
        public TimeSpan Lead { get; set; }
        public bool IsSynced => _lyrics?.IsSynced == true;
        /// <summary>L'utente ha scelto una riga: il momento in cui viene cantata.</summary>
        public event Action<TimeSpan>? Chosen;

        public LyricsView()
        {
            Background = Brushes.Transparent; // il tasto destro vale anche tra una riga e l'altra
            _scroll.Content = _lines;
            Children.Add(_scroll);
            Children.Add(_message);
            _patience.Tick += (s, e) => { _patience.Stop(); Center(true); };
            _scroll.AddHandler(PointerWheelChangedEvent, (s, e) => LetRead(), RoutingStrategies.Tunnel);
            SizeChanged += (s, e) => { Pad(); Dispatcher.UIThread.Post(() => Center(false), DispatcherPriority.Loaded); };
        }

        public void Show(Lyrics lyrics)
        {
            Reset();
            _lyrics = lyrics;
            foreach (var line in lyrics.Lines)
            {
                bool synced = lyrics.IsSynced;
                var block = Kit.Text(line.Text.Length > 0 ? line.Text : synced ? "…" : " ", Size, synced ? "Dim" : "Ink", strong: synced, wrap: true);
                block.LineHeight = Math.Round(Size * 1.3);
                block.Padding = new Thickness(0, 0, 0, synced ? Math.Round(Size * 0.42) : 2);
                if (synced)
                {
                    block.Cursor = new Cursor(StandardCursorType.Hand);
                    var time = line.Time;
                    block.Tapped += (s, e) => { _patience.Stop(); Chosen?.Invoke(time > Lead ? time - Lead : TimeSpan.Zero); };
                }
                _blocks.Add(block);
                _lines.Children.Add(block);
            }
            Pad();
            _scroll.IsVisible = true;
            UpdateLayout(); // il testo può arrivare a canzone iniziata: per portare in vista la riga giusta bisogna sapere dove sta
        }

        public void ShowMessage(string text, string? action = null, Action? run = null)
        {
            Reset();
            _message.Children.Add(Kit.Text(text, Size, "Dim", wrap: true));
            if (action != null) _message.Children.Add(Kit.Button("QuietButton", null, action, "", () => run?.Invoke()).With(b => b.HorizontalAlignment = HorizontalAlignment.Left).At(0, 12));
        }

        private void Reset()
        {
            _moving?.Stop();
            _patience.Stop();
            _lyrics = null;
            _current = -2;
            _blocks.Clear();
            _lines.Children.Clear();
            _message.Children.Clear();
            _scroll.IsVisible = false;
            _scroll.Offset = default;
        }

        /// <summary>Spazio sotto, perché anche l'ultima riga possa stare al centro dell'attenzione.</summary>
        private void Pad() => _lines.Margin = new Thickness(0, 0, 0, IsSynced && Bounds.Height > 0 ? Bounds.Height * 0.65 : 16);

        /// <summary>Evidenzia la riga di questo istante. Restituisce quando arriverà la prossima.</summary>
        public TimeSpan? Follow(TimeSpan position)
        {
            if (_lyrics == null || !_lyrics.IsSynced) return null;
            int now = _lyrics.LineAt(position + Lead);
            if (now != _current)
            {
                if (_current >= 0) _blocks[_current].Tint(TextBlock.ForegroundProperty, "Dim");
                if (now >= 0) _blocks[now].Tint(TextBlock.ForegroundProperty, "Ink");
                bool animate = _current >= -1 && Math.Abs(now - _current) < 6;
                _current = now;
                if (!_patience.IsEnabled) Center(animate);
            }
            return now + 1 < _lyrics.Lines.Count ? _lyrics.Lines[now + 1].Time - Lead : (TimeSpan?)null;
        }

        private void Center(bool animate)
        {
            if (!IsSynced || !IsEffectivelyVisible || _scroll.Viewport.Height <= 0) return;
            double target = 0, from = _scroll.Offset.Y;
            if (_current >= 0) target = Math.Max(0, _blocks[_current].Bounds.Center.Y - _scroll.Viewport.Height * 0.32);
            target = Math.Min(target, Math.Max(0, _scroll.Extent.Height - _scroll.Viewport.Height));
            _moving?.Stop();
            if (!animate) { _scroll.Offset = new Vector(0, target); return; }
            _moving = Motion.Run(380, t => _scroll.Offset = new Vector(0, from + (target - from) * t));
        }

        /// <summary>L'utente scorre da sé: il testo torna a seguire la musica solo dopo qualche secondo.</summary>
        private void LetRead()
        {
            _moving?.Stop();
            _patience.Stop();
            _patience.Start();
        }
    }
}
