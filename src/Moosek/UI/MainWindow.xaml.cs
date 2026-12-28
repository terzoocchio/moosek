using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Moosek.Audio;
using Moosek.Library;

namespace Moosek.UI
{
    /// <summary>
    /// La finestra: Copertina a sinistra, Scaffale a destra. Se lo spazio basta per una metà sola resta la Copertina, che
    /// da bassa diventa il mini-player e da grande riempie tutto.
    /// </summary>
    internal sealed partial class MainWindow : Window, IStage, SleeveView.IFrame
    {
        private const double BothWidth = 720, CompactHeight = 420, MinSleeve = 300, MaxSleeve = 480, MinCrate = 380;
        private static readonly Size Mini = new Size(400, 148);
        private readonly Core _core;
        private readonly Shell _shell;
        private readonly DispatcherTimer _arrivals = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        private readonly DispatcherTimer _dragGone = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        private readonly List<string> _arrived = new List<string>();
        private bool _mini, _full, _maximized, _wasMaximized, _connected;
        private bool _elsewhere;        // si apre su uno schermo di densità diversa da quello principale
        private bool _leaving, _atOnce; // si sta chiudendo: appena finite le scritture, oppure subito
        private Rect _wanted, _normal;  // in pixel: dove aprirsi, e dove tornare dal mini-player

        public MainWindow(Core core)
        {
            _core = core;
            CoverLoader.Attach(core.Covers);
            Theme.SetMode(core.Settings.Theme);
            Theme.SetSleeve(SleeveColors.Parse(core.Settings.SleeveColors) ?? SleeveColors.Idle);
            InitializeComponent();
            Theme.Attach(this, Sleeve);
            Theme.Changed += ShowSeam;
            _shell = new Shell(core, this);
            Place();
            Arrange();
            Sleeve.Attach(_shell, this);
            Crate.Attach(_shell);

            SizeChanged += (s, e) => Arrange();
            StateChanged += (s, e) => OnState();
            Splitter.DragDelta += (s, e) => { Settings.SleeveWidth = SleeveWidth(Sleeve.ActualWidth + e.HorizontalChange); Arrange(); };
            Splitter.MouseDoubleClick += (s, e) => { Settings.SleeveWidth = 340; Arrange(); };
            _arrivals.Tick += (s, e) => { _arrivals.Stop(); var paths = _arrived.OrderBy(p => p, StringComparer.CurrentCultureIgnoreCase).ToArray(); _arrived.Clear(); Import(paths, false); };
            _dragGone.Tick += (s, e) => { _dragGone.Stop(); Toast.Hide(); };
            core.Player.TrackChanged += ShowTitle;
            core.Player.StateChanged += ConnectSystem;
            _shell.Written += () => { if (_leaving) Close(); };
        }

        private IntPtr Handle => new WindowInteropHelper(this).Handle;
        private Settings Settings => _core.Settings;
        private Toast Toast => Crate.IsVisible ? Crate.Notifications : Sleeve.Notifications;

        // ---- Forma

        private void Arrange()
        {
            double width = ActualWidth > 0 ? ActualWidth : Width, height = ActualHeight > 0 ? ActualHeight : Height;
            bool alone = _mini || width < BothWidth, full = _full && !alone, one = alone || full, hidden = Crate.Visibility != Visibility.Visible;
            Crate.Visibility = Splitter.Visibility = one ? Visibility.Collapsed : Visibility.Visible;
            SleeveColumn.Width = one ? new GridLength(1, GridUnitType.Star) : new GridLength(SleeveWidth(Settings.SleeveWidth));
            CrateColumn.Width = one ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            Sleeve.SetShape(full ? SleeveShape.Wide : height < CompactHeight ? SleeveShape.Compact : SleeveShape.Tall, one);
            ShowSeam();
            if (hidden && !one && IsLoaded) Crate.WakeUp();
        }

        private double SleeveWidth(double wanted) => Math.Round(Math.Max(MinSleeve, Math.Min(Math.Min(MaxSleeve, (ActualWidth > 0 ? ActualWidth : Width) - MinCrate), wanted)));

        private void ShowSeam()
        {
            var crate = (System.Windows.Media.SolidColorBrush)Resources["Ground"];
            Seam.Visibility = Crate.Visibility == Visibility.Visible && Palette.Contrast(Theme.Colors.Ground, Theme.IsDark ? System.Windows.Media.Color.FromRgb(0x18, 0x18, 0x18) : System.Windows.Media.Colors.White) < 1.12 && crate != null ? Visibility.Visible : Visibility.Collapsed;
        }

        public void ToggleMini()
        {
            if (!_mini)
            {
                _wasMaximized = _maximized;
                _normal = NormalBounds;
                _mini = true;
                _full = false;
                WindowState = WindowState.Normal;
                Screens.Move(Handle, Screens.Fit(MiniPlace()));
                Topmost = true;
            }
            else
            {
                RememberMini();
                _mini = false;
                Topmost = false;
                WindowState = WindowState.Normal; // anche il mini-player si può ingrandire, e una finestra ingrandita non si sposta
                Screens.Move(Handle, Screens.Fit(_normal));
                if (_wasMaximized) WindowState = WindowState.Maximized;
            }
            Arrange();
        }

        /// <summary>Dove lo si era lasciato; la prima volta, nell'angolo dello schermo in cui si è.</summary>
        private Rect MiniPlace()
        {
            bool known = !double.IsNaN(Settings.MiniLeft) && !double.IsNaN(Settings.MiniTop);
            var near = known ? new Rect(Settings.MiniLeft, Settings.MiniTop, 1, 1) : _normal;
            double scale = Screens.Scale(near), gap = 16 * scale;
            var size = new Size(Mini.Width * scale, Mini.Height * scale);
            var area = Screens.WorkArea(near);
            return new Rect(known ? near.TopLeft : new Point(area.Right - size.Width - gap, area.Bottom - size.Height - gap), size);
        }

        private void OnState()
        {
            FitMaximized();
            if (WindowState == WindowState.Minimized) return;
            _maximized = WindowState == WindowState.Maximized;
            Sleeve.WakeUp();
            // Chi ingrandisce il mini-player rivuole la finestra, e la vuole grande.
            if (_mini && _maximized) Dispatcher.BeginInvoke(new Action(() => { if (!_mini) return; _wasMaximized = true; ToggleMini(); }));
        }

        public void ToggleFull()
        {
            bool full = !(_full && !_mini);
            ShowCrate(); // la vista intera parte sempre da una finestra larga abbastanza
            _full = full;
            Arrange();
            if (!full) Crate.Page.TakeFocus();
        }

        /// <summary>Fa posto allo Scaffale, qualunque forma abbia la finestra.</summary>
        private void ShowCrate()
        {
            if (_mini) ToggleMini();
            _full = false;
            if (ActualWidth < BothWidth && WindowState == WindowState.Normal)
            {
                var at = Screens.BoundsOf(Handle);
                double scale = Screens.Scale(Handle);
                Screens.Move(Handle, Screens.Inside(new Rect(at.Left, at.Top, 1000 * scale, Math.Max(at.Height, 640 * scale))));
            }
            Arrange();
        }

        private void RememberMini() => (Settings.MiniLeft, Settings.MiniTop) = (NormalBounds.Left, NormalBounds.Top);

        /// <summary>Posto e misura, in pixel, che la finestra ha quando non è né ingrandita né ridotta a icona.</summary>
        private Rect NormalBounds
        {
            get
            {
                if (WindowState == WindowState.Normal) return Screens.BoundsOf(Handle);
                var bounds = RestoreBounds;
                bounds.Scale(Screens.Scale(Handle), Screens.Scale(Handle));
                return bounds;
            }
        }

        /// <summary>Dove la si era lasciata; la prima volta, in mezzo allo schermo principale.</summary>
        private void Place()
        {
            if (!double.IsNaN(Settings.WindowLeft) && !double.IsNaN(Settings.WindowTop))
                _wanted = Screens.Fit(new Rect(Settings.WindowLeft, Settings.WindowTop, Settings.WindowWidth, Settings.WindowHeight));
            else
            {
                var area = Screens.WorkArea(Screens.Main);
                double scale = Screens.Scale(Screens.Main);
                _wanted = Screens.Center(area, new Size(Math.Min(Settings.WindowWidth * scale, area.Width * 0.94), Math.Min(Settings.WindowHeight * scale, area.Height * 0.94)));
            }
            double unit = Screens.SystemScale;
            (Left, Top, Width, Height) = (_wanted.Left / unit, _wanted.Top / unit, Math.Max(MinWidth, _wanted.Width / unit), Math.Max(MinHeight, _wanted.Height / unit));
            _maximized = Settings.Maximized;
            _elsewhere = Screens.Scale(_wanted) != unit;
            if (_maximized && !_elsewhere) WindowState = WindowState.Maximized;
        }

        /// <summary>Ingrandita, una finestra senza bordo sporge dallo schermo di quanto sarebbe largo il bordo.</summary>
        private void FitMaximized()
        {
            var handle = Handle;
            if (WindowState != WindowState.Maximized || handle == IntPtr.Zero) { Root.Margin = default; return; }
            uint dpi = GetDpiForWindow(handle);
            Root.Margin = new Thickness((GetSystemMetricsForDpi(32, dpi) + GetSystemMetricsForDpi(92, dpi)) * 96.0 / dpi); // SM_CXSIZEFRAME, SM_CXPADDEDBORDER
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            if (_elsewhere)
            {
                // WPF ha letto le misure con la densità dello schermo principale: adesso che la finestra c'è, la si mette al suo posto.
                Screens.Move(Handle, _wanted);
                if (_maximized) WindowState = WindowState.Maximized;
            }
            FitMaximized();
        }

        protected override void OnDpiChanged(DpiScale before, DpiScale now)
        {
            base.OnDpiChanged(before, now);
            FitMaximized();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);
            if (e.Cancel) return;
            if (IsVisible) Remember();
            Hide(); // ciò che resta da salvare non fa aspettare l'utente
            if (_atOnce || !_shell.IsWriting) return;
            // Moosek sta scrivendo nei file: la finestra sparisce lo stesso, il programma si chiude appena ha finito.
            e.Cancel = _leaving = true;
            _core.Player.Pause();
        }

        /// <summary>Chi aggiorna o toglie Moosek non può aspettare: si finisce il file che si sta scrivendo, e basta.</summary>
        public void CloseAtOnce()
        {
            _atOnce = true;
            Close();
        }

        /// <summary>Si stava chiudendo, ma serve ancora.</summary>
        private void ComeBack()
        {
            if (!_leaving) return;
            _leaving = false;
            Show();
        }

        /// <summary>Annota misura e posizione, per ritrovarle.</summary>
        public void Remember()
        {
            if (Handle == IntPtr.Zero) return;
            if (_mini) RememberMini();
            var bounds = _mini ? _normal : NormalBounds;
            if (bounds.IsEmpty || bounds.Width < 1) return;
            (Settings.WindowLeft, Settings.WindowTop, Settings.WindowWidth, Settings.WindowHeight) = (bounds.Left, bounds.Top, bounds.Width, bounds.Height);
            Settings.Maximized = _mini ? _wasMaximized : _maximized;
        }

        // ---- Ciò che chiede il resto di Moosek

        public void Notify(Notice notice)
        {
            if (notice.IsError) ComeBack(); // qualcosa non si è potuto salvare: va detto prima di chiudere
            var toast = Toast;
            (toast == Crate.Notifications ? Sleeve.Notifications : Crate.Notifications).Hide(); // un avviso alla volta: quello di prima poteva stare dall'altra parte
            toast.Show(notice);
        }
        public void OpenAlbum(Album album, Track? select) { ShowCrate(); Crate.OpenAlbum(album, select); }
        public void OpenArtist(Artist artist) { ShowCrate(); Crate.OpenArtist(artist); }
        public void OpenPlaylist(Playlist playlist, bool rename) { ShowCrate(); Crate.OpenPlaylist(playlist, rename); }
        public void OpenEditor(IReadOnlyList<Track> tracks, bool search) => OpenSheet(new EditSheet(_shell, tracks, search));
        public void OpenSheet(ISheet sheet) { ShowCrate(); Crate.OpenSheet(sheet); }
        public bool CanOpenSheet => Crate.IsVisible && !Crate.HasSheet;
        public void CloseSheet() => Crate.CloseSheet();
        public void LyricsChanged() => Sleeve.ReloadLyrics();

        public void RevealCurrent()
        {
            if (!(_core.Player.Current is Track track)) return;
            ShowCrate();
            Crate.Reveal(track);
        }

        public void GoBack()
        {
            if (_mini) ToggleMini();
            else if (_full) ToggleFull();
            else if (Crate.IsVisible) Crate.Back();
        }

        public void SetTheme(string mode)
        {
            Settings.Theme = mode;
            Settings.Save();
            Theme.SetMode(mode);
        }

        public string? PickFolder() => FolderPicker.Show(Handle, "Scegli una cartella di musica");

        // ---- File che arrivano da fuori

        /// <summary>
        /// Qualcuno ha aperto dei file con Moosek già in funzione. Con più file scelti insieme Windows avvia Moosek una
        /// volta per ognuno: si aspetta un attimo che arrivino tutti.
        /// </summary>
        public void OpenFromOutside(IReadOnlyList<string> paths)
        {
            ComeBack();
            if (WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(this);
            Activate();
            if (paths.Count == 0) return;
            _arrived.AddRange(paths);
            _arrivals.Stop();
            _arrivals.Start();
        }

        /// <summary>Le cartelle entrano in libreria, le playlist si copiano, i brani si ascoltano.</summary>
        public async void Import(string[] paths, bool enqueue)
        {
            var folders = paths.Where(Directory.Exists).ToList();
            var files = paths.Except(folders).Where(File.Exists).ToList();
            var lists = files.Where(PlaylistFile.IsPlaylist).ToList();
            var audio = files.Where(AudioFormats.IsAudio).ToList();
            if (folders.Count > 0) _shell.AddFolders(folders);
            foreach (string list in lists) _shell.ImportPlaylist(list);
            if (audio.Count > 0)
            {
                var tracks = (await Task.WhenAll(audio.Select(_core.Library.Load))).OfType<Track>().ToList();
                if (tracks.Count == 0) Notify(new Notice { Text = "In questi file non c'è musica", IsError = true });
                else if (enqueue) _shell.Enqueue(tracks);
                else _shell.Play(tracks, 0, tracks.Count == 1 ? tracks[0].DisplayTitle : "File aperti");
            }
            else if (folders.Count + lists.Count == 0) Notify(new Notice { Text = paths.Length == 1 ? "Moosek non riconosce questo file" : "Moosek non riconosce questi file", IsError = true });
        }

        /// <summary>A fine corsa WPF farebbe rimbalzare l'intera finestra sotto il dito.</summary>
        protected override void OnManipulationBoundaryFeedback(ManipulationBoundaryFeedbackEventArgs e) => e.Handled = true;

        protected override void OnPreviewDragOver(DragEventArgs e)
        {
            base.OnPreviewDragOver(e);
            if (TrackDrag.Current != null || !(e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] paths)) return;
            if (!_dragGone.IsEnabled) Notify(new Notice { Text = Directory.Exists(paths[0]) ? "Lascia per aggiungere alla libreria" : PlaylistFile.IsPlaylist(paths[0]) ? "Lascia per aggiungere la playlist" : "Lascia per ascoltare", Stays = true });
            _dragGone.Stop();
            _dragGone.Start();
        }

        protected override void OnPreviewDrop(DragEventArgs e)
        {
            base.OnPreviewDrop(e);
            if (!_dragGone.IsEnabled) return;
            _dragGone.Stop(); // l'avviso che sta per arrivare dice com'è andata, e deve restare
            Toast.Hide();
        }

        protected override void OnDragOver(DragEventArgs e)
        {
            base.OnDragOver(e);
            if (e.Handled) return;
            e.Effects = TrackDrag.Current == null && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        protected override void OnDrop(DragEventArgs e)
        {
            base.OnDrop(e);
            if (e.Handled || TrackDrag.Current != null || !(e.Data.GetData(DataFormats.FileDrop) is string[] paths)) return;
            e.Handled = true;
            Import(paths, false);
        }

        // ---- Windows: titolo, tasti multimediali, barra delle applicazioni

        private void ShowTitle()
        {
            var track = _core.Player.Current;
            Title = track == null ? "Moosek" : track.DisplayTitle + (track.KnownArtist.Length > 0 ? ", " + track.KnownArtist : "") + " - Moosek";
        }

        /// <summary>
        /// Al primo ascolto, e appena la musica è partita: chi apre Moosek per cercare un brano non paga il collegamento
        /// con Windows, e se qualcosa va storto qui si continua ad ascoltare.
        /// </summary>
        private void ConnectSystem()
        {
            if (_connected || !_core.Player.IsPlaying) return;
            _connected = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                var handle = Handle;
                if (handle != IntPtr.Zero) new SystemControls(this, handle, _core); // resta in vita finché ascolta il lettore
            }));
        }

        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);
    }
}
