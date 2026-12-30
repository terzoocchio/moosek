using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Moosek.Library;

namespace Moosek.UI
{
    /// <summary>Un album nella griglia. Si apre con un clic; il disco che compare sopra lo suona.</summary>
    internal sealed class AlbumTile : Button
    {
        protected override Type StyleKeyOverride => typeof(Button);
        private readonly CoverImage _cover = new CoverImage();
        private readonly Panel _art = new Panel();
        private readonly TextBlock _title = Kit.Text("", 14.5), _artist = Kit.Text("", 13, "Dim");
        private readonly Button _play;

        public AlbumTile(Shell shell)
        {
            Theme = Kit.Look("ChoiceButton");
            Classes.Add("cover");
            Cursor = new Cursor(StandardCursorType.Hand);
            _title.FontWeight = FontWeight.Medium;
            _play = new Button { Theme = Kit.Look("PlayButton"), Width = 44, Height = 44, Focusable = false, IsVisible = false, Content = new Glyph("Play", 18), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 10, 10) };
            Kit.Hint(_play, "Riproduci l'album");
            _play.Click += (s, e) => { if (Album is Album album) shell.PlayInOrder(album.Tracks, album.Title); e.Handled = true; };
            Content = new StackPanel().Fill(_art.Fill(_cover, _play), _title.At(0, 8), _artist);
            Click += (s, e) => { if (ReferenceEquals(e.Source, this) && Album is Album album) shell.Stage.OpenAlbum(album); };
            ContextRequested += (s, e) =>
            {
                if (Album == null) return;
                Menus.Open(Menus.ForAlbum(shell, Album), this, below: !e.TryGetPosition(this, out _));
                e.Handled = true;
            };
            AddHandler(KeyDownEvent, (s, e) =>
            {
                if (e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.Meta || Album == null) return;
                shell.PlayNext(Album.Tracks);
                e.Handled = true;
            }, RoutingStrategies.Tunnel);
        }

        public Album? Album { get; private set; }
        public double Side { set { if (_art.Height != value) _art.Height = value; } }

        public void Show(Album album)
        {
            Album = album;
            _cover.Source = album;
            _title.Text = album.Title;
            _artist.Text = album.Artist;
            AutomationProperties.SetName(this, album.Title + ", " + album.Artist);
        }

        protected override void OnPointerEntered(PointerEventArgs e) { base.OnPointerEntered(e); _play.IsVisible = true; }
        protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); _play.IsVisible = false; }
    }

    /// <summary>Una fila di copertine larghe uguali. Scorrendo cambiano i dati, non gli elementi.</summary>
    internal sealed class TileLine : Panel
    {
        public const double Gap = 20, TextHeight = 46, LineGap = 22;
        private readonly Shell _shell;
        private int _columns = 1;

        public TileLine(Shell shell) => _shell = shell;

        protected override void OnDataContextChanged(EventArgs e)
        {
            base.OnDataContextChanged(e);
            if (DataContext is TileLineData line) Show(line.Albums, line.Columns);
        }

        public void Show(IReadOnlyList<Album> albums, int columns)
        {
            _columns = Math.Max(1, columns);
            while (Children.Count < albums.Count) Children.Add(new AlbumTile(_shell));
            for (int i = 0; i < Children.Count; i++)
            {
                Children[i].IsVisible = i < albums.Count;
                if (i < albums.Count) ((AlbumTile)Children[i]).Show(albums[i]);
            }
            InvalidateMeasure();
        }

        /// <summary>Quante copertine stanno in questa larghezza.</summary>
        public static int ColumnsFor(double width, double least = 164) => Math.Max(2, (int)((width + Gap) / (least + Gap)));
        private double TileWidth(double width) => Math.Max(1, Math.Floor((width - Gap * (_columns - 1)) / _columns));

        protected override Size MeasureOverride(Size available)
        {
            double width = double.IsInfinity(available.Width) ? 800 : available.Width, tile = TileWidth(width);
            foreach (var child in Children) { ((AlbumTile)child).Side = tile; child.Measure(new Size(tile, tile + TextHeight)); }
            return new Size(width, tile + TextHeight + LineGap);
        }

        protected override Size ArrangeOverride(Size size)
        {
            double tile = TileWidth(size.Width);
            for (int i = 0; i < Children.Count; i++) Children[i].Arrange(new Rect(i * (tile + Gap), 0, tile, tile + TextHeight));
            return size;
        }
    }

    internal sealed class TileLineData
    {
        public IReadOnlyList<Album> Albums = Array.Empty<Album>();
        public int Columns;
    }

    /// <summary>Tutti gli album, una fila per riga: si creano solo le file che si vedono.</summary>
    internal sealed class TileGrid : Decorator
    {
        private readonly ItemsControl _lines;
        private readonly ScrollViewer _scroll;
        private IReadOnlyList<Album> _albums = Array.Empty<Album>();
        private int _columns, _count;

        public TileGrid(Shell shell)
        {
            _lines = new ItemsControl { Margin = new Thickness(24, 2, 24, 0), ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()), ItemTemplate = new FuncDataTemplate<TileLineData>((line, names) => new TileLine(shell), supportsRecycling: true) };
            Child = _scroll = new ScrollViewer { Content = _lines, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            SizeChanged += (s, e) => { if (e.WidthChanged && TileLine.ColumnsFor(Room) != _columns) Lines(false); };
        }

        private double Room => Bounds.Width - 48;

        public void Show(IReadOnlyList<Album> albums, bool fromTop) { _albums = albums; Lines(fromTop); }

        private void Lines(bool fromTop)
        {
            if (Bounds.Width <= 0) return;
            double line = _count == 0 ? 0 : _scroll.Extent.Height / _count, into = 0;
            int first = 0, before = _columns; // l'album in cima deve restare in cima anche se cambiano le colonne
            if (!fromTop && line > 0) { first = (int)(_scroll.Offset.Y / line) * _columns; into = _scroll.Offset.Y % line; }
            _columns = TileLine.ColumnsFor(Room);
            _count = (_albums.Count + _columns - 1) / _columns;
            _lines.ItemsSource = Enumerable.Range(0, _count).Select(i => new TileLineData { Albums = _albums.Skip(i * _columns).Take(_columns).ToList(), Columns = _columns }).ToList();
            UpdateLayout();
            if (_count > 0) _scroll.Offset = new Vector(0, first / _columns * (_scroll.Extent.Height / _count) + (before == _columns ? into : 0));
        }

        public void FocusFirst()
        {
            var line = _lines.GetRealizedContainers().OrderBy(c => c.Bounds.Y).FirstOrDefault(c => c.Bounds.Bottom > _scroll.Offset.Y + 40);
            if (line is ContentPresenter presenter && presenter.Child is TileLine tiles && tiles.Children.Count > 0) tiles.Children[0].Focus(NavigationMethod.Directional);
        }
    }
}
