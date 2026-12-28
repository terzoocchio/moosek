using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using Moosek.Library;
using Moosek.Tags;
using Track = Moosek.Library.Track;

namespace Moosek.UI
{
    /// <summary>Un dato scritto male: com'è, e come andrebbe scritto.</summary>
    internal sealed class UntidyRow : FixRow
    {
        private IReadOnlyList<Track> _tracks = new Track[0];

        public UntidyRow(UntidyItem item) { Item = item; Take(item); Suggest(true); }

        public UntidyItem Item { get; private set; }
        public override IReadOnlyList<Track> Tracks => _tracks;
        private Track First => _tracks[0];
        private bool IsAboutMany => Item.Kind == UntidyKind.Artist || Item.Kind == UntidyKind.Genre; // vale per tutta la libreria, non per un album

        /// <summary>Senza percorsi: deve valere anche se il file cambia nome.</summary>
        public static string MemoOf(UntidyItem item) => string.Join("|", item.Kind.ToString(), item.Before, item.After, item.Kind == UntidyKind.Artist || item.Kind == UntidyKind.Genre ? "" : item.Edits[0].Track.ArtistKey + "|" + item.Edits[0].Track.AlbumKey);
        public override string Memo => MemoOf(Item);

        public override bool MayOpen => true;
        public override bool HasLines => _tracks.Count > 1;
        public override string ActionText => "Modifica";
        public override double ActionWidth => 68;

        public override string Title => Item.Before.StartsWith("senza album", StringComparison.Ordinal) ? "S" + Item.Before.Substring(1) : Item.Before;
        public override string Detail
        {
            get
            {
                string count = Text.Count(_tracks.Count, "brano", "brani");
                if (IsAboutMany) return (Item.Kind == UntidyKind.Artist ? "Artista di " : "Genere di ") + count;
                string artist = First.AlbumGroup?.Artist ?? First.KnownArtist;
                return string.Join(", ", new[] { artist, Item.Kind == UntidyKind.Title ? First.Album : count }.Where(t => t.Length > 0));
            }
        }
        public override string NewTitle => Item.After.Length > 0 ? Item.After : "Nessun genere";
        public override string NewDetail
        {
            get
            {
                if (Item.Kind != UntidyKind.Title) return Item.Why;
                string more = Say(Item.Edits[0].Edit, except: UntidyKind.Title);
                return more.Length == 0 ? Item.Why : Item.Why + ". Si aggiunge: " + more;
            }
        }

        protected override IEnumerable<FixLine> Describe() => Item.Edits.Select(e => new FixLine(
            Item.Kind == UntidyKind.Number ? e.Track.FileName : e.Track.DisplayTitle + (IsAboutMany && e.Track.Album.Length > 0 ? ", " + e.Track.Album : Item.Kind == UntidyKind.Album && e.Track.Number > 0 ? ", traccia " + e.Track.Number : ""),
            Say(e.Edit, except: null)));

        /// <summary>Che cosa si scriverà in un brano: "artista Laura Pausini, traccia 5".</summary>
        private static string Say(TagEdit edit, UntidyKind? except)
        {
            var words = new List<string>();
            void Add(string name, string? value) { if (value != null) words.Add(value.Length > 0 ? name + " " + value : "senza " + name); }
            if (except != UntidyKind.Title) Add("titolo", edit.Title);
            Add("artista", edit.Artist);
            if (edit.AlbumArtist != edit.Artist) Add("artista dell'album", edit.AlbumArtist);
            Add("album", edit.Album);
            Add("genere", edit.Genre);
            if (edit.Year != null) words.Add(edit.Year == 0 ? "senza anno" : "anno " + edit.Year);
            if (edit.Number != null) words.Add(edit.Number == 0 ? "senza numero" : "traccia " + edit.Number);
            if (edit.Disc != null) words.Add(edit.Disc == 0 ? "senza disco" : "disco " + edit.Disc);
            return string.Join(", ", words);
        }

        public void Update(UntidyItem item) { Take(item); Renew(); }

        private void Take(UntidyItem item) { Item = item; _tracks = item.Edits.Select(e => e.Track).ToList(); }
    }

    /// <summary>I dati che ci sono, ma scritti male. Li trova confrontando i brani tra loro, senza internet.</summary>
    internal sealed class UntidyPart : FixPart
    {
        // Lo stesso brano può comparire in più righe: dove due dicono cose diverse vale la prima di questa lista.
        private static readonly UntidyKind[] Order = { UntidyKind.Number, UntidyKind.Album, UntidyKind.Artist, UntidyKind.Genre, UntidyKind.Title };

        public UntidyPart(Shell shell) : base(shell) { }

        public override string Name => "Scritti male";
        protected override IEnumerable<(string, Func<FixRow, bool>)> Ways => new[] { (UntidyKind.Artist, "Artisti"), (UntidyKind.Album, "Album"), (UntidyKind.Number, "Numeri"), (UntidyKind.Genre, "Generi"), (UntidyKind.Title, "Titoli") }
            .Select(k => (k.Item2, (Func<FixRow, bool>)(r => ((UntidyRow)r).Item.Kind == k.Item1)));

        public void Refresh(IEnumerable<UntidyItem> items) => Show(items, item => (UntidyRow.MemoOf(item), item.Edits[0].Track), item => new UntidyRow(item), (row, item) => row.Update(item));

        protected override void Act(FixRow row) => Shell.Edit(row.Tracks);
        protected override ContextMenu MenuFor(FixRow row) => Menus.ForTracks(Shell, row.Tracks, () => Shell.Play(row.Tracks, 0, row.Title), null, () => { });
        protected override string ApplyText(IReadOnlyList<FixRow> chosen) => "Correggi " + chosen.Count.ToString("N0", Text.Italian);
        protected override string StatusText(IReadOnlyList<FixRow> chosen) =>
            !IsLoaded ? "Confronto i brani tra loro."
            : Shown.Count == 0 ? "Non c'è nulla da correggere. Titoli, artisti, album, numeri e generi sono scritti bene."
            : Shown[0].IsLeftAlone ? "Questi li hai lasciati così. Dal menu del tasto destro puoi tornare a segnalarli."
            : "Togli la spunta a ciò che va bene com'è. Si può sempre annullare.";

        protected override Task Apply(IReadOnlyList<FixRow> chosen, CancellationToken cancel) => Shell.Save(Merge(chosen.Cast<UntidyRow>().Select(r => r.Item)));

        internal static List<(Track, TagEdit)> Merge(IEnumerable<UntidyItem> items) => items
            .SelectMany(i => i.Edits.Select(e => (i.Kind, e.Track, e.Edit))).GroupBy(e => e.Track)
            .Select(g => (g.Key, g.OrderBy(e => Array.IndexOf(Order, e.Kind)).Select(e => e.Edit).Aggregate((first, other) => first.With(other)))).ToList();
    }
}
