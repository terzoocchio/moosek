using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Selection;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Moosek.Library;
using Moosek.Playback;
using Track = Moosek.Library.Track;

namespace Moosek.UI
{
    /// <summary>Una riga di un elenco: un brano, oppure un'intestazione.</summary>
    internal abstract class Row { }

    internal sealed class TrackRow : Row
    {
        public Track Track { get; }
        /// <summary>Il posto nella coda, se l'elenco è la coda.</summary>
        public QueueItem? Queued { get; }
        /// <summary>Il posto nel file, se l'elenco è una playlist.</summary>
        public int Position { get; set; }
        public string Number { get; set; } = "";
        /// <summary>Nella pagina dell'album l'artista si ripete solo se cambia da un brano all'altro.</summary>
        public string Artist { get; set; } = "";
        public TrackRow(Track track, QueueItem? queued = null) { Track = track; Queued = queued; }
        public override string ToString() => Track.Label; // lo leggono i lettori di schermo
    }

    internal sealed class HeadingRow : Row
    {
        public string Text = "", Detail = "";
        public string? Action;
        public Action? Run;
        public override string ToString() => Text;
    }

    /// <summary>Un album dentro la pagina dell'artista.</summary>
    internal sealed class AlbumRow : Row
    {
        public readonly Album Album;
        public readonly string Detail;
        public AlbumRow(Album album, string detail) { Album = album; Detail = detail; }
        public override string ToString() => Album.Title;
    }

    /// <summary>Un elemento libero in cima a un elenco, che scorre via con lui: la testata dell'album.</summary>
    internal sealed class ElementRow : Row
    {
        public readonly Control Element;
        public ElementRow(Control element) => Element = element;
        public override string ToString() => "";
    }

    internal enum RowKind { Song, Album, Queue }
    internal enum RowSlot { Art, Title, Sub, Album, Time, More }

    /// <summary>Dispone i pezzi di una riga. Le colonne dipendono soltanto dalla larghezza, quindi righe e intestazione risultano allineate.</summary>
    internal sealed class RowPanel : Panel
    {
        private const double Edge = 8, ArtSize = 40, TimeWidth = 58, MoreWidth = 40, AlbumFrom = 560;
        private readonly List<(Control Control, RowSlot Slot)> _parts = new List<(Control, RowSlot)>();
        private readonly bool _album, _time;
        public RowPanel(double height, bool album, bool time) { Height = height; _album = album; _time = time; }

        public void Put(RowSlot slot, Control control) { _parts.Add((control, slot)); Children.Add(control); }

        public static double TextLeft => Edge + ArtSize + 12;
        private double Right(double width) => width - Edge - MoreWidth - (_time ? TimeWidth : 0);
        private bool ShowsAlbum(double width) => _album && width >= AlbumFrom;
        private double AlbumLeft(double width) => TextLeft + Math.Round((Right(width) - TextLeft) * 0.6);
        private double Room(RowSlot slot, double width) => Math.Max(0, slot switch
        {
            RowSlot.Art => ArtSize,
            RowSlot.Time => _time ? TimeWidth : 0,
            RowSlot.More => MoreWidth,
            RowSlot.Album => ShowsAlbum(width) ? Right(width) - AlbumLeft(width) - 12 : 0,
            _ => (ShowsAlbum(width) ? AlbumLeft(width) - 20 : Right(width) - 8) - TextLeft
        });

        protected override Size MeasureOverride(Size available)
        {
            double width = double.IsInfinity(available.Width) ? 600 : available.Width;
            foreach (var (control, slot) in _parts) control.Measure(new Size(Room(slot, width), Height));
            return new Size(width, Height);
        }

        protected override Size ArrangeOverride(Size size)
        {
            double width = size.Width, middle = size.Height / 2, title = 0, sub = 0;
            foreach (var (control, slot) in _parts)
                if (slot == RowSlot.Title) title = control.DesiredSize.Height; else if (slot == RowSlot.Sub && control.IsVisible) sub = control.DesiredSize.Height;
            double top = Math.Round(middle - (title + sub) / 2);
            foreach (var (control, slot) in _parts)
            {
                double room = Room(slot, width), w = Math.Min(room, control.DesiredSize.Width), h = control.DesiredSize.Height, center = Math.Round(middle - h / 2);
                control.Arrange(slot switch
                {
                    RowSlot.Art => new Rect(Edge, middle - ArtSize / 2, ArtSize, ArtSize),
                    RowSlot.Title => new Rect(TextLeft, top, w, h),
                    RowSlot.Sub => new Rect(TextLeft, top + title, w, h),
                    RowSlot.Album => new Rect(AlbumLeft(width), center, w, room == 0 ? 0 : h),
                    RowSlot.Time => new Rect(Right(width) + room - w, center, w, h),
                    _ => new Rect(width - Edge - MoreWidth, center, MoreWidth, h)
                });
            }
            return size;
        }
    }

    /// <summary>Ciò che si vede di una riga. Scorrendo passa da un brano all'altro senza essere ricreato.</summary>
    internal sealed class RowView : Decorator
    {
        private readonly TrackList _list;
        private TrackFace? _face;

        public RowView(TrackList list) => _list = list;

        protected override void OnDataContextChanged(EventArgs e)
        {
            base.OnDataContextChanged(e);
            if (DataContext is TrackRow track)
            {
                _face ??= new TrackFace(_list);
                if (Child != _face) Child = _face;
                _face.Show(track);
                return;
            }
            _face?.Show(null);
            switch (DataContext)
            {
                case HeadingRow heading: Child = Heading(heading); break;
                case AlbumRow album: Child = AlbumHeading(album); break;
                case ElementRow element:
                    if (element.Element.Parent is Decorator old && old != this) old.Child = null;
                    Child = element.Element;
                    break;
                default: Child = null; break;
            }
        }

        private Control Heading(HeadingRow row)
        {
            var panel = new DockPanel { Margin = new Thickness(8, ReferenceEquals(_list.Rows.FirstOrDefault(), row) ? 6 : 20, 8, 6) };
            if (row.Action != null) panel.Children.Add(Kit.Link(row.Action, 13, () => row.Run?.Invoke()).With(l => l.VerticalAlignment = VerticalAlignment.Bottom).Dock(Dock.Right));
            panel.Children.Add(Kit.Text(row.Text, 16, strong: true).With(t => t.MaxWidth = 420).Dock(Dock.Left));
            panel.Children.Add(Kit.Text(row.Detail, 13, "Dim").At(8, 0, 0, 1).With(d => d.VerticalAlignment = VerticalAlignment.Bottom));
            return panel;
        }

        private Control AlbumHeading(AlbumRow row)
        {
            var cover = new Button { Theme = Kit.Look("ChoiceButton"), Content = new CoverImage(64) { Source = row.Album }, Cursor = new Cursor(StandardCursorType.Hand) };
            cover.Classes.Add("cover");
            Kit.Hint(cover, "Apri l'album");
            cover.Click += (s, e) => _list.Shell.Stage.OpenAlbum(row.Album);
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0) }.Fill(Kit.Text(row.Album.Title, 17, strong: true), Kit.Text(row.Detail, 13, "Dim"));
            var play = Kit.Button("QuietButton", "Play", null, "Riproduci l'album", () => _list.Shell.PlayInOrder(row.Album.Tracks, row.Album.Title));
            play.VerticalAlignment = VerticalAlignment.Center;
            return new DockPanel { Margin = new Thickness(8, 18, 8, 8) }.Fill(cover.Dock(Dock.Left), play.Dock(Dock.Right), texts);
        }

        /// <summary>I pezzi di un brano: copertina o numero, titolo, artista, album, durata.</summary>
        private sealed class TrackFace : Decorator
        {
            private readonly TrackList _list;
            private readonly RowKind _kind;
            private readonly CoverImage? _cover;
            private readonly TextBlock _title = Kit.Text("", 14.5), _sub = Kit.Text("", 13, "Dim"), _album = Kit.Text("", 13, "Dim"), _time = Kit.Text("", 13, "Dim"), _number = Kit.Text("", 13, "Dim");
            private readonly Panel _now = new Panel();
            private readonly Button _play, _more;
            private ListBoxItem? _item;
            private TrackRow? _row;
            private IDisposable? _color, _selected;

            public TrackFace(TrackList list)
            {
                _list = list;
                _kind = list.Kind;
                var panel = new RowPanel(_kind == RowKind.Song ? 52 : _kind == RowKind.Album ? 44 : 50, _kind == RowKind.Song, _kind != RowKind.Queue);
                var art = new Panel();
                if (_kind == RowKind.Album) { _number.HorizontalAlignment = HorizontalAlignment.Center; _number.VerticalAlignment = VerticalAlignment.Center; art.Children.Add(_number); }
                else art.Children.Add(_cover = new CoverImage());
                if (_kind == RowKind.Song) _now.Tint(Panel.BackgroundProperty, "Button");
                _now.Children.Add(new PlayingBars().Tint(PlayingBars.ForegroundProperty, _kind == RowKind.Song ? "ButtonInk" : "Accent"));
                art.Children.Add(_now);
                _play = new Button { Theme = Kit.Look("PlayButton"), Width = 30, Height = 30, Focusable = false, Content = new Glyph("Play", 13), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                Kit.Hint(_play, "Riproduci");
                _play.Click += (s, e) => { if (_row != null) _list.Activate(_row); };
                art.Children.Add(_play);
                panel.Put(RowSlot.Art, art);
                _title.FontWeight = FontWeight.Medium;
                panel.Put(RowSlot.Title, _title);
                panel.Put(RowSlot.Sub, _sub);
                if (_kind == RowKind.Song) panel.Put(RowSlot.Album, _album);
                if (_kind != RowKind.Queue)
                {
                    panel.Put(RowSlot.Time, _time);
                    Link(_sub, () => _list.Shell.OpenArtistOf(_row!.Track));
                    Link(_album, () => _list.Shell.OpenAlbumOf(_row!.Track));
                }
                _more = Kit.Button("IconButton", _kind == RowKind.Queue ? "Close" : "More", null, _kind == RowKind.Queue ? "Togli dalla coda (⌫)" : "Altre azioni", () => { if (_row != null) _list.More(_row, _more!); });
                _more.Focusable = false;
                if (_kind == RowKind.Queue) _more.Content = new Glyph("Close", 14);
                panel.Put(RowSlot.More, _more);
                Child = panel;
            }

            /// <summary>Testo che porta altrove: si sottolinea sotto il puntatore.</summary>
            private static void Link(TextBlock text, Action open)
            {
                text.PointerEntered += (s, e) => { text.TextDecorations = TextDecorations.Underline; text.Cursor = new Cursor(StandardCursorType.Hand); };
                text.PointerExited += (s, e) => text.TextDecorations = null;
                text.Tapped += (s, e) => { if (e.KeyModifiers == KeyModifiers.None) open(); };
            }

            protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
            {
                base.OnAttachedToVisualTree(e);
                _item = this.FindAncestorOfType<ListBoxItem>();
                if (_item != null)
                {
                    _item.PointerEntered += OnHover;
                    _item.PointerExited += OnHover;
                    _selected = _item.GetObservable(ListBoxItem.IsSelectedProperty).Subscribe(new Watcher(() => Hover(_item?.IsPointerOver == true)));
                }
                Listen(true);
                Fill();
            }

            protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
            {
                base.OnDetachedFromVisualTree(e);
                if (_item != null) { _item.PointerEntered -= OnHover; _item.PointerExited -= OnHover; }
                _selected?.Dispose();
                _item = null;
                Listen(false);
            }

            public void Show(TrackRow? row)
            {
                Listen(false);
                _row = row;
                Listen(this.GetVisualRoot() != null);
                if (row != null) Fill();
            }

            private Track? _heard;
            private void Listen(bool on)
            {
                if (_heard != null) _heard.PropertyChanged -= OnTrack;
                _heard = on ? _row?.Track : null;
                if (_heard != null) _heard.PropertyChanged += OnTrack;
            }

            private void OnTrack(object? sender, PropertyChangedEventArgs e) => Fill();
            private void OnHover(object? sender, PointerEventArgs e) => Hover(e.RoutedEvent == PointerEnteredEvent);

            private void Fill()
            {
                if (_row == null) return;
                var track = _row.Track;
                bool current = track.IsCurrent && _kind != RowKind.Queue;
                if (_cover != null) _cover.Source = track;
                _title.Text = track.DisplayTitle;
                _title.FontWeight = current ? FontWeight.SemiBold : FontWeight.Medium;
                _color?.Dispose();
                _color = _title.Bind(TextBlock.ForegroundProperty, _title.GetResourceObservable(current ? "Accent" : track.Unreadable ? "Faint" : "Ink"));
                _sub.Text = _kind == RowKind.Album ? _row.Artist : track.DisplayArtist;
                _sub.IsVisible = _sub.Text.Length > 0;
                _album.Text = track.Album;
                _time.Text = track.DurationText;
                _number.Text = _row.Number;
                Hover(_item?.IsPointerOver == true);
            }

            private void Hover(bool over)
            {
                bool current = _row?.Track.IsCurrent == true && _kind != RowKind.Queue;
                _play.IsVisible = over;
                _more.Opacity = over || _item?.IsSelected == true && _kind != RowKind.Queue ? 1 : 0;
                _now.IsVisible = current && (!over || _kind == RowKind.Song);
                _number.IsVisible = !over && !current;
            }
        }
    }

    internal sealed class Watcher : IObserver<bool>
    {
        private readonly Action _changed;
        public Watcher(Action changed) => _changed = changed;
        public void OnNext(bool value) => _changed();
        public void OnCompleted() { }
        public void OnError(Exception error) { }
    }

    /// <summary>
    /// L'elenco di brani, uguale ovunque: libreria, album, artista, playlist, ricerca, coda. Doppio clic o Invio suona,
    /// il tasto destro apre il menu, Opzione con le frecce riordina.
    /// </summary>
    internal sealed class TrackList : ListBox
    {
        protected override Type StyleKeyOverride => typeof(ListBox);

        public TrackList(Shell shell, RowKind kind)
        {
            Shell = shell;
            Kind = kind;
            SelectionMode = SelectionMode.Multiple;
            Padding = new Thickness(16, 0, 7, 16);
            ItemTemplate = new FuncDataTemplate<Row>((row, names) => new RowView(this), supportsRecycling: true);
            DoubleTapped += (s, e) => { if (!InButton(e.Source) && RowAt(e.Source) is TrackRow row) { Activate(row); e.Handled = true; } };
            ContextRequested += OnContext;
            AddHandler(KeyDownEvent, OnKeys, RoutingStrategies.Tunnel);
        }

        public Shell Shell { get; }
        public RowKind Kind { get; }
        /// <summary>Il nome di ciò che si sta guardando; diventa l'origine della coda.</summary>
        public string ContextName { get; set; } = "";
        public IReadOnlyList<Row> Rows { get; private set; } = Array.Empty<Row>();
        /// <summary>Si è scelto un brano. Se nessuno risponde, si suona l'elenco a partire da lì.</summary>
        public Action<TrackRow>? Activated { get; set; }
        /// <summary>Con Canc o dal menu. Se è nullo, l'elenco non si può accorciare.</summary>
        public Action<IReadOnlyList<TrackRow>>? Removed { get; set; }
        public string RemoveLabel { get; set; } = "Togli dalla playlist";
        /// <summary>Le righe vanno prima di questa, o in fondo se è nulla. Se è nullo, l'elenco non si riordina.</summary>
        public Action<IReadOnlyList<TrackRow>, TrackRow?>? Reordered { get; set; }

        public IReadOnlyList<TrackRow> SelectedRows
        {
            get
            {
                var chosen = new HashSet<object>((SelectedItems ?? Array.Empty<object>()).OfType<TrackRow>());
                return chosen.Count == 0 ? Array.Empty<TrackRow>() : Rows.OfType<TrackRow>().Where(chosen.Contains).ToList(); // nell'ordine in cui si vedono
            }
        }
        public IReadOnlyList<Track> SelectedTracks => SelectedRows.Select(r => r.Track).ToList();

        /// <summary>Sostituisce il contenuto. Selezione, fuoco e punto di lettura restano dove possono.</summary>
        public void Show(IReadOnlyList<Row> rows, bool fromTop = false)
        {
            var selected = fromTop ? new HashSet<object>() : new HashSet<object>(SelectedRows.Select(KeyOf));
            var scroll = Scroll as ScrollViewer;
            var offset = fromTop ? default : scroll?.Offset ?? default;
            bool focused = IsKeyboardFocusWithin && !(TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox);
            Rows = rows;
            ItemsSource = rows;
            if (selected.Count > 0)
            {
                using (Selection.BatchUpdate()) for (int i = 0; i < rows.Count; i++) if (rows[i] is TrackRow row && selected.Contains(KeyOf(row))) Selection.Select(i);
            }
            if (scroll == null) return;
            scroll.Offset = offset;
            Dispatcher.UIThread.Post(() => { if (Rows != rows) return; scroll.Offset = offset; if (focused) (ContainerFromIndex(SelectedIndex) ?? this).Focus(); }, DispatcherPriority.Loaded);
        }

        private static object KeyOf(TrackRow row) => (object?)row.Queued ?? row.Track;

        /// <summary>Porta in vista un brano e lo seleziona.</summary>
        public bool Reveal(Track track)
        {
            int index = Rows.ToList().FindIndex(r => r is TrackRow row && row.Track == track);
            if (index < 0) return false;
            Selection.Clear();
            SelectedIndex = index;
            Dispatcher.UIThread.Post(() =>
            {
                ScrollIntoView(index);
                UpdateLayout();
                if (Scroll is ScrollViewer scroll && ContainerFromIndex(index) is Control item && item.TranslatePoint(new Point(0, item.Bounds.Height / 2), scroll) is Point at) // al centro, non sul bordo
                    scroll.Offset = new Vector(0, Math.Max(0, scroll.Offset.Y + at.Y - scroll.Viewport.Height / 2));
            }, DispatcherPriority.Loaded);
            return true;
        }

        public void FocusFirst()
        {
            if (SelectedIndex < 0 || !(SelectedItem is TrackRow)) SelectedIndex = Rows.ToList().FindIndex(r => r is TrackRow);
            if (SelectedIndex < 0) { Focus(); return; }
            Dispatcher.UIThread.Post(FocusSelected, DispatcherPriority.Loaded);
        }

        private void FocusSelected()
        {
            if (SelectedIndex < 0) return;
            ScrollIntoView(SelectedIndex);
            UpdateLayout();
            ContainerFromIndex(SelectedIndex)?.Focus(NavigationMethod.Directional);
        }

        protected override void PrepareContainerForItemOverride(Control container, object? item, int index)
        {
            base.PrepareContainerForItemOverride(container, item, index);
            bool heading = !(item is TrackRow);
            container.Classes.Set("heading", heading);
            container.Focusable = !heading;
        }

        /// <summary>Un clic su un'intestazione non sceglie niente.</summary>
        protected override void OnPointerPressed(PointerPressedEventArgs e) { if (RowAt(e.Source) is Row row && !(row is TrackRow)) e.Handled = true; base.OnPointerPressed(e); }

        // ---- Suonare

        public void Activate(TrackRow row)
        {
            if (Activated != null) { Activated(row); return; }
            var rows = Rows.OfType<TrackRow>().ToList();
            Shell.Play(rows.Select(r => r.Track).ToList(), rows.IndexOf(row), ContextName);
        }

        private void Play(IReadOnlyList<TrackRow> rows)
        {
            if (rows.Count == 1 || Activated != null) Activate(rows[0]);
            else Shell.Play(rows.Select(r => r.Track).ToList(), 0, ContextName); // più brani scelti: si vogliono sentire quelli
        }

        private void OnKeys(object? sender, KeyEventArgs e)
        {
            if (e.Source is TextBox || InButton(e.Source)) return;
            if (e.KeyModifiers == KeyModifiers.None && (e.Key == Key.Up || e.Key == Key.Down))
            {
                int step = e.Key == Key.Up ? -1 : 1, at = SelectedIndex + step; // le intestazioni si saltano
                while (at >= 0 && at < Rows.Count && !(Rows[at] is TrackRow)) at += step;
                if (at >= 0 && at < Rows.Count) { Selection.Clear(); SelectedIndex = at; FocusSelected(); }
                else if (step < 0) ScrollIntoView(0); // la testata torna in vista
                e.Handled = true;
                return;
            }
            var rows = SelectedRows;
            if (rows.Count == 0) return;
            e.Handled = true;
            if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None) Play(rows);
            else if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.Meta) Shell.PlayNext(rows.Select(r => r.Track).ToList());
            else if ((e.Key == Key.Delete || e.Key == Key.Back) && Removed != null) Removed(rows);
            else if ((e.Key == Key.Up || e.Key == Key.Down) && e.KeyModifiers == KeyModifiers.Alt && Reordered != null) Shift(rows, e.Key == Key.Up ? -1 : 1);
            else e.Handled = false;
        }

        /// <summary>Le righe scelte salgono o scendono di un posto.</summary>
        private void Shift(IReadOnlyList<TrackRow> rows, int step)
        {
            var all = Rows.OfType<TrackRow>().ToList();
            int first = all.IndexOf(rows[0]), last = all.IndexOf(rows[rows.Count - 1]);
            if (step < 0 ? first == 0 : last == all.Count - 1) return;
            Reordered!(rows, step < 0 ? all[first - 1] : last + 2 < all.Count ? all[last + 2] : null);
        }

        // ---- Menu

        internal void More(TrackRow row, Control button)
        {
            if (Kind == RowKind.Queue) { Removed?.Invoke(new[] { row }); return; }
            if (!SelectedRows.Contains(row)) { Selection.Clear(); SelectedItem = row; }
            Menus.Open(Menu(), button, below: true);
        }

        private void OnContext(object? sender, ContextRequestedEventArgs e)
        {
            if (e.Source is TextBox || SelectedRows.Count == 0) return;
            bool pointer = e.TryGetPosition(this, out _);
            if (pointer && !(RowAt(e.Source) is TrackRow)) return;
            Menus.Open(Menu(), pointer ? this : ContainerFromIndex(SelectedIndex) ?? this, below: !pointer);
            e.Handled = true;
        }

        private ContextMenu Menu()
        {
            var rows = SelectedRows;
            return Menus.ForTracks(Shell, rows.Select(r => r.Track).ToList(), () => Play(rows), Removed == null ? null : RemoveLabel, () => Removed?.Invoke(rows), Reordered == null ? null : step => Shift(rows, step));
        }

        private static bool InButton(object? source) => (source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) != null;
        private static Row? RowAt(object? source) => (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as Row;
    }
}
