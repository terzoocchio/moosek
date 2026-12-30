using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Moosek.Audio;
using Moosek.Library;
using Track = Moosek.Library.Track;

namespace Moosek.UI
{
    /// <summary>La finestra: Copertina a sinistra, Scaffale a destra. I pulsanti di macOS stanno sopra la copertina.</summary>
    internal sealed class MainWindow : Window, IStage
    {
        private const double MinSleeve = 300, MaxSleeve = 480, MinCrate = 420; // insieme fanno la larghezza minima
        protected override Type StyleKeyOverride => typeof(Window);
        private readonly Core _core;
        private readonly Shell _shell;
        private readonly Grid _halves;
        private readonly DispatcherTimer _arrivals = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        private readonly List<string> _arrived = new List<string>();
        private bool _connected, _leaving, _focusByKeyboard;
        private PixelPoint _place;
        private Size _size;

        public MainWindow(Core core)
        {
            _core = core;
            CoverLoader.Attach(core.Covers);
            Tints.SetMode(core.Settings.Theme);
            Tints.SetSleeve(SleeveColors.Parse(core.Settings.SleeveColors) ?? SleeveColors.Idle);
            Title = "Moosek";
            MinWidth = MinSleeve + MinCrate;
            MinHeight = 560;
            ExtendClientAreaToDecorationsHint = true;
            ExtendClientAreaTitleBarHeightHint = 40;
            _shell = new Shell(core, this);
            var edge = new Decorator();
            Tints.Attach(this, edge); // i colori servono già mentre si costruiscono le due metà
            Sleeve = new SleeveView(_shell);
            Crate = new CrateView(_shell);
            edge.Child = Sleeve;

            var splitter = new GridSplitter { Width = 6, HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.Transparent, Focusable = false, ResizeDirection = GridResizeDirection.Columns, ResizeBehavior = GridResizeBehavior.PreviousAndCurrent, Template = new FuncControlTemplate<GridSplitter>((s, names) => new Border { Background = Brushes.Transparent }) };
            _halves = new Grid();
            var left = new ColumnDefinition(Math.Max(MinSleeve, Math.Min(MaxSleeve, Settings.SleeveWidth)), GridUnitType.Pixel) { MinWidth = MinSleeve, MaxWidth = MaxSleeve };
            _halves.ColumnDefinitions.Add(left);
            _halves.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star) { MinWidth = MinCrate });
            splitter.DragCompleted += (s, e) => Settings.SleeveWidth = Math.Round(_halves.ColumnDefinitions[0].ActualWidth);
            splitter.DoubleTapped += (s, e) => { Settings.SleeveWidth = 340; _halves.ColumnDefinitions[0].Width = new GridLength(340); };
            Content = _halves.Fill(edge.Cell(0, 0), Crate.Cell(0, 1), splitter.Cell(0, 1));
            // Se la finestra si stringe cede la copertina, che poi torna com'era: altrimenti lo Scaffale uscirebbe dal bordo.
            _halves.SizeChanged += (s, e) => left.MaxWidth = Math.Max(MinSleeve, Math.Min(MaxSleeve, e.NewSize.Width - MinCrate));
            Place();

            PositionChanged += (s, e) => Note();
            SizeChanged += (s, e) => Note();
            PropertyChanged += (s, e) => { if (e.Property == WindowStateProperty) Sleeve.WakeUp(); };
            _arrivals.Tick += (s, e) => { _arrivals.Stop(); var paths = _arrived.OrderBy(p => p, StringComparer.CurrentCultureIgnoreCase).ToArray(); _arrived.Clear(); Import(paths); };
            core.Player.TrackChanged += ShowTitle;
            core.Player.StateChanged += ConnectSystem;
            _shell.Written += () => { if (_leaving) Close(); };

            AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel);
            AddHandler(GotFocusEvent, (s, e) => _focusByKeyboard = e.NavigationMethod != NavigationMethod.Pointer && e.NavigationMethod != NavigationMethod.Unspecified, RoutingStrategies.Bubble, handledEventsToo: true);
            DragDrop.SetAllowDrop(this, true);
            AddHandler(DragDrop.DragOverEvent, (s, e) => e.DragEffects = Dropped(e).Count > 0 ? DragDropEffects.Copy : DragDropEffects.None);
            AddHandler(DragDrop.DropEvent, (s, e) => { var paths = Dropped(e); if (paths.Count > 0) Import(paths); });
            Opened += (s, e) => Crate.Page.TakeFocus();
        }

        internal SleeveView Sleeve { get; }
        internal CrateView Crate { get; }
        internal Shell Shell => _shell;
        private Settings Settings => _core.Settings;

        // ---- Posto e chiusura

        /// <summary>Dove la si era lasciata, se quello schermo c'è ancora; altrimenti in mezzo.</summary>
        private void Place()
        {
            Width = Math.Max(MinWidth, Settings.WindowWidth);
            Height = Math.Max(MinHeight, Settings.WindowHeight);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            if (Screens.Primary is Screen main) { Width = Math.Max(MinWidth, Math.Min(Width, main.WorkingArea.Width / main.Scaling)); Height = Math.Max(MinHeight, Math.Min(Height, main.WorkingArea.Height / main.Scaling)); }
            if (!double.IsNaN(Settings.WindowLeft) && !double.IsNaN(Settings.WindowTop))
            {
                var at = new PixelPoint((int)Settings.WindowLeft, (int)Settings.WindowTop);
                if (Screens.All.Any(s => s.WorkingArea.Contains(at + new PixelPoint(100, 20)))) { WindowStartupLocation = WindowStartupLocation.Manual; Position = at; }
            }
            if (Settings.Maximized) WindowState = WindowState.Maximized;
        }

        /// <summary>La misura da ritrovare è quella di quando la finestra non è ingrandita.</summary>
        private void Note()
        {
            if (WindowState != WindowState.Normal || !IsVisible) return;
            _place = Position;
            _size = ClientSize;
        }

        protected override void OnClosing(WindowClosingEventArgs e)
        {
            base.OnClosing(e);
            if (e.Cancel) return;
            if (_size.Width > 0) (Settings.WindowLeft, Settings.WindowTop, Settings.WindowWidth, Settings.WindowHeight) = (_place.X, _place.Y, _size.Width, _size.Height);
            Settings.Maximized = WindowState == WindowState.Maximized;
            if (!_shell.IsWriting) return;
            // Moosek sta scrivendo nei file: la finestra sparisce lo stesso, il programma si chiude appena ha finito.
            e.Cancel = _leaving = true;
            _core.Player.Pause();
            Hide();
        }

        /// <summary>Si stava chiudendo, ma serve ancora.</summary>
        private void ComeBack()
        {
            if (!_leaving) return;
            _leaving = false;
            Show();
        }

        // ---- Ciò che chiede il resto di Moosek

        public void Notify(Notice notice)
        {
            if (notice.IsError) ComeBack(); // qualcosa non si è potuto salvare: va detto prima di chiudere
            Crate.Notifications.Show(notice);
        }
        public void OpenAlbum(Album album, Track? select) => Crate.OpenAlbum(album, select);
        public void OpenArtist(Artist artist) => Crate.OpenArtist(artist);
        public void OpenPlaylist(Playlist playlist, bool rename) => Crate.OpenPlaylist(playlist, rename);
        public void OpenEditor(IReadOnlyList<Track> tracks, bool search) => OpenSheet(new EditSheet(_shell, tracks, search));
        public void OpenSheet(ISheet sheet) => Crate.OpenSheet(sheet);
        public bool CanOpenSheet => !Crate.HasSheet;
        public void CloseSheet() => Crate.CloseSheet();
        public void LyricsChanged() => Sleeve.ReloadLyrics();
        public void RevealCurrent() { if (_core.Player.Current is Track track) Crate.Reveal(track); }
        public void GoBack() => Crate.Back();
        public void SetTheme(string mode) { Settings.Theme = mode; Settings.Save(); Tints.SetMode(mode); }

        public async Task<string?> PickFolder()
        {
            var chosen = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Scegli una cartella di musica" });
            return chosen.FirstOrDefault()?.TryGetLocalPath();
        }

        // ---- File che arrivano da fuori

        /// <summary>Il Finder ha aperto dei file con Moosek, anche già in funzione. Possono arrivare in più volte.</summary>
        public void OpenFromOutside(IReadOnlyList<string> paths)
        {
            ComeBack();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            if (paths.Count == 0) return;
            _arrived.AddRange(paths);
            _arrivals.Stop();
            _arrivals.Start();
        }

        private static List<string> Dropped(DragEventArgs e) => (e.Data.GetFiles() ?? Enumerable.Empty<IStorageItem>()).Select(f => f.TryGetLocalPath()).OfType<string>().ToList();

        /// <summary>Le cartelle entrano in libreria, le playlist si copiano, i brani si ascoltano.</summary>
        public async void Import(IReadOnlyList<string> paths)
        {
            var folders = paths.Where(Directory.Exists).Select(p => p.TrimEnd('/')).ToList();
            var files = paths.Where(File.Exists).ToList();
            var lists = files.Where(PlaylistFile.IsPlaylist).ToList();
            var audio = files.Where(AudioFormats.IsAudio).ToList();
            if (folders.Count > 0) _shell.AddFolders(folders);
            foreach (string list in lists) _shell.ImportPlaylist(list);
            if (audio.Count > 0)
            {
                var tracks = (await Task.WhenAll(audio.Select(_core.Library.Load))).OfType<Track>().ToList();
                if (tracks.Count == 0) Notify(new Notice { Text = "In questi file non c'è musica", IsError = true });
                else _shell.Play(tracks, 0, tracks.Count == 1 ? tracks[0].DisplayTitle : "File aperti");
            }
            else if (folders.Count + lists.Count == 0) Notify(new Notice { Text = paths.Count == 1 ? "Moosek non riconosce questo file" : "Moosek non riconosce questi file", IsError = true });
        }

        // ---- macOS: titolo, menu, tasti multimediali

        private void ShowTitle()
        {
            var track = _core.Player.Current;
            Title = track == null ? "Moosek" : track.DisplayTitle + (track.KnownArtist.Length > 0 ? ", " + track.KnownArtist : "");
        }

        /// <summary>Al primo ascolto: chi apre Moosek per cercare un brano non paga il collegamento con il Centro di Controllo.</summary>
        private void ConnectSystem()
        {
            if (_connected || !_core.Player.IsPlaying) return;
            _connected = true;
            if (TryGetPlatformHandle()?.HandleDescriptor != "NSWindow") return; // nelle prove non c'è una finestra vera
            Dispatcher.UIThread.Post(() => { try { new Mac.MediaKeys(_core.Player); } catch (Exception e) { Program.Log(e); } }, DispatcherPriority.Background);
        }

        /// <summary>Il menu accanto alla mela.</summary>
        public NativeMenu AppMenu()
        {
            var menu = new NativeMenu();
            void Add(string text, Key key, Action run)
            {
                var item = new NativeMenuItem(text) { Gesture = new KeyGesture(key, KeyModifiers.Meta) };
                item.Click += (s, e) => run();
                menu.Items.Add(item);
            }
            Add("Impostazioni…", Key.OemComma, () => OpenSheet(new SettingsSheet(_shell)));
            menu.Items.Add(new NativeMenuItemSeparator());
            Add("Nascondi Moosek", Key.H, Mac.ObjC.HideApp);
            Add("Esci da Moosek", Key.Q, Close);
            return menu;
        }

        // ---- Tastiera

        private object? Focused => FocusManager?.GetFocusedElement();

        /// <summary>Le scorciatoie che valgono ovunque, prima che un elenco se ne serva per sé.</summary>
        private void OnShortcut(object? sender, KeyEventArgs e)
        {
            if (e.Handled) return;
            bool typing = Focused is TextBox { IsReadOnly: false };
            e.Handled = Everywhere(e.Key, e.KeyModifiers) || !typing && WhenNotTyping(e);
        }

        private bool Everywhere(Key key, KeyModifiers with)
        {
            if (with != KeyModifiers.Meta) return false;
            var player = _core.Player;
            switch (key)
            {
                case Key.F: Crate.StartSearch(""); return true;
                case Key.L: RevealCurrent(); return true;
                case Key.D: Sleeve.ToggleFavorite(); return true;
                case Key.T: OpenSheet(new EqualizerSheet(_shell)); return true;
                case Key.OemComma: OpenSheet(new SettingsSheet(_shell)); return true;
                case Key.W: case Key.Q: Close(); return true;
                case Key.M: WindowState = WindowState.Minimized; return true;
                case Key.Up: player.Volume = Math.Min(1, player.Volume + 0.05); return true;
                case Key.Down: player.Volume = Math.Max(0, player.Volume - 0.05); return true;
                case Key.D1: case Key.NumPad1: Open("brani"); return true;
                case Key.D2: case Key.NumPad2: Open("album"); return true;
                case Key.D3: case Key.NumPad3: Open("artisti"); return true;
                case Key.D4: case Key.NumPad4: Open("playlist"); return true;
            }
            return false;
        }

        private bool WhenNotTyping(KeyEventArgs e)
        {
            var player = _core.Player;
            Key key = e.Key;
            bool sideways = key == Key.Left || key == Key.Right, left = key == Key.Left;
            switch (e.KeyModifiers)
            {
                case KeyModifiers.None when key == Key.Space:
                    if (_focusByKeyboard && (Focused is Button || Focused is LineSlider)) return false; // con Tab si è arrivati su un pulsante: lì lo spazio serve a premere
                    Sleeve.PlayOrStart();
                    return true;
                case KeyModifiers.Shift when sideways: player.Seek(player.Position + TimeSpan.FromSeconds(left ? -5 : 5)); return true;
                case KeyModifiers.Meta | KeyModifiers.Shift when sideways: Sleeve.ShiftLyrics(left ? SleeveView.LyricsStep : -SleeveView.LyricsStep); return true;
                case KeyModifiers.Meta when sideways: if (left) player.Previous(); else player.Next(); return true;
                case KeyModifiers.Meta when key == Key.Z: _ = _shell.Undo(); return true;
                case KeyModifiers.Meta when key == Key.E: EditChosen(); return true;
            }
            // Qualunque lettera comincia una ricerca
            if (e.KeyModifiers != KeyModifiers.None && e.KeyModifiers != KeyModifiers.Shift || Crate.HasSheet || e.KeySymbol is not { Length: > 0 } text || !(char.IsLetterOrDigit(text[0]) || char.IsPunctuation(text[0]))) return false;
            Crate.StartSearch(text);
            return true;
        }

        /// <summary>I brani scelti nell'elenco in cui si è: anche la coda è un elenco.</summary>
        private void EditChosen()
        {
            if (Crate.HasSheet) return;
            var list = (Focused as Visual)?.FindAncestorOfType<TrackList>(includeSelf: true);
            _shell.Edit(list != null && list.SelectedTracks.Count > 0 ? list.SelectedTracks : Crate.Page.Selection);
        }

        /// <summary>Qui arriva solo ciò che nessun altro ha usato.</summary>
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled) return;
            bool typing = Focused is TextBox { IsReadOnly: false };
            if (e.Key == Key.Escape || e.Key == Key.Back && !typing) { GoBack(); e.Handled = true; }
            else if (e.Key == Key.F2 && !typing) { EditChosen(); e.Handled = true; }
        }

        private void Open(string section)
        {
            Crate.CloseSheet();
            Crate.Select(section);
            Crate.Page.TakeFocus();
        }
    }
}
