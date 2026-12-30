using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Moosek.UI
{
    /// <summary>Tastiera e tasti laterali del mouse.</summary>
    internal sealed partial class MainWindow
    {
        private bool _focusByKeyboard;

        protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            base.OnGotKeyboardFocus(e);
            _focusByKeyboard = InputManager.Current.MostRecentInputDevice is KeyboardDevice;
        }

        /// <summary>Le scorciatoie che valgono ovunque, prima che un elenco se ne serva per sé.</summary>
        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            if (e.Handled) return;
            bool typing = Keyboard.FocusedElement is TextBoxBase;
            e.Handled = Everywhere(e.Key, Keyboard.Modifiers) || !typing && WhenNotTyping(e.Key, Keyboard.Modifiers);
        }

        private bool Everywhere(Key key, ModifierKeys with)
        {
            var player = _core.Player;
            if (with == ModifierKeys.Control)
                switch (key)
                {
                    case Key.F: if (_mini) return true; ShowCrate(); Crate.StartSearch(""); return true;
                    case Key.L: RevealCurrent(); return true;
                    case Key.M: ToggleMini(); return true;
                    case Key.D: Sleeve.ToggleFavorite(); return true;
                    case Key.T: OpenSheet(new EqualizerSheet(_shell)); return true;
                    case Key.OemComma: OpenSheet(new SettingsSheet(_shell)); return true;
                    case Key.Up: player.Volume = Math.Min(1, player.Volume + 0.05); return true;
                    case Key.Down: player.Volume = Math.Max(0, player.Volume - 0.05); return true;
                    case Key.D1: case Key.NumPad1: Open("brani"); return true;
                    case Key.D2: case Key.NumPad2: Open("album"); return true;
                    case Key.D3: case Key.NumPad3: Open("artisti"); return true;
                    case Key.D4: case Key.NumPad4: Open("playlist"); return true;
                    case Key.D5: case Key.NumPad5: if (_core.Library.Tracks.Count > 0) Open("sistemare"); return true;
                }
            if (with != ModifierKeys.None) return false;
            if (key == Key.F1) { OpenSheet(new SettingsSheet(_shell, toShortcuts: true)); return true; }
            if (key == Key.F11) { ToggleFull(); return true; }
            return false;
        }

        private bool WhenNotTyping(Key key, ModifierKeys with)
        {
            var player = _core.Player;
            if (with == ModifierKeys.None && key == Key.Space)
            {
                // Con Tab si è arrivati su un pulsante, o con le frecce su una proposta: lì lo spazio serve a premere, o a spuntare. Con il mouse no: resta play e pausa.
                if (_focusByKeyboard && (Keyboard.FocusedElement is ButtonBase || Keyboard.FocusedElement is Slider || Keyboard.FocusedElement is ListBoxItem item && item.DataContext is FixRow)) return false;
                Sleeve.PlayOrStart();
                return true;
            }
            if (with == ModifierKeys.Shift && (key == Key.Left || key == Key.Right)) { player.Seek(player.Position + TimeSpan.FromSeconds(key == Key.Left ? -5 : 5)); return true; }
            if (with == (ModifierKeys.Control | ModifierKeys.Shift) && (key == Key.Left || key == Key.Right)) { Sleeve.ShiftLyrics(key == Key.Left ? SleeveView.LyricsStep : -SleeveView.LyricsStep); return true; }
            if (with != ModifierKeys.Control) return false;
            switch (key)
            {
                case Key.Left: player.Previous(); return true;
                case Key.Right: player.Next(); return true;
                case Key.Z: _ = _shell.Undo(); return true;
                case Key.E: EditChosen(); return true;
            }
            return false;
        }

        /// <summary>I brani scelti nell'elenco in cui si è: anche la coda è un elenco.</summary>
        private void EditChosen()
        {
            if (Crate.HasSheet) return;
            var list = TrackList.Ancestor<TrackList>(Keyboard.FocusedElement as DependencyObject, stopAt: typeof(MainWindow));
            if (list != null) _shell.Edit(list.SelectedTracks);
            else if (Crate.IsVisible) _shell.Edit(Crate.Page.Selection);
        }

        /// <summary>Qui arriva solo ciò che nessun altro ha usato.</summary>
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled) return;
            bool typing = Keyboard.FocusedElement is TextBoxBase;
            if (e.Key == Key.Escape || e.Key == Key.Back && !typing || e.Key == Key.BrowserBack || e.Key == Key.System && e.SystemKey == Key.Left) { GoBack(); e.Handled = true; }
            else if (e.Key == Key.F2 && !typing) { EditChosen(); e.Handled = true; }
        }

        protected override void OnPreviewTextInput(TextCompositionEventArgs e)
        {
            base.OnPreviewTextInput(e);
            if (e.Handled || _mini || Keyboard.FocusedElement is TextBoxBase || Crate.HasSheet) return;
            if (e.Text.Length == 0 || char.IsControl(e.Text[0]) || e.Text == " ") return;
            ShowCrate();
            Crate.StartSearch(e.Text);
            e.Handled = true;
        }

        protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
        {
            base.OnPreviewMouseDown(e);
            if (e.ChangedButton != MouseButton.XButton1) return;
            GoBack();
            e.Handled = true;
        }

        private void Open(string section)
        {
            ShowCrate();
            Crate.CloseSheet();
            Crate.Select(section);
            Crate.Page.TakeFocus();
        }
    }
}
