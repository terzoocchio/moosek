using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Moosek.Library;

namespace Moosek.UI
{
    /// <summary>Le regole di una playlist: mentre si scelgono si vede quanti brani ne vengono fuori.</summary>
    internal sealed class RulesSheet : ISheet
    {
        private readonly Shell _shell;
        private readonly Playlist? _playlist;
        private readonly PlaylistRules _rules;
        private readonly DockPanel _view = new DockPanel();
        private readonly StackPanel _body = new StackPanel { Margin = new Thickness(24, 0, 24, 24) };
        private readonly Button _genre, _save;
        private readonly TextBox _from = Year("Dall'anno"), _to = Year("All'anno");
        private readonly TextBlock _count = Parts.Text("", 14, "Dim");

        /// <param name="shell">Le azioni.</param>
        /// <param name="playlist">Quella da cambiare; nullo per farne una nuova.</param>
        public RulesSheet(Shell shell, Playlist? playlist = null)
        {
            _shell = shell;
            _playlist = playlist;
            _rules = PlaylistRules.Parse(playlist?.Rules?.ToString() ?? "") ?? new PlaylistRules();
            var close = Parts.Button("IconButton", "Close", null, "Chiudi (Esc)", () => shell.Stage.CloseSheet());
            var top = new DockPanel { Margin = new Thickness(24, 14, 12, 6) };
            DockPanel.SetDock(close, Dock.Right);
            top.Children.Add(close);
            top.Children.Add(Parts.Text("Playlist con regole", 22, strong: true));
            _save = Parts.Button("PillButton", null, playlist == null ? "Crea" : "Salva", "", Save);
            var bottom = new DockPanel { Margin = new Thickness(24, 12, 24, 20) };
            DockPanel.SetDock(_save, Dock.Right);
            _count.VerticalAlignment = VerticalAlignment.Center;
            bottom.Children.Add(_save);
            bottom.Children.Add(_count);
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(bottom, Dock.Bottom);
            _view.Children.Add(top);
            _view.Children.Add(bottom);
            _view.Children.Add(new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });

            Title("Genere");
            _genre = new Button { Style = Parts.Style("LinkButton"), FontSize = 15, HorizontalAlignment = HorizontalAlignment.Left };
            _genre.Click += (s, e) => Menus.Open(GenreMenu(), _genre, _genre);
            _body.Children.Add(_genre);

            Title("Anni");
            var years = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var part in new UIElement[] { Word("dal"), _from, Word("al"), _to }) years.Children.Add(part);
            _from.Text = _rules.From > 0 ? _rules.From.ToString() : "";
            _to.Text = _rules.To > 0 ? _rules.To.ToString() : "";
            foreach (var box in new[] { _from, _to })
            {
                box.TextChanged += (s, e) => { (_rules.From, _rules.To) = (Number(_from), Number(_to)); Show(); };
                box.KeyDown += (s, e) => { if (e.Key == Key.Enter && _save.IsEnabled) { Save(); e.Handled = true; } };
            }
            _body.Children.Add(years);

            Pick("Ascolti", new[] { ("", "Tutti"), ("mai", "Mai ascoltati"), ("qualche", "Già ascoltati") }, _rules.Heard, key => _rules.Heard = key);
            Pick("Aggiunti", new[] { ("0", "Sempre"), ("30", "Ultimo mese"), ("90", "Tre mesi"), ("365", "Un anno") }, _rules.AddedDays.ToString(), key => _rules.AddedDays = int.Parse(key));
            Pick("Ordine", new[] { ("artista", "Artista"), ("aggiunti", "Più recenti"), ("ascolti", "Più ascoltati"), ("caso", "A caso") }, _rules.Sort, key => _rules.Sort = key);
            Pick("Quanti", new[] { ("0", "Tutti"), ("25", "25"), ("50", "50"), ("100", "100") }, _rules.Limit.ToString(), key => _rules.Limit = int.Parse(key));
            Show();
        }

        public FrameworkElement View => _view;
        public void OnClosing() { }
        public void TakeFocus() => _genre.Focus();

        private void Title(string text)
        {
            var title = Parts.Text(text, 16, strong: true);
            title.Margin = new Thickness(0, 22, 0, 8);
            _body.Children.Add(title);
        }

        private static TextBlock Word(string text)
        {
            var word = Parts.Text(text, 15);
            word.VerticalAlignment = VerticalAlignment.Center;
            word.Margin = new Thickness(0, 0, 8, 0);
            return word;
        }

        private static TextBox Year(string name)
        {
            var box = new TextBox { Style = Parts.Style("TextField"), Width = 72, MaxLength = 4, Margin = new Thickness(0, 0, 14, 0) };
            AutomationProperties.SetName(box, name);
            return box;
        }

        private static int Number(TextBox box) => box.Text.Trim().Length == 4 && int.TryParse(box.Text, out int year) && year > 0 ? year : 0;

        private void Pick(string title, (string Key, string Label)[] options, string selected, Action<string> chosen)
        {
            Title(title);
            var row = Parts.Choice("Regole" + title, options, selected, key => { chosen(key); Show(); });
            foreach (RadioButton option in row.Children) option.FontSize = 14;
            _body.Children.Add(row);
        }

        internal ContextMenu GenreMenu()
        {
            var menu = new ContextMenu();
            void Set(string genre) { _rules.Genre = genre; Show(); }
            menu.Items.Add(Menus.Choice("Qualsiasi", "", _rules.Genre.Length == 0, () => Set("")));
            menu.Items.Add(new Separator());
            foreach (string genre in PlaylistRules.GenresIn(_shell.Library.Tracks))
                menu.Items.Add(Menus.Choice(genre, "", Genres.Key(genre) == Genres.Key(_rules.Genre), () => Set(genre)));
            return menu;
        }

        private void Show()
        {
            _genre.Content = _rules.Genre.Length == 0 ? "Qualsiasi" : _rules.Genre;
            int count = _shell.Core.Matching(_rules).Count;
            bool half = new[] { _from, _to }.Any(b => b.Text.Trim().Length > 0 && Number(b) == 0);
            _count.Text = half ? "Gli anni si scrivono con quattro cifre" : _rules.IsEmpty ? "Scegli almeno una regola" : count == 0 ? "Per ora nessun brano" : Text.Count(count, "brano", "brani");
            _save.IsEnabled = !half && !_rules.IsEmpty;
        }

        private void Save()
        {
            _shell.Stage.CloseSheet();
            if (_playlist == null) _shell.NewPlaylist(_rules); else _shell.ChangeRules(_playlist, _rules);
        }
    }
}
