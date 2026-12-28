using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Moosek.Library;
using Track = Moosek.Library.Track;

namespace Moosek.UI
{
    /// <summary>Una cartella i cui file prenderebbero un altro nome.</summary>
    internal sealed class NameRow : FixRow
    {
        private readonly Func<string, string> _short;
        private IReadOnlyList<Track> _tracks = new Track[0];

        public NameRow(NamingGroup group, Func<string, string> shorten) { Group = group; _short = shorten; Take(group); }

        public NamingGroup Group { get; private set; }
        public override IReadOnlyList<Track> Tracks => _tracks;
        public override bool MayOpen => true;
        public override bool HasLines => _tracks.Count > 1 || Moves;
        private bool Moves => Group.From != Group.To;
        private string More => _tracks.Count == 1 ? "" : _tracks.Count == 2 ? ", e un altro" : ", e altri " + (_tracks.Count - 1);

        public override string Title => Moves ? _short(Group.From) : Inside(_tracks[0].Path, Group.From);
        public override string Detail => Moves
            ? Path.GetFileName(_tracks[0].Path) + More + (Group.Parts > 1 ? ". Si divide in " + Group.Parts + " album" : "")
            : "in " + _short(Group.From) + More;
        public override string NewTitle => Moves ? _short(Group.To) : Inside(Group.Moves[0].To, Group.To); // anche solo in "CD1"
        public override string NewDetail => Moves ? Inside(Group.Moves[0].To, Group.To) + More : "";

        protected override IEnumerable<FixLine> Describe() => Group.Moves.Select(m => new FixLine(Inside(m.Track.Path, Group.From), Inside(m.To, Group.To)));
        private static string Inside(string path, string folder) => FileWalker.IsInside(path, folder) && path.Length > folder.Length + 1 ? path.Substring(folder.Length + 1) : path;

        public void Update(NamingGroup group) { Take(group); Renew(); }
        private void Take(NamingGroup group) { Group = group; _tracks = group.Moves.Select(m => m.Track).ToList(); }
    }

    /// <summary>I nomi che file e cartelle avrebbero se venissero dai dati dei brani. Qui niente è già spuntato: un nome non è mai sbagliato.</summary>
    internal sealed class NamesPart : FixPart
    {
        private readonly Func<ISet<Track>> _copies;
        private readonly Func<int> _untidy;
        private readonly Button _hint = new Button { Style = Parts.Style("LinkButton"), FontSize = 14, Margin = new Thickness(0, 2, 0, 0), Visibility = Visibility.Collapsed };
        private NamingPlan? _plan;
        private bool _folders, _planning, _again;

        /// <param name="shell">Chi esegue.</param>
        /// <param name="copies">I doppioni: prima si sceglie quale copia tenere.</param>
        /// <param name="untidy">Quanti dati risultano scritti male.</param>
        /// <param name="toUntidy">Porta a "Scritti male".</param>
        public NamesPart(Shell shell, Func<ISet<Track>> copies, Func<int> untidy, Action toUntidy) : base(shell)
        {
            _copies = copies;
            _untidy = untidy;
            _hint.Click += (s, e) => toUntidy();
            Notes.Children.Add(_hint);
            var choice = Parts.Choice("Nomi", new[] { ("file", "Solo i file"), ("cartelle", "File e cartelle") }, "file", key => { _folders = key == "cartelle"; _ = Plan(); });
            choice.Margin = new Thickness(0, 0, 0, 6);
            Filters.Children.Add(choice);
        }

        public override string Name => "Nomi dei file";
        public override int? Count => null;
        protected override void ShowFilters(List<(string Label, int Count)> ways) { } // al loro posto c'è la scelta tra file e cartelle

        /// <summary>I nomi si calcolano quando servono: finché nessuno guarda, non si fa niente.</summary>
        public async Task Plan()
        {
            _again = true;
            if (_planning) return;
            _planning = true;
            while (_again)
            {
                _again = false;
                var catalog = Shell.Library.Catalog;
                var tracks = Shell.Library.Tracks.ToArray();
                List<string> roots = FileWalker.Outermost(Shell.Settings.Folders);
                var copies = _copies();
                bool folders = _folders;
                NamingPlan plan;
                try { plan = await Task.Run(() => FileNames.Plan(catalog, tracks, roots, folders, copies)); }
                catch (Exception e) when (!(e is OutOfMemoryException)) { Program.Log(e); plan = new NamingPlan(); }
                if (_again) continue;
                _plan = plan;
                string Shorten(string folder) => roots.Find(r => FileWalker.IsInside(folder, r)) is string root ? folder.Length > root.Length + 1 ? folder.Substring(root.Length + 1) : Path.GetFileName(root) : folder;
                Show(plan.Groups, group => (group.From, group.To), group => new NameRow(group, Shorten), (row, group) => row.Update(group));
            }
            _planning = false;
        }

        protected override ContextMenu MenuFor(FixRow row) => Menus.ForTracks(Shell, row.Tracks, () => Shell.Play(row.Tracks, 0, row.Title), null, () => { });

        protected override string ApplyText(IReadOnlyList<FixRow> chosen) => chosen.Count == 0 ? "Rinomina" : "Rinomina " + chosen.Sum(r => r.Tracks.Count).ToString("N0", Text.Italian) + " file";

        protected override string StatusText(IReadOnlyList<FixRow> chosen)
        {
            if (_plan == null) return "Preparo i nomi.";
            string left = Left(_plan);
            if (Rows.Count == 0) return "I nomi corrispondono già ai dati." + left;
            int all = Rows.Sum(r => r.Tracks.Count);
            return (_folders ? Text.Count(all, "file andrebbe", "file andrebbero") + " in «Artista\\Album (anno)»." : Text.Count(all, "file si chiamerebbe", "file si chiamerebbero") + " «01 - Titolo».") + " Playlist, coda e ascolti li seguono, e si può annullare." + left;
        }

        private static string Left(NamingPlan plan)
        {
            var left = new List<string>();
            if (plan.WithoutData > 0) left.Add(Text.Count(plan.WithoutData, "brano senza dati", "brani senza dati"));
            if (plan.Copies > 0) left.Add(Text.Count(plan.Copies, "doppione", "doppioni"));
            return left.Count == 0 ? "" : (plan.WithoutData + plan.Copies == 1 ? " Resta fuori " : " Restano fuori ") + string.Join(" e ", left) + ".";
        }

        protected override void OnStatus(IReadOnlyList<FixRow> chosen)
        {
            int untidy = _untidy();
            _hint.Content = untidy == 1 ? "Un dato è scritto male: prima conviene correggerlo" : untidy.ToString("N0", Text.Italian) + " dati sono scritti male: prima conviene correggerli";
            _hint.Visibility = untidy > 0 && Rows.Count > 0 && !IsWorking ? Visibility.Visible : Visibility.Collapsed;
        }

        protected override Task Apply(IReadOnlyList<FixRow> chosen, CancellationToken cancel)
        {
            var groups = chosen.Select(r => ((NameRow)r).Group).ToList();
            return Shell.Rename(groups, Counter("Rinomino", groups.Sum(g => g.Moves.Count)), cancel);
        }
    }
}
