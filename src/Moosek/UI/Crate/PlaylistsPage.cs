using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Moosek.Library;

namespace Moosek.UI
{
    /// <summary>Le playlist: quelle che si compilano da sole, quelle create in Moosek e quelle trovate nelle cartelle di musica.</summary>
    internal sealed class PlaylistsPage : IPage
    {
        private readonly Shell _shell;
        private readonly SplitView _view;
        private readonly TrackList _tracks;
        private readonly TextBox _name = new TextBox { Style = Parts.Style("TextField"), FontSize = 28, FontWeight = FontWeights.SemiBold, Height = 46, Padding = new Thickness(4, 0, 6, 0), Margin = new Thickness(-6, 0, 8, 0), HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 120 };
        private readonly TextBlock _detail = Parts.Text("", 14, "Dim"), _empty = Parts.Text("", 15, "Dim");
        private readonly StackPanel _header = new StackPanel { Margin = new Thickness(8, 0, 8, 12) };
        private readonly Button _back, _remove, _rules, _first;
        private readonly WrapPanel _actions;
        private readonly Grid _detailView = new Grid();
        private Playlist? _playlist;
        private string _shownName = "";
        private bool _filling;

        public PlaylistsPage(Shell shell)
        {
            _shell = shell;
            _tracks = new TrackList(shell, "SongRow") { AllowDrop = true };
            _back = Parts.Button("IconButton", "Back", null, "Tutte le playlist (Esc)", () => _view!.Leave());
            _back.HorizontalAlignment = HorizontalAlignment.Left;
            _back.Margin = new Thickness(-8, 0, 0, 4);
            _remove = Parts.Button("QuietButton", "Trash", null, "Elimina la playlist", () => shell.RemovePlaylist(_playlist!));
            _detail.Margin = new Thickness(0, 2, 0, 14);
            _detail.TextWrapping = _empty.TextWrapping = TextWrapping.Wrap;
            _rules = Parts.Button("QuietButton", "Filter", null, "Cambia le regole", () => shell.Stage.OpenSheet(new RulesSheet(shell, _playlist)));
            _actions = Parts.Actions(shell, () => Playable, _rules, _remove);
            _name.SetResourceReference(Control.BackgroundProperty, "Ground");
            System.Windows.Automation.AutomationProperties.SetName(_name, "Nome della playlist");
            _name.LostKeyboardFocus += (s, e) => { if (!_tracks.IsFilling) Rename(); };
            _name.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { Rename(); _tracks.FocusFirst(); e.Handled = true; }
                else if (e.Key == Key.Escape) { _name.Text = _playlist?.Name ?? ""; _tracks.Focus(); e.Handled = true; }
            };
            _header.Children.Add(_back);
            _header.Children.Add(_name);
            _header.Children.Add(_detail);
            _header.Children.Add(_actions);
            _header.Children.Add(_empty);
            _first = Parts.Button("PillButton", "Plus", "Nuova playlist", "", () => shell.NewPlaylist(new Track[0]));
            _first.HorizontalAlignment = HorizontalAlignment.Left;
            _first.Margin = new Thickness(0, 16, 0, 0);
            _header.Children.Add(_first);

            var list = new ListBox { ItemTemplate = (DataTemplate)Application.Current.FindResource("PlaylistItem"), AllowDrop = true };
            TextSearch.SetTextPath(list, "Name");
            list.SelectionChanged += (s, e) => { if (!_filling && list.SelectedItem is Playlist playlist) Show(playlist, fromTop: true); };
            list.KeyDown += (s, e) =>
            {
                if (_playlist == null || _playlist.IsAutomatic) return;
                if (e.Key == Key.F2) { StartRename(); e.Handled = true; }
                else if (e.Key == Key.Delete) { shell.RemovePlaylist(_playlist); e.Handled = true; }
            };
            list.ContextMenuOpening += (s, e) =>
            {
                if (!(list.SelectedItem is Playlist playlist)) return;
                Menus.Open(playlist.IsAutomatic ? Menus.ForAutomatic(shell, playlist, Tracks()) : Menus.ForPlaylist(shell, playlist, Tracks(), StartRename), list, null);
                e.Handled = true;
            };
            list.DragOver += (s, e) => { e.Effects = TrackDrag.Current != null && Under(e) != null ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
            list.Drop += (s, e) => { if (TrackDrag.Current is TrackDrag drag && Under(e) is Playlist target) shell.AddToPlaylist(target, drag.Tracks); e.Handled = true; };
            var create = Parts.Button("QuietButton", "Plus", "Nuova playlist", "", () => shell.NewPlaylist(new Track[0]));
            create.HorizontalAlignment = HorizontalAlignment.Left;
            create.Margin = new Thickness(24, 2, 16, 0);
            var byRules = Parts.Button("QuietButton", "Filter", "Playlist con regole", "", () => shell.Stage.OpenSheet(new RulesSheet(shell)));
            byRules.HorizontalAlignment = HorizontalAlignment.Left;
            byRules.Margin = new Thickness(24, 6, 16, 12);
            var above = new StackPanel();
            above.Children.Add(create);
            above.Children.Add(byRules);
            _detailView.Children.Add(_tracks);
            _view = new SplitView(list, above, _detailView) { Activated = () => { if (_playlist != null) shell.PlayInOrder(Tracks(), _playlist.Name); } };
            list.ItemContainerStyle = Parts.Style("PlaylistListItem");
            _view.LayoutChanged += () => _back.Visibility = _view.ShowsOnlyDetail ? Visibility.Visible : Visibility.Collapsed;
            shell.Core.Playlists.Changed += () => { if (_view.IsVisible) Refresh(); };
        }

        private static Playlist? Under(DragEventArgs e) => TrackList.Ancestor<ListBoxItem>(e.OriginalSource as DependencyObject, typeof(ListBox))?.DataContext is Playlist playlist && !playlist.IsFixed ? playlist : null;

        public UIElement View => _view;
        public (IReadOnlyList<Track> Tracks, string Name) Playable => (Tracks(), _playlist?.Name ?? "");
        public IReadOnlyList<Track> Selection => _tracks.SelectedTracks;
        public bool Back() => _view.Leave();
        public void TakeFocus()
        {
            if (_view.ShowsOnlyDetail) _tracks.FocusFirst();
            else ((_view.List.ItemContainerGenerator.ContainerFromItem(_view.List.SelectedItem) as UIElement) ?? _view.List).Focus();
        }

        private IReadOnlyList<Track> Tracks() => _tracks.Rows.OfType<TrackRow>().Select(r => r.Track).ToList();

        public void Open(Playlist playlist, bool rename)
        {
            Refresh();
            _view.List.SelectedItem = playlist;
            _view.List.ScrollIntoView(playlist);
            _view.Enter();
            if (rename) _view.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(StartRename));
        }

        private void StartRename()
        {
            _view.Enter();
            _name.Focus();
            _name.SelectAll();
        }

        private void Rename()
        {
            if (_playlist == null || _name.Text.Trim() == _playlist.Name) return;
            if (_name.Text.Trim().Length == 0) { _name.Text = _playlist.Name; return; }
            var renamed = _shell.RenamePlaylist(_playlist, _name.Text);
            _playlist = renamed;
            Refresh();
        }

        public void Refresh()
        {
            var own = _shell.Core.Playlists.Items;
            var automatic = _shell.Core.Automatic;
            var items = own.ToList();
            _shell.Core.FillByRules();
            if (_shell.Library.Tracks.Count > 0)
            {
                automatic.Update(_shell.Library.Tracks, _shell.Library.Catalog); // adesso e poi basta: un elenco che cambia mentre lo si legge confonde
                automatic.Items[automatic.Items.Count - 1].EndsGroup = own.Count > 0;
                items.InsertRange(0, automatic.Items);
            }
            // Una copia appena nata prende il posto dell'originale che si stava guardando.
            var current = items.FirstOrDefault(p => p == _playlist) ?? own.FirstOrDefault(p => _playlist != null && p.Origin.Length > 0 && p.Origin == _playlist.File) ?? items.FirstOrDefault();
            _filling = true;
            _view.Fill(items, current, another: current != _playlist);
            _filling = false;
            _first.Visibility = current == null ? Visibility.Visible : Visibility.Collapsed;
            if (current != null) { Show(current, fromTop: current != _playlist); return; }
            _playlist = null;
            _name.Visibility = _detail.Visibility = _actions.Visibility = Visibility.Collapsed;
            Explain("Una playlist raccoglie i brani che scegli tu. Creane una qui, oppure da qualunque brano con il tasto destro.");
            _tracks.Show(new Row[] { new ElementRow(_header) });
        }

        /// <param name="playlist">La playlist da mostrare.</param>
        /// <param name="fromTop">Se ricominciare dall'inizio.</param>
        /// <param name="outside">I file fuori dalla libreria già cercati; nullo quello che non c'è.</param>
        private void Show(Playlist playlist, bool fromTop, IReadOnlyDictionary<string, Track?>? outside = null)
        {
            _playlist = playlist;
            _tracks.ContextName = playlist.Name;
            _name.Visibility = _detail.Visibility = _actions.Visibility = Visibility.Visible;
            if (!_name.IsKeyboardFocused || _name.Text == _shownName) _name.Text = playlist.Name; // ciò che si sta scrivendo non si tocca
            _shownName = playlist.Name;
            bool automatic = playlist.IsAutomatic, fixedList = playlist.IsFixed;
            Hint.SetText(_remove, playlist.IsOwn ? "Elimina la playlist" : "Nascondi la playlist");
            _rules.Visibility = playlist.Rules != null ? Visibility.Visible : Visibility.Collapsed;
            _remove.Visibility = automatic ? Visibility.Collapsed : Visibility.Visible;
            _name.IsReadOnly = automatic;
            _name.Focusable = _name.IsHitTestVisible = !automatic;
            _tracks.Removed = fixedList ? (Action<IReadOnlyList<TrackRow>>?)null : Remove;
            _tracks.Reordered = fixedList ? (Action<IReadOnlyList<TrackRow>, TrackRow?>?)null : Move;
            _tracks.Received = fixedList ? (Action<IReadOnlyList<Track>, TrackRow?>?)null : Insert;

            var rows = new List<Row> { new ElementRow(_header) };
            int missing = 0;
            var elsewhere = new List<string>();
            for (int i = 0; i < playlist.Paths.Count; i++)
            {
                string path = playlist.Paths[i];
                var track = _shell.Library.Find(path);
                if (track == null && (outside == null || !outside.TryGetValue(path, out track)))
                {
                    var loading = _shell.Library.Load(path); // un file fuori dalle cartelle della libreria
                    if (loading.IsCompleted) track = loading.Result;
                    if (track == null) { elsewhere.Add(path); continue; }
                }
                if (track == null) { missing++; continue; }
                rows.Add(new TrackRow(track) { Position = i });
            }
            int count = rows.Count - 1;
            _detail.Text = (count > 0 ? Parts.Summary(rows.OfType<TrackRow>().Select(r => r.Track).ToList()) : "Nessun brano") +
                           (missing > 0 ? ". " + (missing == 1 ? "Un file non si trova più" : missing + " file non si trovano più") : "") +
                           (fixedList ? count == 0 ? "" : playlist == _shell.Core.Automatic.Most ? ". Il conteggio resta su questo PC" : ". Si aggiorna da sola" : playlist.IsOwn ? "" : ". Dal file " + System.IO.Path.GetFileName(playlist.File));
            foreach (UIElement button in _actions.Children) if (button != _remove && button != _rules) button.Visibility = count + elsewhere.Count > 0 ? Visibility.Visible : Visibility.Collapsed; // niente da suonare, niente pulsanti
            Explain(playlist.Paths.Count > 0 ? "" : fixedList ? WhyEmpty(playlist) : "Trascina qui dei brani, oppure aggiungili con il tasto destro da qualunque elenco.");
            _tracks.Show(rows, fromTop);
            if (elsewhere.Count > 0) _ = LoadElsewhere(playlist, elsewhere);
        }

        private void Explain(string text)
        {
            _empty.Text = text;
            _empty.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private string WhyEmpty(Playlist playlist) => playlist.Rules != null ? "Per ora nessun brano segue queste regole." : playlist == _shell.Core.Automatic.Never ? "Hai ascoltato tutto." : "Qui compariranno i brani che ascolti di più. Il conteggio resta su questo PC.";

        private async Task LoadElsewhere(Playlist playlist, List<string> paths)
        {
            var outside = new Dictionary<string, Track?>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in paths) if (!outside.ContainsKey(path)) outside[path] = await _shell.Library.Load(path);
            if (_playlist == playlist && _view.IsVisible) Show(playlist, fromTop: false, outside);
        }

        // ---- Modifiche: le righe conoscono il proprio posto nel file, che può contenere anche brani che non si trovano

        private void Change(IReadOnlyList<TrackRow> rows, Func<List<string>, HashSet<int>, List<string>> change, Func<int, string> what)
        {
            if (_playlist == null || rows.Count == 0) return;
            _playlist = _shell.ChangePlaylist(_playlist, change(_playlist.Paths, new HashSet<int>(rows.Select(r => r.Position))), what(rows.Count));
            Refresh();
        }

        private void Remove(IReadOnlyList<TrackRow> rows) => Change(rows, (paths, gone) => paths.Where((p, i) => !gone.Contains(i)).ToList(), n => Text.Count(n, "brano tolto", "brani tolti") + " da «" + _playlist!.Name + "»");

        private void Move(IReadOnlyList<TrackRow> rows, TrackRow? before) => Change(rows, (paths, moved) =>
        {
            var result = paths.Where((p, i) => !moved.Contains(i)).ToList();
            int at = before == null ? result.Count : before.Position - moved.Count(i => i < before.Position);
            result.InsertRange(at, rows.Select(r => paths[r.Position]));
            return result;
        }, n => Text.Count(n, "brano spostato", "brani spostati"));

        private void Insert(IReadOnlyList<Track> tracks, TrackRow? before)
        {
            if (_playlist == null) return;
            var paths = _playlist.Paths.ToList();
            paths.InsertRange(before?.Position ?? paths.Count, tracks.Select(t => t.Path));
            _playlist = _shell.ChangePlaylist(_playlist, paths, Text.Count(tracks.Count, "brano aggiunto", "brani aggiunti") + " a «" + _playlist.Name + "»");
            Refresh();
        }
    }
}
