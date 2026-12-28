using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Moosek.Library;
using Track = Moosek.Library.Track;

namespace Moosek.UI
{
    /// <summary>Contiene un elemento che appartiene ai dati e non alla riga: scorrendo passa da un contenitore all'altro.</summary>
    internal sealed class Holder : Decorator
    {
        public Holder() => DataContextChanged += (s, e) =>
        {
            var element = (DataContext as ElementRow)?.Element;
            if (element == Child) return;
            if (element is FrameworkElement inner && inner.Parent is Holder old) old.Child = null;
            Child = element;
        };
    }

    /// <summary>Che cosa si sta trascinando. Vale solo dentro Moosek; fuori si trascinano i file.</summary>
    internal sealed class TrackDrag
    {
        public static TrackDrag? Current;
        public TrackList Source = null!;
        public IReadOnlyList<TrackRow> Rows = new TrackRow[0];
        public IReadOnlyList<Track> Tracks => Rows.Select(r => r.Track).ToList();
    }

    /// <summary>
    /// L'elenco di brani, uguale ovunque: libreria, album, artista, playlist, ricerca, coda. Doppio clic o Invio suona,
    /// il tasto destro apre il menu, trascinando si riordina o si copia altrove.
    /// </summary>
    internal sealed class TrackList : ListBox
    {
        private sealed class Templates : DataTemplateSelector
        {
            private readonly string _track;
            public Templates(string track) => _track = track;
            public override DataTemplate SelectTemplate(object item, DependencyObject container) =>
                (DataTemplate)Application.Current.FindResource(item is TrackRow ? _track : item is ElementRow ? "ElementRow" : item is AlbumRow ? "AlbumRow" : "HeadingRow");
        }

        private readonly Shell _shell;
        private ScrollViewer? _scroll;
        private double? _going; // lo scorrimento appena chiesto, finché non è quello vero
        private Point _press;
        private RowItem? _pressed;
        private string? _link;
        private InsertionLine? _line;

        /// <param name="shell">Le azioni.</param>
        /// <param name="template">SongRow, AlbumTrackRow o QueueRow.</param>
        public TrackList(Shell shell, string template)
        {
            _shell = shell;
            ItemTemplateSelector = new Templates(template);
            AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnButton));
        }

        /// <summary>Il nome di ciò che si sta guardando; diventa l'origine della coda.</summary>
        public string ContextName { get; set; } = "";
        public IReadOnlyList<Row> Rows { get; private set; } = new Row[0];
        /// <summary>Si è scelto un brano. Se nessuno risponde, si suona l'elenco a partire da lì.</summary>
        public Action<TrackRow>? Activated { get; set; }
        /// <summary>Con Canc o dal menu. Se è nullo, l'elenco non si può accorciare.</summary>
        public Action<IReadOnlyList<TrackRow>>? Removed { get; set; }
        public string RemoveLabel { get; set; } = "Togli dalla playlist";
        /// <summary>Le righe trascinate vanno prima di questa, o in fondo se è nulla. Se è nullo, l'elenco non si riordina.</summary>
        public Action<IReadOnlyList<TrackRow>, TrackRow?>? Reordered { get; set; }
        /// <summary>Accetta brani trascinati da un altro elenco, nello stesso modo.</summary>
        public Action<IReadOnlyList<Track>, TrackRow?>? Received { get; set; }

        public ScrollViewer? Scroller => _scroll ??= FindScroller(this);
        /// <summary>Le righe stanno cambiando: un campo della testata che perde il fuoco adesso lo riavrà subito.</summary>
        public bool IsFilling { get; private set; }

        public IReadOnlyList<TrackRow> SelectedRows
        {
            get
            {
                if (SelectedItems.Count == 0) return new TrackRow[0];
                if (SelectedItems.Count == 1) return SelectedItems[0] is TrackRow one ? new[] { one } : new TrackRow[0];
                var set = new HashSet<object>(SelectedItems.Cast<object>());
                return Rows.OfType<TrackRow>().Where(set.Contains).ToList(); // nell'ordine in cui si vedono, non in cui si sono scelte
            }
        }
        public IReadOnlyList<Track> SelectedTracks => SelectedRows.Select(r => r.Track).ToList();

        /// <summary>Sostituisce il contenuto. Selezione e punto di lettura restano dove possono.</summary>
        public void Show(IReadOnlyList<Row> rows, bool fromTop = false)
        {
            var selected = fromTop ? new HashSet<object>() : new HashSet<object>(SelectedItems.OfType<TrackRow>().Select(KeyOf));
            double offset = fromTop ? 0 : _going ?? Scroller?.VerticalOffset ?? 0;
            Rows = rows;
            if (rows.Count > 0 && rows[0] is HeadingRow heading) heading.IsFirst = true;
            IsFilling = true;
            FocusKeeper.Hold(this, () =>
            {
                ItemsSource = rows;
                if (selected.Count > 0) SetSelectedItems(rows.OfType<TrackRow>().Where(r => selected.Contains(KeyOf(r))).ToList());
                Scroller?.ScrollToVerticalOffset(offset);
            });
            IsFilling = false;
            // Vale dal prossimo disegno: se le righe cambiano ancora prima di allora, si riparte da qui e non da quello vecchio.
            _going = offset;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => _going = null));
        }

        private static object KeyOf(TrackRow row) => (object?)row.Queued ?? row.Track;

        /// <summary>Porta in vista un brano e lo seleziona.</summary>
        public bool Reveal(Track track)
        {
            var row = Rows.OfType<TrackRow>().FirstOrDefault(r => r.Track == track);
            if (row == null) return false;
            SelectedItem = row;
            _going = null;
            if (Scroller is ScrollViewer scroll && scroll.ViewportHeight > 0)
            {
                ScrollIntoView(row);
                UpdateLayout();
                if (ItemContainerGenerator.ContainerFromItem(row) is RowItem item) // al centro, non sul bordo
                    scroll.ScrollToVerticalOffset(scroll.VerticalOffset + item.TranslatePoint(new Point(0, item.ActualHeight / 2), scroll).Y - scroll.ViewportHeight / 2);
            }
            else ScrollIntoView(row);
            return true;
        }

        public void FocusFirst()
        {
            var first = SelectedItem ?? Rows.FirstOrDefault(r => !r.IsHeading);
            if (first == null) return;
            SelectedItem = first;
            ScrollIntoView(first);
            UpdateLayout();
            (ItemContainerGenerator.ContainerFromItem(first) as RowItem)?.Focus();
        }

        protected override DependencyObject GetContainerForItemOverride() => new RowItem();
        protected override bool IsItemItsOwnContainerOverride(object item) => item is RowItem;
        protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
        {
            ((RowItem)element).IsHeading = item is Row row && row.IsHeading;
            base.PrepareContainerForItemOverride(element, item);
        }

        // ---- Suonare

        private void Activate(TrackRow row)
        {
            if (Activated != null) { Activated(row); return; }
            var rows = Rows.OfType<TrackRow>().ToList();
            _shell.Play(rows.Select(r => r.Track).ToList(), rows.IndexOf(row), ContextName);
        }

        protected override void OnMouseDoubleClick(MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left && RowAt(e.OriginalSource)?.DataContext is TrackRow row && !IsInButton(e.OriginalSource)) Activate(row);
        }

        private void OnButton(object sender, RoutedEventArgs e)
        {
            if (!(e.OriginalSource is FrameworkElement button)) return;
            var data = button.DataContext;
            switch (button.Tag as string)
            {
                case "play": Activate((TrackRow)data); break;
                case "remove": Removed?.Invoke(new[] { (TrackRow)data }); break;
                case "heading": ((HeadingRow)data).Run?.Invoke(); break;
                case "open": _shell.Stage.OpenAlbum(((AlbumRow)data).Album); break;
                case "playalbum": _shell.PlayInOrder(((AlbumRow)data).Album.Tracks, ((AlbumRow)data).Album.Title); break;
                case "more":
                    if (!SelectedItems.Contains(data)) SelectedItem = data;
                    OpenMenu(button);
                    break;
                default: return;
            }
            e.Handled = true;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            var rows = SelectedRows;
            if (rows.Count > 0 && !(e.OriginalSource is TextBoxBase))
            {
                if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
                {
                    if (rows.Count == 1 || Activated != null) Activate(rows[0]);
                    else _shell.Play(rows.Select(r => r.Track).ToList(), 0, ContextName); // più brani scelti: si vogliono sentire quelli
                    e.Handled = true;
                }
                else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { _shell.PlayNext(rows.Select(r => r.Track).ToList()); e.Handled = true; }
                else if (e.Key == Key.Delete && Removed != null) { Removed(rows); e.Handled = true; }
            }
            if (!e.Handled) base.OnKeyDown(e);
        }

        // ---- Menu

        protected override void OnContextMenuOpening(ContextMenuEventArgs e)
        {
            if (e.OriginalSource is TextBoxBase || SelectedRows.Count == 0) return;
            bool keyboard = e.CursorLeft < 0;
            if (!keyboard && RowAt(e.OriginalSource)?.DataContext as TrackRow == null) return;
            OpenMenu(keyboard ? ItemContainerGenerator.ContainerFromItem(SelectedItem) as FrameworkElement : null);
            e.Handled = true;
        }

        private void OpenMenu(FrameworkElement? below)
        {
            var rows = SelectedRows;
            var menu = Menus.ForTracks(_shell, rows.Select(r => r.Track).ToList(), () => Play(rows), Removed == null ? null : RemoveLabel, () => Removed?.Invoke(rows));
            Menus.Open(menu, this, below);
        }

        private void Play(IReadOnlyList<TrackRow> rows)
        {
            if (rows.Count == 1) Activate(rows[0]);
            else _shell.Play(rows.Select(r => r.Track).ToList(), 0, ContextName);
        }

        // ---- Collegamenti e trascinamento

        protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            _press = e.GetPosition(this);
            _pressed = IsInButton(e.OriginalSource) || !(RowAt(e.OriginalSource) is RowItem row && row.DataContext is TrackRow) ? null : row; // da una testata non si trascina nulla
            _link = Keyboard.Modifiers == ModifierKeys.None && e.ClickCount == 1 ? (e.OriginalSource as TextBlock)?.Tag as string : null;
            base.OnPreviewMouseLeftButtonDown(e);
        }

        protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (_link != null && (e.OriginalSource as TextBlock)?.Tag as string == _link && _pressed?.DataContext is TrackRow row)
            {
                if (_link == "album") _shell.OpenAlbumOf(row.Track);
                else if (_link == "artist") _shell.OpenArtistOf(row.Track);
            }
            _link = null;
            _pressed = null;
            base.OnPreviewMouseLeftButtonUp(e);
        }

        protected override void OnPreviewMouseMove(MouseEventArgs e)
        {
            if (_pressed == null || e.LeftButton != MouseButtonState.Pressed || e.StylusDevice != null) { base.OnPreviewMouseMove(e); return; } // un dito non trascina: per Windows il pulsante è già stato lasciato, e la riga cadrebbe subito dove capita
            var moved = e.GetPosition(this) - _press;
            if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            var rows = SelectedRows;
            _pressed.KeepSelection();
            _pressed = null;
            _link = null;
            if (rows.Count == 0) return;
            ReleaseMouseCapture();
            var files = new StringCollection();
            foreach (var row in rows.Take(5000)) files.Add(row.Track.Path);
            var data = new DataObject();
            data.SetFileDropList(files);
            TrackDrag.Current = new TrackDrag { Source = this, Rows = rows };
            try { DragDrop.DoDragDrop(this, data, DragDropEffects.Copy); } // solo copia: trascinando in una cartella i file non devono sparire da qui
            finally { TrackDrag.Current = null; HideLine(); }
            e.Handled = true;
        }

        protected override void OnGiveFeedback(GiveFeedbackEventArgs e)
        {
            if (e.Effects == DragDropEffects.None) return;
            e.UseDefaultCursors = false;
            Mouse.SetCursor(Cursors.Hand);
            e.Handled = true;
        }

        private bool Accepts(TrackDrag? drag) => drag != null && (drag.Source == this ? Reordered != null : Received != null);

        protected override void OnDragOver(DragEventArgs e)
        {
            var drag = TrackDrag.Current;
            if (!Accepts(drag)) { base.OnDragOver(e); return; }
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
            double y = e.GetPosition(this).Y;
            if (Scroller is ScrollViewer scroll) // vicino ai bordi l'elenco scorre
                if (y < 36) scroll.ScrollToVerticalOffset(scroll.VerticalOffset - 14);
                else if (y > ActualHeight - 36) scroll.ScrollToVerticalOffset(scroll.VerticalOffset + 14);
            Target(e, out double at);
            if (_line == null && AdornerLayer.GetAdornerLayer(this) is AdornerLayer layer) layer.Add(_line = new InsertionLine(this));
            _line?.MoveTo(at);
        }

        protected override void OnDragLeave(DragEventArgs e) { HideLine(); base.OnDragLeave(e); }

        protected override void OnDrop(DragEventArgs e)
        {
            var drag = TrackDrag.Current;
            HideLine();
            if (!Accepts(drag)) { base.OnDrop(e); return; }
            var before = Target(e, out _);
            e.Handled = true;
            if (drag!.Source != this) { Received!(drag.Tracks, before); return; }
            while (before != null && drag.Rows.Contains(before)) before = After(before);
            Reordered!(drag.Rows, before);
        }

        /// <summary>La riga prima della quale cadrebbe ciò che si trascina.</summary>
        private TrackRow? Target(DragEventArgs e, out double at)
        {
            var item = RowAt(InputHitTest(e.GetPosition(this)));
            if (item == null)
            {
                var last = Rows.Count == 0 ? null : ItemContainerGenerator.ContainerFromIndex(Rows.Count - 1) as RowItem;
                at = last == null ? 0 : last.TranslatePoint(new Point(0, last.ActualHeight), this).Y;
                return null;
            }
            bool lower = e.GetPosition(item).Y > item.ActualHeight / 2;
            at = item.TranslatePoint(new Point(0, lower ? item.ActualHeight : 0), this).Y;
            var row = (Row)item.DataContext;
            return row is TrackRow track && !lower ? track : After(row);
        }

        private TrackRow? After(Row row) => Rows.SkipWhile(r => r != row).Skip(1).OfType<TrackRow>().FirstOrDefault();

        private void HideLine()
        {
            if (_line != null) AdornerLayer.GetAdornerLayer(this)?.Remove(_line);
            _line = null;
        }

        // ----

        private static bool IsInButton(object source) => Ancestor<ButtonBase>(source as DependencyObject, stopAt: typeof(RowItem)) != null;
        private static RowItem? RowAt(object? source) => Ancestor<RowItem>(source as DependencyObject, stopAt: typeof(TrackList));

        internal static T? Ancestor<T>(DependencyObject? from, Type stopAt) where T : DependencyObject
        {
            for (var at = from; at != null && at.GetType() != stopAt; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
                if (at is T found) return found;
            return null;
        }

        internal static ScrollViewer? FindScroller(DependencyObject root)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if ((child as ScrollViewer ?? FindScroller(child)) is ScrollViewer found) return found;
            }
            return null;
        }

        private sealed class InsertionLine : Adorner
        {
            private double _y;
            public InsertionLine(UIElement list) : base(list) => IsHitTestVisible = false;
            public void MoveTo(double y) { if (_y == y) return; _y = y; InvalidateVisual(); }
            protected override void OnRender(DrawingContext dc)
            {
                if (((FrameworkElement)AdornedElement).TryFindResource("Accent") is Brush brush)
                    dc.DrawRoundedRectangle(brush, null, new Rect(20, Math.Max(0, _y - 1.5), Math.Max(0, AdornedElement.RenderSize.Width - 48), 3), 1.5, 1.5);
            }
        }
    }
}
