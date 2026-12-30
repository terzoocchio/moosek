using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Moosek.Audio;
using Moosek.Library;
using Moosek.Online;
using Moosek.Playback;
using Moosek.Tags;
using Track = Moosek.Library.Track;

namespace Moosek.UI
{
    /// <summary>La Copertina: il brano in ascolto, i comandi, il testo e la coda. Tutto il colore di Moosek sta qui.</summary>
    internal sealed class SleeveView : Panel
    {
        public const int LyricsStep = 500;
        private readonly Shell _shell;
        private readonly DispatcherTimer _clock = new DispatcherTimer();
        private readonly LyricsView _lyrics = new LyricsView { Margin = new Thickness(24, 4, 24, 0) };
        private readonly TrackList _queue;
        private readonly Image _oldCover = new Image(), _newCover = new Image();
        private readonly Antlers _sign = new Antlers { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Width = 190, Height = 130 }, _idleSign = new Antlers { Width = 190, Height = 130 };
        private readonly Panel _cover = new Panel { ClipToBounds = true, Background = Brushes.Transparent };
        private readonly TextBlock _title = Kit.Text("", 22, strong: true, wrap: true), _elapsed = Kit.Text("0:00", 12.5, "Dim"), _total = Kit.Text("", 12.5, "Dim"), _sleep = Kit.Text("", 13, strong: true);
        private readonly TextBlock _idleText = Kit.Text("", 22, strong: true, wrap: true), _idleDetail = Kit.Text("", 14, "Dim", wrap: true);
        private readonly Button _artist, _find, _heart, _play, _shuffle, _repeat, _mute, _options, _idleButton;
        private readonly RadioButton _lyricsTab, _queueTab;
        private readonly WaveBar _wave = new WaveBar { Height = 44 };
        private readonly LineSlider _volume = new LineSlider(0, 1, 0.05, vertical: false, "Volume") { MinWidth = 40, MaxWidth = 90 };
        private readonly StackPanel _idle = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(32, 0) };
        private readonly DockPanel _body = new DockPanel();
        private Track? _shown;
        private CancellationTokenSource _work = new CancellationTokenSource();
        private string _coverKey = "", _lyricsFor = "";
        private DateTime _lively;
        private double _volumeBeforeMute = 0.5;
        private bool _anyCover;
        private Motion? _fading;

        private Player Player => _shell.Player;
        private PlayQueue Queue => _shell.Player.Queue;
        private Settings Settings => _shell.Settings;
        private bool ShowsLyrics => _lyricsTab.IsChecked == true;

        public SleeveView(Shell shell)
        {
            _shell = shell;
            ClipToBounds = true;
            this.Tint(BackgroundProperty, "Ground");

            // Copertina, che è anche la maniglia della finestra
            foreach (var image in new[] { _oldCover, _newCover }) RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);
            _find = Kit.Button("QuietButton", null, "Cerca la copertina", "", () => _ = SearchCover());
            _find.HorizontalAlignment = HorizontalAlignment.Center;
            _find.VerticalAlignment = VerticalAlignment.Bottom;
            _find.Margin = new Thickness(0, 0, 0, 16);
            _cover.Fill(_sign.Tint(Antlers.ForegroundProperty, "Ink"), _oldCover, _newCover, _find);
            _cover.PointerPressed += (s, e) => { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) (TopLevel.GetTopLevel(this) as Window)?.BeginMoveDrag(e); };

            // Titolo, artista, preferiti
            _title.MaxLines = 2;
            _title.LineHeight = 27;
            _title.Cursor = new Cursor(StandardCursorType.Hand);
            _title.Tapped += (s, e) => { if (_shown?.AlbumGroup != null) _shell.OpenAlbumOf(_shown); };
            _artist = Kit.Link("", 15, () => { if (_shown != null) _shell.OpenArtistOf(_shown); }).At(0, 2);
            _heart = Kit.Button("IconButton", "Heart", null, "Aggiungi ai preferiti (⌘D)", ToggleFavorite).At(8, -4, -8, -4);
            _heart.VerticalAlignment = VerticalAlignment.Top;
            var info = new DockPanel { Margin = new Thickness(24, 18, 24, 0) }.Fill(_heart.Dock(Dock.Right), new StackPanel().Fill(_title, _artist));

            // Forma d'onda e tempi
            _wave.Sought += seconds => Player.Seek(TimeSpan.FromSeconds(seconds));
            foreach (var time in new[] { _elapsed, _total }) time.FontFeatures = new FontFeatureCollection { FontFeature.Parse("tnum") };
            var times = new DockPanel { Margin = new Thickness(0, 6, 0, 0), LastChildFill = false }.Fill(_elapsed.Dock(Dock.Left), _total.Dock(Dock.Right));
            var wave = new StackPanel { Margin = new Thickness(24, 18, 24, 0) }.Fill(_wave, times);

            // Comandi
            _shuffle = Kit.Button("IconButton", "Shuffle", null, "Ordine casuale", () => { _shell.SetShuffle(!Queue.Shuffle); ShowState(); });
            _repeat = Kit.Button("IconButton", "Repeat", null, "Ripeti tutto", () => { _shell.CycleRepeat(); ShowState(); });
            foreach (var toggle in new[] { _shuffle, _repeat }) toggle.Classes.Add("toggle");
            var previous = Kit.Button("IconButton", null, null, "Brano precedente (⌘←)", Player.Previous);
            var next = Kit.Button("IconButton", null, null, "Brano successivo (⌘→)", Player.Next);
            foreach (var (button, icon) in new[] { (previous, "Previous"), (next, "Next") }) { button.Content = new Glyph(icon, 22); button.HorizontalAlignment = HorizontalAlignment.Center; }
            _play = new Button { Theme = Kit.Look("PlayButton"), Content = new Glyph("Play", 22) };
            _play.Click += (s, e) => PlayOrStart();
            var controls = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,*,Auto"), Margin = new Thickness(16, 8, 16, 0) }
                .Fill(_shuffle.Cell(0, 0), previous.Cell(0, 1), _play.Cell(0, 2), next.Cell(0, 3), _repeat.Cell(0, 4));

            // Testo, coda, opzioni di ascolto, volume
            _lyricsTab = Tab("Testo", "testo");
            _queueTab = Tab("Coda", "coda").At(18);
            _options = Kit.Button("IconButton", "Options", null, "Opzioni di ascolto", () => Menus.Open(Menus.ForListening(_shell), _options!, below: true));
            ((StackPanel)_options.Content!).Children.Add(_sleep.At(4));
            _mute = Kit.Button("IconButton", "VolumeHigh", null, "Silenzia", ToggleMute).At(0, 0, 4);
            _volume.Moved += value => Player.Volume = value;
            _volume.VerticalAlignment = VerticalAlignment.Center;
            Kit.Hint(_volume, "Volume (⌘↑, ⌘↓)");
            var tabs = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto,Auto,84"), Height = 36, Margin = new Thickness(24, 10, 24, 6) }
                .Fill(_lyricsTab.Cell(0, 0), _queueTab.Cell(0, 1), _options.Cell(0, 3), _mute.Cell(0, 4), _volume.Cell(0, 5));

            _queue = new TrackList(shell, RowKind.Queue)
            {
                RemoveLabel = "Togli dalla coda", Activated = row => Player.JumpTo(row.Queued!), Removed = rows => _shell.RemoveFromQueue(rows.Select(r => r.Queued!).ToList()),
                Reordered = (rows, before) => _shell.MoveInQueue(rows.Select(r => r.Queued!).ToList(), before?.Queued)
            };
            _lyrics.Chosen += time => { Player.Seek(time); if (!Player.IsPlaying) Player.Play(); };
            _lyrics.ContextRequested += (s, e) => { if (!_lyrics.IsSynced) return; Menus.Open(LyricsMenu(), _lyrics, below: false); e.Handled = true; };

            _body.Fill(_cover.Dock(Dock.Top), info.Dock(Dock.Top), wave.Dock(Dock.Top), controls.Dock(Dock.Top), tabs.Dock(Dock.Top), new Panel().Fill(_lyrics, _queue));
            Children.Add(_body);

            // Quando non c'è nulla in ascolto: il cartello
            foreach (var text in new[] { _idleText, _idleDetail }) text.TextAlignment = TextAlignment.Center;
            _idleButton = Kit.Button("PillButton", null, "Riproduci a caso", "", StartFromIdle).At(0, 20);
            _idleButton.HorizontalAlignment = HorizontalAlignment.Center;
            Children.Add(_idle.Fill(_idleSign.Tint(Antlers.ForegroundProperty, "Ink"), _idleText.At(0, 28), _idleDetail.At(0, 6), _idleButton));

            _clock.Tick += (s, e) => Tick();
            _shell.Core.Playlists.Changed += ShowFavorite;
            _shell.OptionsChanged += () => { ShowFavorite(); FillQueue(); };
            Player.TrackChanged += OnTrackChanged;
            Player.StateChanged += OnStateChanged;
            Player.Sought += () => { _lively = DateTime.UtcNow.AddSeconds(1); Tick(); };
            Queue.Changed += FillQueue;
            _shell.Core.Analysis.Growing += (path, shape) => { if (_shown?.Path == path) _wave.Show(shape); };
            _shell.Core.Analysis.Ready += ShowWave;
            _shell.Core.Sleep.Changed += ShowSleep;
            _shell.Library.Changed += ShowIdle;
            _shell.Library.ScanProgress += ShowIdle;

            (Settings.Panel == "coda" ? _queueTab : _lyricsTab).IsChecked = true;
            ShowBody();
            ShowSleep();
            ShowState();
            OnTrackChanged();
        }

        private RadioButton Tab(string text, string panel)
        {
            var tab = new RadioButton { Theme = Kit.Look("TextTab"), GroupName = "Corpo", Content = text, FontSize = 15, VerticalAlignment = VerticalAlignment.Center };
            tab.Click += (s, e) => { Settings.Panel = panel; ShowBody(); };
            return tab;
        }

        /// <summary>La copertina è quadrata, ma su una finestra bassa lascia posto al testo.</summary>
        protected override Size MeasureOverride(Size available)
        {
            double width = double.IsInfinity(available.Width) ? 340 : available.Width, height = double.IsInfinity(available.Height) ? 760 : available.Height;
            _cover.Height = Math.Max(120, Math.Min(width, height - 400));
            _cover.Width = width;
            return base.MeasureOverride(available);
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
            if (track == null) { _coverKey = ""; _oldCover.Source = _newCover.Source = null; return; }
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
            _title.Text = _shown!.DisplayTitle;
            Kit.Say(_artist, _shown.DisplayArtist);
            _artist.IsEnabled = _shown.KnownArtist.Length > 0;
            ShowFavorite();
        }

        public void ToggleFavorite() { if (_shown != null) _shell.ToggleFavorite(new[] { _shown }); }

        private static void Icon(Button button, string name) { if (button.Content is Panel panel) ((Glyph)panel.Children[0]).Icon = name; else ((Glyph)button.Content!).Icon = name; }

        private void ShowFavorite()
        {
            bool loved = _shown != null && _shell.IsFavorite(_shown);
            Icon(_heart, loved ? "HeartFull" : "Heart");
            Kit.Hint(_heart, loved ? "Togli dai preferiti (⌘D)" : "Aggiungi ai preferiti (⌘D)");
        }

        private void OnTrackEdited(object? sender, PropertyChangedEventArgs e)
        {
            if (sender != _shown || e.PropertyName == nameof(Track.IsCurrent)) return;
            ShowTexts();
            _ = LoadCover();
        }

        private void SetColors(SleeveColors? colors)
        {
            Settings.SleeveColors = colors?.ToString() ?? "";
            Tints.SetSleeve(colors ?? SleeveColors.Idle);
        }

        /// <summary>Non segue il brano ma l'immagine: se il brano dopo ha la stessa copertina, quella che si sta leggendo va bene anche per lui.</summary>
        private async Task LoadCover()
        {
            var source = CoverStore.SourceFor(_shown!);
            string key = source == null ? "" : source.Path + "|" + source.Cover + "|" + source.CoverFile + "|" + source.Modified;
            if (key == _coverKey && key.Length > 0) return;
            _coverKey = key;
            Bitmap? image = null;
            SleeveColors? colors = null;
            if (source != null)
            {
                int pixels = (int)Math.Ceiling(480 * (TopLevel.GetTopLevel(this)?.RenderScaling ?? 2)); // quanto basta alla Copertina più larga
                (image, colors) = await Task.Run<(Bitmap?, SleeveColors?)>(() =>
                {
                    var bytes = _shell.Core.Covers.Original(source);
                    var decoded = bytes == null ? null : CoverStore.Decode(bytes, pixels);
                    return decoded == null ? (null, null) : (decoded, Palette.FromCover(decoded));
                });
                if (key != _coverKey || _shown == null) return;
            }
            var track = _shown!;
            _find.IsVisible = image == null && track.AlbumGroup != null;
            _sign.IsVisible = image == null;
            SetColors(colors ?? Palette.ForSign(track.AlbumKey.Length > 0 ? track.AlbumKey : track.ArtistKey.Length > 0 ? track.ArtistKey : track.Folder));
            bool first = !_anyCover;
            _anyCover = true;
            _fading?.Stop();
            _oldCover.Source = _newCover.Source;
            _oldCover.Stretch = _newCover.Stretch;
            _newCover.Source = image;
            // Quasi quadrata: riempie, tagliando un filo ai lati. Molto diversa: si vede intera.
            if (image != null) _newCover.Stretch = Math.Abs(Math.Log(image.Size.Width / image.Size.Height)) < 0.24 ? Stretch.UniformToFill : Stretch.Uniform;
            if (first) { _oldCover.Source = null; _newCover.Opacity = 1; return; } // appena aperto si mostra e basta
            _fading = Motion.Run(380, t => { _newCover.Opacity = t; _oldCover.Opacity = image == null ? 1 - t : 1; }, () => _oldCover.Source = null);
        }

        /// <summary>Trova e mette la copertina dell'album in ascolto. Se la proposta non è sicura, si apre la scelta.</summary>
        private async Task SearchCover()
        {
            var album = _shown?.AlbumGroup;
            if (album == null) return;
            var label = (TextBlock)((StackPanel)_find.Content!).Children[0];
            _find.IsEnabled = false;
            label.Text = "Cerco la copertina";
            try
            {
                var found = await _shell.Core.Finder.Covers(album.Artist, album.Title, CancellationToken.None);
                if (found.Count == 0 || !found[0].IsSafe) { _shell.Edit(album.Tracks, search: true); return; }
                var image = await _shell.Core.Finder.DownloadImage(found[0].CoverUrl, CancellationToken.None);
                if (image == null) _shell.Edit(album.Tracks, search: true);
                else await AlbumCovers.Save(_shell, album.Tracks, image, "Copertina aggiunta: " + album.Title);
            }
            catch (OnlineException e) { _shell.Stage.Notify(new Notice { Text = e.Message, IsError = true }); }
            finally { _find.IsEnabled = true; label.Text = "Cerca la copertina"; }
        }

        // ---- Forma d'onda

        private async Task LoadWave(Track track, CancellationToken cancel)
        {
            _wave.Show(null); // i punti funzionano lo stesso da cursore
            var known = await Task.Run(() => _shell.Core.Analysis.Find(track.Path));
            if (!cancel.IsCancellationRequested && known != null) ShowWave(track.Path, known);
        }

        private void ShowWave(string path, Analysis found)
        {
            if (_shown?.Path != path) return;
            _wave.Show(found.Shape);
            Player.SetRealDuration(_shown, found.Duration);
            Tick();
        }

        // ---- Testo e coda

        private void ShowBody()
        {
            bool lyrics = ShowsLyrics;
            _lyrics.IsVisible = lyrics;
            _queue.IsVisible = !lyrics;
            if (lyrics) { _ = LoadLyrics(); Tick(); } else FillQueue();
        }

        private void FillQueue()
        {
            if (!_queue.IsVisible) return;
            var rows = new List<Row>();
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
            var before = new HashSet<object?>(_queue.Rows.OfType<TrackRow>().Select(r => r.Queued));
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
            catch (OnlineException e) { if (!cancel.IsCancellationRequested) _lyrics.ShowMessage(e.Message, "Riprova", () => _ = LoadLyrics(true)); }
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
            menu.Items.Add(Menus.Item("Anticipa il testo", null, () => ShiftLyrics(LyricsStep), "⇧⌘←"));
            menu.Items.Add(Menus.Item("Ritarda il testo", null, () => ShiftLyrics(-LyricsStep), "⇧⌘→"));
            if (_shown != null && _shell.Library.Overrides.LyricsLead(_shown.Path) != 0) menu.Items.Add(Menus.Item("Rimetti il testo com'era", "Undo", () => ShiftLyrics(null)));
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
        public void PlayOrStart() { if (Player.Current == null) StartFromIdle(); else Player.Toggle(); }

        private void StartFromIdle()
        {
            var tracks = _shell.Library.Tracks;
            if (tracks.Count > 0) _shell.PlayShuffled(tracks, "Tutti i brani"); else _shell.AddFolder();
        }

        public void ToggleMute()
        {
            if (Player.Volume > 0) { _volumeBeforeMute = Player.Volume; Player.Volume = 0; } else Player.Volume = _volumeBeforeMute;
        }

        private void OnStateChanged()
        {
            ShowState();
            PlayingBars.SetPlaying(Player.IsPlaying);
            if (Player.IsPlaying || DateTime.UtcNow < _lively) Tick();
        }

        private void ShowState()
        {
            bool playing = Player.IsPlaying;
            Icon(_play, playing ? "Pause" : "Play");
            Kit.Hint(_play, playing ? "Pausa (Spazio)" : "Riproduci (Spazio)");
            _shuffle.Classes.Set("on", Queue.Shuffle);
            Kit.Hint(_shuffle, Queue.Shuffle ? "Torna all'ordine normale" : "Ordine casuale");
            _repeat.Classes.Set("on", Queue.Repeat != RepeatMode.None);
            Icon(_repeat, Queue.Repeat == RepeatMode.One ? "RepeatOnce" : "Repeat");
            Kit.Hint(_repeat, Queue.Repeat == RepeatMode.None ? "Ripeti tutto" : Queue.Repeat == RepeatMode.All ? "Ripeti questo brano" : "Non ripetere");
            _volume.Value = Player.Volume;
            Icon(_mute, Player.Volume <= 0 ? "VolumeOff" : Player.Volume < 0.5 ? "VolumeLow" : "VolumeHigh");
            Kit.Hint(_mute, Player.Volume <= 0 ? "Riattiva l'audio" : "Silenzia");
        }

        /// <summary>Se la musica si fermerà da sola, al posto delle opzioni c'è la luna, con i minuti che mancano.</summary>
        private void ShowSleep()
        {
            var sleep = _shell.Core.Sleep;
            bool counts = sleep.MinutesLeft > 0;
            Icon(_options, sleep.IsOn ? "Moon" : "Options");
            _sleep.Text = counts ? sleep.MinutesLeft + "′" : "";
            _sleep.IsVisible = counts;
            _options.Width = counts ? 62 : 36;
            Kit.Hint(_options, sleep.IsOn ? Menus.WhenItStops(_shell) : "Opzioni di ascolto");
        }

        private void Tick()
        {
            if (_shown == null) { _clock.Stop(); return; }
            var position = Player.Position;
            var duration = Player.Duration;
            _wave.Set(position.TotalSeconds, Math.Max(1, duration.TotalSeconds));
            Set(_elapsed, Text.Duration(position));
            Set(_total, duration > TimeSpan.Zero ? Text.Duration(duration) : "");
            var next = ShowsLyrics ? _lyrics.Follow(position) : null;
            bool running = (Player.IsPlaying || DateTime.UtcNow < _lively) && (TopLevel.GetTopLevel(this) as Window)?.WindowState != WindowState.Minimized;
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
            _idle.IsVisible = idle;
            _body.IsVisible = !idle;
            if (!idle) return;
            var library = _shell.Library;
            if (library.IsLoaded && Tints.Colors != SleeveColors.Idle) SetColors(null); // prima potrebbe ancora tornare il disco dell'altra volta
            int count = library.Tracks.Count;
            bool ready = library.IsLoaded && (count > 0 || library.ScansCompleted > 0);
            _idleButton.Opacity = ready ? 1 : 0;
            _idleButton.IsEnabled = ready;
            ((TextBlock)((StackPanel)_idleButton.Content!).Children[0]).Text = count > 0 ? "Riproduci a caso" : "Scegli una cartella";
            if (library.IsScanning && library.ScanTotal > 200)
            {
                _idleSign.Grow(library.ScanDone / (double)library.ScanTotal);
                Set(_idleText, "Leggo la tua musica");
                Set(_idleDetail, $"{library.ScanDone.ToString("N0", Text.Italian)} brani di {library.ScanTotal.ToString("N0", Text.Italian)}");
                return;
            }
            _idleSign.Grow(1);
            if (count > 0)
            {
                Set(_idleText, Text.Count(count, "brano", "brani"));
                Set(_idleDetail, Text.Count(library.Catalog.Albums.Count, "album", "album") + ", " + Text.Count(library.Catalog.Artists.Count, "artista", "artisti"));
            }
            else if (library.ScansCompleted > 0)
            {
                Set(_idleText, "Qui non c'è ancora musica");
                Set(_idleDetail, "Scegli la cartella in cui la tieni, oppure trascinala qui");
            }
        }

        /// <summary>Con la rotella sopra i comandi si cambia il volume.</summary>
        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e);
            if (e.Handled || _lyrics.IsPointerOver || _queue.IsPointerOver || e.Delta.Y == 0) return;
            Player.Volume = Math.Max(0, Math.Min(1, Player.Volume + e.Delta.Y * 0.04));
            e.Handled = true;
        }
    }
}
