using System;
using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moosek.UI
{
    /// <summary>
    /// Elenco a sinistra e contenuto a destra. Se lo spazio non basta per entrambi se ne vede uno alla volta, e dal
    /// contenuto si torna all'elenco.
    /// </summary>
    internal sealed class SplitView : Grid
    {
        private const double ListWidth = 250, Both = 620;
        private readonly Grid _detail = new Grid();
        private readonly Border _side = new Border { BorderThickness = new Thickness(0, 0, 1, 0) };
        private bool _narrow, _inside, _empty;

        public SplitView(ListBox list, UIElement? footer, UIElement detail)
        {
            List = list;
            list.Style = Parts.Style("PlainList");
            list.ItemContainerStyle = Parts.Style("PlainListItem");
            list.Padding = new Thickness(16, 0, 16, 0);
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ListWidth) });
            ColumnDefinitions.Add(new ColumnDefinition());
            var side = new DockPanel();
            if (footer != null) { DockPanel.SetDock(footer, Dock.Top); side.Children.Add(footer); }
            side.Children.Add(list);
            _side.Child = side;
            _side.SetResourceReference(Border.BorderBrushProperty, "Line");
            _detail.Children.Add(detail);
            SetColumn(_detail, 1);
            Children.Add(_side);
            Children.Add(_detail);
            SizeChanged += (s, e) => { _narrow = ActualWidth < Both; Arrange(); };
            // Con lo spazio stretto si entra nel contenuto solo quando l'utente sceglie, non perché qualcosa è già selezionato.
            list.PreviewMouseLeftButtonUp += (s, e) => { if (IsOnItem(e)) Enter(); };
            list.MouseDoubleClick += (s, e) => { if (e.ChangedButton == MouseButton.Left && IsOnItem(e)) Activated?.Invoke(); };
            list.KeyDown += (s, e) => { if (e.Key == Key.Enter && list.SelectedItem != null) { Enter(); e.Handled = true; } };
        }

        private static bool IsOnItem(RoutedEventArgs e) => TrackList.Ancestor<ListBoxItem>(e.OriginalSource as DependencyObject, typeof(ListBox)) != null;

        public ListBox List { get; }
        /// <summary>Doppio clic su un elemento dell'elenco.</summary>
        public Action? Activated { get; set; }
        public bool IsNarrow => _narrow;
        /// <summary>Si vede solo il contenuto: serve un modo per tornare.</summary>
        public event Action? LayoutChanged;
        public bool ShowsOnlyDetail => _narrow && _inside && !_empty;

        /// <summary>Mostra il contenuto dell'elemento scelto.</summary>
        public void Enter()
        {
            _inside = true;
            Arrange();
        }

        /// <returns>Vero se si è tornati dall'elemento all'elenco.</returns>
        public bool Leave()
        {
            if (!ShowsOnlyDetail) return false;
            _inside = false;
            Arrange();
            (List.ItemContainerGenerator.ContainerFromItem(List.SelectedItem) as ListBoxItem)?.Focus();
            return true;
        }

        /// <param name="items">Gli elementi.</param>
        /// <param name="selected">Quello scelto.</param>
        /// <param name="another">Non è quello di prima: lo si porta in vista. Altrimenti l'elenco resta al punto in cui lo si stava leggendo.</param>
        public void Fill(IEnumerable items, object? selected, bool another)
        {
            double offset = TrackList.FindScroller(List)?.VerticalOffset ?? 0;
            FocusKeeper.Hold(List, () =>
            {
                List.ItemsSource = items;
                List.SelectedItem = selected;
                TrackList.FindScroller(List)?.ScrollToVerticalOffset(offset);
            });
            bool empty = List.Items.Count == 0;
            if (empty != _empty) { _empty = empty; Arrange(); }
            if (selected != null && another) List.ScrollIntoView(selected);
        }

        private void Arrange()
        {
            bool list = !_empty && (!_narrow || !_inside), detail = _empty || !_narrow || _inside; // un elenco vuoto non occupa spazio: parla il contenuto
            _side.Visibility = list ? Visibility.Visible : Visibility.Collapsed;
            _detail.Visibility = detail ? Visibility.Visible : Visibility.Collapsed;
            _side.BorderThickness = new Thickness(0, 0, _narrow ? 0 : 1, 0);
            ColumnDefinitions[0].Width = !list ? new GridLength(0) : _narrow ? new GridLength(1, GridUnitType.Star) : new GridLength(ListWidth);
            ColumnDefinitions[1].Width = !detail ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            LayoutChanged?.Invoke();
        }
    }
}
