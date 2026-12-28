using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Moosek.Library;

namespace Moosek.UI
{
    /// <summary>Artisti, album e brani insieme, aggiornati a ogni tasto.</summary>
    internal sealed class SearchPage : IPage
    {
        private readonly Shell _shell;
        private readonly TrackList _list;
        private readonly WrapPanel _artists = new WrapPanel { Margin = new Thickness(8, 0, 8, 0) };
        private readonly TileLine _albums = new TileLine { Margin = new Thickness(8, 0, 4, 0) };
        private readonly Grid _view = new Grid();
        private readonly TextBlock _nothing = Parts.Text("", 16, "Dim");
        private IReadOnlyList<Album> _foundAlbums = new Album[0];
        private Catalog? _seen;
        private string _shown = "", _query = "";

        public SearchPage(Shell shell)
        {
            _shell = shell;
            _list = new TrackList(shell, "SongRow");
            TileGrid.Hook(_albums, shell);
            _nothing.Margin = new Thickness(24, 8, 24, 0);
            _nothing.TextWrapping = TextWrapping.Wrap;
            _view.Children.Add(_list);
            _view.Children.Add(_nothing);
            _list.SizeChanged += (s, e) => { if (e.WidthChanged) Tiles(); };
        }

        public string Query { get => _query; set => _query = value.Trim(); }
        public UIElement View => _view;
        public (IReadOnlyList<Track>, string) Playable => (_list.Rows.OfType<TrackRow>().Select(r => r.Track).ToList(), "Ricerca: " + _query);
        public IReadOnlyList<Track> Selection => _list.SelectedTracks;
        public void TakeFocus() => _list.FocusFirst();
        public bool Back() => false;

        public void PlayFirst()
        {
            var (tracks, name) = Playable;
            if (tracks.Count > 0) _shell.Play(tracks, 0, name);
            else if (_foundAlbums.Count > 0) _shell.Stage.OpenAlbum(_foundAlbums[0]);
        }

        public void Refresh()
        {
            var catalog = _shell.Library.Catalog;
            if (_shown == _query && _seen == catalog) return;
            bool typed = _shown != _query;
            _shown = _query;
            _seen = catalog;
            var tracks = Search.Run(_shell.Library.Tracks, _query);
            var artists = Search.Artists(catalog, _query, 6);
            _foundAlbums = Search.Albums(catalog, _query, 8);

            var rows = new List<Row>();
            if (artists.Count > 0)
            {
                _artists.Children.Clear();
                foreach (var artist in artists)
                {
                    var button = Parts.Button("QuietButton", null, artist.Name, "", () => _shell.Stage.OpenArtist(artist));
                    button.Margin = new Thickness(0, 0, 8, 8);
                    _artists.Children.Add(button);
                }
                rows.Add(new HeadingRow { Text = "Artisti" });
                rows.Add(new ElementRow(_artists));
            }
            if (_foundAlbums.Count > 0)
            {
                rows.Add(new HeadingRow { Text = "Album" });
                rows.Add(new ElementRow(_albums));
                Tiles();
            }
            if (tracks.Count > 0)
            {
                rows.Add(new HeadingRow { Text = "Brani", Detail = tracks.Count.ToString("N0", Text.Italian) });
                rows.AddRange(tracks.Select(t => new TrackRow(t)));
            }
            _nothing.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            _nothing.Text = $"Nella tua libreria non c'è nulla che contenga «{_query}»";
            _list.ContextName = "Ricerca: " + _query;
            _list.Show(rows, fromTop: typed);
        }

        /// <summary>Una fila sola, con quanti album ci stanno.</summary>
        private void Tiles()
        {
            int columns = TileLine.ColumnsFor(_list.ActualWidth - 56, 132);
            _albums.Show(_foundAlbums.Take(columns).ToList(), columns);
        }
    }
}
