using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Moosek.Library;

namespace Moosek.UI
{
    /// <summary>Una pagina dello Scaffale.</summary>
    internal interface IPage
    {
        UIElement View { get; }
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

    /// <summary>Un foglio che entra da destra sopra lo Scaffale.</summary>
    internal interface ISheet
    {
        FrameworkElement View { get; }
        /// <summary>Il foglio si chiude; se restano modifiche non salvate, ne dà conto.</summary>
        void OnClosing();
        void TakeFocus();
    }

    /// <summary>Lo Scaffale: ricerca, sezioni, pagine e fogli.</summary>
    internal sealed partial class CrateView : UserControl
    {
        private const double SheetWidth = 460;
        private readonly Dictionary<string, IPage> _pages = new Dictionary<string, IPage>();
        private readonly Stack<IPage> _above = new Stack<IPage>(); // pagine aperte sopra la sezione: album, artista
        private readonly DispatcherTimer _count;
        private Shell _shell = null!;
        private SearchPage? _search;
        private ISheet? _sheet;
        private string _section = "";
        private bool _stale, _counted;

        public CrateView()
        {
            InitializeComponent();
            _count = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(400) };
            _count.Tick += (s, e) => { _count.Stop(); CountGaps(); };
        }

        public Toast Notifications => Notices;
        public IPage Page => _search != null && SearchBox.Text.Trim().Length > 0 ? _search : _above.Count > 0 ? _above.Peek() : _pages[_section];
        public bool HasSheet => _sheet != null;
        public string SectionName => _section;

        public void Attach(Shell shell)
        {
            _shell = shell;
            var tabs = new Dictionary<string, RadioButton> { ["brani"] = SongsTab, ["album"] = AlbumsTab, ["artisti"] = ArtistsTab, ["playlist"] = PlaylistsTab, ["sistemare"] = FixTab };
            foreach (var tab in tabs)
            {
                tab.Value.Checked += (s, e) => Open(tab.Key);
                tab.Value.PreviewMouseLeftButtonDown += (s, e) => { if (tab.Value.IsChecked == true) Open(tab.Key); }; // premere la sezione in cui si è riporta al suo inizio
            }
            SearchBox.TextChanged += (s, e) => OnSearch();
            SearchBox.IsKeyboardFocusedChanged += (s, e) => SearchLine.Visibility = SearchBox.IsKeyboardFocused ? Visibility.Visible : Visibility.Collapsed;
            SearchBox.PreviewKeyDown += OnSearchKey;
            ClearButton.Click += (s, e) => { SearchBox.Clear(); SearchBox.Focus(); };
            GearButton.Click += (s, e) => { if (_sheet is SettingsSheet) CloseSheet(); else OpenSheet(new SettingsSheet(_shell)); };
            ShuffleButton.Click += (s, e) => { var (tracks, name) = Page.Playable; _shell.PlayShuffled(tracks, name); };
            Veil.MouseLeftButtonDown += (s, e) => CloseSheet();
            shell.Library.Changed += OnLibraryChanged;
            shell.Library.ScanProgress += ShowScan;
            SizeChanged += (s, e) => Fit();
            string section = tabs.ContainsKey(shell.Settings.Section) && shell.Settings.Section != "sistemare" ? shell.Settings.Section : "brani";
            tabs[section].IsChecked = true;
            Fit();
        }

        // ---- Sezioni e pagine

        private void Open(string section)
        {
            _section = section;
            _above.Clear();
            if (SearchBox.Text.Length > 0) { SearchBox.Clear(); return; } // svuotare la ricerca mostra già la pagina
            if (section != "sistemare") _shell.Settings.Section = section;
            if (!_pages.ContainsKey(section)) _pages[section] = Create(section);
            Present();
        }

        private IPage Create(string section)
        {
            switch (section)
            {
                case "album": return new AlbumsPage(_shell);
                case "artisti": return new ArtistsPage(_shell);
                case "playlist": return new PlaylistsPage(_shell);
                case "sistemare": return new FixPage(_shell);
                default: return new SongsPage(_shell);
            }
        }

        public void Select(string section)
        {
            var tab = section == "album" ? AlbumsTab : section == "artisti" ? ArtistsTab : section == "playlist" ? PlaylistsTab : section == "sistemare" ? FixTab : SongsTab;
            if (tab.IsChecked == true) Open(section);
            else tab.IsChecked = true;
        }

        /// <summary>Mette in scena la pagina corrente. Le altre restano pronte, ma non occupano la disposizione.</summary>
        private void Present()
        {
            if (!_pages.ContainsKey(_section)) _pages[_section] = Create(_section);
            var page = Page;
            var view = page.View;
            if (!StageArea.Children.Contains(view)) StageArea.Children.Add(view);
            foreach (UIElement child in StageArea.Children) child.Visibility = child == view ? Visibility.Visible : Visibility.Collapsed;
            for (int i = StageArea.Children.Count - 1; i >= 0; i--) // le pagine di album e artisti lasciate indietro si buttano
            {
                var child = StageArea.Children[i];
                if (child != view && child != _search?.View && !_pages.Values.Any(p => p.View == child) && !_above.Any(p => p.View == child)) StageArea.Children.RemoveAt(i);
            }
            page.Refresh();
            ShuffleButton.Visibility = page is FixPage ? Visibility.Collapsed : Visibility.Visible;
            ShuffleButton.IsEnabled = page.Playable.Tracks.Count > 0;
        }

        public void OpenAlbum(Album album, Track? select)
        {
            CloseSheet();
            if (SearchBox.Text.Length > 0) SearchBox.Clear();
            if (_above.Count > 0 && _above.Peek() is AlbumPage open && open.Album.Key == album.Key) { open.Select(select); return; }
            var page = new AlbumPage(_shell, album);
            _above.Push(page);
            Present();
            page.Select(select);
        }

        public void OpenArtist(Artist artist)
        {
            CloseSheet();
            if (SearchBox.Text.Length > 0) SearchBox.Clear();
            Select("artisti");
            ((ArtistsPage)_pages["artisti"]).Open(artist);
        }

        public void OpenPlaylist(Playlist playlist, bool rename)
        {
            CloseSheet();
            if (SearchBox.Text.Length > 0) SearchBox.Clear();
            Select("playlist");
            ((PlaylistsPage)_pages["playlist"]).Open(playlist, rename);
        }

        /// <summary>Un passo indietro: foglio, ricerca, pagina aperta sopra, livello interno. Falso se si è già all'inizio.</summary>
        public bool Back()
        {
            if (_sheet != null) { CloseSheet(); return true; }
            if (SearchBox.Text.Length > 0) { SearchBox.Clear(); Page.TakeFocus(); return true; }
            if (_above.Count > 0) { _above.Pop(); Present(); Page.TakeFocus(); return true; }
            return Page.Back();
        }

        /// <summary>Porta in vista il brano in ascolto, nell'elenco di tutti i brani.</summary>
        public void Reveal(Track track)
        {
            CloseSheet();
            if (SearchBox.Text.Length > 0) SearchBox.Clear();
            Select("brani");
            ((SongsPage)_pages["brani"]).Reveal(track);
        }

        private void OnLibraryChanged()
        {
            CoverImage.RefreshAll();
            _count.Stop();
            if (_counted) _count.Start(); // durante una lettura le novità arrivano a raffica: si conta quando si calmano
            else { _counted = true; Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(CountGaps)); }
            if (Visibility != Visibility.Visible) { _stale = true; return; } // a finestra ancora chiusa invece ci si prepara
            _stale = false;
            Page.Refresh();
            ShuffleButton.IsEnabled = Page.Playable.Tracks.Count > 0;
        }

        /// <summary>Lo Scaffale torna in vista dopo il mini-player o la vista intera.</summary>
        public void WakeUp()
        {
            if (_stale) OnLibraryChanged();
        }

        private void CountGaps()
        {
            // Il numero dice solo che cosa manca: il resto si cerca quando la pagina è aperta, e non è detto che sia da cambiare.
            int gaps = Gaps.Find(_shell.Library.Tracks, _shell.Library.Catalog).Count;
            FixCount.Text = gaps > 0 ? gaps.ToString("N0", Text.Italian) : "";
            FixTab.Visibility = _shell.Library.Tracks.Count > 0 || _section == "sistemare" ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowScan()
        {
            var library = _shell.Library;
            bool show = library.IsScanning && library.ScanTotal > 200;
            ScanBar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show) ScanBar.Width = ActualWidth * library.ScanDone / library.ScanTotal;
        }

        /// <summary>Più lo spazio è poco, meno parole.</summary>
        private void Fit()
        {
            double width = ActualWidth;
            foreach (var tab in new[] { SongsTab, AlbumsTab, ArtistsTab, PlaylistsTab }) { tab.FontSize = width < 520 ? 19 : width < 640 ? 22 : 27; tab.Margin = new Thickness(0, 0, width < 640 ? 14 : 20, 0); }
            FixLabel.Visibility = width < 640 ? Visibility.Collapsed : Visibility.Visible;
            FixIcon.Visibility = width < 640 ? Visibility.Visible : Visibility.Collapsed;
            FixCount.Visibility = width < 460 ? Visibility.Collapsed : Visibility.Visible;
            Hint.SetText(FixTab, width < 640 ? "Da sistemare" : "");
            ShuffleLabel.Visibility = width < 560 ? Visibility.Collapsed : Visibility.Visible;
            ShuffleButton.Padding = width < 560 ? new Thickness(10, 0, 10, 0) : new Thickness(16, 0, 18, 1);
            SearchPlace.Width = Math.Max(150, Math.Min(440, width - 230));
            if (_sheet != null) SheetPlace.Width = Math.Min(width, SheetWidth);
        }

        // ---- Ricerca

        /// <summary>Qualunque lettera premuta fuori da un campo comincia una ricerca.</summary>
        public void StartSearch(string text)
        {
            CloseSheet();
            SearchBox.Focus();
            if (text.Length == 0) { SearchBox.SelectAll(); return; }
            SearchBox.Text = text;
            SearchBox.CaretIndex = SearchBox.Text.Length;
        }

        private void OnSearch()
        {
            bool any = SearchBox.Text.Trim().Length > 0;
            ClearButton.Visibility = SearchBox.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (any)
            {
                _search ??= new SearchPage(_shell);
                _search.Query = SearchBox.Text;
            }
            Present();
        }

        private void OnSearchKey(object sender, KeyEventArgs e)
        {
            if (_search == null || SearchBox.Text.Trim().Length == 0) return;
            if (e.Key == Key.Down) { _search.TakeFocus(); e.Handled = true; }
            else if (e.Key == Key.Enter) { _search.PlayFirst(); e.Handled = true; }
        }

        // ---- Fogli

        public void OpenSheet(ISheet sheet)
        {
            _sheet?.OnClosing();
            _sheet = sheet;
            SheetPlace.Child = sheet.View;
            SheetPlace.Width = Math.Min(ActualWidth, SheetWidth);
            Veil.Visibility = SheetPlace.Visibility = Visibility.Visible;
            Slide(0, 0.72);
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => { if (_sheet == sheet) sheet.TakeFocus(); }));
        }

        public void CloseSheet()
        {
            if (_sheet == null) return;
            var closing = _sheet;
            _sheet = null;
            closing.OnClosing();
            bool hadFocus = SheetPlace.IsKeyboardFocusWithin;
            Slide(SheetPlace.Width, 0, () =>
            {
                if (_sheet != null) return;
                SheetPlace.Child = null;
                Veil.Visibility = SheetPlace.Visibility = Visibility.Collapsed;
            });
            if (hadFocus) Page.TakeFocus();
        }

        private void Slide(double to, double veil, Action? done = null)
        {
            if (!SystemParameters.ClientAreaAnimation)
            {
                SheetSlide.X = to;
                Veil.Opacity = veil;
                done?.Invoke();
                return;
            }
            var time = TimeSpan.FromMilliseconds(200);
            var ease = new CubicEase();
            var move = new DoubleAnimation(to == 0 ? SheetPlace.Width : 0, to, time) { EasingFunction = ease };
            if (done != null) move.Completed += (s, e) => done();
            SheetSlide.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, move);
            Veil.BeginAnimation(OpacityProperty, new DoubleAnimation(veil, time));
        }
    }
}
