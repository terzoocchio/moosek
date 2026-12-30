using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Moosek.Audio;
using Moosek.Library;

namespace Moosek.UI
{
    /// <summary>Un foglio che entra da destra sopra lo Scaffale.</summary>
    internal interface ISheet
    {
        Control View { get; }
        /// <summary>Il foglio si chiude; se restano modifiche non salvate, ne dà conto.</summary>
        void OnClosing();
        void TakeFocus();
    }

    /// <summary>Ciò che i fogli hanno in comune: il titolo in alto, il pulsante per chiudere, il contenuto che scorre.</summary>
    internal static class SheetFrame
    {
        public static ScrollViewer Build(DockPanel view, Shell shell, string title, Control body, Control? bottom = null)
        {
            var close = Kit.Button("IconButton", "Close", null, "Chiudi (Esc)", () => shell.Stage.CloseSheet());
            view.Children.Add(new DockPanel { Margin = new Thickness(24, 14, 12, 10) }.Fill(close.Dock(Dock.Right), Kit.Text(title, 22, strong: true).With(t => t.VerticalAlignment = VerticalAlignment.Center)).Dock(Dock.Top));
            if (bottom != null) view.Children.Add(bottom.Dock(Dock.Bottom));
            var scroll = new ScrollViewer { Content = body, Focusable = true, FocusAdorner = null };
            view.Children.Add(scroll);
            return scroll;
        }
    }

    /// <summary>L'equalizzatore: le curve pronte e dieci cursori. Ciò che si sposta si sente subito.</summary>
    internal sealed class EqualizerSheet : ISheet
    {
        private readonly Shell _shell;
        private readonly DockPanel _view = new DockPanel();
        private readonly CheckBox _on;
        private readonly List<LineSlider> _bands = new List<LineSlider>();
        private readonly List<TextBlock> _values = new List<TextBlock>();
        private readonly List<RadioButton> _presets = new List<RadioButton>();
        private readonly TextBlock _note = Kit.Text("", 13, "Dim", wrap: true).At(0, 16);
        private readonly DispatcherTimer _settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };

        public EqualizerSheet(Shell shell)
        {
            _shell = shell;
            _on = Kit.Switch("Attivo", shell.SetEqualizer);
            var presets = new WrapPanel { Margin = new Thickness(0, 20, 0, 12) };
            foreach (var (name, gains) in EqualizerPresets.All)
            {
                var preset = new RadioButton { Theme = Kit.Look("TextTab"), GroupName = "Curve", Content = name, FontSize = 14, Margin = new Thickness(0, 0, 16, 6) };
                preset.Click += (s, e) => { _settle.Stop(); shell.SetBands(gains); };
                _presets.Add(preset);
                presets.Children.Add(preset);
            }
            var grid = new Grid { Height = 240 };
            foreach (double frequency in Equalizer.Frequencies)
            {
                int column = _bands.Count;
                grid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
                var value = Kit.Text("0", 12.5, "Dim");
                var label = Kit.Text(frequency >= 1000 ? frequency / 1000 + "k" : ((int)frequency).ToString(), 12.5, "Dim");
                var band = new LineSlider(-Equalizer.MaxGain, Equalizer.MaxGain, 0.5, vertical: true, frequency >= 1000 ? frequency / 1000 + " chilohertz" : (int)frequency + " hertz");
                band.Moved += v => { ShowValues(); _settle.Stop(); _settle.Start(); };
                foreach (var text in new[] { value, label }) text.HorizontalAlignment = HorizontalAlignment.Center;
                grid.Children.Add(new DockPanel().Fill(value.Dock(Dock.Top), label.Dock(Dock.Bottom), band).Cell(0, column));
                _bands.Add(band);
                _values.Add(value);
            }
            SheetFrame.Build(_view, shell, "Equalizzatore", new StackPanel { Margin = new Thickness(24, 12, 24, 24) }.Fill(_on, presets, grid, _note));
            _settle.Tick += (s, e) => Settle(); // mentre si trascina la musica non deve ripartire a ogni pixel
            shell.OptionsChanged += Show;
            Show();
        }

        public Control View => _view;
        public void TakeFocus() => _bands[0].Focus();
        public void OnClosing()
        {
            if (_settle.IsEnabled) Settle();
            _shell.OptionsChanged -= Show;
        }

        private double[] Gains => _bands.Select(b => b.Value).ToArray();
        private void Settle() { _settle.Stop(); _shell.SetBands(Gains); }

        private void Show()
        {
            _on.IsChecked = _shell.Settings.Equalizer;
            if (!_settle.IsEnabled) // altrimenti l'utente ha già spostato altro
            {
                var gains = EqualizerPresets.Parse(_shell.Settings.Bands);
                for (int i = 0; i < gains.Length; i++) _bands[i].Value = gains[i];
            }
            ShowValues();
        }

        private void ShowValues()
        {
            var gains = Gains;
            for (int i = 0; i < gains.Length; i++) _values[i].Text = Decibels(gains[i], sign: true);
            string? name = EqualizerPresets.NameOf(gains);
            foreach (var preset in _presets) preset.IsChecked = (string)preset.Content! == name;
            double drop = Math.Round(-Equalizer.Preamp(gains), 1);
            _note.Text = _shell.Settings.Equalizer && drop > 0 ? "Per non distorcere, tutto il resto scende di " + Decibels(drop, sign: false) + " dB. Se la musica è piano, alza il volume." : "Un doppio clic riporta una banda a zero.";
        }

        private static string Decibels(double gain, bool sign) => gain.ToString(sign ? "+0.#;−0.#;0" : "0.#", Text.Italian);
    }

    /// <summary>Le poche cose da decidere. Ogni scelta vale subito.</summary>
    internal sealed class SettingsSheet : ISheet
    {
        private static readonly (string Keys, string What)[] Shortcuts =
        {
            ("Spazio", "Riproduci o metti in pausa"),
            ("⌘→ o ⌘←", "Brano successivo o precedente"),
            ("⇧→ o ⇧←", "Avanti o indietro di 5 secondi"),
            ("⌘↑ o ⌘↓", "Volume"),
            ("⇧⌘← o ⇧⌘→", "Testo in anticipo o in ritardo"),
            ("Qualunque lettera o ⌘F", "Cerca"),
            ("Invio", "Riproduci il brano scelto"),
            ("⌘Invio", "Riproduci dopo"),
            ("⌘E", "Modifica dettagli"),
            ("⌘Z", "Annulla l'ultima modifica"),
            ("⌫", "Togli dalla playlist o dalla coda"),
            ("⌥↑ o ⌥↓", "Sposta nella playlist o nella coda"),
            ("⌘1, 2, 3 o 4", "Brani, album, artisti, playlist"),
            ("⌘L", "Vai al brano in ascolto"),
            ("⌘D", "Metti o togli il brano in ascolto dai preferiti"),
            ("⌘T", "Equalizzatore"),
            ("Esc", "Indietro")
        };

        private readonly Shell _shell;
        private readonly DockPanel _view = new DockPanel();
        private readonly StackPanel _body = new StackPanel { Margin = new Thickness(24, 0, 24, 24) }, _folders = new StackPanel(), _formats = new StackPanel();
        private readonly ScrollViewer _scroll;
        private readonly CheckBox _even, _goOn;
        private readonly Button _output, _fade;

        public SettingsSheet(Shell shell)
        {
            _shell = shell;
            _scroll = SheetFrame.Build(_view, shell, "Impostazioni", _body);

            Title("Cartelle di musica");
            var again = Kit.Link("Ricontrolla adesso", 14, () => { shell.Library.Rescan(); shell.Stage.Notify(new Notice { Text = "Ricontrollo le cartelle" }); }).At(16);
            again.VerticalAlignment = VerticalAlignment.Center;
            _body.Fill(_folders, new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) }.Fill(Kit.Button("QuietButton", "Plus", "Aggiungi cartella", "", shell.AddFolder), again));
            shell.Library.Changed += ShowFolders;

            Title("Ascolto");
            _even = Kit.Switch("Volume uniforme tra un brano e l'altro", shell.SetEvenVolume);
            _goOn = Kit.Switch("Finita la coda, continua con brani simili", shell.SetKeepPlaying).At(0, 10, 0, 12);
            _output = Kit.Link("", 15, () => Menus.Open(Menus.ForOutputs(shell), _output!, below: true));
            _fade = Kit.Link("", 15, () => Menus.Open(Menus.ForCrossfade(shell), _fade!, below: true));
            _body.Fill(_even, _goOn, Labelled("Uscita audio", _output), Labelled("Dissolvenza tra i brani", _fade), Command("Equalizzatore", () => shell.Stage.OpenSheet(new EqualizerSheet(shell))));
            shell.OptionsChanged += ShowOptions;

            Title("Aspetto");
            _body.Children.Add(Kit.Choice(new[] { ("auto", "Come il Mac"), ("chiaro", "Chiaro"), ("scuro", "Scuro") }, shell.Settings.Theme, 15, shell.Stage.SetTheme));

            Title("Testi delle canzoni");
            var online = Kit.Switch("Cercali online quando mancano", on => { shell.Settings.OnlineLyrics = on; shell.Settings.Save(); shell.Stage.LyricsChanged(); });
            online.IsChecked = shell.Settings.OnlineLyrics;
            _body.Fill(online, Small("Ai servizi online arrivano solo titolo, artista, album e durata del brano."));

            Title("Formati audio");
            _body.Children.Add(_formats);

            Title("Scorciatoie da tastiera");
            var table = new Grid { ColumnDefinitions = new ColumnDefinitions("180,*") };
            foreach (var (keys, what) in Shortcuts)
            {
                int row = table.RowDefinitions.Count;
                table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                table.Fill(Kit.Text(keys, 14, wrap: true).At(0, 0, 12, 8).Cell(row, 0), Kit.Text(what, 14, "Dim", wrap: true).At(0, 0, 0, 8).Cell(row, 1));
            }
            _body.Children.Add(table);

            Title("Moosek " + typeof(SettingsSheet).Assembly.GetName().Version!.ToString(3));
            _body.Fill(Small("Programma libero, con licenza MIT. I dati vengono da Deezer e iTunes, i testi da LRCLIB. Moosek usa Avalonia (MIT), TagLibSharp (LGPL 2.1), il carattere National Park (OFL) e le icone Phosphor (MIT)."),
                Kit.Link("Leggi le licenze", 13, shell.ShowLicenses).At(0, 8));
            ShowFolders();
            ShowOptions();
            ShowFormats();
        }

        public Control View => _view;
        public void OnClosing() { _shell.OptionsChanged -= ShowOptions; _shell.Library.Changed -= ShowFolders; }
        public void TakeFocus()
        {
            ShowFormats(); // FFmpeg può essere stato installato nel frattempo
            _scroll.Focus(); // con le frecce si scorre; sul primo pulsante no, perché toglierebbe una cartella
        }

        private void Title(string text) => _body.Children.Add(Kit.Text(text, 16, strong: true).At(0, 26, 0, 10));
        private static TextBlock Small(string text) => Kit.Text(text, 13, "Dim", wrap: true).At(0, 6);
        private static Button Command(string text, Action run) => Kit.Button("QuietButton", null, text, "", run).At(0, 10).With(b => b.HorizontalAlignment = HorizontalAlignment.Left);
        /// <summary>Il nome dell'opzione, e accanto il valore da premere per cambiarlo.</summary>
        private static DockPanel Labelled(string name, Button value) => new DockPanel { Margin = new Thickness(0, 0, 0, 6) }.Fill(Kit.Text(name, 15).Dock(Dock.Left), value.At(12));

        private void ShowOptions()
        {
            var settings = _shell.Settings;
            _even.IsChecked = settings.EvenVolume;
            _goOn.IsChecked = settings.KeepPlaying;
            string fade = Menus.CrossfadeText(settings.Crossfade);
            Kit.Say(_fade, char.ToUpper(fade[0]) + fade.Substring(1));
            Kit.Say(_output, settings.Output.Length == 0 ? "Quella del Mac" : settings.OutputName);
        }

        private void ShowFolders()
        {
            _folders.Children.Clear();
            foreach (string folder in _shell.Settings.Folders)
            {
                int count = _shell.Library.Tracks.Count(t => FileWalker.IsInside(t.Path, folder));
                var remove = Kit.Button("IconButton", "Close", null, "Togli dalla libreria", () => { _shell.RemoveFolder(folder); ShowFolders(); });
                remove.Width = remove.Height = 30;
                var number = Kit.Text(count.ToString("N0", Text.Italian), 14, "Dim").At(12, 0, 6);
                var name = Kit.Text(folder, 15);
                number.VerticalAlignment = name.VerticalAlignment = VerticalAlignment.Center;
                ToolTip.SetTip(name, folder);
                _folders.Children.Add(new DockPanel { Margin = new Thickness(0, 0, 0, 2) }.Fill(remove.Dock(Dock.Right), number.Dock(Dock.Right), name));
            }
            if (_shell.Settings.Folders.Count == 0) _folders.Children.Add(Kit.Text("Nessuna cartella", 15, "Dim"));
        }

        private void ShowFormats()
        {
            _formats.Children.Clear();
            bool all = Ffmpeg.IsAvailable;
            _formats.Fill(Kit.Text(all ? "Moosek apre qualsiasi formato" : "Per ora si aprono MP3, M4A, FLAC, WAV e AIFF", 15, wrap: true),
                Small(all ? "Quelli che macOS non conosce li legge FFmpeg, già presente su questo Mac. Restano fuori solo i MIDI e i file protetti."
                          : "Per tutti gli altri serve FFmpeg, un componente gratuito. Se usi Homebrew, nel Terminale scrivi: brew install ffmpeg"));
            if (!all) _formats.Children.Add(Command("Come avere FFmpeg", _shell.InstallFfmpeg));
        }
    }
}
