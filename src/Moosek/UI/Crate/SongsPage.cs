using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Moosek.Library;
using Track = Moosek.Library.Track;

namespace Moosek.UI
{
    /// <summary>Tutti i brani, ordinabili.</summary>
    internal sealed class SongsPage : IPage
    {
        private readonly Shell _shell;
        private readonly DockPanel _view = new DockPanel();
        private readonly TrackList _list;
        private readonly UIElement _header;
        private readonly Dictionary<string, RadioButton> _sorts = new Dictionary<string, RadioButton>();
        private List<Track> _tracks = new List<Track>();
        private Catalog? _seen;
        private string _sorted = "";

        public SongsPage(Shell shell)
        {
            _shell = shell;
            _list = new TrackList(shell, "SongRow") { ContextName = "Tutti i brani" };
            _header = Header();
            DockPanel.SetDock(_header, Dock.Top);
            _view.Children.Add(_header);
            _view.Children.Add(_list);
        }

        public UIElement View => _view;
        public (IReadOnlyList<Track>, string) Playable => (_tracks, "Tutti i brani");
        public IReadOnlyList<Track> Selection => _list.SelectedTracks;
        public void TakeFocus() => _list.FocusFirst();
        public bool Back() => false;
        public void Reveal(Track track) { _list.Reveal(track); _list.FocusFirst(); }

        /// <summary>L'intestazione usa lo stesso pannello delle righe, quindi le colonne coincidono.</summary>
        private UIElement Header()
        {
            var row = new RowPanel { Height = 30, WithAlbum = true, Margin = new Thickness(16, 0, 20, 4) };
            var first = new StackPanel { Orientation = Orientation.Horizontal };
            first.Children.Add(Sort("titolo", "Titolo"));
            first.Children.Add(Sort("artista", "Artista"));
            first.Children.Add(Sort("aggiunti", "Aggiunti di recente"));
            Put(first, RowSlot.Title);
            Put(Sort("album", "Album"), RowSlot.Album);
            Put(Sort("durata", "Durata"), RowSlot.Time);
            return row;

            void Put(FrameworkElement element, RowSlot slot) { RowPanel.SetSlot(element, slot); row.Children.Add(element); }
        }

        private RadioButton Sort(string key, string label)
        {
            var button = new RadioButton
            {
                Style = (Style)Application.Current.FindResource("TextTab"), GroupName = "Ordine", FontSize = 13, Margin = new Thickness(0, 0, key == "durata" || key == "album" ? 0 : 14, 0),
                IsChecked = _shell.Settings.TrackSort == key
            };
            _sorts[key] = button;
            button.Tag = label;
            Label(key);
            button.PreviewMouseLeftButtonDown += (s, e) => { if (button.IsChecked == true) { Flip(); e.Handled = true; } };
            button.PreviewKeyDown += (s, e) => { if (button.IsChecked == true && (e.Key == Key.Space || e.Key == Key.Enter)) { Flip(); e.Handled = true; } };
            button.Checked += (s, e) =>
            {
                _shell.Settings.TrackSort = key;
                _shell.Settings.TrackSortDescending = false;
                Resort();
            };
            return button;
        }

        private void Flip()
        {
            _shell.Settings.TrackSortDescending = !_shell.Settings.TrackSortDescending;
            Resort();
        }

        private void Resort()
        {
            foreach (string key in _sorts.Keys) Label(key);
            _seen = null;
            Refresh(fromTop: true);
        }

        /// <summary>L'ordinamento attivo dice anche il verso.</summary>
        private void Label(string key)
        {
            var button = _sorts[key];
            var text = new TextBlock { Text = (string)button.Tag };
            if (_shell.Settings.TrackSort != key) { button.Content = text; return; }
            var both = new StackPanel { Orientation = Orientation.Horizontal };
            both.Children.Add(text);
            var arrow = Icon.Named(_shell.Settings.TrackSortDescending ? "Down" : "Up", 10);
            arrow.Margin = new Thickness(5, 1, 0, 0);
            both.Children.Add(arrow);
            button.Content = both;
        }

        public void Refresh() => Refresh(false);

        private void Refresh(bool fromTop)
        {
            string sort = _shell.Settings.TrackSort + _shell.Settings.TrackSortDescending;
            if (_seen == _shell.Library.Catalog && _sorted == sort) return;
            _seen = _shell.Library.Catalog;
            _sorted = sort;
            bool ready = _shell.Settings.TrackSort == "titolo" && !_shell.Settings.TrackSortDescending;
            _tracks = ready ? _seen.ByTitle : Catalog.Sorted(_shell.Library.Tracks, _shell.Settings.TrackSort, _shell.Settings.TrackSortDescending);
            _header.Visibility = _tracks.Count > 0 ? Visibility.Visible : Visibility.Hidden; // senza brani le colonne non dicono nulla
            _list.Show(_tracks.Select(t => new TrackRow(t)).ToList(), fromTop);
        }
    }
}
