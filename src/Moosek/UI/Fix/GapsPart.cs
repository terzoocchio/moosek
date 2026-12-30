using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Moosek.Library;
using Moosek.Online;
using Moosek.Tags;
using Track = Moosek.Library.Track;

namespace Moosek.UI
{
    internal enum FixState { Waiting, Searching, Safe, Doubtful, NotFound }

    /// <summary>Che cosa manca a un brano o a un album, e che cosa si propone.</summary>
    internal sealed class GapRow : FixRow
    {
        private readonly Func<string, Task<byte[]?>> _download;
        private BitmapSource? _thumb;
        private bool _asked;

        public GapRow(GapItem item, Func<string, Task<byte[]?>> download) { Item = item; _download = download; }

        public GapItem Item { get; private set; }
        public FixState State { get; private set; }
        public Candidate? Proposal { get; private set; }
        /// <summary>I campi vuoti che la proposta riempie.</summary>
        public TagEdit Edit { get; private set; } = new TagEdit();
        public bool HasProposal => State == FixState.Safe || State == FixState.Doubtful;
        protected override bool IsReady => HasProposal;

        public override IReadOnlyList<Track> Tracks => Item.Tracks;
        public override bool HasPicture => true;
        public override bool MayBringCover => true;
        public override bool HasState => true;
        public override string ActionText => "Scegli";
        public override double ActionWidth => 56;

        public override object Picture => (object?)Item.Album ?? Item.Track;
        public override string Title => Item.Album?.Title ?? Item.Track.DisplayTitle;
        public override string Detail => Item.Album != null
            ? Item.Album.Artist + ", " + Text.Count(Item.Tracks.Count, "brano", "brani")
            : (Item.Track.KnownArtist.Length > 0 ? Item.Track.KnownArtist + ", " : "") + "manca " + Missing(Item.Missing);
        public override string StateText => State == FixState.Searching ? "Cerco" : State == FixState.Safe ? "Sicura" : State == FixState.Doubtful ? "Da controllare" : State == FixState.NotFound ? "Non trovato" : "";
        public override bool IsSure => State == FixState.Safe;
        public override bool BringsCover => Proposal != null && Proposal.CoverUrl.Length > 0 && (Item.Missing & Gap.Cover) != 0;
        public override string NewTitle => !HasProposal ? "" : Item.Album != null ? Proposal!.Album : Edit.Title ?? (Edit.Album != null ? Proposal!.Album : Proposal!.Title);
        public override string NewDetail
        {
            get
            {
                if (!HasProposal) return "";
                if (Item.Album != null) return Proposal!.Artist;
                var parts = new List<string> { Edit.Artist ?? Proposal!.Artist }; // l'artista serve sempre, per capire se la proposta è giusta
                if (Edit.Album != null && Edit.Title != null) parts.Add("album " + Edit.Album);
                if (Edit.Genre != null && (Item.Missing & Gap.Genre) != 0) parts.Add(Edit.Genre);
                if (Edit.Year > 0) parts.Add(Edit.Year.ToString()!);
                return string.Join(", ", parts);
            }
        }

        /// <summary>L'immagine proposta. Si scarica solo quando la riga si vede.</summary>
        public override BitmapSource? NewPicture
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
                Raise(nameof(NewPicture));
            }
            catch (Exception e) when (e is OnlineException || e is OperationCanceledException) { }
        }

        public void Mark(FixState state) { State = state; Renew(); }

        public void Propose(Candidate? proposal)
        {
            Proposal = proposal;
            _thumb = null;
            _asked = false;
            Weigh(FixState.NotFound);
            Suggest(State == FixState.Safe, afresh: true);
            Renew();
        }

        /// <summary>
        /// La libreria è cambiata. Se l'utente ha scritto lui qualcosa, la proposta vale solo per ciò che resta vuoto; se non
        /// serve più a niente si può cercare ancora, con i dati nuovi.
        /// </summary>
        public void Update(GapItem item)
        {
            bool filled = item.Missing != Item.Missing;
            if (!filled && item.Album == Item.Album) return;
            Item = item;
            if (filled && State != FixState.Searching) Weigh(FixState.Waiting);
            Renew();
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
            bool minor = names.Count == 0; // a chi manca il titolo, dire che manca anche l'anno non serve
            if (minor && (gap & Gap.Genre) != 0) names.Add("il genere");
            if (minor && (gap & Gap.Year) != 0) names.Add("l'anno");
            return names.Count < 2 ? string.Concat(names) : string.Join(", ", names.Take(names.Count - 1)) + " e " + names[names.Count - 1];
        }
    }

    /// <summary>
    /// I brani a cui manca qualcosa. Moosek cerca online e propone; si scrive solo ciò che l'utente lascia spuntato, e
    /// solo nei campi vuoti.
    /// </summary>
    internal sealed class GapsPart : FixPart
    {
        private const int Together = 4;
        private readonly TextBlock _searchText = new TextBlock();
        private readonly Button _search;

        public GapsPart(Shell shell) : base(shell)
        {
            _search = new Button { Content = _searchText };
            _search.Click += (s, e) => _ = Work(SearchAll);
            AddButton(_search);
        }

        public override string Name => "Dati mancanti";
        protected override IEnumerable<(string, Func<FixRow, bool>)> Ways => new[] { (Gap.Cover, "Senza copertina"), (Gap.Album, "Senza album"), (Gap.Artist, "Senza artista"), (Gap.Title, "Senza titolo"), (Gap.Genre, "Senza genere"), (Gap.Year, "Senza anno") }
            .Select(g => (g.Item2, (Func<FixRow, bool>)(r => (((GapRow)r).Item.Missing & g.Item1) != 0)));

        public void Refresh() => Show(Gaps.Find(Shell.Library.Tracks, Shell.Library.Catalog), item => (object?)item.Album?.Key ?? item.Track,
            item => new GapRow(item, url => Shell.Core.Finder.DownloadImage(url, CancellationToken.None)), (row, item) => row.Update(item));

        protected override void Act(FixRow row) => Shell.Edit(row.Tracks, search: true);

        protected override ContextMenu MenuFor(FixRow row) => ((GapRow)row).Item.Album is Album album
            ? Menus.ForAlbum(Shell, album)
            : Menus.ForTracks(Shell, row.Tracks, () => Shell.Play(row.Tracks, 0, row.Title), null, () => { });

        protected override string ApplyText(IReadOnlyList<FixRow> chosen) => "Applica " + chosen.Count.ToString("N0", Text.Italian);

        protected override string StatusText(IReadOnlyList<FixRow> chosen) =>
            Shown.Count == 0 ? "Non manca nulla. Titoli, artisti, album, copertine, generi e anni sono tutti al loro posto."
            : Shown.Any(r => r.CanChoose) ? "Le proposte sicure sono già spuntate. Si riempie solo ciò che manca, e si può annullare."
            : Shown.All(r => ((GapRow)r).State != FixState.Waiting) ? "Per questi non ho trovato nulla. Con «Scegli» puoi cercare a mano."
            : "Moosek cerca online quello che manca e ti mostra le proposte prima di scriverle.";

        protected override void OnStatus(IReadOnlyList<FixRow> chosen)
        {
            int waiting = Shown.Count(r => ((GapRow)r).State == FixState.Waiting);
            _search.Visibility = waiting > 0 && !IsWorking ? Visibility.Visible : Visibility.Collapsed;
            _search.Style = Parts.Style(chosen.Count > 0 ? "QuietButton" : "PillButton");
            _searchText.Text = waiting == Shown.Count ? "Cerca online" : "Continua a cercare";
        }

        // ---- Ricerca

        private async Task SearchAll(CancellationToken stop)
        {
            using CancellationTokenSource search = CancellationTokenSource.CreateLinkedTokenSource(stop);
            Queue<GapRow> jobs = new Queue<GapRow>(Shown.Cast<GapRow>().Where(r => r.State == FixState.Waiting));
            int total = jobs.Count, done = 0, errors = 0;
            string? error = null;
            void Progress() => Say($"Cerco online, {done.ToString("N0", Text.Italian)} di {total.ToString("N0", Text.Italian)}");
            Progress();

            async Task Worker()
            {
                while (jobs.Count > 0 && !search.IsCancellationRequested)
                {
                    var row = jobs.Dequeue();
                    row.Mark(FixState.Searching);
                    try
                    {
                        row.Propose(await Find(Shell.Core.Finder, row.Item, search.Token));
                        errors = 0;
                    }
                    catch (OperationCanceledException) { row.Mark(FixState.Waiting); }
                    catch (OnlineException e)
                    {
                        row.Mark(FixState.Waiting);
                        error = e.Message;
                        if (++errors >= Together) search.Cancel(); // il servizio è fermo: inutile insistere
                    }
                    done++;
                    Progress();
                }
            }

            await Task.WhenAll(Enumerable.Range(0, Together).Select(_ => Worker()));
            if (error != null && errors > 0) Shell.Stage.Notify(new Notice { Text = error, IsError = true, Action = "Riprova", Run = () => _ = Work(SearchAll) });
        }

        internal static async Task<Candidate?> Find(MetadataFinder finder, GapItem item, CancellationToken cancel)
        {
            if (item.Album != null) return (await finder.Covers(item.Album.Artist, item.Album.Title, cancel, quick: true)).FirstOrDefault();
            var best = (await finder.Search(Wanted.From(item.Track), cancel, quick: true)).FirstOrDefault();
            return best == null ? null : await finder.Complete(best, cancel, year: item.Track.Year == 0);
        }

        // ---- Scrittura

        protected override Task Apply(IReadOnlyList<FixRow> chosen, CancellationToken cancel) => Shell.Write(async () =>
        {
            var total = new EditOutcome();
            var undo = new List<Func<Task<EditOutcome>>>();
            int done = 0, missingImages = 0, failures = 0;
            string? offline = null;
            foreach (GapRow row in chosen)
            {
                if (cancel.IsCancellationRequested || failures >= Together) break; // internet si è fermato: gli altri restano qui, pronti
                Say($"Salvo {++done} di {chosen.Count}");
                byte[]? image = null;
                if (row.BringsCover)
                {
                    try { image = await Shell.Core.Finder.DownloadImage(row.Proposal!.CoverUrl, cancel); failures = 0; }
                    catch (OperationCanceledException) { break; }
                    catch (OnlineException e) { failures++; offline = e.Message; }
                    if (image == null) missingImages++;
                }
                EditOutcome outcome;
                if (row.Item.Album != null)
                {
                    if (image == null) continue;
                    outcome = await AlbumCovers.Write(Shell, row.Item.Tracks, image);
                }
                else
                {
                    var edit = row.WhatToWrite();
                    edit.Cover = image;
                    outcome = await Shell.Core.Tags.Apply(new[] { (row.Item.Track, edit) });
                }
                total.Saved += outcome.Saved;
                total.Errors.AddRange(outcome.Errors);
                if (outcome.Undo != null) undo.Add(outcome.Undo);
            }
            if (undo.Count > 0) total.Undo = async () =>
            {
                var back = new EditOutcome();
                foreach (var step in Enumerable.Reverse(undo)) { var one = await step(); back.Saved += one.Saved; back.Errors.AddRange(one.Errors); }
                return back;
            };
            Shell.Report(total, Text.Count(total.Saved, "brano sistemato", "brani sistemati"));
            if (missingImages > 0 && total.Errors.Count == 0) Shell.Stage.Notify(new Notice { Text = Text.Count(missingImages, "copertina non si è potuta scaricare", "copertine non si sono potute scaricare") + (offline == null ? "" : ". " + offline), IsError = true });
        });
    }
}
