using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using Moosek.Library;
using Moosek.Tags;
using Track = Moosek.Library.Track;

namespace Moosek.UI
{
    /// <summary>Un album che sta in due posti: quale copia resta, e quale va nel Cestino.</summary>
    internal sealed class DuplicateRow : FixRow
    {
        private readonly Func<Track, Track, bool?> _verdict;
        private readonly Func<string, string> _short;
        private HashSet<Track>? _wanted; // i brani che l'utente ha chiesto di tenere, al posto di quelli proposti
        private IReadOnlyList<Track> _tracks = new Track[0];
        private int _same, _known;
        private bool _checking;

        /// <param name="set">Le due copie.</param>
        /// <param name="verdict">Se due file suonano uguali; nullo se non si è ancora guardato.</param>
        /// <param name="shorten">Il percorso di una cartella, senza la parte che è uguale per tutte.</param>
        public DuplicateRow(DuplicateSet set, Func<Track, Track, bool?> verdict, Func<string, string> shorten)
        {
            Set = set;
            _verdict = verdict;
            _short = shorten;
            Take(set);
            Weigh();
        }

        public DuplicateSet Set { get; private set; }
        public override IReadOnlyList<Track> Tracks => _tracks;
        public static string MemoOf(DuplicateSet set) => "Copie|" + string.Join("|", new[] { set.Keep, set.Drop }.OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
        public override string Memo => MemoOf(Set);
        public bool IsKnown => _known == Set.Pairs.Count;
        public bool IsExact => _same == Set.Pairs.Count;
        /// <summary>Quanti brani non sono identici a quello che resta.</summary>
        public int Different => _known - _same;

        public override bool HasPicture => true;
        public override bool HasState => true;
        public override bool MayOpen => true;
        public override bool HasLines => true;
        public override string ActionText => "Tieni l'altra";
        public override double ActionWidth => 88;

        private Track First => Set.Pairs[0].Keep;
        public override object Picture => (object?)First.AlbumGroup ?? First;
        public override string Title => Set.Pairs.Count > 1 && First.AlbumGroup != null ? First.AlbumGroup.Title : First.DisplayTitle;
        public override string Detail => string.Join(", ", new[] { First.AlbumGroup?.Artist ?? First.KnownArtist, Text.Count(Set.Pairs.Count, "brano", "brani"), Bytes(Set.Size) }.Where(t => t.Length > 0));
        public override string NewTitle => Set.SameFolder ? "Nella stessa cartella" : "Resta " + Places().Keep;
        public override string NewDetail => Set.SameFolder ? _short(Set.Keep) : "Nel Cestino " + Places().Drop + (Set.Rest == 0 ? "" : ". " + (Set.Rest == 1 ? "L'altro brano resta lì" : "Gli altri " + Set.Rest + " brani restano lì"));
        public override string StateText => !IsKnown ? _checking ? "Confronto" : "" : IsExact ? "Audio identico" : _same > 0 ? _same + " identici su " + _known : HasOtherFormat ? "Altro formato" : "Audio diverso";
        public override bool IsSure => IsKnown && IsExact;

        protected override IEnumerable<FixLine> Describe()
        {
            string Name(Track track, string folder) => FileWalker.IsInside(track.Path, folder) && track.Path.Length > folder.Length + 1 ? track.Path.Substring(folder.Length + 1) : Path.GetFileName(track.Path);
            yield return new FixLine("Nel Cestino, da " + _short(Set.Drop), "Resta, in " + _short(Set.Keep));
            foreach (var (drop, keep) in Set.Pairs) yield return new FixLine(Name(drop, Set.Drop), Name(keep, Set.Keep) + (_verdict(drop, keep) == false ? ", non è identico" : ""));
        }

        /// <summary>I nomi delle due cartelle senza la parte in comune, e i formati se sono diversi.</summary>
        private (string Keep, string Drop) Places()
        {
            string[] keep = _short(Set.Keep).Split('\\'), drop = _short(Set.Drop).Split('\\');
            int common = 0;
            while (common < Math.Min(keep.Length, drop.Length) - 1 && string.Equals(keep[common], drop[common], StringComparison.OrdinalIgnoreCase)) common++;
            string a = string.Join("\\", keep.Skip(common)), b = string.Join("\\", drop.Skip(common));
            return HasOtherFormat ? (a + ", " + Quality(Set.Pairs.Select(p => p.Keep)), b + ", " + Quality(Set.Pairs.Select(p => p.Drop))) : (a, b);
        }

        private bool HasOtherFormat => Quality(Set.Pairs.Select(p => p.Keep)) != Quality(Set.Pairs.Select(p => p.Drop));

        private static readonly int[] Rates = { 64, 96, 112, 128, 160, 192, 224, 256, 320 };

        /// <summary>"FLAC", "MP3 192 kbps".</summary>
        private static string Quality(IEnumerable<Track> tracks)
        {
            var all = tracks.ToList();
            string kind = all.GroupBy(t => Path.GetExtension(t.Path).TrimStart('.').ToUpperInvariant()).OrderByDescending(g => g.Count()).First().Key;
            if (all.Count(Duplicates.IsLossless) * 2 > all.Count) return kind;
            double kbps = all.Average(Duplicates.Kbps);
            int near = Rates.OrderBy(r => Math.Abs(r - kbps)).First();
            return kind + " " + (Math.Abs(near - kbps) <= near * 0.08 ? near : (int)Math.Round(kbps / 10) * 10) + " kbps";
        }

        public static string Bytes(long size) => size < 1000 * 1000 ? Math.Max(1, size / 1000) + " kB" : size < 1000L * 1000 * 1000 ? (size / 1e6).ToString("N0", Text.Italian) + " MB" : (size / 1e9).ToString("N1", Text.Italian) + " GB";

        public void Update(DuplicateSet set)
        {
            Take(_wanted != null && set.Pairs.Any(p => _wanted.Contains(p.Drop)) ? set.Turned() : set);
            Weigh();
            Renew();
        }

        /// <summary>Resta l'altra copia.</summary>
        public void Turn()
        {
            Take(Set.Turned());
            _wanted = new HashSet<Track>(Set.Pairs.Select(p => p.Keep));
            Weigh();
            Renew();
        }

        private void Take(DuplicateSet set) { Set = set; _tracks = set.Pairs.Select(p => p.Drop).ToList(); }

        /// <summary>Si comincia, o si smette, di confrontare i suoi brani.</summary>
        public void Check(bool checking) { _checking = checking; Weigh(); Renew(); }

        /// <summary>Già spuntati sono solo i dischi in cui ogni brano suona identico all'altro.</summary>
        private void Weigh()
        {
            _known = _same = 0;
            foreach (var (drop, keep) in Set.Pairs) if (_verdict(drop, keep) is bool same) { _known++; if (same) _same++; }
            Suggest(IsKnown && IsExact);
        }
    }

    /// <summary>
    /// Gli album che stanno in due posti. Prima di proporne uno si guarda se l'audio è davvero lo stesso; prima di spostarlo
    /// nel Cestino lo si confronta per intero.
    /// </summary>
    internal sealed class DuplicatesPart : FixPart
    {
        private readonly Dictionary<(string, long, long, string, long, long), bool> _verdicts = new Dictionary<(string, long, long, string, long, long), bool>();
        private volatile bool _visible;
        private bool _checking;

        public DuplicatesPart(Shell shell) : base(shell)
        {
            View.IsVisibleChanged += (s, e) => { _visible = View.IsVisible; _ = CheckAll(); }; // legge dal disco: solo se qualcuno guarda
        }

        public override string Name => "Doppioni";
        protected override IEnumerable<(string, Func<FixRow, bool>)> Ways => new (string, Func<FixRow, bool>)[] { ("Identici", r => r.IsSure), ("Diversi", r => ((DuplicateRow)r).IsKnown && !r.IsSure) };
        /// <summary>I brani che andrebbero nel Cestino.</summary>
        public ISet<Track> Copies => new HashSet<Track>(Rows.Where(r => !r.IsLeftAlone).SelectMany(r => r.Tracks));

        public void Refresh(IEnumerable<DuplicateSet> sets)
        {
            List<string> roots = FileWalker.Outermost(Shell.Settings.Folders);
            string Shorten(string folder) => roots.Find(r => FileWalker.IsInside(folder, r) && folder.Length > r.Length + 1) is string root ? folder.Substring(root.Length + 1) : folder;
            Show(sets, set => (DuplicateRow.MemoOf(set), set.Pairs[0].Keep.AlbumKey), set => new DuplicateRow(set, Verdict, Shorten), (row, set) => row.Update(set));
            _ = CheckAll();
        }

        // ---- Confronto veloce: solo qualche punto di ogni file

        private static (string, long, long, string, long, long) KeyOf(Track a, Track b)
        {
            if (string.CompareOrdinal(a.Path, b.Path) > 0) (a, b) = (b, a);
            return (a.Path, a.Size, a.Modified, b.Path, b.Size, b.Modified);
        }

        private bool? Verdict(Track a, Track b) => _verdicts.TryGetValue(KeyOf(a, b), out bool same) ? same : (bool?)null;

        private async Task CheckAll()
        {
            if (_checking) return;
            _checking = true;
            bool any = false;
            while (_visible && Rows.Cast<DuplicateRow>().FirstOrDefault(r => !r.IsKnown) is DuplicateRow row)
            {
                any = true;
                row.Check(true);
                var pairs = row.Set.Pairs.Where(p => Verdict(p.Drop, p.Keep) == null).Select(p => (Key: KeyOf(p.Drop, p.Keep), A: p.Drop.Path, B: p.Keep.Path)).ToList();
                var answers = await Task.Run(() => pairs.TakeWhile(_ => _visible).Select(p => (p.Key, Same: SoundsTheSame(p.A, p.B))).ToList());
                foreach (var (key, same) in answers) _verdicts[key] = same;
                row.Check(false);
                ShowStatus();
            }
            _checking = false;
            if (any) Sift(); // "Identici" e "Diversi" si contano alla fine: se cambiassero a ogni riga, l'elenco non starebbe fermo
        }

        private static bool SoundsTheSame(string a, string b)
        {
            try { return AudioShape.IsSameMusic(a, b, whole: false); }
            catch (Exception e) when (!(e is OutOfMemoryException)) { return false; } // un file rovinato o sparito: non si propone di buttarne via l'altro
        }

        // ----

        protected override void Act(FixRow row) { ((DuplicateRow)row).Turn(); ShowStatus(); }

        protected override ContextMenu MenuFor(FixRow row)
        {
            var set = ((DuplicateRow)row).Set;
            List<Track> keep = set.Pairs.Select(p => p.Keep).ToList(), drop = set.Pairs.Select(p => p.Drop).ToList();
            var menu = new ContextMenu();
            menu.Items.Add(Menus.Item("Ascolta la copia che resta", "Play", () => Shell.PlayInOrder(keep, row.Title)));
            menu.Items.Add(Menus.Item("Ascolta quella di troppo", null, () => Shell.PlayInOrder(drop, row.Title)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Menus.Item("Mostra nella cartella quella che resta", "Folder", () => Shell.ShowInFolder(keep[0])));
            menu.Items.Add(Menus.Item("Mostra nella cartella quella di troppo", null, () => Shell.ShowInFolder(drop[0])));
            return menu;
        }

        protected override string ApplyText(IReadOnlyList<FixRow> chosen) => chosen.Count == 0 ? "Sposta nel Cestino" : "Sposta " + Text.Count(chosen.Sum(r => r.Tracks.Count), "brano", "brani") + " nel Cestino";

        protected override string StatusText(IReadOnlyList<FixRow> chosen)
        {
            if (!IsLoaded) return "Cerco i brani che stanno in due posti.";
            if (Shown.Count == 0) return "Nessun brano sta in due posti.";
            if (Shown[0].IsLeftAlone) return "Questi li hai lasciati così. Dal menu del tasto destro puoi tornare a segnalarli.";
            if (chosen.Count == 0) return "Gli stessi brani, dello stesso album, in due posti. Scegli quali copie spostare nel Cestino.";
            int different = chosen.Sum(r => ((DuplicateRow)r).Different);
            return $"Liberi {DuplicateRow.Bytes(chosen.Sum(r => ((DuplicateRow)r).Set.Size))}. " + (different == 0
                ? "Sono già spuntate solo le copie con l'audio identico. Si può annullare."
                : (different == 1 ? "Attenzione, un brano non è identico" : "Attenzione, " + different + " brani non sono identici") + " a quello che resta: prima ascoltali. Si può annullare.");
        }

        protected override Task Apply(IReadOnlyList<FixRow> chosen, CancellationToken cancel)
        {
            var pairs = chosen.Cast<DuplicateRow>().SelectMany(r => r.Set.Pairs).Select(p => (p.Drop, p.Keep, Verdict(p.Drop, p.Keep) == true)).ToList();
            return Shell.Recycle(pairs, Counter("Confronto", pairs.Count), cancel);
        }
    }
}
