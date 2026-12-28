using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Moosek.Library;
using Moosek.Playback;

namespace Moosek.UI
{
    /// <summary>Una riga di un elenco: un brano, oppure un'intestazione.</summary>
    internal abstract class Row
    {
        public virtual bool IsHeading => true;
    }

    internal sealed class TrackRow : Row
    {
        public override bool IsHeading => false;
        public Track Track { get; }
        /// <summary>Il posto nella coda, se l'elenco è la coda.</summary>
        public QueueItem? Queued { get; }
        /// <summary>Il posto nel file, se l'elenco è una playlist.</summary>
        public int Position { get; set; }
        /// <summary>Numero di traccia, nella pagina dell'album.</summary>
        public string Number { get; set; } = "";
        /// <summary>Nella pagina dell'album l'artista si ripete solo se cambia da un brano all'altro.</summary>
        public string Artist { get; set; } = "";
        public TrackRow(Track track, QueueItem? queued = null) { Track = track; Queued = queued; }
        public override string ToString() => Track.Label; // lo leggono i lettori di schermo e la ricerca per lettera
    }

    /// <summary>Il titolo di un gruppo: "Brani", "Disco 2", "Dopo".</summary>
    internal sealed class HeadingRow : Row
    {
        public string Text { get; set; } = "";
        public string Detail { get; set; } = "";
        public string? Action { get; set; }
        public Action? Run { get; set; }
        /// <summary>In cima all'elenco non le serve lo spazio che la stacca da ciò che precede.</summary>
        public bool IsFirst { get; set; }
        public override string ToString() => Text;
    }

    /// <summary>Un album dentro la pagina dell'artista.</summary>
    internal sealed class AlbumRow : Row
    {
        public Album Album { get; }
        public string Detail { get; }
        public AlbumRow(Album album, string detail) { Album = album; Detail = detail; }
        public override string ToString() => Album.Title;
    }

    /// <summary>Un elemento libero in cima a un elenco, che scorre via con lui: la testata dell'album, i risultati della ricerca.</summary>
    internal sealed class ElementRow : Row
    {
        public UIElement Element { get; }
        public ElementRow(UIElement element) => Element = element;
        public override string ToString() => "";
    }

    internal enum RowSlot { Art, Number, Title, Sub, Album, Time, More }

    /// <summary>
    /// Dispone i pezzi di una riga in un solo passaggio. Le colonne dipendono soltanto dalla larghezza, quindi righe e
    /// intestazione risultano allineate senza doversi parlare.
    /// </summary>
    internal sealed class RowPanel : Panel
    {
        public const double Edge = 8, ArtSize = 40, TimeWidth = 58, MoreWidth = 40, AlbumFrom = 560;

        public static readonly DependencyProperty SlotProperty = DependencyProperty.RegisterAttached("Slot", typeof(RowSlot), typeof(RowPanel), new PropertyMetadata(RowSlot.Title));
        public static RowSlot GetSlot(DependencyObject d) => (RowSlot)d.GetValue(SlotProperty);
        public static void SetSlot(DependencyObject d, RowSlot value) => d.SetValue(SlotProperty, value);

        /// <summary>Ha la colonna dell'album, se c'è spazio.</summary>
        public bool WithAlbum { get; set; }
        /// <summary>Ha la colonna della durata.</summary>
        public bool WithTime { get; set; } = true;

        public static double TextLeft => Edge + ArtSize + 12;
        private double Right(double width) => width - Edge - MoreWidth - (WithTime ? TimeWidth : 0);
        private bool ShowsAlbum(double width) => WithAlbum && width >= AlbumFrom;
        private double AlbumLeft(double width) => TextLeft + Math.Round((Right(width) - TextLeft) * 0.6);

        protected override Size MeasureOverride(Size available)
        {
            double width = double.IsInfinity(available.Width) ? 600 : available.Width, height = double.IsNaN(Height) ? 52 : Height;
            foreach (UIElement child in InternalChildren) child.Measure(new Size(Math.Max(0, Room(GetSlot(child), width)), height));
            return new Size(width, height);
        }

        private double Room(RowSlot slot, double width)
        {
            switch (slot)
            {
                case RowSlot.Art: case RowSlot.Number: return ArtSize;
                case RowSlot.Time: return WithTime ? TimeWidth : 0;
                case RowSlot.More: return MoreWidth;
                case RowSlot.Album: return ShowsAlbum(width) ? Right(width) - AlbumLeft(width) - 12 : 0;
                default: return (ShowsAlbum(width) ? AlbumLeft(width) - 20 : Right(width) - 8) - TextLeft;
            }
        }

        protected override Size ArrangeOverride(Size size)
        {
            double width = size.Width, middle = size.Height / 2, title = 0, sub = 0;
            foreach (UIElement child in InternalChildren)
            {
                if (child.Visibility == Visibility.Collapsed) continue;
                if (GetSlot(child) == RowSlot.Title) title = Math.Max(title, child.DesiredSize.Height);
                else if (GetSlot(child) == RowSlot.Sub) sub = Math.Max(sub, child.DesiredSize.Height);
            }
            double top = Math.Round(middle - (title + sub) / 2);
            foreach (UIElement child in InternalChildren)
            {
                var slot = GetSlot(child);
                double room = Math.Max(0, Room(slot, width)), w = Math.Min(room, child.DesiredSize.Width), h = child.DesiredSize.Height, center = Math.Round(middle - h / 2);
                switch (slot)
                {
                    case RowSlot.Art: child.Arrange(new Rect(Edge, middle - ArtSize / 2, ArtSize, ArtSize)); break;
                    case RowSlot.Number: child.Arrange(new Rect(Edge, center, ArtSize, h)); break;
                    case RowSlot.Title: child.Arrange(new Rect(TextLeft, top, w, h)); break;
                    case RowSlot.Sub: child.Arrange(new Rect(TextLeft, top + title, w, h)); break;
                    case RowSlot.Album: child.Arrange(new Rect(AlbumLeft(width), center, w, room == 0 ? 0 : h)); break;
                    case RowSlot.Time: child.Arrange(new Rect(Right(width) + room - w, center, w, h)); break;
                    case RowSlot.More: child.Arrange(new Rect(width - Edge - MoreWidth, center, MoreWidth, h)); break;
                }
            }
            return size;
        }
    }

    /// <summary>
    /// Il contenitore di una riga. Le intestazioni non si selezionano. Premendo su una di più righe selezionate la
    /// selezione resta com'è fino al rilascio: potrebbe essere l'inizio di un trascinamento.
    /// </summary>
    internal sealed class RowItem : ListBoxItem
    {
        public static readonly DependencyProperty IsHeadingProperty = DependencyProperty.Register(nameof(IsHeading), typeof(bool), typeof(RowItem),
            new FrameworkPropertyMetadata(false, (d, e) => ((RowItem)d).Focusable = !(bool)e.NewValue));
        public bool IsHeading { get => (bool)GetValue(IsHeadingProperty); set => SetValue(IsHeadingProperty, value); }
        private bool _selectOnRelease;

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (IsHeading) return;
            _selectOnRelease = IsSelected && Keyboard.Modifiers == ModifierKeys.None && ItemsControl.ItemsControlFromItemContainer(this) is ListBox list && list.SelectedItems.Count > 1;
            if (_selectOnRelease) { Focus(); e.Handled = true; }
            else base.OnMouseLeftButtonDown(e);
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (_selectOnRelease && ItemsControl.ItemsControlFromItemContainer(this) is ListBox list)
            {
                list.UnselectAll();
                IsSelected = true;
            }
            _selectOnRelease = false;
            base.OnMouseLeftButtonUp(e);
        }

        protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
        {
            if (!IsHeading) base.OnMouseRightButtonDown(e);
        }

        /// <summary>È cominciato un trascinamento: il rilascio non deve più cambiare la selezione.</summary>
        public void KeepSelection() => _selectOnRelease = false;
    }
}
