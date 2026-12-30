using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Moosek.Audio;
using Moosek.Library;
using Moosek.Online;
using Moosek.Playback;
using Moosek.Tags;

namespace Moosek.UI
{
    /// <summary>La Copertina: il brano in ascolto, i comandi, il testo e la coda. Tutto il colore di Moosek sta qui.</summary>
    internal sealed partial class SleeveView : UserControl
    {
        public const int LyricsStep = 500;
        private readonly DispatcherTimer _clock = new DispatcherTimer(DispatcherPriority.Normal);
        private readonly LyricsView _lyrics = new LyricsView();
        private Shell _shell = null!;
        private IFrame _frame = null!;
        private TrackList? _queue;
        private Track? _shown;
        private CancellationTokenSource _work = new CancellationTokenSource();
        private string _coverKey = "", _lyricsFor = "";
        private int _coverPixels, _coverFullPixels;
        private DateTime _lively;
        private Point? _pressed;
        private double _volumeBeforeMute = 0.5;
        private bool _quiet, _alone, _anyCover;

        /// <summary>Ciò che la Copertina chiede alla finestra che la contiene.</summary>
        internal interface IFrame
        {
            void ToggleFull();
            void ToggleMini();
            void Import(string[] paths, bool enqueue);
        }

        public SleeveView() => InitializeComponent();

        private Player Player => _shell.Player;
        private PlayQueue Queue => _shell.Player.Queue;
        private Settings Settings => _shell.Settings;
        public SleeveShape Shape => Parts.Shape;
        public Toast Notifications => Notices;
        private bool ShowsLyrics => Shape != SleeveShape.Compact && LyricsTab.IsChecked == true;

        public void Attach(Shell shell, IFrame frame)
        {
            _shell = shell;
            _frame = frame;
            BodyPart.Children.Add(_lyrics);

            PlayPause.Click += (s, e) => PlayOrStart();
            PreviousButton.Click += (s, e) => Player.Previous();
            NextButton.Click += (s, e) => Player.Next();
            ShuffleToggle.Click += (s, e) => _shell.SetShuffle(!Queue.Shuffle);
            RepeatToggle.Click += (s, e) => { _shell.CycleRepeat(); ShowState(); };
            Wave.Sought += seconds => Player.Seek(TimeSpan.FromSeconds(seconds));
            _lyrics.Chosen += time => { Player.Seek(time); if (!Player.IsPlaying) Player.Play(); };
            _lyrics.Background = Brushes.Transparent; // il tasto destro vale anche tra una riga e l'altra
            _lyrics.MouseRightButtonUp += (s, e) => { if (_lyrics.IsSynced) { Menus.Open(LyricsMenu(), _lyrics, null); e.Handled = true; } };
            ArtistLink.Click += (s, e) => { if (_shown != null) { if (Shape != SleeveShape.Tall) return; _shell.OpenArtistOf(_shown); } };
            TitleText.MouseLeftButtonUp += (s, e) => { if (_shown?.AlbumGroup != null && Shape == SleeveShape.Tall) _shell.OpenAlbumOf(_shown); };
            FavoriteButton.Click += (s, e) => ToggleFavorite();
            _shell.Core.Playlists.Changed += ShowFavorite;
            _shell.OptionsChanged += ShowFavorite; // può cambiare quale playlist è quella dei preferiti
            MiniButton.Click += (s, e) => _frame.ToggleMini();
            FullButton.Click += (s, e) => { if (Shape == SleeveShape.Compact) _frame.ToggleMini(); else _frame.ToggleFull(); };
            FindCover.Click += (s, e) => _ = SearchCover();
            LyricsTab.Checked += (s, e) => ShowBody("testo");
            QueueTab.Checked += (s, e) => ShowBody("coda");
            VolumeSlider.ValueChanged += (s, e) => { if (!_quiet) Player.Volume = VolumeSlider.Value; };
            MuteButton.Click += (s, e) => ToggleMute();
            OptionsButton.Click += (s, e) => Menus.Open(Menus.ForListening(_shell), OptionsButton, OptionsButton);
            IdleButton.Click += (s, e) => StartFromIdle();
            _clock.Tick += (s, e) => Tick();

            CoverPart.MouseEnter += (s, e) => Reveal(CoverButtons, true);
            CoverPart.MouseLeave += (s, e) => { Reveal(CoverButtons, false); _pressed = null; };
            CoverPart.MouseLeftButtonDown += (s, e) => _pressed = e.GetPosition(this);
            CoverPart.MouseMove += OnCoverMove;
            CoverPart.MouseLeftButtonUp += (s, e) => { if (_pressed != null) { _pressed = null; if (Shape == SleeveShape.Compact) _frame.ToggleMini(); else _frame.ToggleFull(); } };
            CoverPart.SizeChanged += (s, e) => { if (CoverSize() > _coverPixels && _coverFullPixels > _coverPixels) _ = LoadCover(resize: true); };

            Player.TrackChanged += OnTrackChanged;
            Player.StateChanged += OnStateChanged;
            Player.Sought += () => { _lively = DateTime.UtcNow.AddSeconds(1); Tick(); };
            Queue.Changed += () => { if (_queue?.IsVisible == true) FillQueue(); };
            _shell.Core.Analysis.Growing += (path, shape) => { if (_shown?.Path == path) Wave.Show(shape, animate: true); };
            _shell.Core.Analysis.Ready += ShowWave;
            _shell.Core.Sleep.Changed += ShowSleep;
            _shell.OptionsChanged += () => { if (_queue?.IsVisible == true) FillQueue(); };
            _shell.Library.Changed += ShowIdle;
            _shell.Library.ScanProgress += ShowIdle;

            (Settings.Panel == "coda" ? QueueTab : LyricsTab).IsChecked = true;
            Dress();
            ShowSleep();
            OnTrackChanged();
        }

        // ---- Forma

        /// <param name="shape">La forma.</param>
        /// <param name="alone">Lo Scaffale non si vede: i pulsanti della finestra toccano alla Copertina.</param>
        public void SetShape(SleeveShape shape, bool alone)
        {
            if (shape == Shape && alone == _alone) return;
            Parts.Shape = shape;
            _alone = alone;
            ShowButtons();
            Dress();
        }

        /// <summary>A vista intera stanno sul fondo e si vedono sempre; altrove coprirebbero qualcosa, quindi solo quando serve.</summary>
        private void ShowButtons()
        {
            Buttons.Visibility = _alone && (Shape == SleeveShape.Wide || IsMouseOver) ? Visibility.Visible : Visibility.Collapsed;
            if (Shape == SleeveShape.Wide) Buttons.ClearValue(Panel.BackgroundProperty);
            else Buttons.SetResourceReference(Panel.BackgroundProperty, "Ground");
        }

        private void Dress()
        {
            var shape = Shape;
            bool compact = shape == SleeveShape.Compact, wide = shape == SleeveShape.Wide;
            TitleText.FontSize = compact ? 15 : wide ? 30 : 22;
            TitleText.LineHeight = compact ? 19 : wide ? 36 : 27;
            TitleText.MaxHeight = TitleText.LineHeight * (compact ? 1 : 2);
            TitleText.Cursor = shape == SleeveShape.Tall ? Cursors.Hand : null;
            ArtistLink.FontSize = compact ? 13 : wide ? 19 : 15;
            ArtistLink.IsHitTestVisible = shape == SleeveShape.Tall;
            Wave.Height = compact ? 26 : wide ? 56 : 44;
            Times.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            TabsPart.Visibility = BodyPart.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            PlayPause.Width = PlayPause.Height = compact ? 40 : 56;
            PlayIcon.Width = PlayIcon.Height = compact ? 16 : 22;
            PreviousButton.Height = NextButton.Height = compact ? 36 : 44;
            ShuffleToggle.Visibility = RepeatToggle.Visibility = compact && ActualWidth < 380 ? Visibility.Collapsed : Visibility.Visible;
            FavoriteButton.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            MiniButton.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            FullIcon.Glyph = Icon.Find(wide ? "Shrink" : "Expand");
            Hint.SetText(FullButton, compact ? "Torna alla finestra intera (Ctrl+M)" : wide ? "Torna alla libreria (Esc)" : "Apri a tutta finestra (F11)");
            _lyrics.LineSize = wide ? Math.Max(24, Math.Min(38, ActualWidth / 34)) : 17;
            _lyrics.Margin = wide ? new Thickness(0) : new Thickness(24, 4, 24, 0);
            if (_queue != null) _queue.Padding = wide ? new Thickness(0, 0, 16, 0) : new Thickness(16, 0, 16, 0);

            IdleStack.Orientation = compact ? Orientation.Horizontal : Orientation.Vertical;
            IdleSign.Width = compact ? 84 : 190;
            IdleSign.Height = compact ? 58 : 130;
            IdleText.Visibility = IdleDetail.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            IdleButton.Margin = compact ? new Thickness(24, 0, 0, 0) : new Thickness(0, 20, 0, 0);
            if (ShowsLyrics) _ = LoadLyrics();
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo info)
        {
            base.OnRenderSizeChanged(info);
            if (_shell != null && Shape != SleeveShape.Tall) Dress();
        }

        protected override void OnMouseEnter(MouseEventArgs e) => ShowButtons();
        protected override void OnMouseLeave(MouseEventArgs e) => ShowButtons();

        private static void Reveal(UIElement element, bool shown)
        {
            double to = shown ? 1 : 0;
            if (SystemParameters.ClientAreaAnimation) element.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(120)));
            else element.Opacity = to;
        }

        private void OnCoverMove(object sender, MouseEventArgs e)
        {
            if (_pressed == null || e.LeftButton != MouseButtonState.Pressed || e.StylusDevice != null) return;
            if ((e.GetPosition(this) - _pressed.Value).Length < 5) return;
            _pressed = null;
            Window.GetWindow(this)?.DragMove(); // la copertina è anche la maniglia della finestra
        }

        // ---- Brano

        private void OnTrackChanged()
        {
            var track = Player.Current;
            if (_shown != null) _shown.PropertyChanged -= OnTrackEdited;
            bool same = track == _shown;
            _shown = track;
            if (track != null) track.PropertyChanged += OnTrackEdited;
            if (!same || track == null)
            {
                _work.Cancel();
                _work = new CancellationTokenSource();
                _lyricsFor = "";
            }
            ShowIdle();
            if (track == null) { _coverKey = ""; OldCover.Source = NewCover.Source = null; return; }
            ShowTexts();
            if (!same)
            {
                _ = LoadCover();
                _ = LoadWave(track, _work.Token);
                if (ShowsLyrics) _ = LoadLyrics();
            }
            Tick();
        }

        private void ShowTexts()
        {
            TitleText.Text = _shown!.DisplayTitle;
            ArtistLink.Content = _shown.DisplayArtist;
            ArtistLink.IsEnabled = _shown.KnownArtist.Length > 0;
            ShowFavorite();
        }

        public void ToggleFavorite() { if (_shown != null) _shell.ToggleFavorite(new[] { _shown }); }

        private void ShowFavorite()
        {
            bool loved = _shown != null && _shell.IsFavorite(_shown);
            FavoriteIcon.Glyph = Icon.Find(loved ? "HeartFull" : "Heart");
            Hint.SetText(FavoriteButton, loved ? "Togli dai preferiti (Ctrl+D)" : "Aggiungi ai preferiti (Ctrl+D)");
        }

        private void OnTrackEdited(object sender, PropertyChangedEventArgs e)
        {
            if (sender != _shown || e.PropertyName == nameof(Track.IsCurrent)) return;
            ShowTexts();
            _ = LoadCover();
        }

        private void SetColors(SleeveColors? colors)
        {
            Settings.SleeveColors = colors?.ToString() ?? "";
            Theme.SetSleeve(colors ?? SleeveColors.Idle);
        }

        private int CoverSize() => (int)Math.Ceiling(Math.Max(320, (CoverPart.ActualWidth > 0 ? CoverPart.ActualWidth : Settings.SleeveWidth) * VisualTreeHelper.GetDpi(this).DpiScaleX) / 160) * 160;

        /// <summary>Non segue il brano ma l'immagine: se il brano dopo ha la stessa copertina, quella che si sta leggendo va bene anche per lui.</summary>
        private async Task LoadCover(bool resize = false)
        {
            var source = CoverStore.SourceFor(_shown!);
            string key = source == null ? "" : source.Path + "|" + source.Cover + "|" + source.CoverFile + "|" + source.Modified;
            if (key == _coverKey && key.Length > 0 && !resize) return;
            _coverKey = key;
            BitmapSource? image = null;
            var colors = source == null ? null : Theme.Colors;
            if (source != null)
            {
                int pixels = CoverSize();
                (image, colors) = await Task.Run<(BitmapSource?, SleeveColors?)>(() =>
                {
                    var bytes = _shell.Core.Covers.Original(source);
                    var decoded = bytes == null ? null : CoverStore.Decode(bytes, pixels);
                    if (decoded == null) return (null, null);
                    if (!resize) _coverFullPixels = CoverStore.WidthOf(bytes!);
                    return (decoded, resize ? null : Palette.FromCover(decoded));
                });
                if (key != _coverKey || _shown == null) return;
                _coverPixels = pixels;
            }
            var track = _shown!;
            FindCover.Visibility = image == null && track.AlbumGroup != null ? Visibility.Visible : Visibility.Collapsed;
            Sign.Visibility = image == null ? Visibility.Visible : Visibility.Collapsed;
            if (resize && image != null) { NewCover.Source = image; return; }
            if (image == null) colors = Palette.ForSign(track.AlbumKey.Length > 0 ? track.AlbumKey : track.ArtistKey.Length > 0 ? track.ArtistKey : track.Folder);
            bool first = !_anyCover;
            _anyCover = true;
            SetColors(colors);
            OldCover.Source = NewCover.Source;
            OldCover.Stretch = NewCover.Stretch;
            NewCover.Source = image;
            // Quasi quadrata: riempie, tagliando un filo ai lati. Molto diversa: si vede intera.
            if (image != null) NewCover.Stretch = Math.Abs(Math.Log(image.PixelWidth / (double)image.PixelHeight)) < 0.24 ? Stretch.UniformToFill : Stretch.Uniform;
            if (first || !SystemParameters.ClientAreaAnimation || OldCover.Source == null && image == null) { OldCover.Source = null; return; } // appena aperto si mostra e basta
            var time = TimeSpan.FromMilliseconds(380);
            var show = new DoubleAnimation(0, 1, time);
            show.Completed += (s, e) => { if (NewCover.Source == image) OldCover.Source = null; };
            NewCover.BeginAnimation(OpacityProperty, show);
            OldCover.BeginAnimation(OpacityProperty, image == null ? new DoubleAnimation(1, 0, time) : null); // se arriva un'altra immagine la copre, senza far trasparire il fondo
        }

        /// <summary>Trova e mette la copertina dell'album in ascolto. Se la proposta non è sicura, si apre la scelta.</summary>
        private async Task SearchCover()
        {
            var album = _shown?.AlbumGroup;
            if (album == null) return;
            FindCover.IsEnabled = false;
            FindCover.Content = "Cerco la copertina";
            try
            {
                var found = await _shell.Core.Finder.Covers(album.Artist, album.Title, CancellationToken.None);
                if (found.Count == 0 || !found[0].IsSafe) { _shell.Edit(album.Tracks, search: true); return; }
                var image = await _shell.Core.Finder.DownloadImage(found[0].CoverUrl, CancellationToken.None);
                if (image == null) _shell.Edit(album.Tracks, search: true);
                else await AlbumCovers.Save(_shell, album.Tracks, image, "Copertina aggiunta: " + album.Title);
            }
            catch (OnlineException e) { _shell.Stage.Notify(new Notice { Text = e.Message, IsError = true }); }
            finally { FindCover.IsEnabled = true; FindCover.Content = "Cerca la copertina"; }
        }

        // ---- Forma d'onda

        private async Task LoadWave(Track track, CancellationToken cancel)
        {
            Wave.Show(null, animate: true); // i punti funzionano lo stesso da cursore
            var known = await Task.Run(() => _shell.Core.Analysis.Find(track.Path));
            if (!cancel.IsCancellationRequested && known != null) ShowWave(track.Path, known);
        }

        private void ShowWave(string path, Analysis found)
        {
            if (_shown?.Path != path) return;
            Wave.Show(found.Shape, animate: true);
            Player.SetRealDuration(_shown, found.Duration);
            Tick();
        }

        // ---- Testo e coda

        private void ShowBody(string panel)
        {
            Settings.Panel = panel;
            bool queue = panel == "coda";
            if (queue && _queue == null)
            {
                _queue = new TrackList(_shell, "QueueRow")
                {
                    RemoveLabel = "Togli dalla coda", Activated = row => Player.JumpTo(row.Queued!), Removed = rows => _shell.RemoveFromQueue(rows.Select(r => r.Queued!).ToList()),
                    Reordered = (rows, before) => _shell.MoveInQueue(rows.Select(r => r.Queued!).ToList(), before?.Queued),
                    AllowDrop = true
                };
                _queue.IsVisibleChanged += (s, e) => { if (_queue.IsVisible) FillQueue(); }; // mentre non si vedeva può essere cambiata
                BodyPart.Children.Add(_queue);
                Dress();
            }
            _lyrics.Visibility = queue ? Visibility.Collapsed : Visibility.Visible;
            if (_queue != null) _queue.Visibility = queue ? Visibility.Visible : Visibility.Collapsed;
            if (!queue) { _ = LoadLyrics(); Tick(); }
        }

        private void FillQueue()
        {
            var rows = new System.Collections.Generic.List<Row>();
            var next = Queue.UpNext;
            var rest = Queue.Rest;
            if (next.Count > 0)
            {
                rows.Add(new HeadingRow { Text = "Dopo", Detail = Text.Count(next.Count, "brano", "brani"), Action = "Svuota", Run = () => _shell.RemoveFromQueue(next) });
                rows.AddRange(next.Select(i => new TrackRow(i.Track, i)));
            }
            if (rest.Count > 0)
            {
                rows.Add(new HeadingRow { Text = next.Count > 0 ? "Poi da " + Queue.ContextName : "Da " + Queue.ContextName, Action = next.Count > 0 ? null : "Svuota", Run = _shell.ClearQueue });
                rows.AddRange(rest.Select(i => new TrackRow(i.Track, i)));
            }
            if (Queue.Similar.Count > 0)
            {
                rows.Add(new HeadingRow { Text = rows.Count > 0 ? "Poi brani simili" : "Brani simili", Action = "Ferma qui", Run = _shell.StopAfterQueue });
                rows.AddRange(Queue.Similar.Select(i => new TrackRow(i.Track, i)));
            }
            if (rows.Count == 0)
            {
                bool goesOn = Settings.KeepPlaying && Queue.WantsSimilar;
                rows.Add(Queue.Repeat != RepeatMode.None ? new HeadingRow { Text = Queue.Repeat == RepeatMode.All ? "Alla fine si ricomincia" : "Questo brano si ripete" }
                    : goesOn ? new HeadingRow { Text = "Poi si continua con brani simili" }
                    : new HeadingRow { Text = "Dopo non c'è altro", Action = Settings.KeepPlaying && !Queue.Ends ? null : "Continua con brani simili", Run = () => _shell.SetKeepPlaying(true) });
            }
            var before = new System.Collections.Generic.HashSet<object?>(_queue!.Rows.OfType<TrackRow>().Select(r => r.Queued));
            _queue.Show(rows, fromTop: !rows.OfType<TrackRow>().Any(r => before.Contains(r.Queued))); // è un'altra coda: si guarda dall'inizio
        }

        private async Task LoadLyrics(bool again = false)
        {
            var track = _shown;
            if (track == null || _lyricsFor == track.Path && !again) return;
            _lyricsFor = track.Path;
            var cancel = _work.Token;
            try
            {
                var finder = _shell.Core.Lyrics;
                if (!again)
                {
                    var local = await finder.Find(track, online: false, cancel);
                    if (cancel.IsCancellationRequested) return;
                    if (local.IsSynced || local.State == LyricsState.Instrumental || !Settings.OnlineLyrics) { ShowLyrics(local); return; }
                    if (local.Lines.Count > 0) ShowLyrics(local); // intanto si legge questo; online può esserci quello sincronizzato
                    else _lyrics.ShowMessage("Cerco il testo");
                    await Task.Delay(300, cancel);
                }
                else _lyrics.ShowMessage("Cerco il testo");
                var found = await finder.Find(track, online: true, cancel, again);
                if (!cancel.IsCancellationRequested) ShowLyrics(found);
            }
            catch (OperationCanceledException) { }
            catch (OnlineException e)
            {
                if (!cancel.IsCancellationRequested) _lyrics.ShowMessage(e.Message, "Riprova", () => _ = LoadLyrics(true));
            }
        }

        private void ShowLyrics(Lyrics lyrics)
        {
            if (lyrics.State == LyricsState.Instrumental) _lyrics.ShowMessage("È un brano strumentale");
            else if (lyrics.State == LyricsState.NotFound || lyrics.Lines.Count == 0)
            {
                if (Settings.OnlineLyrics) _lyrics.ShowMessage("Il testo di questo brano non si trova", "Cerca di nuovo", () => _ = LoadLyrics(true));
                else _lyrics.ShowMessage("Nel file non c'è il testo", "Cerca i testi online", () => { Settings.OnlineLyrics = true; Settings.Save(); _ = LoadLyrics(true); });
            }
            else
            {
                if (_shown != null) _lyrics.Lead = TimeSpan.FromMilliseconds(_shell.Library.Overrides.LyricsLead(_shown.Path));
                _lyrics.Show(lyrics);
                Tick();
            }
        }

        /// <summary>Il testo arriva prima o dopo, rispetto alla musica. Vale per questo brano, anche le prossime volte.</summary>
        /// <param name="milliseconds">Di quanto spostarlo ancora; nullo per rimetterlo com'era.</param>
        public void ShiftLyrics(int? milliseconds)
        {
            var track = _shown;
            if (track == null || !ShowsLyrics || !_lyrics.IsSynced) return;
            int before = _shell.Library.Overrides.LyricsLead(track.Path), after = milliseconds == null ? 0 : Math.Max(-30000, Math.Min(30000, before + milliseconds.Value));
            if (after == before) return;
            _shell.SetLyricsLead(track, after, lead => { if (_shown == track) { _lyrics.Lead = TimeSpan.FromMilliseconds(lead); Tick(); } });
        }

        private ContextMenu LyricsMenu()
        {
            var menu = new ContextMenu();
            bool moved = _shown != null && _shell.Library.Overrides.LyricsLead(_shown.Path) != 0;
            menu.Items.Add(Menus.Item("Anticipa il testo", null, () => ShiftLyrics(LyricsStep), "Ctrl+Maiusc+Sinistra"));
            menu.Items.Add(Menus.Item("Ritarda il testo", null, () => ShiftLyrics(-LyricsStep), "Ctrl+Maiusc+Destra"));
            if (moved) menu.Items.Add(Menus.Item("Rimetti il testo com'era", "Undo", () => ShiftLyrics(null)));
            return menu;
        }

        /// <summary>È cambiata un'impostazione: si riparte da capo.</summary>
        public void ReloadLyrics()
        {
            _lyricsFor = "";
            if (ShowsLyrics) _ = LoadLyrics();
        }

        // ---- Comandi

        /// <summary>Play e pausa; se non c'è nulla in ascolto, si comincia da qualcosa.</summary>
        public void PlayOrStart()
        {
            if (Player.Current == null) StartFromIdle();
            else Player.Toggle();
        }

        private void StartFromIdle()
        {
            var tracks = _shell.Library.Tracks;
            if (tracks.Count > 0) _shell.PlayShuffled(tracks, "Tutti i brani");
            else _shell.AddFolder();
        }

        public void ToggleMute()
        {
            if (Player.Volume > 0) { _volumeBeforeMute = Player.Volume; Player.Volume = 0; }
            else Player.Volume = _volumeBeforeMute;
        }

        private void OnStateChanged()
        {
            ShowState();
            bool playing = Player.IsPlaying;
            PlayingBars.SetPlaying(playing);
            if (playing || DateTime.UtcNow < _lively) Tick();
        }

        private void ShowState()
        {
            _quiet = true;
            bool playing = Player.IsPlaying;
            PlayIcon.Glyph = Icon.Find(playing ? "Pause" : "Play");
            Hint.SetText(PlayPause, playing ? "Pausa (Spazio)" : "Riproduci (Spazio)");
            ShuffleToggle.IsChecked = Queue.Shuffle;
            Hint.SetText(ShuffleToggle, Queue.Shuffle ? "Torna all'ordine normale" : "Ordine casuale");
            RepeatToggle.IsChecked = Queue.Repeat == RepeatMode.None ? false : Queue.Repeat == RepeatMode.All ? true : (bool?)null;
            RepeatIcon.Glyph = Icon.Find(Queue.Repeat == RepeatMode.One ? "RepeatOnce" : "Repeat");
            Hint.SetText(RepeatToggle, Queue.Repeat == RepeatMode.None ? "Ripeti tutto" : Queue.Repeat == RepeatMode.All ? "Ripeti questo brano" : "Non ripetere");
            VolumeSlider.Value = Player.Volume;
            VolumeIcon.Glyph = Icon.Find(Player.Volume <= 0 ? "VolumeOff" : Player.Volume < 0.5 ? "VolumeLow" : "VolumeHigh");
            Hint.SetText(MuteButton, Player.Volume <= 0 ? "Riattiva l'audio" : "Silenzia");
            _quiet = false;
        }

        /// <summary>Se la musica si fermerà da sola, al posto delle opzioni c'è la luna, con i minuti che mancano.</summary>
        private void ShowSleep()
        {
            var sleep = _shell.Core.Sleep;
            bool counts = sleep.MinutesLeft > 0;
            OptionsIcon.Glyph = Icon.Find(sleep.IsOn ? "Moon" : "Options");
            SleepText.Text = counts ? sleep.MinutesLeft + "′" : "";
            SleepText.Visibility = counts ? Visibility.Visible : Visibility.Collapsed;
            OptionsButton.Width = counts ? double.NaN : 36;
            OptionsButton.MinWidth = counts ? 62 : 0;
            Hint.SetText(OptionsButton, sleep.IsOn ? Menus.WhenItStops(_shell) : "Opzioni di ascolto");
        }

        private void Tick()
        {
            if (_shown == null) { _clock.Stop(); return; }
            var position = Player.Position;
            var duration = Player.Duration;
            Wave.Maximum = Math.Max(1, duration.TotalSeconds);
            Wave.Value = position.TotalSeconds;
            Set(ElapsedText, Text.Duration(position));
            Set(TotalText, duration > TimeSpan.Zero ? Text.Duration(duration) : "");
            var next = ShowsLyrics ? _lyrics.Follow(position) : null;

            bool running = (Player.IsPlaying || DateTime.UtcNow < _lively) && Window.GetWindow(this)?.WindowState != WindowState.Minimized;
            if (!running) { _clock.Stop(); return; }
            double wait = 250; // quattro volte al secondo bastano; prima, se sta per cominciare una riga del testo
            if (next is TimeSpan line && line > position) wait = Math.Max(15, Math.Min(wait, (line - position).TotalMilliseconds));
            _clock.Interval = TimeSpan.FromMilliseconds(wait);
            _clock.Start();
        }

        /// <summary>La finestra è tornata visibile.</summary>
        public void WakeUp() => Tick();

        private static void Set(TextBlock block, string text) { if (block.Text != text) block.Text = text; }

        // ---- A riposo

        private void ShowIdle()
        {
            bool idle = Player.Current == null;
            Idle.Visibility = idle ? Visibility.Visible : Visibility.Collapsed;
            if (!idle) return;
            var library = _shell.Library;
            if (library.IsLoaded && Theme.Colors != SleeveColors.Idle) SetColors(null); // prima potrebbe ancora tornare il disco dell'altra volta
            int count = library.Tracks.Count;
            bool reading = library.IsScanning && library.ScanTotal > 0;
            IdleButton.Visibility = library.IsLoaded && (count > 0 || library.ScansCompleted > 0) ? Visibility.Visible : Visibility.Hidden;
            IdleButton.Content = count > 0 ? "Riproduci a caso" : "Scegli una cartella";
            if (reading && library.ScanTotal > 200)
            {
                IdleSign.Grow(library.ScanDone / (double)library.ScanTotal);
                Set(IdleText, "Leggo la tua musica");
                Set(IdleDetail, $"{library.ScanDone.ToString("N0", Text.Italian)} brani di {library.ScanTotal.ToString("N0", Text.Italian)}");
                return;
            }
            if (IdleSign.Level < 1) IdleSign.Grow(1);
            if (count > 0)
            {
                Set(IdleText, Text.Count(count, "brano", "brani"));
                Set(IdleDetail, Text.Count(library.Catalog.Albums.Count, "album", "album") + ", " + Text.Count(library.Catalog.Artists.Count, "artista", "artisti"));
            }
            else if (library.ScansCompleted > 0)
            {
                Set(IdleText, "Qui non c'è ancora musica");
                Set(IdleDetail, "Scegli la cartella in cui la tieni, oppure trascinala qui");
            }
        }

        // ---- Rotella e trascinamento

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            if (BodyPart.IsMouseOver) return;
            Player.Volume = Math.Max(0, Math.Min(1, Player.Volume + (e.Delta > 0 ? 0.04 : -0.04)));
            e.Handled = true;
        }

        protected override void OnDragOver(DragEventArgs e)
        {
            e.Effects = TrackDrag.Current != null && TrackDrag.Current.Source != _queue || TrackDrag.Current == null && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        protected override void OnDrop(DragEventArgs e)
        {
            e.Handled = true;
            if (TrackDrag.Current is TrackDrag drag) { if (drag.Source != _queue) _shell.Enqueue(drag.Tracks); }
            else if (e.Data.GetData(DataFormats.FileDrop) is string[] files) _frame.Import(files, enqueue: _queue?.IsVisible == true && Player.Current != null);
        }
    }
}
