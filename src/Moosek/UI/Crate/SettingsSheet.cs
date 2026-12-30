using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Moosek.Audio;
using Moosek.Library;

namespace Moosek.UI
{
    /// <summary>Le poche cose da decidere. Ogni scelta vale subito.</summary>
    internal sealed class SettingsSheet : ISheet
    {
        private static readonly (string Keys, string What)[] Shortcuts =
        {
            ("Spazio", "Riproduci o metti in pausa"),
            ("Ctrl+Destra o Sinistra", "Brano successivo o precedente"),
            ("Maiusc+Destra o Sinistra", "Avanti o indietro di 5 secondi"),
            ("Ctrl+Su o Giù", "Volume"),
            ("Ctrl+Maiusc+Sinistra o Destra", "Testo in anticipo o in ritardo"),
            ("Qualunque lettera o Ctrl+F", "Cerca"),
            ("Invio", "Riproduci il brano scelto"),
            ("Ctrl+Invio", "Riproduci dopo"),
            ("Ctrl+E", "Modifica dettagli"),
            ("Ctrl+Z", "Annulla l'ultima modifica"),
            ("Canc", "Togli dalla playlist o dalla coda"),
            ("Ctrl+1, 2, 3, 4 o 5", "Brani, album, artisti, playlist, da sistemare"),
            ("Ctrl+L", "Vai al brano in ascolto"),
            ("Ctrl+D", "Metti o togli il brano in ascolto dai preferiti"),
            ("Ctrl+M", "Mini-player"),
            ("Ctrl+T", "Equalizzatore"),
            ("F11", "Copertina e testo a tutta finestra"),
            ("Esc", "Indietro")
        };

        private readonly Shell _shell;
        private readonly DockPanel _view = new DockPanel();
        private readonly StackPanel _body = new StackPanel { Margin = new Thickness(24, 0, 24, 24) }, _folders = new StackPanel(), _formats = new StackPanel(), _installed = new StackPanel();
        private readonly ScrollViewer _scroll;
        private readonly TextBlock _shortcutsTitle;
        private readonly CheckBox _even = Switch("Volume uniforme tra un brano e l'altro"), _goOn = Switch("Finita la coda, continua con brani simili");
        private readonly Button _output = new Button { Style = Parts.Style("LinkButton"), FontSize = 15, Margin = new Thickness(12, 0, 0, 0) };
        private readonly Button _fade = new Button { Style = Parts.Style("LinkButton"), FontSize = 15, Margin = new Thickness(12, 0, 0, 0) };
        private readonly bool _toShortcuts;

        public SettingsSheet(Shell shell, bool toShortcuts = false)
        {
            _shell = shell;
            _toShortcuts = toShortcuts;
            var close = Parts.Button("IconButton", "Close", null, "Chiudi (Esc)", () => shell.Stage.CloseSheet());
            var top = new DockPanel { Margin = new Thickness(24, 14, 12, 6) };
            DockPanel.SetDock(close, Dock.Right);
            top.Children.Add(close);
            top.Children.Add(Parts.Text("Impostazioni", 22, strong: true));
            DockPanel.SetDock(top, Dock.Top);
            _view.Children.Add(top);
            _scroll = new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = true, FocusVisualStyle = null };
            _view.Children.Add(_scroll);

            Title("Cartelle di musica");
            _body.Children.Add(_folders);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            row.Children.Add(Parts.Button("QuietButton", "Plus", "Aggiungi cartella", "", () => { shell.AddFolder(); ShowFolders(); }));
            var again = new Button { Style = Parts.Style("LinkButton"), Content = "Ricontrolla adesso", FontSize = 14, Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            again.Click += (s, e) => { shell.Library.Rescan(); shell.Stage.Notify(new Notice { Text = "Ricontrollo le cartelle" }); };
            row.Children.Add(again);
            _body.Children.Add(row);

            Title("Ascolto");
            _even.Click += (s, e) => shell.SetEvenVolume(_even.IsChecked == true);
            _goOn.Click += (s, e) => shell.SetKeepPlaying(_goOn.IsChecked == true);
            _goOn.Margin = new Thickness(0, 10, 0, 12);
            _output.Click += (s, e) => Menus.Open(Menus.ForOutputs(shell), _output, _output);
            _fade.Click += (s, e) => Menus.Open(Menus.ForCrossfade(shell), _fade, _fade);
            foreach (var part in new UIElement[] { _even, _goOn, Labelled("Uscita audio", _output), Labelled("Dissolvenza tra i brani", _fade) }) _body.Children.Add(part);
            _body.Children.Add(Command("Equalizzatore", () => shell.Stage.OpenSheet(new EqualizerSheet(shell))));
            shell.OptionsChanged += ShowOptions;

            Title("Aspetto");
            var theme = Parts.Choice("Tema", new[] { ("auto", "Come Windows"), ("chiaro", "Chiaro"), ("scuro", "Scuro") }, shell.Settings.Theme, shell.Stage.SetTheme);
            foreach (RadioButton option in theme.Children) option.FontSize = 15;
            _body.Children.Add(theme);

            Title("Testi delle canzoni");
            var online = Switch("Cercali online quando mancano");
            online.IsChecked = shell.Settings.OnlineLyrics;
            online.Click += (s, e) => { shell.Settings.OnlineLyrics = online.IsChecked == true; shell.Settings.Save(); shell.Stage.LyricsChanged(); };
            _body.Children.Add(online);
            Note("Ai servizi online arrivano solo titolo, artista, album e durata del brano.");

            Title("Formati audio");
            _body.Children.Add(_formats);

            if (AppPaths.Profile == null) // un Moosek su chiavetta non si installa
            {
                Title("Moosek in Windows");
                _body.Children.Add(_installed);
            }

            _shortcutsTitle = Title("Scorciatoie da tastiera");
            var table = new Grid();
            table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
            table.ColumnDefinitions.Add(new ColumnDefinition());
            foreach (var (keys, what) in Shortcuts)
            {
                var left = Parts.Text(keys, 14);
                var right = Parts.Text(what, 14, "Dim");
                foreach (var cell in new[] { left, right }) { cell.TextWrapping = TextWrapping.Wrap; cell.Margin = new Thickness(0, 0, 12, 8); Grid.SetRow(cell, table.RowDefinitions.Count); table.Children.Add(cell); }
                Grid.SetColumn(right, 1);
                table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }
            _body.Children.Add(table);

            Title("Moosek " + Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
            Note("I dati vengono da Deezer e iTunes, i testi da LRCLIB. Moosek usa TagLibSharp (LGPL 2.1), il carattere National Park (OFL) e le icone Phosphor (MIT).");
            var licenses = new Button { Style = Parts.Style("LinkButton"), Content = "Leggi le licenze", FontSize = 13, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
            licenses.Click += (s, e) => shell.ShowLicenses();
            _body.Children.Add(licenses);
            ShowFolders();
            ShowOptions();
            ShowFormats();
            ShowInstalled();
        }

        public FrameworkElement View => _view;
        public void OnClosing() => _shell.OptionsChanged -= ShowOptions;
        public void TakeFocus()
        {
            ShowFormats(); // FFmpeg può essere stato installato nel frattempo
            _scroll.Focus(); // con le frecce si scorre; sul primo pulsante no, perché toglierebbe una cartella
            if (_toShortcuts) _shortcutsTitle.BringIntoView(new Rect(0, 0, 10, 500));
        }

        private TextBlock Title(string text)
        {
            var title = Parts.Text(text, 16, strong: true);
            title.Margin = new Thickness(0, 26, 0, 10);
            _body.Children.Add(title);
            return title;
        }

        private static CheckBox Switch(string text) => new CheckBox { Style = Parts.Style("Switch"), Content = Parts.Text(text, 15) };

        /// <summary>Le stesse opzioni si cambiano anche dalla Copertina.</summary>
        /// <summary>Il nome dell'opzione, e accanto il valore da premere per cambiarlo.</summary>
        private static DockPanel Labelled(string name, Button value)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var label = Parts.Text(name, 15);
            DockPanel.SetDock(label, Dock.Left);
            value.SetResourceReference(Control.ForegroundProperty, "Dim");
            value.HorizontalAlignment = HorizontalAlignment.Left;
            row.Children.Add(label);
            row.Children.Add(value);
            return row;
        }

        private void ShowOptions()
        {
            var settings = _shell.Settings;
            _even.IsChecked = settings.EvenVolume;
            _goOn.IsChecked = settings.KeepPlaying;
            string fade = Menus.CrossfadeText(settings.Crossfade);
            _fade.Content = char.ToUpper(fade[0]) + fade.Substring(1);
            _output.Content = settings.Output.Length == 0 ? "Quella di Windows" : settings.OutputName;
        }

        private void Note(string text) => _body.Children.Add(Small(text));

        private static TextBlock Small(string text)
        {
            var note = Parts.Text(text, 13, "Dim");
            note.TextWrapping = TextWrapping.Wrap;
            note.Margin = new Thickness(0, 6, 0, 0);
            return note;
        }

        private void ShowFolders()
        {
            _folders.Children.Clear();
            foreach (string folder in _shell.Settings.Folders)
            {
                int count = _shell.Library.Tracks.Count(t => FileWalker.IsInside(t.Path, folder));
                var remove = Parts.Button("IconButton", "Close", null, "Togli dalla libreria", () => { _shell.RemoveFolder(folder); ShowFolders(); });
                remove.Width = remove.Height = 30;
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
                DockPanel.SetDock(remove, Dock.Right);
                row.Children.Add(remove);
                var number = Parts.Text(count.ToString("N0", Text.Italian), 14, "Dim");
                number.VerticalAlignment = VerticalAlignment.Center;
                number.Margin = new Thickness(12, 0, 6, 0);
                DockPanel.SetDock(number, Dock.Right);
                row.Children.Add(number);
                var name = Parts.Text(folder, 15);
                name.VerticalAlignment = VerticalAlignment.Center;
                name.ToolTip = folder;
                row.Children.Add(name);
                _folders.Children.Add(row);
            }
            if (_shell.Settings.Folders.Count == 0) _folders.Children.Add(Parts.Text("Nessuna cartella", 15, "Dim"));
        }

        private void ShowFormats()
        {
            _formats.Children.Clear();
            bool all = Ffmpeg.IsAvailable;
            var text = Parts.Text(all ? "Moosek apre qualsiasi formato" : "Per ora si aprono MP3, M4A, FLAC, WAV e WMA", 15);
            text.TextWrapping = TextWrapping.Wrap;
            _formats.Children.Add(text);
            _formats.Children.Add(Small(all ? "Quelli che Windows non conosce li legge FFmpeg, già presente su questo PC. Restano fuori solo i MIDI e i file protetti." : "Per tutti gli altri serve FFmpeg, un componente gratuito."));
            if (!all) _formats.Children.Add(Command("Installa FFmpeg", _shell.InstallFfmpeg));
        }

        private void ShowInstalled()
        {
            _installed.Children.Clear();
            bool done = Installation.ForUser.IsCurrent;
            _installed.Children.Add(Parts.Text(done ? "È nel menu Start e in «Apri con»" : "Per ora è solo un file da aprire", 15));
            _installed.Children.Add(Small(done ? "Per aprire la musica sempre con Moosek, sceglilo tra le app predefinite." : "Installato, lo trovi nel menu Start e in «Apri con» dei file musicali. Non serve essere amministratore."));
            _installed.Children.Add(done ? Command("Apri le app predefinite", _shell.ChooseDefaultPlayer) : Command("Installa Moosek", () => _shell.InstallMoosek(ShowInstalled)));
        }

        private static Button Command(string text, Action run)
        {
            var button = Parts.Button("QuietButton", null, text, "", run);
            button.HorizontalAlignment = HorizontalAlignment.Left;
            button.Margin = new Thickness(0, 10, 0, 0);
            return button;
        }
    }
}
