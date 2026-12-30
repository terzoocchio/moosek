using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Moosek.Library;
using Track = Moosek.Library.Track;

namespace Moosek.UI
{
    /// <summary>"Da sistemare": quello che manca, quello che è scritto male, quello che c'è due volte, le copertine fuori posto e i nomi dei file.</summary>
    internal sealed class FixPage : IPage
    {
        private readonly Shell _shell;
        private readonly DockPanel _view = new DockPanel();
        private readonly Grid _place = new Grid();
        private readonly GapsPart _gaps;
        private readonly UntidyPart _untidy;
        private readonly DuplicatesPart _duplicates;
        private readonly CoversPart _covers;
        private readonly NamesPart _names;
        private readonly Dictionary<FixPart, RadioButton> _tabs = new Dictionary<FixPart, RadioButton>();
        private Catalog? _seen;
        private bool _looking, _again;

        public FixPage(Shell shell)
        {
            _shell = shell;
            _gaps = new GapsPart(shell);
            _untidy = new UntidyPart(shell);
            _duplicates = new DuplicatesPart(shell);
            _covers = new CoversPart(shell);
            _names = new NamesPart(shell, () => _duplicates.Copies, () => _untidy.Count ?? 0, () => Open(_untidy!));
            Part = _gaps;

            var tabs = new WrapPanel { Margin = new Thickness(24, 0, 24, 8) };
            foreach (var part in new FixPart[] { _gaps, _untidy, _duplicates, _covers, _names })
            {
                var count = new TextBlock { Margin = new Thickness(5, 0, 0, 0), FontWeight = FontWeights.Normal };
                System.Windows.Documents.Typography.SetNumeralAlignment(count, FontNumeralAlignment.Tabular);
                var label = new StackPanel { Orientation = Orientation.Horizontal };
                label.Children.Add(new TextBlock { Text = part.Name });
                label.Children.Add(count);
                var tab = _tabs[part] = new RadioButton { Style = Parts.Style("TextTab"), GroupName = "Parti", FontSize = 15, Margin = new Thickness(0, 0, 18, 6), Content = label };
                tab.Checked += (s, e) => Present(part);
                part.CountChanged += () => count.Text = part.Count > 0 ? part.Count.Value.ToString("N0", Text.Italian) : "";
                part.View.Visibility = Visibility.Collapsed;
                tabs.Children.Add(tab);
                _place.Children.Add(part.View);
            }
            DockPanel.SetDock(tabs, Dock.Top);
            _view.Children.Add(tabs);
            _view.Children.Add(_place);
            _tabs[_gaps].IsChecked = true;
        }

        /// <summary>La parte che si vede.</summary>
        public FixPart Part { get; private set; }
        public UIElement View => _view;
        public (IReadOnlyList<Track>, string) Playable => (Part.Shown.SelectMany(r => r.Tracks).ToList(), "Da sistemare");
        public IReadOnlyList<Track> Selection => Part.Selected?.Tracks ?? new Track[0];
        public void TakeFocus() => Part.TakeFocus();
        public bool Back() => false;

        public void Open(FixPart part) => _tabs[part].IsChecked = true;
        /// <summary>Apre una parte per nome.</summary>
        public void Open(string name) => Open(_tabs.Keys.First(p => p.Name == name));

        private void Present(FixPart part)
        {
            Part = part;
            foreach (var other in _tabs.Keys) other.View.Visibility = other == part ? Visibility.Visible : Visibility.Collapsed;
            if (part == _names && _seen != null) _ = _names.Plan();
        }

        public void Refresh()
        {
            if (_seen == _shell.Library.Catalog) return;
            _seen = _shell.Library.Catalog;
            _gaps.Refresh();
            _covers.Refresh();
            Look();
        }

        /// <summary>Cerca dati scritti male e doppioni in sottofondo: è mezzo secondo di lavoro, ma la finestra non deve accorgersene.</summary>
        private async void Look()
        {
            _again = true;
            if (_looking) return;
            _looking = true;
            while (_again)
            {
                _again = false;
                var tracks = _shell.Library.Tracks.ToArray();
                var untidy = Try(() => Untidy.Find(tracks));
                var duplicates = Try(() => Duplicates.Find(tracks));
                await Task.WhenAll(untidy, duplicates);
                if (_again) continue; // intanto la libreria è cambiata: questi brani potrebbero non essere più così
                _untidy.Refresh(untidy.Result);
                _duplicates.Refresh(duplicates.Result);
                if (Part == _names) _ = _names.Plan();
            }
            _looking = false;
        }

        /// <summary>Un nome mai visto non deve chiudere Moosek: si annota, e per questa volta non si propone niente.</summary>
        private static Task<List<T>> Try<T>(Func<List<T>> find) => Task.Run(() =>
        {
            try { return find(); }
            catch (Exception e) when (!(e is OutOfMemoryException)) { Program.Log(e); return new List<T>(); }
        });
    }
}
