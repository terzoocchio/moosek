using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Moosek.Library;
using Track = Moosek.Library.Track;
using Moosek.Online;
using Moosek.Tags;

namespace Moosek.UI
{
    internal enum FixState { Waiting, Searching, Safe, Doubtful, NotFound }

    /// <summary>Una riga di "Da sistemare": che cosa manca e che cosa si propone.</summary>
    internal sealed class FixRow : INotifyPropertyChanged
    {
        private readonly Func<string, Task<byte[]?>> _download;
        private BitmapSource? _thumb;
        private bool _asked, _chosen;

        public FixRow(GapItem item, Func<string, Task<byte[]?>> download) { Item = item; _download = download; }

        public GapItem Item { get; private set; }
        public FixState State { get; private set; }
        public Candidate? Proposal { get; private set; }
        /// <summary>I campi vuoti che la proposta riempie.</summary>
        public TagEdit Edit { get; private set; } = new TagEdit();
        public bool BringsCover => Proposal != null && Proposal.CoverUrl.Length > 0 && (Item.Missing & Gap.Cover) != 0;

        public object Key => (object?)Item.Album?.Key ?? Item.Track;
        public object Picture => (object?)Item.Album ?? Item.Track;
        public string Title => Item.Album?.Title ?? Item.Track.DisplayTitle;
        public string Detail => Item.Album != null
            ? Item.Album.Artist + ", " + Text.Count(Item.Tracks.Count, "brano", "brani")
            : (Item.Track.KnownArtist.Length > 0 ? Item.Track.KnownArtist + ", " : "") + "manca " + Missing(Item.Missing);
        public bool HasProposal => State == FixState.Safe || State == FixState.Doubtful;
        public string StateText => State == FixState.Searching ? "Cerco" : State == FixState.Safe ? "Sicura" : State == FixState.Doubtful ? "Da controllare" : State == FixState.NotFound ? "Non trovato" : "";
        public string ProposalTitle => !HasProposal ? "" : Item.Album != null ? Proposal!.Album : Edit.Title ?? (Edit.Album != null ? Proposal!.Album : Proposal!.Title);
        public string ProposalDetail
        {
            get
            {
                if (!HasProposal) return "";
                if (Item.Album != null) return Proposal!.Artist;
                var parts = new List<string> { Edit.Artist ?? Proposal!.Artist }; // l'artista serve sempre, per capire se la proposta è giusta
                if (Edit.Album != null && Edit.Title != null) parts.Add("album " + Edit.Album);
                if (Edit.Year > 0) parts.Add(Edit.Year.ToString()!);
                return string.Join(", ", parts);
            }
        }

        public bool IsChosen
        {
            get => _chosen;
            set { if (_chosen == value) return; _chosen = value && HasProposal; Raise(nameof(IsChosen)); ChosenChanged?.Invoke(); }
        }
        public Action? ChosenChanged;

        /// <summary>L'immagine proposta. Si scarica solo quando la riga si vede.</summary>
        public BitmapSource? Thumb
        {
            get
            {
                if (!_asked && BringsCover) { _asked = true; _ = LoadThumb(Proposal!); }
                return _thumb;
            }
        }

        private async Task LoadThumb(Candidate of)
        {
            try
            {
                var bytes = await _download(of.ThumbUrl.Length > 0 ? of.ThumbUrl : of.CoverUrl);
                if (bytes == null || Proposal != of) return;
                _thumb = await Task.Run(() => CoverStore.Decode(bytes, 96));
                Raise(nameof(Thumb));
            }
            catch (Exception e) when (e is OnlineException || e is OperationCanceledException) { }
        }

        public void Mark(FixState state) { State = state; Raise(null); }

        public void Propose(Candidate? proposal)
        {
            Proposal = proposal;
            _thumb = null;
            _asked = false;
            Weigh(FixState.NotFound);
            _chosen = State == FixState.Safe;
            Raise(null);
        }

        /// <summary>
        /// La libreria è cambiata. Se l'utente ha scritto lui qualcosa, la proposta vale solo per ciò che resta vuoto; se non
        /// serve più a niente si può cercare ancora, con i dati nuovi.
        /// </summary>
        public void Update(GapItem item)
        {
            bool filled = item.Missing != Item.Missing;
            Item = item;
            if (filled && State != FixState.Searching) Weigh(FixState.Waiting);
            _chosen &= HasProposal;
            Raise(null);
        }

        private void Weigh(FixState useless)
        {
            Edit = WhatToWrite();
            State = Proposal == null || Edit.IsEmpty && !BringsCover ? useless : Proposal.IsSafe ? FixState.Safe : FixState.Doubtful;
        }

        /// <summary>Soltanto i campi che sono vuoti adesso.</summary>
        public TagEdit WhatToWrite() => Proposal == null || Item.Album != null ? new TagEdit() : Proposal.Fill(Item.Track);

        private static string Missing(Gap gap)
        {
            var names = new List<string>();
            if ((gap & Gap.Title) != 0) names.Add("il titolo");
            if ((gap & Gap.Artist) != 0) names.Add("l'artista");
            if ((gap & Gap.Album) != 0) names.Add("l'album");
            if ((gap & Gap.Cover) != 0) names.Add("la copertina");
            return names.Count < 2 ? string.Concat(names) : string.Join(", ", names.Take(names.Count - 1)) + " e " + names[names.Count - 1];
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void Raise(string? property) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
        public override string ToString() => Title + ". " + StateText;
    }

    /// <summary>
    /// I brani a cui manca qualcosa. Moosek cerca online e propone; si scrive solo ciò che l'utente lascia spuntato, e
    /// solo nei campi vuoti.
    /// </summary>
    internal sealed class FixPage : IPage
    {
        private const int Together = 4;
        private readonly Shell _shell;
        private readonly DockPanel _view = new DockPanel();
        private readonly ListBox _list = new ListBox { Style = Parts.Style("PlainList"), ItemContainerStyle = Parts.Style("PlainListItem"), Padding = new Thickness(16, 0, 20, 0) };
        private readonly StackPanel _filters = new StackPanel { Orientation = Orientation.Horizontal };
        private readonly TextBlock _status = Parts.Text("", 14, "Dim"), _searchText = new TextBlock(), _applyText = new TextBlock();
        private readonly Button _search, _apply;
        private readonly Dictionary<object, FixRow> _rows = new Dictionary<object, FixRow>();
        private List<FixRow> _all = new List<FixRow>(), _shown = new List<FixRow>();
        private Gap _filter;
        private Catalog? _seen;
        private CancellationTokenSource? _work;

        public FixPage(Shell shell)
        {
            _shell = shell;
            _search = new Button { Style = Parts.Style("PillButton"), Content = _searchText };
            _apply = new Button { Style = Parts.Style("PillButton"), Content = _applyText, Margin = new Thickness(8, 0, 0, 0) };
            _search.Click += (s, e) => { if (_work != null) _work.Cancel(); else _ = SearchAll(); };
            _apply.Click += (s, e) => _ = shell.Write(Apply);

            var bar = new DockPanel { Margin = new Thickness(24, 0, 20, 14), LastChildFill = true };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            buttons.Children.Add(_search);
            buttons.Children.Add(_apply);
            DockPanel.SetDock(buttons, Dock.Right);
            _status.TextWrapping = TextWrapping.Wrap;
            _status.VerticalAlignment = VerticalAlignment.Center;
            _status.Margin = new Thickness(0, 0, 16, 0);
            bar.Children.Add(buttons);
            bar.Children.Add(_status);
            _filters.Margin = new Thickness(24, 4, 24, 12);
            foreach (UIElement top in new UIElement[] { _filters, bar }) { DockPanel.SetDock(top, Dock.Top); _view.Children.Add(top); }
            _view.Children.Add(_list);

            _list.ItemTemplate = (DataTemplate)Application.Current.FindResource("FixItem");
            _list.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) => { if ((e.OriginalSource as FrameworkElement)?.Tag as string == "choose" && ((FrameworkElement)e.OriginalSource).DataContext is FixRow row) shell.Edit(row.Item.Tracks, search: true); }));
            _list.PreviewKeyDown += (s, e) =>
            {
                if (!(_list.SelectedItem is FixRow row)) return;
                if (e.Key == Key.Enter) { shell.Edit(row.Item.Tracks, search: true); e.Handled = true; }
                else if (e.Key == Key.Space) { row.IsChosen = !row.IsChosen; e.Handled = true; }
            };
            _list.ContextMenuOpening += (s, e) =>
            {
                if (!(_list.SelectedItem is FixRow row)) return;
                Menus.Open(row.Item.Album != null ? Menus.ForAlbum(shell, row.Item.Album) : Menus.ForTracks(shell, row.Item.Tracks, () => shell.Play(row.Item.Tracks, 0, row.Title), null, () => { }), _list, null);
                e.Handled = true;
            };
        }

        public UIElement View => _view;
        public (IReadOnlyList<Track>, string) Playable => (_shown.SelectMany(r => r.Item.Tracks).ToList(), "Da sistemare");
        public IReadOnlyList<Track> Selection => (_list.SelectedItem as FixRow)?.Item.Tracks ?? new Track[0];
        public void TakeFocus() => _list.Focus();
        public bool Back() => false;

        public void Refresh()
        {
            if (_seen == _shell.Library.Catalog) return;
            _seen = _shell.Library.Catalog;
            _all = Gaps.Find(_shell.Library.Tracks, _seen).Select(item =>
            {
                object key = (object?)item.Album?.Key ?? item.Track;
                if (!_rows.TryGetValue(key, out var row)) _rows[key] = row = new FixRow(item, url => _shell.Core.Finder.DownloadImage(url, CancellationToken.None)) { ChosenChanged = ShowStatus };
                else if (row.Item.Missing != item.Missing || row.Item.Album != item.Album) row.Update(item);
                return row;
            }).ToList();
            var alive = new HashSet<FixRow>(_all);
            foreach (var gone in _rows.Where(p => !alive.Contains(p.Value)).Select(p => p.Key).ToList()) _rows.Remove(gone);
            Filter();
        }

        private void Filter()
        {
            _filters.Children.Clear();
            foreach (var (gap, label) in new[] { (Gap.None, "Tutto"), (Gap.Cover, "Senza copertina"), (Gap.Album, "Senza album"), (Gap.Artist, "Senza artista"), (Gap.Title, "Senza titolo") })
            {
                int count = _all.Count(r => gap == Gap.None || (r.Item.Missing & gap) != 0);
                if (gap != Gap.None && count == 0) { if (_filter == gap) _filter = Gap.None; continue; }
                var button = new RadioButton { Style = Parts.Style("TextTab"), GroupName = "Lacune", FontSize = 13, Margin = new Thickness(0, 0, 14, 0), Content = label + " " + count.ToString("N0", Text.Italian), IsChecked = _filter == gap };
                button.Checked += (s, e) => { _filter = gap; Fill(); };
                _filters.Children.Add(button);
            }
            Fill();
        }

        private void Fill()
        {
            _shown = _all.Where(r => _filter == Gap.None || (r.Item.Missing & _filter) != 0).ToList();
            double offset = TrackList.FindScroller(_list)?.VerticalOffset ?? 0;
            object? selected = _list.SelectedItem;
            FocusKeeper.Hold(_list, () =>
            {
                _list.ItemsSource = _shown;
                _list.SelectedItem = selected; // chi è sistemato sparisce, e con lui la scelta
                TrackList.FindScroller(_list)?.ScrollToVerticalOffset(offset);
            });
            ShowStatus();
        }

        private void ShowStatus()
        {
            int waiting = _shown.Count(r => r.State == FixState.Waiting), chosen = _shown.Count(r => r.IsChosen), found = _shown.Count(r => r.HasProposal);
            bool working = _work != null;
            _search.Visibility = working || waiting > 0 ? Visibility.Visible : Visibility.Collapsed;
            _search.Style = Parts.Style(working || chosen > 0 ? "QuietButton" : "PillButton");
            _searchText.Text = working ? "Ferma" : waiting == _shown.Count ? "Cerca online" : "Continua a cercare";
            _apply.Visibility = found > 0 && !working ? Visibility.Visible : Visibility.Collapsed;
            _apply.IsEnabled = chosen > 0;
            _applyText.Text = "Applica " + chosen.ToString("N0", Text.Italian);
            if (working) return;
            _status.Text = _shown.Count == 0 ? "Non manca nulla. Titoli, artisti, album e copertine sono tutti al loro posto."
                : found > 0 ? "Le proposte sicure sono già spuntate. Si riempie solo ciò che manca, e si può annullare."
                : waiting == 0 ? "Per questi non ho trovato nulla. Con «Scegli» puoi cercare a mano."
                : "Moosek cerca online quello che manca e ti mostra le proposte prima di scriverle.";
        }

        // ---- Ricerca

        private async Task SearchAll()
        {
            Queue<FixRow> jobs = new Queue<FixRow>(_shown.Where(r => r.State == FixState.Waiting));
            int total = jobs.Count, done = 0, errors = 0;
            string? error = null;
            CancellationTokenSource search = new CancellationTokenSource();
            _work = search;
            ShowStatus();
            void Progress() => _status.Text = $"Cerco online, {done.ToString("N0", Text.Italian)} di {total.ToString("N0", Text.Italian)}";
            Progress();

            async Task Worker(CancellationTokenSource work)
            {
                while (jobs.Count > 0 && !work.IsCancellationRequested)
                {
                    var row = jobs.Dequeue();
                    row.Mark(FixState.Searching);
                    try
                    {
                        row.Propose(await Find(_shell.Core.Finder, row.Item, work.Token));
                        errors = 0;
                    }
                    catch (OperationCanceledException) { row.Mark(FixState.Waiting); }
                    catch (OnlineException e)
                    {
                        row.Mark(FixState.Waiting);
                        error = e.Message;
                        if (++errors >= Together) work.Cancel(); // il servizio è fermo: inutile insistere
                    }
                    done++;
                    Progress();
                }
            }

            await Task.WhenAll(Enumerable.Range(0, Together).Select(_ => Worker(search)));
            _work = null;
            ShowStatus();
            if (error != null && errors > 0) _shell.Stage.Notify(new Notice { Text = error, IsError = true, Action = "Riprova", Run = () => _ = SearchAll() });
        }

        internal static async Task<Candidate?> Find(MetadataFinder finder, GapItem item, CancellationToken cancel)
        {
            if (item.Album != null) return (await finder.Covers(item.Album.Artist, item.Album.Title, cancel, quick: true)).FirstOrDefault();
            var best = (await finder.Search(Wanted.From(item.Track), cancel, quick: true)).FirstOrDefault();
            return best == null ? null : await finder.Complete(best, cancel);
        }

        // ---- Scrittura

        private async Task Apply()
        {
            var chosen = _shown.Where(r => r.IsChosen).ToList();
            if (chosen.Count == 0) return;
            var work = _work = new CancellationTokenSource();
            ShowStatus();
            var total = new EditOutcome();
            var undo = new List<Func<Task<EditOutcome>>>();
            int done = 0, missingImages = 0, failures = 0;
            string? offline = null;
            foreach (var row in chosen)
            {
                if (work.IsCancellationRequested || failures >= Together) break; // internet si è fermato: gli altri restano qui, pronti
                _status.Text = $"Salvo {++done} di {chosen.Count}";
                byte[]? image = null;
                if (row.BringsCover)
                {
                    try { image = await _shell.Core.Finder.DownloadImage(row.Proposal!.CoverUrl, work.Token); failures = 0; }
                    catch (OperationCanceledException) { break; }
                    catch (OnlineException e) { failures++; offline = e.Message; }
                    if (image == null) missingImages++;
                }
                EditOutcome outcome;
                if (row.Item.Album != null)
                {
                    if (image == null) continue;
                    outcome = await AlbumCovers.Write(_shell, row.Item.Tracks, image);
                }
                else
                {
                    var edit = row.WhatToWrite();
                    edit.Cover = image;
                    outcome = await _shell.Core.Tags.Apply(new[] { (row.Item.Track, edit) });
                }
                total.Saved += outcome.Saved;
                total.Errors.AddRange(outcome.Errors);
                if (outcome.Undo != null) undo.Add(outcome.Undo);
            }
            _work = null;
            if (undo.Count > 0) total.Undo = async () =>
            {
                var back = new EditOutcome();
                foreach (var step in Enumerable.Reverse(undo)) { var one = await step(); back.Saved += one.Saved; back.Errors.AddRange(one.Errors); }
                return back;
            };
            _shell.Report(total, Text.Count(total.Saved, "brano sistemato", "brani sistemati"));
            if (missingImages > 0 && total.Errors.Count == 0) _shell.Stage.Notify(new Notice { Text = Text.Count(missingImages, "copertina non si è potuta scaricare", "copertine non si sono potute scaricare") + (offline == null ? "" : ". " + offline), IsError = true });
            ShowStatus();
        }
    }
}
