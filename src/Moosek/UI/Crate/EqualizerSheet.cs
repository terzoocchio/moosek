using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using Moosek.Audio;
using Moosek.Library;

namespace Moosek.UI
{
    /// <summary>L'equalizzatore: le curve pronte e dieci cursori. Ciò che si sposta si sente subito.</summary>
    internal sealed class EqualizerSheet : ISheet
    {
        private readonly Shell _shell;
        private readonly DockPanel _view = new DockPanel();
        private readonly CheckBox _on = new CheckBox { Style = Parts.Style("Switch"), Content = Parts.Text("Attivo", 15) };
        private readonly List<Slider> _bands = new List<Slider>();
        private readonly List<TextBlock> _values = new List<TextBlock>();
        private readonly List<RadioButton> _presets = new List<RadioButton>();
        private readonly TextBlock _note = Parts.Text("", 13, "Dim");
        private readonly DispatcherTimer _settle = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(120) };
        private bool _quiet;

        public EqualizerSheet(Shell shell)
        {
            _shell = shell;
            var close = Parts.Button("IconButton", "Close", null, "Chiudi (Esc)", () => shell.Stage.CloseSheet());
            var top = new DockPanel { Margin = new Thickness(24, 14, 12, 6) };
            DockPanel.SetDock(close, Dock.Right);
            top.Children.Add(close);
            top.Children.Add(Parts.Text("Equalizzatore", 22, strong: true));
            DockPanel.SetDock(top, Dock.Top);
            _view.Children.Add(top);
            var body = new StackPanel { Margin = new Thickness(24, 12, 24, 24) };
            _view.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });

            _on.Click += (s, e) => shell.SetEqualizer(_on.IsChecked == true);
            body.Children.Add(_on);

            var presets = new WrapPanel { Margin = new Thickness(0, 20, 0, 12) };
            foreach (var (name, gains) in EqualizerPresets.All)
            {
                var preset = new RadioButton { Style = Parts.Style("TextTab"), GroupName = "Curve", Content = name, FontSize = 14, Margin = new Thickness(0, 0, 16, 6) };
                preset.Checked += (s, e) => { if (_quiet) return; _settle.Stop(); shell.SetBands(gains); };
                _presets.Add(preset);
                presets.Children.Add(preset);
            }
            body.Children.Add(presets);

            var grid = new Grid { Height = 240 };
            foreach (double frequency in Equalizer.Frequencies)
            {
                int column = _bands.Count;
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                var value = Parts.Text("0", 12.5, "Dim");
                Typography.SetNumeralAlignment(value, FontNumeralAlignment.Tabular);
                var label = Parts.Text(frequency >= 1000 ? frequency / 1000 + "k" : ((int)frequency).ToString(), 12.5, "Dim");
                var band = new Slider { Style = Parts.Style("BandSlider"), Minimum = -Equalizer.MaxGain, Maximum = Equalizer.MaxGain, SmallChange = 0.5, LargeChange = 3, TickFrequency = 0.5, IsSnapToTickEnabled = true };
                AutomationProperties.SetName(band, frequency >= 1000 ? frequency / 1000 + " chilohertz" : (int)frequency + " hertz");
                band.ValueChanged += (s, e) => { if (_quiet) return; ShowValues(); _settle.Stop(); _settle.Start(); };
                band.MouseDoubleClick += (s, e) => { band.Value = 0; e.Handled = true; };
                var place = new DockPanel();
                foreach (var (text, side) in new[] { (value, Dock.Top), (label, Dock.Bottom) }) { text.HorizontalAlignment = HorizontalAlignment.Center; DockPanel.SetDock(text, side); place.Children.Add(text); }
                place.Children.Add(band);
                Grid.SetColumn(place, column);
                grid.Children.Add(place);
                _bands.Add(band);
                _values.Add(value);
            }
            body.Children.Add(grid);
            _note.TextWrapping = TextWrapping.Wrap;
            _note.Margin = new Thickness(0, 16, 0, 0);
            body.Children.Add(_note);

            _settle.Tick += (s, e) => Settle(); // mentre si trascina la musica non deve ripartire a ogni pixel
            shell.OptionsChanged += Show;
            Show();
        }

        public FrameworkElement View => _view;
        public void TakeFocus() => _bands[0].Focus();

        public void OnClosing()
        {
            if (_settle.IsEnabled) Settle();
            _shell.OptionsChanged -= Show;
        }

        private double[] Gains => _bands.Select(b => b.Value).ToArray();

        private void Settle()
        {
            _settle.Stop();
            _shell.SetBands(Gains);
        }

        private void Show()
        {
            var settings = _shell.Settings;
            _on.IsChecked = settings.Equalizer;
            if (!_settle.IsEnabled) // altrimenti l'utente ha già spostato altro
            {
                var gains = EqualizerPresets.Parse(settings.Bands);
                _quiet = true;
                for (int i = 0; i < gains.Length; i++) _bands[i].Value = gains[i];
                _quiet = false;
            }
            ShowValues();
        }

        private void ShowValues()
        {
            var gains = Gains;
            for (int i = 0; i < gains.Length; i++) _values[i].Text = Decibels(gains[i], sign: true);
            string? name = EqualizerPresets.NameOf(gains);
            _quiet = true;
            foreach (var preset in _presets) preset.IsChecked = (string)preset.Content == name;
            _quiet = false;
            double drop = Math.Round(-Equalizer.Preamp(gains), 1);
            _note.Text = _shell.Settings.Equalizer && drop > 0 ? "Per non distorcere, tutto il resto scende di " + Decibels(drop, sign: false) + " dB. Se la musica è piano, alza il volume." : "Un doppio clic riporta una banda a zero.";
        }

        private static string Decibels(double gain, bool sign) => gain.ToString(sign ? "+0.#;−0.#;0" : "0.#", Text.Italian);
    }
}
