using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Moosek.Library;

namespace Moosek.UI
{
    /// <summary>Gli artisti; di quello scelto, i brani raggruppati per album.</summary>
    internal sealed class ArtistsPage : IPage
    {
        private readonly Shell _shell;
        private readonly SplitView _view;
        private readonly TrackList _tracks;
        private readonly TextBlock _name = Parts.Text("", 28, strong: true), _detail = Parts.Text("", 14, "Dim");
        private readonly StackPanel _header = new StackPanel { Margin = new Thickness(8, 0, 8, 0) };
        private readonly Button _back;
        private Catalog? _seen;
        private Artist? _artist;
        private bool _filling;

        public ArtistsPage(Shell shell)
        {
            _shell = shell;
            _tracks = new TrackList(shell, "AlbumTrackRow");
            _back = Parts.Button("IconButton", "Back", null, "Tutti gli artisti (Esc)", () => _view!.Leave());
            _back.HorizontalAlignment = HorizontalAlignment.Left;
            _back.Margin = new Thickness(-8, 0, 0, 4);
            _detail.Margin = new Thickness(0, 2, 0, 14);
            _header.Children.Add(_back);
            _header.Children.Add(_name);
            _header.Children.Add(_detail);
            _header.Children.Add(Parts.Actions(shell, () => (_artist!.Tracks, _artist.Name)));

            var list = new ListBox { ItemTemplate = (DataTemplate)Application.Current.FindResource("ArtistItem") };
            TextSearch.SetTextPath(list, "Name");
            list.SelectionChanged += (s, e) => { if (!_filling && list.SelectedItem is Artist artist) Show(artist, fromTop: true); };
            list.ContextMenuOpening += (s, e) => { if (list.SelectedItem is Artist artist) { Menus.Open(Menus.ForArtist(shell, artist), list, null); e.Handled = true; } };
            _view = new SplitView(list, null, _tracks) { Activated = () => { if (_artist != null) shell.PlayInOrder(_artist.Tracks, _artist.Name); } };
            _view.LayoutChanged += () => _back.Visibility = _view.ShowsOnlyDetail ? Visibility.Visible : Visibility.Collapsed;
        }

        public UIElement View => _view;
        public (IReadOnlyList<Track>, string) Playable => _artist == null ? (_shell.Library.Tracks, "Tutti i brani") : ((IReadOnlyList<Track>)_artist.Tracks, _artist.Name);
        public IReadOnlyList<Track> Selection => _tracks.SelectedTracks;
        public bool Back() => _view.Leave();
        public void TakeFocus()
        {
            if (_view.ShowsOnlyDetail) _tracks.FocusFirst();
            else ((_view.List.ItemContainerGenerator.ContainerFromItem(_view.List.SelectedItem) as UIElement) ?? _view.List).Focus();
        }

        public void Open(Artist artist)
        {
            Refresh();
            var current = _shell.Library.Catalog.Artists.Find(a => a.Key == artist.Key) ?? artist;
            _view.List.SelectedItem = current;
            _view.List.ScrollIntoView(current);
            _view.Enter();
        }

        public void Refresh()
        {
            var catalog = _shell.Library.Catalog;
            if (_seen == catalog) return;
            _seen = catalog;
            var current = catalog.Artists.Find(a => a.Key == _artist?.Key) ?? catalog.Artists.FirstOrDefault();
            _filling = true;
            _view.Fill(catalog.Artists, current, another: current?.Key != _artist?.Key);
            _filling = false;
            if (current != null) Show(current, fromTop: false);
            else { _artist = null; _tracks.Show(new Row[0]); }
        }

        private void Show(Artist artist, bool fromTop)
        {
            _artist = artist;
            _name.Text = artist.Name;
            _name.TextWrapping = TextWrapping.Wrap;
            _detail.Text = (artist.Albums.Count > 0 ? Text.Count(artist.Albums.Count, "album", "album") + ", " : "") + Parts.Summary(artist.Tracks);
            _tracks.ContextName = artist.Name;
            var rows = new List<Row> { new ElementRow(_header) };
            Album? album = null;
            bool first = true;
            foreach (var track in artist.Tracks) // già in ordine: per album, dal più vecchio
            {
                if (first || track.AlbumGroup != album)
                {
                    album = track.AlbumGroup;
                    if (album != null) rows.Add(new AlbumRow(album, string.Join(", ", new[] { album.YearText, Text.Count(artist.Tracks.Count(t => t.AlbumGroup == album), "brano", "brani") }.Where(p => p.Length > 0))));
                    else rows.Add(new HeadingRow { Text = first ? "Brani" : "Brani senza album" });
                    first = false;
                }
                rows.Add(new TrackRow(track) { Number = track.Number > 0 ? track.Number.ToString() : "", Artist = track.KnownArtist != artist.Name ? track.DisplayArtist : "" });
            }
            _tracks.Show(rows, fromTop);
        }
    }
}
