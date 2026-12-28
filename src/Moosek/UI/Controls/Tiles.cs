using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Moosek.Library;
using Track = Moosek.Library.Track;

namespace Moosek.UI
{
    /// <summary>Un album nella griglia. Si apre con un clic; il disco che compare sopra lo suona.</summary>
    internal sealed class AlbumTile : Button
    {
        public AlbumTile() => SetResourceReference(StyleProperty, "AlbumTile");
        public Album? Album => DataContext as Album;
    }

    /// <summary>Una fila di copertine larghe uguali. Scorrendo cambiano i dati, non gli elementi: riciclarla costa poco.</summary>
    internal sealed class TileLine : Panel
    {
        public const double Gap = 20, TextHeight = 46, LineGap = 22;
        private int _columns = 1;

        public TileLine() => DataContextChanged += (s, e) => { if (DataContext is TileLineData line) Show(line.Albums, line.Columns); };

        public void Show(IReadOnlyList<Album> albums, int columns)
        {
            _columns = Math.Max(1, columns);
            while (InternalChildren.Count < albums.Count) InternalChildren.Add(new AlbumTile());
            for (int i = 0; i < InternalChildren.Count; i++)
            {
                var tile = (AlbumTile)InternalChildren[i];
                tile.Visibility = i < albums.Count ? Visibility.Visible : Visibility.Collapsed;
                if (i < albums.Count) tile.DataContext = albums[i];
            }
            InvalidateMeasure();
        }

        /// <summary>Quante copertine stanno in questa larghezza.</summary>
        public static int ColumnsFor(double width, double least = 164) => Math.Max(2, (int)((width + Gap) / (least + Gap)));

        private double TileWidth(double width) => Math.Floor((width - Gap * (_columns - 1)) / _columns);

        protected override Size MeasureOverride(Size available)
        {
            double width = double.IsInfinity(available.Width) ? 800 : available.Width, tile = Math.Max(1, TileWidth(width));
            foreach (UIElement child in InternalChildren) child.Measure(new Size(tile, tile + TextHeight));
            return new Size(width, tile + TextHeight + LineGap);
        }

        protected override Size ArrangeOverride(Size size)
        {
            double tile = Math.Max(1, TileWidth(size.Width));
            for (int i = 0; i < InternalChildren.Count; i++) InternalChildren[i].Arrange(new Rect(i * (tile + Gap), 0, tile, tile + TextHeight));
            return size;
        }
    }

    internal sealed class TileLineData
    {
        public IReadOnlyList<Album> Albums = new Album[0];
        public int Columns;
    }

    /// <summary>Tutti gli album, una fila per riga: così la virtualizzazione è quella normale di WPF.</summary>
    internal sealed class TileGrid : ItemsControl
    {
        private readonly Shell _shell;
        private IReadOnlyList<Album> _albums = new Album[0];
        private int _columns;
        private ScrollViewer? _scroll;

        public TileGrid(Shell shell)
        {
            _shell = shell;
            SetResourceReference(StyleProperty, "TileGrid");
            Hook(this, shell);
        }

        private ScrollViewer? Scroller => _scroll ??= TrackList.FindScroller(this);
        private double Room => ActualWidth - Padding.Left - Padding.Right;

        public void Show(IReadOnlyList<Album> albums, bool fromTop)
        {
            _albums = albums;
            Lines(fromTop);
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo info)
        {
            base.OnRenderSizeChanged(info);
            if (info.WidthChanged && TileLine.ColumnsFor(Room) != _columns) Lines(false);
        }

        private void Lines(bool fromTop)
        {
            if (ActualWidth <= 0) return;
            int first = 0; // l'album in cima deve restare in cima anche se cambiano le colonne
            double line = _columns == 0 || Items.Count == 0 ? 0 : (Scroller?.ExtentHeight ?? 0) / Items.Count, into = 0;
            if (!fromTop && line > 0 && Scroller != null) { first = (int)(Scroller.VerticalOffset / line) * _columns; into = Scroller.VerticalOffset % line; }
            int before = _columns;
            _columns = TileLine.ColumnsFor(Room);
            ItemsSource = Enumerable.Range(0, (_albums.Count + _columns - 1) / _columns).Select(i => new TileLineData { Albums = _albums.Skip(i * _columns).Take(_columns).ToList(), Columns = _columns }).ToList();
            UpdateLayout();
            if (Items.Count > 0) Scroller?.ScrollToVerticalOffset(first / _columns * (Scroller.ExtentHeight / Items.Count) + (before == _columns ? into : 0));
        }

        public void FocusFirst()
        {
            if (Items.Count > 0) (ItemContainerGenerator.ContainerFromIndex(Math.Max(0, (int)((Scroller?.VerticalOffset ?? 0) / Math.Max(1, Scroller?.ExtentHeight / Items.Count ?? 1)))) as FrameworkElement)?.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }

        /// <summary>Clic, tasto destro e tastiera sulle copertine contenute in un elemento qualsiasi.</summary>
        public static void Hook(UIElement host, Shell shell)
        {
            host.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var source = (FrameworkElement)e.OriginalSource;
                if (!(source.DataContext is Album album)) return;
                if (source is AlbumTile) shell.Stage.OpenAlbum(album);
                else if (source.Tag as string == "play") shell.PlayInOrder(album.Tracks, album.Title);
                e.Handled = true;
            }));
            host.AddHandler(ContextMenuService.ContextMenuOpeningEvent, new ContextMenuEventHandler((s, e) =>
            {
                var tile = TrackList.Ancestor<AlbumTile>(e.OriginalSource as DependencyObject, typeof(Window));
                if (tile?.Album == null) return;
                Menus.Open(Menus.ForAlbum(shell, tile.Album), tile, e.CursorLeft < 0 ? tile : null);
                e.Handled = true;
            }));
            host.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((s, e) =>
            {
                if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.Control || !((e.OriginalSource as AlbumTile)?.Album is Album album)) return;
                shell.PlayNext(album.Tracks);
                e.Handled = true;
            }));
        }
    }
}
