using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Moosek.Library;
using Moosek.Tags;
using Track = Moosek.Library.Track;

namespace Moosek.UI
{
    /// <summary>Un album con qualche copertina che non c'entra: quella sbagliata, e quella degli altri.</summary>
    internal sealed class CoverRow : FixRow
    {
        private BitmapSource? _odd, _right;

        public CoverRow(OddCover item, BitmapSource? odd, BitmapSource? right) { Item = item; _odd = odd; _right = right; Suggest(true); }

        public OddCover Item { get; private set; }
        public override IReadOnlyList<Track> Tracks => Item.Odd;
        public override string Memo => MemoOf(Item);
        /// <summary>Senza percorsi: deve valere anche se i file cambiano nome.</summary>
        public static string MemoOf(OddCover item) => "Copertina|" + item.Album.Key + "|" + string.Join("|", item.Odd.Select(t => t.Disc + "." + t.Number + " " + t.DisplayTitle).OrderBy(t => t, StringComparer.Ordinal));

        public override bool HasPicture => true;
        public override bool MayBringCover => true;
        public override bool BringsCover => true;
        public override object? Picture => _odd;
        public override BitmapSource? NewPicture => _right;
        public override bool MayOpen => true;
        public override bool HasLines => Item.Odd.Count > 1;

        public override string Title => Item.Odd.Count == 1 ? Item.Odd[0].DisplayTitle : Item.Album.Title;
        public override string Detail => string.Join(", ", new[] { Item.Album.Artist, Item.Odd.Count == 1 ? Item.Album.Title : Text.Count(Item.Odd.Count, "brano", "brani") }.Where(t => t.Length > 0));
        public override string NewTitle => "Come il resto dell'album";
        public override string NewDetail => "Ce l'hanno " + Item.Right.Count + " brani su " + (Item.Right.Count + Item.Odd.Count);
        protected override IEnumerable<FixLine> Describe() => Item.Odd.Select(t => new FixLine(t.DisplayTitle, ""));

        public void Update(OddCover item, BitmapSource? odd, BitmapSource? right) { Item = item; _odd = odd; _right = right; Renew(); }
    }

    /// <summary>
    /// Le copertine diverse da quelle del resto dell'album. Per saperlo bisogna aprire ogni file: si fa solo mentre qualcuno
    /// guarda questa parte, un album alla volta, e di ciò che si è letto resta l'impronta.
    /// </summary>
    internal sealed class CoversPart : FixPart
    {
        private readonly Dictionary<(string, long, long), OddCovers.Print?> _prints = new Dictionary<(string, long, long), OddCovers.Print?>();
        private readonly Dictionary<string, ((string, long, long) OddFile, (string, long, long) RightFile, BitmapSource? Odd, BitmapSource? Right)> _pictures = new Dictionary<string, ((string, long, long), (string, long, long), BitmapSource?, BitmapSource?)>();
        private Catalog? _done;
        private volatile bool _visible;
        private bool _looking;
        private int _seen, _all;

        public CoversPart(Shell shell) : base(shell)
        {
            View.IsVisibleChanged += (s, e) => { _visible = View.IsVisible; _ = Look(); };
        }

        public override string Name => "Copertine";

        public void Refresh() => _ = Look();

        private static (string, long, long) KeyOf(Track track) => (track.Path, track.Size, track.Modified);

        private async Task Look()
        {
            if (_looking) return;
            _looking = true;
            try
            {
                while (_visible && _done != Shell.Library.Catalog)
                {
                    var catalog = Shell.Library.Catalog;
                    var albums = catalog.Albums.Where(OddCovers.IsWorthLooking).ToList();
                    var found = new List<OddCover>();
                    (_seen, _all) = (0, albums.Count);
                    ShowStatus();
                    int shown = 0;
                    foreach (var album in albums)
                    {
                        var missing = album.Tracks.Where(t => OddCovers.HasOwn(t) && !_prints.ContainsKey(KeyOf(t))).ToList();
                        if (missing.Count > 0)
                        {
                            foreach (var (key, print) in await Task.Run(() => Prints(missing))) _prints[key] = print;
                            if (!_visible || catalog != Shell.Library.Catalog) break; // le impronte lette restano: si riprende da qui
                        }
                        if (OddCovers.Judge(album, t => _prints.TryGetValue(KeyOf(t), out var p) ? p : null) is OddCover odd)
                        {
                            found.Add(odd);
                            string memo = CoverRow.MemoOf(odd);
                            Track wrong = odd.Odd[0], right = odd.Right[0];
                            if (!_pictures.TryGetValue(memo, out var had) || had.OddFile != KeyOf(wrong) || had.RightFile != KeyOf(right)) _pictures[memo] = await Task.Run(() => (KeyOf(wrong), KeyOf(right), Small(wrong), Small(right)));
                        }
                        _seen++;
                        if (found.Count > shown || _seen % 20 == 0 && missing.Count > 0) { if (found.Count > shown && !IsLoaded) Present(found); shown = found.Count; ShowStatus(); }
                    }
                    if (!_visible || catalog != Shell.Library.Catalog) continue;
                    _done = catalog;
                    Present(found);
                }
            }
            finally { _looking = false; }
        }

        private void Present(IEnumerable<OddCover> found) => Show(found, CoverRow.MemoOf, item => new CoverRow(item, _pictures[CoverRow.MemoOf(item)].Odd, _pictures[CoverRow.MemoOf(item)].Right), (row, item) => row.Update(item, _pictures[CoverRow.MemoOf(item)].Odd, _pictures[CoverRow.MemoOf(item)].Right));

        /// <summary>Di norma i brani di un album hanno la stessa identica immagine: la si guarda una volta sola.</summary>
        private static List<((string, long, long), OddCovers.Print?)> Prints(IReadOnlyList<Track> tracks)
        {
            var known = new List<(byte[] Bytes, OddCovers.Print? Print)>();
            var prints = new List<((string, long, long), OddCovers.Print?)>();
            foreach (var track in tracks)
            {
                var bytes = TagReader.ReadCover(track.Path);
                OddCovers.Print? print = null;
                if (bytes != null)
                {
                    int at = known.FindIndex(k => k.Bytes.Length == bytes.Length && k.Bytes.SequenceEqual(bytes));
                    if (at < 0) { known.Add((bytes, CoverStore.PrintOf(bytes))); at = known.Count - 1; }
                    print = known[at].Print;
                }
                prints.Add((KeyOf(track), print));
            }
            return prints;
        }

        private static BitmapSource? Small(Track track) => TagReader.ReadCover(track.Path) is byte[] bytes ? CoverStore.Decode(bytes, 96) : null;

        protected override ContextMenu MenuFor(FixRow row) => Menus.ForTracks(Shell, row.Tracks, () => Shell.Play(row.Tracks, 0, row.Title), null, () => { });
        protected override string ApplyText(IReadOnlyList<FixRow> chosen) => chosen.Count == 0 ? "Cambia copertina" : "Cambia copertina a " + Text.Count(chosen.Sum(r => r.Tracks.Count), "brano", "brani");

        protected override string StatusText(IReadOnlyList<FixRow> chosen) =>
            _done == null || _looking && _done != Shell.Library.Catalog ? "Guardo le copertine: album " + _seen.ToString("N0", Text.Italian) + " di " + _all.ToString("N0", Text.Italian) + "."
            : Shown.Count == 0 ? "In ogni album i brani hanno la stessa copertina."
            : Shown[0].IsLeftAlone ? "Questi li hai lasciati così. Dal menu del tasto destro puoi tornare a segnalarli."
            : "Brani con una copertina diversa dal resto del loro album. Si può sempre annullare.";

        protected override async Task Apply(IReadOnlyList<FixRow> chosen, CancellationToken cancel)
        {
            var items = chosen.Cast<CoverRow>().Select(r => r.Item).ToList();
            var edits = await Task.Run(() => items.SelectMany(item => TagReader.ReadCover(item.Right[0].Path) is byte[] cover ? item.Odd.Select(t => (t, new TagEdit { Cover = cover })) : Enumerable.Empty<(Track, TagEdit)>()).ToList());
            if (edits.Count > 0 && !cancel.IsCancellationRequested) await Shell.Save(edits);
        }
    }
}
