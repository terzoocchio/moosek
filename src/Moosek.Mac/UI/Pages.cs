using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Moosek.Library;
using Track = Moosek.Library.Track;

namespace Moosek.UI
{
    /// <summary>Una pagina dello Scaffale.</summary>
    internal interface IPage
    {
        Control View { get; }
        /// <summary>I dati sono cambiati, oppure la pagina torna in vista.</summary>
        void Refresh();
        /// <summary>Porta qui il fuoco della tastiera.</summary>
        void TakeFocus();
        /// <summary>I brani che si vedono adesso, per "A caso".</summary>
        (IReadOnlyList<Track> Tracks, string Name) Playable { get; }
        /// <summary>I brani scelti, per le scorciatoie da tastiera.</summary>
        IReadOnlyList<Track> Selection { get; }
        /// <summary>Esc o "indietro" dentro la pagina. Falso se non c'è un livello sopra.</summary>
        bool Back();
    }

    /// <summary>Tutti i brani, ordinabili.</summary>
    internal sealed class SongsPage : IPage
    {
        private readonly Shell _shell;
        private readonly DockPanel _view = new DockPanel();
        private readonly TrackList _list;
        private readonly RowPanel _header = new RowPanel(30, album: true, time: true) { Margin = new Thickness(16, 0, 20, 4) };
        private readonly Dictionary<string, (RadioButton Tab, Glyph Arrow)> _sorts = new Dictionary<string, (RadioButton, Glyph)>();
        private List<Track> _tracks = new List<Track>();
        private Catalog? _seen;
        private string _sorted = "";

        public SongsPage(Shell shell)
        {
            _shell = shell;
            _list = new TrackList(shell, RowKind.Song) { ContextName = "Tutti i brani" };
            // L'intestazione usa lo stesso pannello delle righe, quindi le colonne coincidono.
            _header.Put(RowSlot.Title, new StackPanel { Orientation = Orientation.Horizontal }.Fill(Sort("titolo", "Titolo", 14), Sort("artista", "Artista", 14), Sort("aggiunti", "Aggiunti di recente", 0)));
            _header.Put(RowSlot.Album, Sort("album", "Album", 0));
            _header.Put(RowSlot.Time, Sort("durata", "Durata", 0));
            _view.Fill(_header.Dock(Dock.Top), _list);
        }

        public Control View => _view;
        public (IReadOnlyList<Track> Tracks, string Name) Playable => (_tracks, "Tutti i brani");
        public IReadOnlyList<Track> Selection => _list.SelectedTracks;
        public void TakeFocus() => _list.FocusFirst();
        public bool Back() => false;
        public void Reveal(Track track) { _list.Reveal(track); _list.FocusFirst(); }

        private RadioButton Sort(string key, string label, double gap)
        {
            var arrow = new Glyph("Up", 10) { Margin = new Thickness(5, 1, 0, 0) };
            var tab = new RadioButton
            {
                Theme = Kit.Look("TextTab"), GroupName = "Ordine", FontSize = 13, Margin = new Thickness(0, 0, gap, 0), IsChecked = _shell.Settings.TrackSort == key,
                Content = new StackPanel { Orientation = Orientation.Horizontal }.Fill(new TextBlock { Text = label }, arrow)
            };
            AutomationProperties.SetName(tab, label);
            _sorts[key] = (tab, arrow);
            tab.Click += (s, e) =>
            {
                var settings = _shell.Settings;
                settings.TrackSortDescending = settings.TrackSort == key && !settings.TrackSortDescending; // premere l'ordine attivo lo rovescia
                settings.TrackSort = key;
                _seen = null;
                Refresh(fromTop: true);
            };
            return tab;
        }

        public void Refresh() => Refresh(false);

        private void Refresh(bool fromTop)
        {
            var settings = _shell.Settings;
            string sort = settings.TrackSort + settings.TrackSortDescending;
            if (_seen == _shell.Library.Catalog && _sorted == sort) return;
            _seen = _shell.Library.Catalog;
            _sorted = sort;
            foreach (var (key, (_, arrow)) in _sorts) { arrow.IsVisible = key == settings.TrackSort; arrow.Icon = settings.TrackSortDescending ? "Down" : "Up"; }
            _tracks = settings.TrackSort == "titolo" && !settings.TrackSortDescending ? _seen.ByTitle : Catalog.Sorted(_shell.Library.Tracks, settings.TrackSort, settings.TrackSortDescending);
            _header.Opacity = _tracks.Count > 0 ? 1 : 0; // senza brani le colonne non dicono nulla
            _header.IsEnabled = _tracks.Count > 0;
            _list.Show(_tracks.Select(t => new TrackRow(t)).ToList(), fromTop);
        }
    }

    /// <summary>La griglia di tutti gli album.</summary>
    internal sealed class AlbumsPage : IPage
    {
        private readonly Shell _shell;
        private readonly DockPanel _view = new DockPanel();
        private readonly TileGrid _grid;
        private readonly Button _filterButton;
        private AlbumFilter? _filter; // vale finché Moosek è aperto
        private IReadOnlyList<Album> _shown = Array.Empty<Album>();
        private Catalog? _seen;

        public AlbumsPage(Shell shell)
        {
            _shell = shell;
            _grid = new TileGrid(shell);
            _grid.SizeChanged += (s, e) => { if (e.PreviousSize.Width == 0) _grid.Show(_shown, fromTop: true); }; // prima non si sapeva quante copertine ci stanno
            var sorts = Kit.Choice(new[] { ("titolo", "Titolo"), ("artista", "Artista"), ("anno", "Anno"), ("aggiunti", "Aggiunti di recente") }, shell.Settings.AlbumSort, 13, key => { shell.Settings.AlbumSort = key; Fill(fromTop: true); });
            _filterButton = Kit.Link("Filtra", 13, () => Menus.Open(FilterMenu(), _filterButton!, below: true));
            _filterButton.VerticalAlignment = VerticalAlignment.Center;
            _view.Fill(new DockPanel { Margin = new Thickness(24, 4, 24, 12) }.Fill(_filterButton.Dock(Dock.Right), sorts).Dock(Dock.Top), _grid);
        }

        public Control View => _view;
        public (IReadOnlyList<Track> Tracks, string Name) Playable => _filter == null ? (_shell.Library.Tracks, "Tutti i brani") : (_shown.SelectMany(a => a.Tracks).ToList(), _filter.Name);
        public IReadOnlyList<Track> Selection => (TopLevel.GetTopLevel(_view)?.FocusManager?.GetFocusedElement() as AlbumTile)?.Album?.Tracks ?? (IReadOnlyList<Track>)Array.Empty<Track>();
        public void TakeFocus() => Dispatcher.UIThread.Post(_grid.FocusFirst, DispatcherPriority.Loaded);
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
        internal void SetFilter(AlbumFilter? filter) { _filter = filter; Fill(fromTop: true); }
        public void Refresh() { if (_seen != _shell.Library.Catalog) Fill(fromTop: false); }

        private void Fill(bool fromTop)
        {
            _seen = _shell.Library.Catalog;
            if (_filter != null) _filter = AlbumFilter.For(_seen.Albums).Find(f => IsSame(f, _filter)); // se non c'è più nessun album così, si torna a vederli tutti
            Kit.Say(_filterButton, _filter?.Name ?? "Filtra");
            AutomationProperties.SetName(_filterButton, "Filtra gli album");
            IEnumerable<Album> albums = _filter == null ? _seen.Albums : _seen.Albums.Where(_filter.Accepts); // già in ordine di titolo
            switch (_shell.Settings.AlbumSort)
            {
                case "artista": albums = albums.OrderBy(a => a.IsCompilation).ThenBy(a => a.ArtistKey, StringComparer.Ordinal).ThenBy(a => a.Year); break;
                case "anno": albums = albums.OrderByDescending(a => a.Year); break;
                case "aggiunti": albums = albums.OrderByDescending(a => a.Added); break;
            }
            _shown = albums.ToList();
            _grid.Show(_shown, fromTop);
        }
    }

    /// <summary>Un album: copertina grande e brani per numero di traccia.</summary>
    internal sealed class AlbumPage : IPage
    {
        private readonly Shell _shell;
        private readonly TrackList _list;
        private readonly CoverImage _cover = new CoverImage(200);
        private readonly TextBlock _title = Kit.Text("", 28, strong: true, wrap: true), _detail = Kit.Text("", 14, "Dim", wrap: true);
        private readonly Button _artist;
        private readonly Grid _header = new Grid { Margin = new Thickness(8, 4, 8, 16), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        private Catalog? _seen;

        public AlbumPage(Shell shell, Album album)
        {
            _shell = shell;
            Album = album;
            _list = new TrackList(shell, RowKind.Album);
            _title.MaxLines = 2;
            _artist = Kit.Link("", 16, () => shell.OpenArtist(Album.Artist));
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(24, 0, 0, 0) }
                .Fill(_title, _artist, _detail.At(0, 4, 0, 18), Kit.Actions(shell, () => Playable, Kit.Button("QuietButton", "Edit", null, "Modifica dettagli", () => shell.Edit(Album.Tracks))));
            var back = Kit.Button("IconButton", "Back", null, "Indietro (Esc)", () => shell.Stage.GoBack()).At(-8, 0, 0, 8);
            back.HorizontalAlignment = HorizontalAlignment.Left;
            _header.Fill(back.Cell(0, 0), _cover.Cell(1, 0), texts.Cell(1, 1));
            _list.SizeChanged += (s, e) => { double side = _list.Bounds.Width < 560 ? 132 : 200; if (_cover.Width != side) _cover.Width = _cover.Height = side; };
        }

        public Album Album { get; private set; }
        public Control View => _list;
        public (IReadOnlyList<Track> Tracks, string Name) Playable => (Album.Tracks, Album.Title);
        public IReadOnlyList<Track> Selection => _list.SelectedRows.Count > 0 ? _list.SelectedTracks : Album.Tracks;
        public void TakeFocus() => _list.FocusFirst();
        public bool Back() => false;
        public void Select(Track? track) { if (track != null) Dispatcher.UIThread.Post(() => _list.Reveal(track), DispatcherPriority.Loaded); }

        public void Refresh()
        {
            var catalog = _shell.Library.Catalog;
            if (_seen == catalog) return;
            _seen = catalog;
            // La libreria è stata riordinata: l'album è un oggetto nuovo, e se è stato rinominato ha anche un'altra chiave.
            if (!catalog.Albums.Contains(Album)) Album = catalog.Albums.Find(a => a.Key == Album.Key) ?? Album.Tracks.Select(t => t.AlbumGroup).FirstOrDefault(a => a != null) ?? Album;
            _title.Text = Album.Title;
            Kit.Say(_artist, Album.Artist);
            _artist.IsEnabled = !Album.IsCompilation;
            string genre = Album.Tracks.Where(t => t.Genre.Length > 0).GroupBy(t => t.Genre).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key ?? "";
            _detail.Text = string.Join(", ", new[] { Album.YearText, genre, Kit.Summary(Album.Tracks) }.Where(p => p.Length > 0));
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

    /// <summary>
    /// Elenco a sinistra e contenuto a destra. Se lo spazio non basta per entrambi se ne vede uno alla volta, e dal
    /// contenuto si torna all'elenco.
    /// </summary>
    internal sealed class ListAndDetail : Grid
    {
        private const double ListWidth = 250, Both = 620;
        private readonly Border _side = new Border();
        private readonly Control _detail;
        private bool _narrow, _inside, _empty;

        public ListAndDetail(ListBox list, Control? above, Control detail)
        {
            List = list;
            _detail = detail;
            list.Padding = new Thickness(16, 0, 7, 16);
            ColumnDefinitions = new ColumnDefinitions(ListWidth + ",*");
            var side = new DockPanel();
            if (above != null) side.Children.Add(above.Dock(Dock.Top));
            _side.Child = side.Fill(list);
            this.Fill(_side.Tint(Border.BorderBrushProperty, "Line").Cell(0, 0), detail.Cell(0, 1));
            SizeChanged += (s, e) => { _narrow = Bounds.Width < Both; Arrange(); };
            // Con lo spazio stretto si entra nel contenuto solo quando l'utente sceglie, non perché qualcosa è già selezionato.
            list.Tapped += (s, e) => { if (IsOnItem(e)) Enter(); };
            list.DoubleTapped += (s, e) => { if (IsOnItem(e)) Activated?.Invoke(); };
            list.AddHandler(KeyDownEvent, (s, e) => { if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None && list.SelectedItem != null) { Enter(); e.Handled = true; } }, RoutingStrategies.Tunnel);
        }

        private static bool IsOnItem(RoutedEventArgs e) => (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) != null;

        public ListBox List { get; }
        /// <summary>Doppio clic su un elemento dell'elenco.</summary>
        public Action? Activated { get; set; }
        /// <summary>Si vede solo il contenuto: serve un modo per tornare.</summary>
        public event Action? LayoutChanged;
        public bool ShowsOnlyDetail => _narrow && _inside && !_empty;
        public void Enter() { _inside = true; Arrange(); }

        /// <returns>Vero se si è tornati dall'elemento all'elenco.</returns>
        public bool Leave()
        {
            if (!ShowsOnlyDetail) return false;
            _inside = false;
            Arrange();
            FocusList();
            return true;
        }

        public void FocusList() => Dispatcher.UIThread.Post(() => (List.ContainerFromIndex(Math.Max(0, List.SelectedIndex)) ?? List).Focus(NavigationMethod.Directional), DispatcherPriority.Loaded);

        /// <param name="items">Gli elementi.</param>
        /// <param name="selected">Quello scelto.</param>
        /// <param name="another">Non è quello di prima: lo si porta in vista. Altrimenti l'elenco resta al punto in cui lo si stava leggendo.</param>
        public void Show(IList items, object? selected, bool another)
        {
            var scroll = List.Scroll as ScrollViewer;
            var offset = scroll?.Offset ?? default;
            bool focused = List.IsKeyboardFocusWithin;
            List.ItemsSource = items;
            List.SelectedItem = selected;
            if (scroll != null) scroll.Offset = offset;
            if (focused) FocusList();
            if (items.Count == 0 != _empty) { _empty = !_empty; Arrange(); }
            if (selected != null && another) List.ScrollIntoView(selected);
        }

        private void Arrange()
        {
            bool list = !_empty && (!_narrow || !_inside), detail = _empty || !_narrow || _inside; // un elenco vuoto non occupa spazio: parla il contenuto
            _side.IsVisible = list;
            _detail.IsVisible = detail;
            _side.BorderThickness = new Thickness(0, 0, _narrow ? 0 : 1, 0);
            ColumnDefinitions[0].Width = !list ? new GridLength(0) : _narrow ? new GridLength(1, GridUnitType.Star) : new GridLength(ListWidth);
            ColumnDefinitions[1].Width = !detail ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            LayoutChanged?.Invoke();
        }

        /// <summary>Un elenco di nomi, ciascuno con il suo numero di brani.</summary>
        public static ListBox Names<T>(Func<T, string> name, Func<T, int> count, Func<T, bool>? line = null) where T : class => new ListBox
        {
            ItemTemplate = new FuncDataTemplate<T>((item, names) =>
            {
                if (item == null) return new Panel();
                var number = Kit.Text(count(item).ToString("N0", Library.Text.Italian), 13, "Dim").At(10, 2);
                number.VerticalAlignment = VerticalAlignment.Center;
                var row = new DockPanel { Height = 38, Margin = new Thickness(8, 0) }.Fill(number.Dock(Dock.Right), Kit.Text(name(item), 14.5).With(t => t.VerticalAlignment = VerticalAlignment.Center));
                AutomationProperties.SetName(row, name(item));
                if (line?.Invoke(item) != true) return row;
                return new StackPanel().Fill(row, new Border { Height = 1, Margin = new Thickness(8) }.Tint(Border.BackgroundProperty, "Line"));
            })
        };
    }

    /// <summary>Gli artisti; di quello scelto, i brani raggruppati per album.</summary>
    internal sealed class ArtistsPage : IPage
    {
        private readonly Shell _shell;
        private readonly ListAndDetail _view;
        private readonly TrackList _tracks;
        private readonly TextBlock _name = Kit.Text("", 28, strong: true, wrap: true), _detail = Kit.Text("", 14, "Dim");
        private readonly StackPanel _header = new StackPanel { Margin = new Thickness(8, 0) };
        private readonly Button _back;
        private Catalog? _seen;
        private Artist? _artist;
        private bool _filling;

        public ArtistsPage(Shell shell)
        {
            _shell = shell;
            _tracks = new TrackList(shell, RowKind.Album);
            _back = Kit.Button("IconButton", "Back", null, "Tutti gli artisti (Esc)", () => _view!.Leave()).At(-8, 0, 0, 4);
            _back.HorizontalAlignment = HorizontalAlignment.Left;
            _header.Fill(_back, _name, _detail.At(0, 2, 0, 14), Kit.Actions(shell, () => Playable));
            var list = ListAndDetail.Names<Artist>(a => a.Name, a => a.Tracks.Count);
            list.SelectionChanged += (s, e) => { if (!_filling && list.SelectedItem is Artist artist) Show(artist, fromTop: true); };
            list.ContextRequested += (s, e) => { if (list.SelectedItem is Artist artist) { Menus.Open(Menus.ForArtist(shell, artist), list, below: false); e.Handled = true; } };
            _view = new ListAndDetail(list, null, _tracks) { Activated = () => { if (_artist != null) shell.PlayInOrder(_artist.Tracks, _artist.Name); } };
            _view.LayoutChanged += () => _back.IsVisible = _view.ShowsOnlyDetail;
        }

        public Control View => _view;
        public (IReadOnlyList<Track> Tracks, string Name) Playable => _artist == null ? (_shell.Library.Tracks, "Tutti i brani") : ((IReadOnlyList<Track>)_artist.Tracks, _artist.Name);
        public IReadOnlyList<Track> Selection => _tracks.SelectedTracks;
        public bool Back() => _view.Leave();
        public void TakeFocus() { if (_view.ShowsOnlyDetail) _tracks.FocusFirst(); else _view.FocusList(); }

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
            _view.Show(catalog.Artists, current, another: current?.Key != _artist?.Key);
            _filling = false;
            if (current != null) Show(current, fromTop: false);
            else { _artist = null; _tracks.Show(Array.Empty<Row>()); }
        }

        private void Show(Artist artist, bool fromTop)
        {
            _artist = artist;
            _name.Text = artist.Name;
            _detail.Text = (artist.Albums.Count > 0 ? Text.Count(artist.Albums.Count, "album", "album") + ", " : "") + Kit.Summary(artist.Tracks);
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

    /// <summary>Le playlist: quelle che si compilano da sole, quelle create in Moosek e quelle trovate nelle cartelle di musica.</summary>
    internal sealed class PlaylistsPage : IPage
    {
        private readonly Shell _shell;
        private readonly ListAndDetail _view;
        private readonly TrackList _tracks;
        private readonly TextBox _name = new TextBox { Theme = Kit.Look("TextField"), FontSize = 28, FontWeight = FontWeight.SemiBold, Height = 46, Padding = new Thickness(4, 0, 6, 0), Margin = new Thickness(-6, 0, 8, 0), HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 120, Background = Brushes.Transparent };
        private readonly TextBlock _detail = Kit.Text("", 14, "Dim", wrap: true), _empty = Kit.Text("", 15, "Dim", wrap: true);
        private readonly StackPanel _header = new StackPanel { Margin = new Thickness(8, 0, 8, 12) };
        private readonly Button _back, _remove, _first;
        private readonly WrapPanel _actions;
        private Playlist? _playlist;
        private string _shownName = "";
        private bool _filling;

        public PlaylistsPage(Shell shell)
        {
            _shell = shell;
            _tracks = new TrackList(shell, RowKind.Song);
            _back = Kit.Button("IconButton", "Back", null, "Tutte le playlist (Esc)", () => _view!.Leave()).At(-8, 0, 0, 4);
            _back.HorizontalAlignment = HorizontalAlignment.Left;
            _remove = Kit.Button("QuietButton", "Trash", null, "Elimina la playlist", () => shell.RemovePlaylist(_playlist!));
            _actions = Kit.Actions(shell, () => Playable, _remove);
            AutomationProperties.SetName(_name, "Nome della playlist");
            _name.LostFocus += (s, e) => { if (!_filling) Rename(); };
            _name.AddHandler(InputElement.KeyDownEvent, (s, e) =>
            {
                if (e.Key == Key.Enter) { Rename(); _tracks.FocusFirst(); e.Handled = true; }
                else if (e.Key == Key.Escape) { _name.Text = _playlist?.Name ?? ""; _tracks.FocusFirst(); e.Handled = true; }
            }, RoutingStrategies.Tunnel);
            _first = Create().At(0, 16);
            _header.Fill(_back, _name, _detail.At(0, 2, 0, 14), _actions, _empty, _first);

            var list = ListAndDetail.Names<Playlist>(p => p.Name, p => p.Paths.Count, p => p.EndsGroup);
            list.SelectionChanged += (s, e) => { if (!_filling && list.SelectedItem is Playlist playlist) Show(playlist, fromTop: true); };
            list.KeyDown += (s, e) =>
            {
                if (_playlist == null || _playlist.IsAutomatic) return;
                if (e.Key == Key.F2) { StartRename(); e.Handled = true; }
                else if (e.Key == Key.Delete || e.Key == Key.Back) { shell.RemovePlaylist(_playlist); e.Handled = true; }
            };
            list.ContextRequested += (s, e) => { if (list.SelectedItem is Playlist playlist) { Menus.Open(Menus.ForPlaylist(shell, playlist, Tracks(), StartRename), list, below: false); e.Handled = true; } };
            _view = new ListAndDetail(list, Create().At(24, 2, 16, 12), _tracks) { Activated = () => { if (_playlist != null) shell.PlayInOrder(Tracks(), _playlist.Name); } };
            _view.LayoutChanged += () => _back.IsVisible = _view.ShowsOnlyDetail;
            shell.Core.Playlists.Changed += () => { if (_view.IsEffectivelyVisible) Refresh(); };
        }

        private Button Create() => Kit.Button("QuietButton", "Plus", "Nuova playlist", "", () => _shell.NewPlaylist(Array.Empty<Track>())).With(b => b.HorizontalAlignment = HorizontalAlignment.Left);

        public Control View => _view;
        public (IReadOnlyList<Track> Tracks, string Name) Playable => (Tracks(), _playlist?.Name ?? "");
        public IReadOnlyList<Track> Selection => _tracks.SelectedTracks;
        public bool Back() => _view.Leave();
        public void TakeFocus() { if (_view.ShowsOnlyDetail) _tracks.FocusFirst(); else _view.FocusList(); }
        private IReadOnlyList<Track> Tracks() => _tracks.Rows.OfType<TrackRow>().Select(r => r.Track).ToList();

        public void Open(Playlist playlist, bool rename)
        {
            Refresh();
            _view.List.SelectedItem = playlist;
            _view.List.ScrollIntoView(playlist);
            _view.Enter();
            if (rename) Dispatcher.UIThread.Post(StartRename, DispatcherPriority.Input);
        }

        private void StartRename()
        {
            _view.Enter();
            _tracks.ScrollIntoView(0);
            _tracks.UpdateLayout();
            _name.Focus();
            _name.SelectAll();
        }

        private void Rename()
        {
            string wanted = (_name.Text ?? "").Trim();
            if (_playlist == null || _playlist.IsAutomatic || wanted == _playlist.Name) return;
            if (wanted.Length == 0) { _name.Text = _playlist.Name; return; }
            _playlist = _shell.RenamePlaylist(_playlist, wanted);
            Refresh();
        }

        public void Refresh()
        {
            var own = _shell.Core.Playlists.Items;
            var automatic = _shell.Core.Automatic;
            var items = own.ToList();
            _shell.Core.FillByRules();
            if (_shell.Library.Tracks.Count > 0)
            {
                automatic.Update(_shell.Library.Tracks, _shell.Library.Catalog); // adesso e poi basta: un elenco che cambia mentre lo si legge confonde
                automatic.Items[automatic.Items.Count - 1].EndsGroup = own.Count > 0;
                items.InsertRange(0, automatic.Items);
            }
            // Una copia appena nata prende il posto dell'originale che si stava guardando.
            var current = items.FirstOrDefault(p => p == _playlist) ?? own.FirstOrDefault(p => _playlist != null && p.Origin.Length > 0 && p.Origin == _playlist.File) ?? items.FirstOrDefault();
            _filling = true;
            _view.Show(items, current, another: current != _playlist);
            _filling = false;
            _first.IsVisible = current == null;
            if (current != null) { Show(current, fromTop: current != _playlist); return; }
            _playlist = null;
            _name.IsVisible = _detail.IsVisible = _actions.IsVisible = false;
            Explain("Una playlist raccoglie i brani che scegli tu. Creane una qui, oppure da qualunque brano con il tasto destro.");
            _tracks.Show(new Row[] { new ElementRow(_header) });
        }

        /// <param name="playlist">La playlist da mostrare.</param>
        /// <param name="fromTop">Se ricominciare dall'inizio.</param>
        /// <param name="outside">I file fuori dalla libreria già cercati; nullo quello che non c'è.</param>
        private void Show(Playlist playlist, bool fromTop, IReadOnlyDictionary<string, Track?>? outside = null)
        {
            _playlist = playlist;
            _tracks.ContextName = playlist.Name;
            _name.IsVisible = _detail.IsVisible = _actions.IsVisible = true;
            if (!_name.IsFocused || _name.Text == _shownName) _name.Text = playlist.Name; // ciò che si sta scrivendo non si tocca
            _shownName = playlist.Name;
            bool automatic = playlist.IsAutomatic, fixedList = playlist.IsFixed;
            Kit.Hint(_remove, playlist.IsOwn ? "Elimina la playlist" : "Nascondi la playlist");
            _remove.IsVisible = !automatic;
            _name.IsReadOnly = automatic;
            _name.Focusable = _name.IsHitTestVisible = !automatic;
            _tracks.Removed = fixedList ? null : Remove;
            _tracks.Reordered = fixedList ? null : Move;

            var rows = new List<Row> { new ElementRow(_header) };
            int missing = 0;
            var elsewhere = new List<string>();
            for (int i = 0; i < playlist.Paths.Count; i++)
            {
                string path = playlist.Paths[i];
                var track = _shell.Library.Find(path);
                if (track == null && (outside == null || !outside.TryGetValue(path, out track)))
                {
                    var loading = _shell.Library.Load(path); // un file fuori dalle cartelle della libreria
                    if (loading.IsCompleted) track = loading.Result;
                    if (track == null) { elsewhere.Add(path); continue; }
                }
                if (track == null) { missing++; continue; }
                rows.Add(new TrackRow(track) { Position = i });
            }
            int count = rows.Count - 1;
            _detail.Text = (count > 0 ? Kit.Summary(rows.OfType<TrackRow>().Select(r => r.Track).ToList()) : "Nessun brano") +
                           (missing > 0 ? ". " + (missing == 1 ? "Un file non si trova più" : missing + " file non si trovano più") : "") +
                           (fixedList ? count == 0 ? "" : playlist == _shell.Core.Automatic.Most ? ". Il conteggio resta su questo Mac" : ". Si aggiorna da sola" : playlist.IsOwn ? "" : ". Dal file " + System.IO.Path.GetFileName(playlist.File));
            foreach (var button in _actions.Children) if (button != _remove) button.IsVisible = count + elsewhere.Count > 0; // niente da suonare, niente pulsanti
            Explain(playlist.Paths.Count > 0 ? "" : fixedList ? WhyEmpty(playlist) : "Aggiungi dei brani con il tasto destro, da qualunque elenco.");
            _filling = true;
            _tracks.Show(rows, fromTop);
            _filling = false;
            if (elsewhere.Count > 0) _ = LoadElsewhere(playlist, elsewhere);
        }

        private void Explain(string text) { _empty.Text = text; _empty.IsVisible = text.Length > 0; }

        private string WhyEmpty(Playlist playlist) => playlist.Rules != null ? "Per ora nessun brano segue queste regole." : playlist == _shell.Core.Automatic.Never ? "Hai ascoltato tutto." : "Qui compariranno i brani che ascolti di più. Il conteggio resta su questo Mac.";

        private async Task LoadElsewhere(Playlist playlist, List<string> paths)
        {
            var outside = new Dictionary<string, Track?>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in paths) if (!outside.ContainsKey(path)) outside[path] = await _shell.Library.Load(path);
            if (_playlist == playlist && _view.IsEffectivelyVisible) Show(playlist, fromTop: false, outside);
        }

        // ---- Modifiche: le righe conoscono il proprio posto nel file, che può contenere anche brani che non si trovano

        private void Change(IReadOnlyList<TrackRow> rows, Func<List<string>, HashSet<int>, List<string>> change, Func<int, string> what)
        {
            if (_playlist == null || rows.Count == 0) return;
            _playlist = _shell.ChangePlaylist(_playlist, change(_playlist.Paths, new HashSet<int>(rows.Select(r => r.Position))), what(rows.Count));
            Refresh();
        }

        private void Remove(IReadOnlyList<TrackRow> rows) => Change(rows, (paths, gone) => paths.Where((p, i) => !gone.Contains(i)).ToList(), n => Text.Count(n, "brano tolto", "brani tolti") + " da «" + _playlist!.Name + "»");

        private void Move(IReadOnlyList<TrackRow> rows, TrackRow? before) => Change(rows, (paths, moved) =>
        {
            var result = paths.Where((p, i) => !moved.Contains(i)).ToList();
            int at = before == null ? result.Count : before.Position - moved.Count(i => i < before.Position);
            result.InsertRange(at, rows.Select(r => paths[r.Position]));
            return result;
        }, n => Text.Count(n, "brano spostato", "brani spostati"));
    }

    /// <summary>Artisti, album e brani insieme, aggiornati a ogni tasto.</summary>
    internal sealed class SearchPage : IPage
    {
        private readonly Shell _shell;
        private readonly TrackList _list;
        private readonly WrapPanel _artists = new WrapPanel { Margin = new Thickness(8, 0) };
        private readonly TileLine _albums;
        private readonly Panel _view = new Panel();
        private readonly TextBlock _nothing = Kit.Text("", 16, "Dim", wrap: true).At(24, 8, 24);
        private IReadOnlyList<Album> _foundAlbums = Array.Empty<Album>();
        private Catalog? _seen;
        private string _shown = "", _query = "";

        public SearchPage(Shell shell)
        {
            _shell = shell;
            _list = new TrackList(shell, RowKind.Song);
            _albums = new TileLine(shell) { Margin = new Thickness(8, 0, 4, 0) };
            _view.Fill(_list, _nothing);
            _list.SizeChanged += (s, e) => { if (e.WidthChanged) Tiles(); };
        }

        public string Query { get => _query; set => _query = value.Trim(); }
        public Control View => _view;
        public (IReadOnlyList<Track> Tracks, string Name) Playable => (_list.Rows.OfType<TrackRow>().Select(r => r.Track).ToList(), "Ricerca: " + _query);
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
                foreach (var artist in artists) _artists.Children.Add(Kit.Button("QuietButton", null, artist.Name, "", () => _shell.Stage.OpenArtist(artist)).At(0, 0, 8, 8));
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
            _nothing.IsVisible = rows.Count == 0;
            _nothing.Text = $"Nella tua libreria non c'è nulla che contenga «{_query}»";
            _list.ContextName = "Ricerca: " + _query;
            _list.Show(rows, fromTop: typed);
        }

        /// <summary>Una fila sola, con quanti album ci stanno.</summary>
        private void Tiles()
        {
            int columns = TileLine.ColumnsFor(_list.Bounds.Width - 40, 132);
            _albums.Show(_foundAlbums.Take(columns).ToList(), columns);
        }
    }
}
