using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Moosek.Library;
using Track = Moosek.Library.Track;

namespace Moosek.UI
{
    /// <summary>Un avviso in basso che se ne va da solo. Finché ci si passa sopra resta.</summary>
    internal sealed class Toast : Border
    {
        private readonly TextBlock _text = Kit.Text("", 14, "Ground", wrap: true).At(0, 9, 0, 10);
        private readonly Button _action;
        private readonly DispatcherTimer _timer = new DispatcherTimer(DispatcherPriority.Background);
        private readonly TranslateTransform _slide = new TranslateTransform();
        private Notice? _notice;

        public Toast()
        {
            IsVisible = false;
            HorizontalAlignment = HorizontalAlignment.Center;
            VerticalAlignment = VerticalAlignment.Bottom;
            Margin = new Thickness(24, 0, 24, 20);
            Padding = new Thickness(18, 0);
            CornerRadius = new CornerRadius(20);
            MaxWidth = 620;
            RenderTransform = _slide;
            this.Tint(BackgroundProperty, "Ink");
            _text.VerticalAlignment = VerticalAlignment.Center;
            _action = Kit.Link("", 14, () => { var run = _notice?.Run; Hide(); run?.Invoke(); }).At(20);
            _action.FontWeight = FontWeight.SemiBold;
            _action.VerticalAlignment = VerticalAlignment.Center;
            ((TextBlock)_action.Content!).Tint(TextBlock.ForegroundProperty, "Ground"); // sul testo, così resta leggibile anche sotto il puntatore
            ((TextBlock)_action.Content!).TextDecorations = TextDecorations.Underline;
            Child = new DockPanel().Fill(_action.Dock(Dock.Right), _text);
            AutomationProperties.SetLiveSetting(_text, AutomationLiveSetting.Polite);
            _timer.Tick += (s, e) => { if (!IsPointerOver && !IsKeyboardFocusWithin) Hide(); };
        }

        public string Shown => _notice?.Text ?? "";

        public void Show(Notice notice)
        {
            bool fresh = _notice == null;
            _notice = notice;
            _text.Text = notice.Text;
            Kit.Say(_action, notice.Action ?? "");
            _action.IsVisible = notice.Action != null;
            IsVisible = true;
            _timer.Stop();
            if (!notice.Stays)
            {
                // Il tempo di leggerlo e, se c'è un'azione, di decidere.
                _timer.Interval = TimeSpan.FromSeconds((notice.Action == null ? 2.5 : 5) + notice.Text.Length / 28.0);
                _timer.Start();
            }
            if (fresh) Motion.Run(220, t => _slide.Y = 64 * (1 - t));
        }

        public void Hide()
        {
            _timer.Stop();
            _notice = null;
            IsVisible = false;
        }
    }

    /// <summary>Lo Scaffale: ricerca, sezioni, pagine e fogli.</summary>
    internal sealed class CrateView : Panel
    {
        private const double SheetWidth = 460;
        private static readonly (string Key, string Label)[] Sections = { ("brani", "Brani"), ("album", "Album"), ("artisti", "Artisti"), ("playlist", "Playlist") };
        private readonly Shell _shell;
        private readonly Dictionary<string, IPage> _pages = new Dictionary<string, IPage>();
        private readonly Dictionary<string, RadioButton> _tabs = new Dictionary<string, RadioButton>();
        private readonly Stack<IPage> _above = new Stack<IPage>(); // gli album aperti sopra la sezione
        private readonly Panel _stage = new Panel { ClipToBounds = true }, _searchPlace = new Panel { Height = 36, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(24, 6, 0, 0) };
        private readonly TextBox _box = new TextBox { Theme = Kit.Look("TextField"), Background = Brushes.Transparent, Padding = default, Watermark = "Cerca, o inizia a scrivere", FontSize = 15, Margin = new Thickness(30, 0, 32, 0) };
        private readonly Border _line = new Border { Height = 2, VerticalAlignment = VerticalAlignment.Bottom, IsVisible = false }, _scan = new Border { Height = 2, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, IsVisible = false };
        private readonly Border _veil = new Border { Opacity = 0, IsVisible = false }, _sheetPlace = new Border { HorizontalAlignment = HorizontalAlignment.Right, BorderThickness = new Thickness(1, 0, 0, 0), IsVisible = false };
        private readonly TranslateTransform _slide = new TranslateTransform();
        private readonly Button _clear, _gear, _shuffle;
        private SearchPage? _search;
        private ISheet? _sheet;
        private Motion? _moving;
        private string _section;

        public CrateView(Shell shell)
        {
            _shell = shell;
            ClipToBounds = true;
            this.Tint(BackgroundProperty, "Ground");

            // In alto: ricerca e impostazioni; lo spazio che resta sposta la finestra
            _box.Classes.Add("bare");
            AutomationProperties.SetName(_box, "Cerca nella libreria");
            _clear = Kit.Button("IconButton", "Close", null, "Svuota la ricerca (Esc)", () => { _box.Text = ""; _box.Focus(); });
            _clear.Width = _clear.Height = 28;
            _clear.HorizontalAlignment = HorizontalAlignment.Right;
            _clear.IsVisible = false;
            _searchPlace.Fill(new Glyph("Search") { HorizontalAlignment = HorizontalAlignment.Left }.Tint(Glyph.ForegroundProperty, "Dim"), _box, _clear, _line.Tint(Border.BackgroundProperty, "Accent"));
            _gear = Kit.Button("IconButton", "Gear", null, "Impostazioni (⌘,)", () => { if (_sheet is SettingsSheet) CloseSheet(); else OpenSheet(new SettingsSheet(_shell)); });
            _gear.HorizontalAlignment = HorizontalAlignment.Right;
            _gear.VerticalAlignment = VerticalAlignment.Top;
            _gear.Margin = new Thickness(0, 6, 16, 0);
            var top = new Panel { Height = 48, Background = Brushes.Transparent }.Fill(_searchPlace, _gear);
            top.PointerPressed += (s, e) =>
            {
                if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || TopLevel.GetTopLevel(this) is not Window window) return;
                if (e.ClickCount == 2) window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                else window.BeginMoveDrag(e);
            };

            // La navigazione è il titolo
            var navigation = new DockPanel { Margin = new Thickness(24, 10, 20, 14), LastChildFill = false };
            foreach (var (key, label) in Sections)
            {
                var tab = new RadioButton { Theme = Kit.Look("TextTab"), GroupName = "Sezione", Content = label, VerticalAlignment = VerticalAlignment.Bottom };
                tab.Click += (s, e) => Open(key); // premere la sezione in cui si è riporta al suo inizio
                _tabs[key] = tab;
                navigation.Children.Add(tab.Dock(Dock.Left));
            }
            _shuffle = Kit.Button("PillButton", "Shuffle", "A caso", "Riproduci a caso quello che vedi", () => { var (tracks, name) = Page.Playable; _shell.PlayShuffled(tracks, name); });
            _shuffle.VerticalAlignment = VerticalAlignment.Bottom;
            navigation.Children.Add(_shuffle.Dock(Dock.Right));

            _sheetPlace.RenderTransform = _slide;
            _sheetPlace.Margin = new Thickness(0, 48, 0, 0);
            _sheetPlace.Tint(Border.BackgroundProperty, "Ground").Tint(Border.BorderBrushProperty, "Line");
            _veil.Tint(Border.BackgroundProperty, "Ground");
            _veil.PointerPressed += (s, e) => { CloseSheet(); e.Handled = true; };
            this.Fill(new DockPanel().Fill(top.Dock(Dock.Top), navigation.Dock(Dock.Top), new Panel().Fill(_stage, _scan.Tint(Border.BackgroundProperty, "Accent"))), _veil, _sheetPlace, Notifications);

            _box.PropertyChanged += (s, e) =>
            {
                if (e.Property == TextBox.TextProperty) OnSearch();
                else if (e.Property == IsFocusedProperty) _line.IsVisible = _box.IsFocused;
            };
            _box.AddHandler(KeyDownEvent, OnSearchKey, RoutingStrategies.Tunnel);
            shell.Library.Changed += OnLibraryChanged;
            shell.Library.ScanProgress += ShowScan;
            SizeChanged += (s, e) => Fit();
            _section = _tabs.ContainsKey(shell.Settings.Section) ? shell.Settings.Section : "brani";
            _tabs[_section].IsChecked = true;
            Fit();
            Present();
        }

        public Toast Notifications { get; } = new Toast();
        public bool HasSheet => _sheet != null;
        public ISheet? Sheet => _sheet;
        public string Query { get => _box.Text ?? ""; private set => _box.Text = value; }
        public IPage Page => _search != null && Query.Trim().Length > 0 ? _search : _above.Count > 0 ? _above.Peek() : _pages[_section];

        // ---- Sezioni e pagine

        private void Open(string section)
        {
            _section = section;
            _above.Clear();
            _shell.Settings.Section = section;
            if (Query.Length > 0) { Query = ""; return; } // svuotare la ricerca mostra già la pagina
            Present();
        }

        private IPage Create(string section) => section switch
        {
            "album" => new AlbumsPage(_shell), "artisti" => new ArtistsPage(_shell), "playlist" => new PlaylistsPage(_shell), _ => new SongsPage(_shell)
        };

        public void Select(string section) { _tabs[section].IsChecked = true; Open(section); }

        /// <summary>Mette in scena la pagina corrente. Le altre restano pronte, ma non occupano la disposizione.</summary>
        private void Present()
        {
            if (!_pages.ContainsKey(_section)) _pages[_section] = Create(_section);
            var page = Page;
            var view = page.View;
            if (!_stage.Children.Contains(view)) _stage.Children.Add(view);
            for (int i = _stage.Children.Count - 1; i >= 0; i--) // le pagine di album lasciate indietro si buttano
            {
                var child = _stage.Children[i];
                child.IsVisible = child == view;
                if (child != view && child != _search?.View && !_pages.Values.Any(p => p.View == child) && !_above.Any(p => p.View == child)) _stage.Children.RemoveAt(i);
            }
            page.Refresh();
            _shuffle.IsEnabled = page.Playable.Tracks.Count > 0;
        }

        private void Leave() { CloseSheet(); if (Query.Length > 0) Query = ""; }

        public void OpenAlbum(Album album, Track? select)
        {
            Leave();
            if (_above.Count > 0 && _above.Peek() is AlbumPage open && open.Album.Key == album.Key) { open.Select(select); return; }
            var page = new AlbumPage(_shell, album);
            _above.Push(page);
            Present();
            page.Select(select);
        }

        public void OpenArtist(Artist artist) { Leave(); Select("artisti"); ((ArtistsPage)_pages["artisti"]).Open(artist); }
        public void OpenPlaylist(Playlist playlist, bool rename) { Leave(); Select("playlist"); ((PlaylistsPage)_pages["playlist"]).Open(playlist, rename); }
        /// <summary>Porta in vista il brano in ascolto, nell'elenco di tutti i brani.</summary>
        public void Reveal(Track track) { Leave(); Select("brani"); ((SongsPage)_pages["brani"]).Reveal(track); }

        /// <summary>Un passo indietro: foglio, ricerca, pagina aperta sopra, livello interno. Falso se si è già all'inizio.</summary>
        public bool Back()
        {
            if (_sheet != null) { CloseSheet(); return true; }
            if (Query.Length > 0) { Query = ""; Page.TakeFocus(); return true; }
            if (_above.Count > 0) { _above.Pop(); Present(); Page.TakeFocus(); return true; }
            return Page.Back();
        }

        private void OnLibraryChanged()
        {
            CoverImage.RefreshAll();
            Page.Refresh();
            _shuffle.IsEnabled = Page.Playable.Tracks.Count > 0;
        }

        private void ShowScan()
        {
            var library = _shell.Library;
            _scan.IsVisible = library.IsScanning && library.ScanTotal > 200;
            if (_scan.IsVisible) _scan.Width = Bounds.Width * library.ScanDone / library.ScanTotal;
        }

        /// <summary>Più lo spazio è poco, meno parole.</summary>
        private void Fit()
        {
            double width = Bounds.Width > 0 ? Bounds.Width : 800;
            foreach (var tab in _tabs.Values) { tab.FontSize = width < 520 ? 19 : width < 640 ? 22 : 27; tab.Margin = new Thickness(0, 0, width < 640 ? 14 : 20, 0); }
            ((StackPanel)_shuffle.Content!).Children[1].IsVisible = width >= 560;
            _shuffle.Padding = width < 560 ? new Thickness(10, 0) : new Thickness(16, 0, 18, 1);
            _searchPlace.Width = Math.Max(150, Math.Min(440, width - 120));
            _sheetPlace.Width = Math.Min(width, SheetWidth);
        }

        // ---- Ricerca

        /// <summary>Qualunque lettera premuta fuori da un campo comincia una ricerca.</summary>
        public void StartSearch(string text)
        {
            CloseSheet();
            _box.Focus();
            if (text.Length == 0) { _box.SelectAll(); return; }
            Query = text;
            _box.CaretIndex = text.Length;
        }

        private void OnSearch()
        {
            _clear.IsVisible = Query.Length > 0;
            if (Query.Trim().Length > 0) (_search ??= new SearchPage(_shell)).Query = Query;
            Present();
        }

        private void OnSearchKey(object? sender, KeyEventArgs e)
        {
            if (_search == null || Query.Trim().Length == 0 || e.KeyModifiers != KeyModifiers.None) return;
            if (e.Key == Key.Down) { _search.TakeFocus(); e.Handled = true; }
            else if (e.Key == Key.Enter) { _search.PlayFirst(); e.Handled = true; }
        }

        // ---- Fogli

        public void OpenSheet(ISheet sheet)
        {
            if (_sheet == sheet) return;
            _sheet?.OnClosing();
            _sheet = sheet;
            _sheetPlace.Child = sheet.View;
            bool fresh = !_sheetPlace.IsVisible;
            _veil.IsVisible = _sheetPlace.IsVisible = true;
            Slide(fresh ? _sheetPlace.Width : _slide.X, 0, 0.72);
            Dispatcher.UIThread.Post(() => { if (_sheet == sheet) sheet.TakeFocus(); }, DispatcherPriority.Input);
        }

        public void CloseSheet()
        {
            if (_sheet == null) return;
            var closing = _sheet;
            bool focused = _sheetPlace.IsKeyboardFocusWithin;
            _sheet = null;
            closing.OnClosing();
            Slide(_slide.X, _sheetPlace.Width, 0, () =>
            {
                if (_sheet != null) return;
                _sheetPlace.Child = null;
                _veil.IsVisible = _sheetPlace.IsVisible = false;
            });
            if (focused) Page.TakeFocus();
        }

        private void Slide(double from, double to, double veil, Action? done = null)
        {
            _moving?.Stop();
            double before = _veil.Opacity;
            _moving = Motion.Run(200, t => { _slide.X = from + (to - from) * t; _veil.Opacity = before + (veil - before) * t; }, done);
        }
    }
}
