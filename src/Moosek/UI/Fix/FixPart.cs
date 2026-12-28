using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Moosek.Library;
using Track = Moosek.Library.Track;

namespace Moosek.UI
{
    /// <summary>
    /// Una parte di "Da sistemare": un elenco di proposte, i filtri, e il pulsante che le mette in pratica. Moosek propone,
    /// l'utente toglie o mette le spunte; si applicano solo le righe che si vedono.
    /// </summary>
    internal abstract class FixPart
    {
        private const string Everything = "Tutto", Alone = "Lasciati così";
        protected readonly Shell Shell;
        private readonly DockPanel _view = new DockPanel(), _bar = new DockPanel { Margin = new Thickness(24, 0, 20, 14) };
        private readonly ListBox _list = new ListBox { Style = Parts.Style("PlainList"), ItemContainerStyle = Parts.Style("PlainListItem"), Padding = new Thickness(16, 0, 20, 0) };
        private readonly StackPanel _buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        private readonly CheckBox _all = new CheckBox { Style = Parts.Style("Tick"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        private readonly TextBlock _status = Parts.Text("", 14, "Dim"), _applyText = new TextBlock();
        private readonly Button _apply, _stop;
        private Dictionary<object, FixRow> _known = new Dictionary<object, FixRow>();
        private List<FixRow> _rows = new List<FixRow>();
        private string _filter = Everything;
        private bool _many;
        private CancellationTokenSource? _work;

        protected FixPart(Shell shell)
        {
            Shell = shell;
            _apply = new Button { Style = Parts.Style("PillButton"), Content = _applyText, Margin = new Thickness(8, 0, 0, 0) };
            _apply.Click += (s, e) => _ = Apply();
            _stop = Parts.Button("QuietButton", null, "Ferma", "", () => _work?.Cancel());
            _stop.Margin = _apply.Margin;
            _buttons.Children.Add(_apply);
            _buttons.Children.Add(_stop);

            _all.Click += (s, e) => ChooseAll();
            _status.TextWrapping = TextWrapping.Wrap;
            Notes.VerticalAlignment = VerticalAlignment.Center;
            Notes.Margin = new Thickness(0, 0, 16, 0);
            Notes.Children.Add(_status);
            foreach (var (part, side) in new (UIElement, Dock)[] { (_buttons, Dock.Right), (_all, Dock.Left), (Notes, Dock.Left) }) { DockPanel.SetDock(part, side); _bar.Children.Add(part); }
            Filters.Margin = new Thickness(24, 0, 24, 6);
            foreach (var top in new UIElement[] { Filters, _bar }) { DockPanel.SetDock(top, Dock.Top); _view.Children.Add(top); }
            _view.Children.Add(_list);
            _view.SizeChanged += (s, e) => // se lo spazio è poco, i pulsanti vanno sotto
            {
                bool narrow = _view.ActualWidth < 600;
                DockPanel.SetDock(_buttons, narrow ? Dock.Bottom : Dock.Right);
                _buttons.Margin = new Thickness(narrow ? -8 : 0, narrow ? 10 : 0, 0, 0);
            };

            _list.ItemTemplate = (DataTemplate)Application.Current.FindResource("FixItem");
            _list.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                if (!(e.OriginalSource is FrameworkElement button) || !(button.DataContext is FixRow row)) return;
                if (button.Tag as string == "act") Act(row);
                else if (button.Tag as string == "more") row.IsOpen = !row.IsOpen;
            }));
            _list.PreviewKeyDown += OnKey;
            _list.ContextMenuOpening += (s, e) =>
            {
                e.Handled = true;
                if (!(_list.SelectedItem is FixRow row)) return;
                var menu = MenuFor(row);
                if (row.Memo.Length > 0)
                {
                    menu.Items.Add(new Separator());
                    menu.Items.Add(Menus.Item(row.IsLeftAlone ? "Torna a segnalarlo" : "Lascia così", row.IsLeftAlone ? null : "Check", () => Shell.LeaveAlone(row.Memo, !row.IsLeftAlone, row.Title, Sift), "Canc"));
                }
                Menus.Open(menu, _list, null);
            };
        }

        public UIElement View => _view;
        public abstract string Name { get; }
        /// <summary>Quante cose ci sono da guardare. Nullo: non si dice, perché non è detto che siano da cambiare.</summary>
        public virtual int? Count => _known.Count == 0 && !IsLoaded ? (int?)null : _rows.Count(r => !r.IsLeftAlone);
        /// <summary>Le righe che si vedono con il filtro scelto.</summary>
        public List<FixRow> Shown { get; private set; } = new List<FixRow>();
        public FixRow? Selected => _list.SelectedItem as FixRow;
        /// <summary>I dati sono arrivati almeno una volta.</summary>
        public bool IsLoaded { get; private set; }
        /// <summary>È cambiato il numero di cose da guardare.</summary>
        public event Action? CountChanged;
        public void TakeFocus() => _list.Focus();

        protected WrapPanel Filters { get; } = new WrapPanel();
        /// <summary>Lo spazio accanto ai pulsanti: lo stato e, se serve, altro sotto.</summary>
        protected StackPanel Notes { get; } = new StackPanel();
        protected IReadOnlyList<FixRow> Rows => _rows;
        protected bool IsWorking => _work != null;
        /// <summary>I modi di restringere l'elenco. Si vedono solo quelli che contengono qualcosa.</summary>
        protected virtual IEnumerable<(string Label, Func<FixRow, bool> Belongs)> Ways => Enumerable.Empty<(string, Func<FixRow, bool>)>();
        /// <summary>Il pulsante che applica: che cosa farà, a quante cose.</summary>
        protected abstract string ApplyText(IReadOnlyList<FixRow> chosen);
        protected abstract string StatusText(IReadOnlyList<FixRow> chosen);
        protected abstract Task Apply(IReadOnlyList<FixRow> chosen, CancellationToken cancel);
        /// <summary>Il pulsante della riga.</summary>
        protected virtual void Act(FixRow row) { }
        protected abstract ContextMenu MenuFor(FixRow row);

        protected void AddButton(Button button) => _buttons.Children.Insert(0, button);

        // ---- Elenco

        /// <summary>L'elenco si rifà. Le righe che c'erano già tengono la spunta, e restano aperte se lo erano.</summary>
        protected void Show<TItem, TRow>(IEnumerable<TItem> items, Func<TItem, object> key, Func<TItem, TRow> create, Action<TRow, TItem> update) where TRow : FixRow
        {
            var now = new Dictionary<object, FixRow>();
            var rows = new List<FixRow>();
            foreach (var item in items)
            {
                object first = key(item), name = first;
                for (int i = 2; now.ContainsKey(name); i++) name = (first, i);
                if (_known.TryGetValue(name, out var row)) update((TRow)row, item);
                else { row = create(item); row.ChosenChanged = () => { if (!_many) ShowStatus(); }; }
                now[name] = row;
                rows.Add(row);
            }
            _known = now;
            _rows = rows;
            IsLoaded = true;
            Sift();
        }

        /// <summary>Divide le righe tra i filtri e mostra quelle del filtro scelto.</summary>
        protected void Sift()
        {
            var alone = new HashSet<string>(Shell.Settings.LeftAlone);
            foreach (var row in _rows) row.IsLeftAlone = alone.Count > 0 && row.Memo.Length > 0 && alone.Contains(row.Memo);
            var ways = new List<(string Label, Func<FixRow, bool> Belongs)> { (Everything, r => !r.IsLeftAlone) };
            foreach (var way in Ways) ways.Add((way.Label, r => !r.IsLeftAlone && way.Belongs(r)));
            ways.Add((Alone, r => r.IsLeftAlone));
            var found = ways.Select(w => (w.Label, Rows: _rows.Where(w.Belongs).ToList())).ToList();
            var useful = found.Where((f, i) => i == 0 || f.Rows.Count > 0).ToList();
            if (useful.Count == 2 && useful[1].Rows.Count == useful[0].Rows.Count) useful.RemoveAt(1); // direbbe due volte la stessa cosa
            if (!useful.Exists(f => f.Label == _filter)) _filter = Everything;
            ShowFilters(useful.Count < 2 ? new List<(string, int)>() : useful.Select(f => (f.Label, f.Rows.Count)).ToList());
            Fill(useful.First(f => f.Label == _filter).Rows);
            CountChanged?.Invoke();
        }

        protected virtual void ShowFilters(List<(string Label, int Count)> ways)
        {
            bool focused = Filters.IsKeyboardFocusWithin;
            Filters.Children.Clear();
            foreach (var (label, count) in ways)
            {
                var button = new RadioButton { Style = Parts.Style("TextTab"), GroupName = "Filtro" + Name, FontSize = 13, Margin = new Thickness(0, 0, 14, 6), Content = label + " " + count.ToString("N0", Text.Italian), IsChecked = _filter == label };
                button.Checked += (s, e) => { _filter = label; Sift(); };
                Filters.Children.Add(button);
                if (focused && button.IsChecked == true) button.Focus();
            }
        }

        private void Fill(List<FixRow> rows)
        {
            Shown = rows;
            double offset = TrackList.FindScroller(_list)?.VerticalOffset ?? 0;
            int at = _list.SelectedIndex;
            var selected = _list.SelectedItem;
            FocusKeeper.Hold(_list, () =>
            {
                _list.ItemsSource = rows;
                _list.SelectedItem = selected;
                if (_list.SelectedItem == null && at >= 0 && _list.IsKeyboardFocusWithin) _list.SelectedIndex = Math.Min(at, rows.Count - 1); // chi era lì è a posto: si passa al vicino
                TrackList.FindScroller(_list)?.ScrollToVerticalOffset(offset);
            });
            ShowStatus();
        }

        private void ChooseAll()
        {
            var rows = Shown.Where(r => r.CanChoose).ToList();
            bool choose = rows.Exists(r => !r.IsChosen);
            _many = true; // lo stato si rifà una volta sola
            foreach (var row in rows) row.IsChosen = choose;
            _many = false;
            ShowStatus();
        }

        protected void ShowStatus()
        {
            var chosen = Shown.Where(r => r.IsChosen).ToList();
            int able = Shown.Count(r => r.CanChoose);
            _all.Visibility = able > 0 && !IsWorking ? Visibility.Visible : Visibility.Collapsed;
            FixPanel.SetHasTicks(_list, able > 0 || IsWorking);
            _all.IsChecked = chosen.Count == 0 ? false : chosen.Count == able ? true : (bool?)null;
            Hint.SetText(_all, chosen.Count == able ? "Togli tutte le spunte" : "Spunta tutto");
            _apply.Visibility = able > 0 && !IsWorking ? Visibility.Visible : Visibility.Collapsed;
            _apply.IsEnabled = chosen.Count > 0;
            _applyText.Text = ApplyText(chosen);
            _stop.Visibility = IsWorking ? Visibility.Visible : Visibility.Collapsed;
            _stop.IsEnabled = IsWorking && !_work!.IsCancellationRequested;
            if (!IsWorking) _status.Text = StatusText(chosen);
            OnStatus(chosen);
        }

        /// <summary>Lo stato è stato riscritto: si aggiorna il resto.</summary>
        protected virtual void OnStatus(IReadOnlyList<FixRow> chosen) { }

        // ---- Lavoro

        private Task Apply()
        {
            var chosen = Shown.Where(r => r.IsChosen).ToList();
            return chosen.Count == 0 ? Task.CompletedTask : Work(cancel => Apply(chosen, cancel));
        }

        /// <summary>Un lavoro alla volta, che si può fermare.</summary>
        protected async Task Work(Func<CancellationToken, Task> work)
        {
            if (IsWorking) return;
            using var cancel = _work = new CancellationTokenSource();
            cancel.Token.Register(() => _stop.IsEnabled = false); // ha capito: finisce ciò che ha in mano
            ShowStatus();
            try { await work(cancel.Token); }
            finally { _work = null; ShowStatus(); }
        }

        /// <summary>A che punto è il lavoro.</summary>
        protected void Say(string progress) { if (IsWorking) _status.Text = progress; }

        /// <summary>Come <see cref="Say"/>, ma da un altro thread e senza esagerare: "Rinomino 120 di 5.792".</summary>
        protected Action<int> Counter(string doing, int total)
        {
            var clock = Stopwatch.StartNew();
            Say(Step(0));
            return done =>
            {
                if (clock.ElapsedMilliseconds < 80 && done < total) return;
                clock.Restart();
                _view.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => Say(Step(done))));
            };
            string Step(int done) => doing + " " + done.ToString("N0", Text.Italian) + " di " + total.ToString("N0", Text.Italian);
        }

        // ---- Tastiera

        private void OnKey(object sender, KeyEventArgs e)
        {
            if (!(_list.SelectedItem is FixRow row) || Keyboard.Modifiers != ModifierKeys.None || Keyboard.FocusedElement is ButtonBase) return;
            switch (e.Key)
            {
                case Key.Space: row.IsChosen = !row.IsChosen; break;
                case Key.Right when row.HasLines: row.IsOpen = true; break;
                case Key.Left when row.IsOpen: row.IsOpen = false; break;
                case Key.Enter: if (row.HasLines) row.IsOpen = !row.IsOpen; else Act(row); break;
                case Key.Delete when row.Memo.Length > 0: Shell.LeaveAlone(row.Memo, !row.IsLeftAlone, row.Title, Sift); break;
                default: return;
            }
            e.Handled = true;
        }
    }
}
