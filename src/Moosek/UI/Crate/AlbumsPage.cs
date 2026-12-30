using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Moosek.Library;

namespace Moosek.UI
{
    /// <summary>Pezzi che si ripetono tra le pagine.</summary>
    internal static class Parts
    {
        public static Style Style(string name) => (Style)Application.Current.FindResource(name);

        public static TextBlock Text(string text, double size, string brush = "Ink", bool strong = false)
        {
            var block = new TextBlock { Text = text, FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis };
            if (strong) block.FontWeight = FontWeights.SemiBold;
            block.SetResourceReference(TextBlock.ForegroundProperty, brush);
            return block;
        }

        public static Button Button(string style, string? icon, string? text, string hint, Action run)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            if (icon != null) content.Children.Add(Icon.Named(icon, 16));
            if (text != null) content.Children.Add(new TextBlock { Text = text, Margin = new Thickness(icon == null ? 0 : 8, 0, 0, 0) });
            var button = new Button { Style = Style(style), Content = content };
            if (text == null) { button.Width = button.Height; button.Padding = new Thickness(0); }
            if (hint.Length > 0) Hint.SetText(button, hint); else System.Windows.Automation.AutomationProperties.SetName(button, text ?? "");
            button.Click += (s, e) => run();
            return button;
        }

        /// <summary>I tre modi di ascoltare un gruppo di brani, più eventuali altri pulsanti.</summary>
        public static WrapPanel Actions(Shell shell, Func<(IReadOnlyList<Track> Tracks, string Name)> what, params Button[] more)
        {
            var row = new WrapPanel();
            row.Children.Add(Button("PillButton", "Play", "Riproduci", "", () => { var (t, n) = what(); shell.PlayInOrder(t, n); }));
            row.Children.Add(Button("QuietButton", "Shuffle", "A caso", "", () => { var (t, n) = what(); shell.PlayShuffled(t, n); }));
            row.Children.Add(Button("QuietButton", "Queue", null, "Aggiungi alla coda", () => shell.Enqueue(what().Tracks)));
            foreach (var button in more) row.Children.Add(button);
            foreach (FrameworkElement child in row.Children) child.Margin = new Thickness(0, 0, 8, 8);
            return row;
        }

        /// <summary>Una scelta tra poche, scritta per esteso.</summary>
        public static StackPanel Choice(string group, IEnumerable<(string Key, string Label)> options, string selected, Action<string> chosen)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var (key, label) in options)
            {
                var button = new RadioButton { Style = Style("TextTab"), GroupName = group, Content = label, FontSize = 13, Margin = new Thickness(0, 0, 14, 0), IsChecked = key == selected };
                button.Checked += (s, e) => chosen(key);
                row.Children.Add(button);
            }
            return row;
        }

        public static string Summary(IReadOnlyCollection<Track> tracks) =>
            Library.Text.Count(tracks.Count, "brano", "brani") + ", " + Library.Text.LongDuration(TimeSpan.FromMilliseconds(tracks.Sum(t => (long)t.DurationMs)));
    }

    /// <summary>La griglia di tutti gli album.</summary>
    internal sealed class AlbumsPage : IPage
    {
        private readonly Shell _shell;
        private readonly DockPanel _view = new DockPanel();
        private readonly TileGrid _grid;
        private readonly Button _filterButton;
        private readonly TextBlock _filterText = new TextBlock { Text = "Filtra" };
        private AlbumFilter? _filter; // vale finché Moosek è aperto: riaprendolo con metà degli album si penserebbe di averli persi
        private IReadOnlyList<Album> _shown = new Album[0];
        private Catalog? _seen;

        public AlbumsPage(Shell shell)
        {
            _shell = shell;
            _grid = new TileGrid(shell);
            var sorts = Parts.Choice("OrdineAlbum", new[] { ("titolo", "Titolo"), ("artista", "Artista"), ("anno", "Anno"), ("aggiunti", "Aggiunti di recente") }, shell.Settings.AlbumSort, key =>
            {
                shell.Settings.AlbumSort = key;
                Fill(fromTop: true);
            });
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            var icon = Icon.Named("Filter", 14);
            icon.Margin = new Thickness(0, 0, 6, 0);
            content.Children.Add(icon);
            content.Children.Add(_filterText);
            _filterButton = new Button { Style = Parts.Style("LinkButton"), Content = content, FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(_filterButton, "Filtra gli album");
            _filterButton.Click += (s, e) => Menus.Open(FilterMenu(), _filterButton, _filterButton);
            var bar = new DockPanel { Margin = new Thickness(24, 4, 24, 12) };
            DockPanel.SetDock(_filterButton, Dock.Right);
            bar.Children.Add(_filterButton);
            bar.Children.Add(sorts);
            DockPanel.SetDock(bar, Dock.Top);
            _view.Children.Add(bar);
            _view.Children.Add(_grid);
        }

        public UIElement View => _view;
        public (IReadOnlyList<Track>, string) Playable => _filter == null ? (_shell.Library.Tracks, "Tutti i brani") : (_shown.SelectMany(a => a.Tracks).ToList(), _filter.Name);
        public IReadOnlyList<Track> Selection => (System.Windows.Input.Keyboard.FocusedElement as AlbumTile)?.Album?.Tracks ?? (IReadOnlyList<Track>)new Track[0];
        public void TakeFocus() => _grid.FocusFirst();
        public bool Back()
        {
            if (_filter == null) return false;
            SetFilter(null);
            return true;
        }

        internal ContextMenu FilterMenu()
        {
            var menu = new ContextMenu();
            var filters = AlbumFilter.For(_shell.Library.Catalog.Albums);
            menu.Items.Add(Menus.Choice("Tutti gli album", "", _filter == null, () => SetFilter(null)));
            foreach (bool decades in new[] { true, false })
            {
                var group = filters.Where(f => f.IsDecade == decades).ToList();
                if (group.Count == 0) continue;
                menu.Items.Add(new Separator());
                foreach (var filter in group) menu.Items.Add(Menus.Choice(filter.Name, filter.Count.ToString("N0", Text.Italian), IsSame(filter, _filter), () => SetFilter(filter)));
            }
            return menu;
        }

        private static bool IsSame(AlbumFilter a, AlbumFilter? b) => b != null && a.IsDecade == b.IsDecade && string.Equals(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);

        private void SetFilter(AlbumFilter? filter)
        {
            _filter = filter;
            Fill(fromTop: true);
        }

        public void Refresh() { if (_seen != _shell.Library.Catalog) Fill(fromTop: false); }

        private void Fill(bool fromTop)
        {
            _seen = _shell.Library.Catalog;
            if (_filter != null) _filter = AlbumFilter.For(_seen.Albums).Find(f => IsSame(f, _filter)); // la libreria è cambiata: se non c'è più nessun album così, si torna a vederli tutti
            _filterText.Text = _filter?.Name ?? "Filtra";
            _filterButton.SetResourceReference(Control.ForegroundProperty, _filter == null ? "Dim" : "Ink");
            IEnumerable<Album> albums = _filter == null ? _seen.Albums : _seen.Albums.Where(_filter.Accepts); // già in ordine di titolo
            switch (_shell.Settings.AlbumSort)
            {
                case "artista": albums = albums.OrderBy(a => a.IsCompilation).ThenBy(a => a.ArtistKey, StringComparer.Ordinal).ThenBy(a => a.Year); break;
                case "anno": albums = albums.OrderByDescending(a => a.Year); break;
                case "aggiunti": albums = albums.OrderByDescending(a => a.Added); break;
            }
            _shown = albums.ToList();
            _grid.Show(_shown.ToList(), fromTop);
        }
    }

    /// <summary>Un album: copertina grande e brani per numero di traccia.</summary>
    internal sealed class AlbumPage : IPage
    {
        private readonly Shell _shell;
        private readonly TrackList _list;
        private readonly CoverImage _cover = new CoverImage();
        private readonly TextBlock _title = Parts.Text("", 28, strong: true), _detail = Parts.Text("", 14, "Dim");
        private readonly Button _artist = new Button { Style = Parts.Style("LinkButton"), FontSize = 16 };
        private readonly Grid _header = new Grid { Margin = new Thickness(8, 4, 8, 16) };
        private Catalog? _seen;

        public AlbumPage(Shell shell, Album album)
        {
            _shell = shell;
            Album = album;
            _list = new TrackList(shell, "AlbumTrackRow");
            _title.TextWrapping = TextWrapping.Wrap;
            _title.MaxHeight = 76;
            _artist.Click += (s, e) => shell.OpenArtist(Album.Artist);

            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(24, 0, 0, 0) };
            texts.Children.Add(_title);
            texts.Children.Add(_artist);
            _detail.Margin = new Thickness(0, 4, 0, 18);
            _detail.TextWrapping = TextWrapping.Wrap;
            texts.Children.Add(_detail);
            texts.Children.Add(Parts.Actions(shell, () => Playable, Parts.Button("QuietButton", "Edit", null, "Modifica dettagli", () => shell.Edit(Album.Tracks))));
            var back = Parts.Button("IconButton", "Back", null, "Indietro (Esc)", () => _shell.Stage.GoBack());
            back.HorizontalAlignment = HorizontalAlignment.Left;
            back.Margin = new Thickness(-8, 0, 0, 8);

            _header.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _header.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _header.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetRow(_cover, 1);
            Grid.SetRow(texts, 1);
            Grid.SetColumn(texts, 1);
            _header.Children.Add(back);
            _header.Children.Add(_cover);
            _header.Children.Add(texts);
            _list.SizeChanged += (s, e) => { double side = _list.ActualWidth < 560 ? 132 : 200; if (_cover.Width != side) _cover.Width = _cover.Height = side; };
        }

        public Album Album { get; private set; }
        public UIElement View => _list;
        public (IReadOnlyList<Track> Tracks, string Name) Playable => (Album.Tracks, Album.Title);
        public IReadOnlyList<Track> Selection => _list.SelectedRows.Count > 0 ? _list.SelectedTracks : Album.Tracks;
        public void TakeFocus() => _list.FocusFirst();
        public bool Back() => false;
        public void Select(Track? track) { if (track != null) _list.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() => _list.Reveal(track))); }

        public void Refresh()
        {
            var catalog = _shell.Library.Catalog;
            if (_seen == catalog) return;
            _seen = catalog;
            // La libreria è stata riordinata: l'album è un oggetto nuovo, e se è stato rinominato ha anche un'altra chiave.
            if (!catalog.Albums.Contains(Album)) Album = catalog.Albums.Find(a => a.Key == Album.Key) ?? Album.Tracks.Select(t => t.AlbumGroup).FirstOrDefault(a => a != null) ?? Album;
            _title.Text = Album.Title;
            _artist.Content = Album.Artist;
            _artist.IsEnabled = !Album.IsCompilation;
            string genre = Album.Tracks.Where(t => t.Genre.Length > 0).GroupBy(t => t.Genre).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key ?? "";
            _detail.Text = string.Join(", ", new[] { Album.YearText, genre, Parts.Summary(Album.Tracks) }.Where(p => p.Length > 0));
            _cover.Source = Album;
            _list.ContextName = Album.Title;

            var rows = new List<Row> { new ElementRow(_header) };
            bool discs = Album.Tracks.Select(t => Math.Max(1, t.Disc)).Distinct().Count() > 1, artists = Album.IsCompilation || Album.Tracks.Select(t => t.ArtistKey).Distinct().Count() > 1;
            int disc = -1;
            foreach (var track in Album.Tracks)
            {
                if (discs && Math.Max(1, track.Disc) != disc) rows.Add(new HeadingRow { Text = "Disco " + (disc = Math.Max(1, track.Disc)) });
                rows.Add(new TrackRow(track) { Number = track.Number > 0 ? track.Number.ToString() : "", Artist = artists || Text.MainArtist(track.Artist) != track.Artist ? track.DisplayArtist : "" });
            }
            _list.Show(rows);
        }
    }
}
