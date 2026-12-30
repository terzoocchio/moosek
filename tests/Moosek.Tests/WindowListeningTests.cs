using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Moosek.Audio;
using Moosek.Library;
using Moosek.Playback;
using Moosek.UI;
using Xunit;
using static Moosek.Tests.Hands;
using Track = Moosek.Library.Track;

namespace Moosek.Tests
{
    /// <summary>Le opzioni di ascolto, i brani simili in fondo alla coda e le playlist che si compilano da sole.</summary>
    [Collection("finestra"), Trait("Gruppo", "finestra")]
    public class WindowListeningTests : WindowCase
    {
        public WindowListeningTests(UiThread ui) : base(ui) { }

        private static string[] Names(ItemsControl menu) => menu.Items.OfType<MenuItem>().Select(i => AutomationProperties.GetName(i)).ToArray();
        private static MenuItem Entry(ItemsControl menu, string name) => menu.Items.OfType<MenuItem>().FirstOrDefault(i => AutomationProperties.GetName(i) == name) ?? throw new Xunit.Sdk.XunitException($"Nel menu non c'è «{name}», ma: " + string.Join("; ", Names(menu)));

        /// <summary>Sceglie una voce del menu di ascolto, anche dentro un sottomenu.</summary>
        private void Choose(params string[] path)
        {
            ItemsControl menu = Menus.ForListening(Shell);
            foreach (string name in path) menu = Entry(menu, name);
            menu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, menu));
        }

        /// <summary>I campioni durano un attimo, e i brani troppo corti non si propongono: si finge che siano canzoni intere.</summary>
        private async Task OpenLong(params string[] titles)
        {
            for (int i = 0; i < titles.Length; i++) Song(titles[i] + ".mp3", titles[i], "Artista " + (char)('A' + i), "Disco " + (char)('A' + i), "variabile.mp3"); // quindici secondi: a computer lento non finisce durante la prova
            await Open(titles.Length);
            foreach (var track in Library.Tracks) track.DurationMs = 180000;
        }

        private static string[] Headings(TrackList list) => list.Rows.OfType<HeadingRow>().Select(h => h.Text + (h.Action == null ? "" : " [" + h.Action + "]")).ToArray();

        [Fact]
        public void Le_opzioni_di_ascolto_valgono_subito_e_si_ricordano() => Run(async () =>
        {
            Song("Alba.mp3", "Alba", "Tizio");
            await Open(1);
            Shell.Play(Library.Tracks, 0, "Prova");
            await Settle();
            Assert.Equal((true, true), (Core.Leveler.IsOn, Core.Continuation.IsOn));
            var menu = Menus.ForListening(Shell);
            Assert.Equal(new[] { "Ferma la musica", "Uscita audio", "Equalizzatore, spento", "Dissolvenza, spenta", "Volume uniforme", "Continua con brani simili" }, Names(menu));
            Assert.True(Entry(menu, "Volume uniforme").IsChecked && Entry(menu, "Continua con brani simili").IsChecked && Entry(Entry(menu, "Uscita audio"), "Quella di Windows").IsChecked);

            Choose("Volume uniforme");
            Choose("Continua con brani simili");
            Assert.Equal((false, false), (Core.Leveler.IsOn, Core.Continuation.IsOn));
            Assert.False(Entry(Menus.ForListening(Shell), "Volume uniforme").IsChecked);
            var saved = Settings.Load(AppPaths.Settings);
            Assert.Equal((false, false), (saved.EvenVolume, saved.KeepPlaying));

            // Le impostazioni mostrano le stesse cose, e si aggiornano se le si cambia dalla Copertina.
            var sheet = new SettingsSheet(Shell);
            Window.OpenSheet(sheet);
            await Settle();
            var even = Field<CheckBox>(sheet, "_even");
            Assert.False(even.IsChecked);
            Choose("Volume uniforme");
            Assert.True(even.IsChecked);
            even.IsChecked = false;
            even.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, even));
            Assert.False(Core.Leveler.IsOn);

            Shell.SetOutput(new AudioDevice("{cuffie}", "Cuffie (Sony WH-1000XM4)")); // scollegata: si vede che è scelta, e intanto si usa quella di Windows
            Assert.Equal(("{cuffie}", "Cuffie (Sony WH-1000XM4)"), (Player.Engine.Device, Field<Button>(sheet, "_output").Content));
            var outputs = Entry(Menus.ForListening(Shell), "Uscita audio");
            var gone = Entry(outputs, "Cuffie, scollegata");
            Assert.True(gone.IsChecked && !gone.IsEnabled && !Entry(outputs, "Quella di Windows").IsChecked);
            Choose("Uscita audio", "Quella di Windows");
            Assert.Equal(("", ""), (Player.Engine.Device, Settings.Load(AppPaths.Settings).Output));
        });

        [Fact]
        public void L_equalizzatore_si_regola_dal_foglio_e_si_ricorda() => Run(async () =>
        {
            Song("Alba.mp3", "Alba", "Tizio");
            await Open(1);
            Choose("Equalizzatore, spento");
            await Settle();
            var sheet = (EqualizerSheet)Field<ISheet>(Crate, "_sheet");
            var bands = Field<List<Slider>>(sheet, "_bands");
            var presets = Field<List<RadioButton>>(sheet, "_presets");
            Assert.Equal((10, "Piatto"), (bands.Count, presets.Single(p => p.IsChecked == true).Content));
            Assert.True(bands.All(b => b.ActualHeight > 100));

            presets.Single(p => (string)p.Content == "Rock").IsChecked = true;
            Assert.Equal((true, 4.0), (Shell.Settings.Equalizer, bands[0].Value)); // chi sceglie una curva la vuole sentire
            Entry(Menus.ForListening(Shell), "Equalizzatore, Rock");

            bands[5].Value = -7.5;
            Assert.DoesNotContain(presets, p => p.IsChecked == true);
            await Until(() => Shell.Settings.Bands == "4 3 2 0 -1 -7.5 1 2 3 3", "la banda spostata si salva");
            bands[5].Value = 2;
            Window.CloseSheet(); // chi chiude subito non perde l'ultimo ritocco
            Assert.Equal("4 3 2 0 -1 2 1 2 3 3", Settings.Load(AppPaths.Settings).Bands);
            Shell.SetEqualizer(false);
            var saved = Settings.Load(AppPaths.Settings);
            Assert.Equal((false, "4 3 2 0 -1 2 1 2 3 3"), (saved.Equalizer, saved.Bands));
        });

        [Fact]
        public void Il_timer_si_vede_sulla_Copertina_e_si_toglie() => Run(async () =>
        {
            Song(@"Disco\1.mp3", "Alba", "Tizio", "Disco");
            Song(@"Disco\2.mp3", "Brina", "Tizio", "Disco");
            Song("3.mp3", "Cenere", "Caio", "Altro");
            await Open(3);
            Shell.Play(new[] { Find("Alba"), Find("Brina"), Find("Cenere") }, 0, "Prova");
            Player.Pause();
            await Settle();
            Assert.Equal((Visibility.Collapsed, 36.0), (Sleeve.SleepText.Visibility, Sleeve.OptionsButton.ActualWidth));
            Assert.Equal(new[] { "Tra 15 minuti", "Tra 30 minuti", "Tra 45 minuti", "Tra un'ora", "A fine brano", "A fine album" }, Names(Entry(Menus.ForListening(Shell), "Ferma la musica")));

            Choose("Ferma la musica", "Tra 30 minuti");
            await Settle();
            Assert.Equal((Visibility.Visible, "30′", "Si ferma tra 30 minuti"), (Sleeve.SleepText.Visibility, Sleeve.SleepText.Text, Hint.GetText(Sleeve.OptionsButton)));
            Assert.True(Sleeve.VolumeSlider.ActualWidth >= 40, "il volume si può ancora regolare: " + Sleeve.VolumeSlider.ActualWidth);
            Choose("Si ferma tra 30 minuti", "Non fermarla");
            await Settle();
            Assert.Equal((Visibility.Collapsed, "Opzioni di ascolto", false), (Sleeve.SleepText.Visibility, Hint.GetText(Sleeve.OptionsButton), Core.Sleep.IsOn));

            Choose("Ferma la musica", "A fine album");
            Assert.Equal((StopPoint.AlbumEnd, "Si ferma a fine album", Visibility.Collapsed), (Player.StopAt, Hint.GetText(Sleeve.OptionsButton), Sleeve.SleepText.Visibility));
            Choose("Si ferma a fine album", "A fine brano");
            Assert.Equal((StopPoint.TrackEnd, "Si ferma a fine brano"), (Player.StopAt, Hint.GetText(Sleeve.OptionsButton)));
            Core.Sleep.Cancel();

            Player.JumpTo(Player.Queue.Rest[0]); // l'ultimo dell'album: dire "a fine album" sarebbe come dire "a fine brano"
            Player.Pause();
            Assert.DoesNotContain("A fine album", Names(Entry(Menus.ForListening(Shell), "Ferma la musica")));

            Sleeve.OptionsButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, Sleeve.OptionsButton));
            await Settle();
            var open = PresentationSource.CurrentSources.OfType<PresentationSource>().SelectMany(s => s.RootVisual == null ? new ContextMenu[0] : All<ContextMenu>(s.RootVisual)).Single(m => m.IsOpen);
            Assert.Same(Sleeve.OptionsButton, open.PlacementTarget);
            open.IsOpen = false;
        });

        [Fact]
        public void Finita_la_coda_si_continua_con_brani_simili_se_non_si_dice_di_no() => Run(async () =>
        {
            await OpenLong("Alba", "Brina", "Cenere", "Duna", "Erba");
            Sleeve.QueueTab.IsChecked = true;
            Shell.Play(new[] { Find("Alba"), Find("Brina") }, 0, "Prova");
            await Settle();
            var queue = Field<TrackList>(Sleeve, "_queue");
            Assert.Equal(new[] { "Da Prova [Svuota]" }, Headings(queue)); // c'è ancora da ascoltare

            Player.Next();
            await Until(() => Headings(queue).SequenceEqual(new[] { "Brani simili [Ferma qui]" }), "i brani simili: " + string.Join("; ", Headings(queue)));
            Assert.Equal(new[] { "Cenere", "Duna", "Erba" }, Titles(queue).OrderBy(t => t)); // non quelli appena sentiti
            Assert.Equal(Titles(queue), Player.Queue.Upcoming.Select(i => i.Track.Title));
            Shell.Enqueue(new[] { Find("Alba") });
            await Settle();
            Assert.Equal(new[] { "Dopo [Svuota]", "Poi brani simili [Ferma qui]" }, Headings(queue)); // ciò che si è scelto passa prima
            Click(Toast, "Annulla");
            await Settle();

            Click(queue, "Ferma qui");
            await Settle();
            Assert.Equal((false, "Finita la coda, la musica si ferma"), (Core.Settings.KeepPlaying, Notice));
            Assert.Equal(new[] { "Dopo non c'è altro [Continua con brani simili]" }, Headings(queue));
            Click(Toast, "Annulla");
            await Until(() => Titles(queue).Length == 3, "di nuovo i brani simili");
            await Settle();
            Click(queue, "Ferma qui");
            await Settle();
            Click(queue, "Continua con brani simili");
            await Until(() => Titles(queue).Length == 3 && Core.Settings.KeepPlaying, "si continua");

            for (int time = 0; time < 2; time++)
            {
                Shell.ClearQueue(); // svuotare vuol dire silenzio, questa volta
                await Settle();
                Assert.Equal(new[] { "Dopo non c'è altro [Continua con brani simili]" }, Headings(queue));
                Assert.True(Core.Settings.KeepPlaying); // l'impostazione non cambia
                if (time > 0) break;
                Click(queue, "Continua con brani simili"); // ma si può cambiare idea
                await Until(() => Titles(queue).Length == 3, "di nuovo i simili");
            }
            Shell.CycleRepeat();
            await Settle();
            Assert.Equal(new[] { "Alla fine si ricomincia" }, Headings(queue));
            Shell.CycleRepeat();
            await Settle();
            Assert.Equal(new[] { "Questo brano si ripete" }, Headings(queue));
        });

        [Fact]
        public void Una_coda_nuova_si_guarda_dall_inizio() => Run(async () =>
        {
            await OpenLong(Enumerable.Range(1, 24).Select(i => "Brano " + i.ToString("00")).ToArray());
            Sleeve.QueueTab.IsChecked = true;
            Shell.Play(Library.Tracks, 0, "Prova");
            Player.Pause();
            await Settle();
            var queue = Field<TrackList>(Sleeve, "_queue");
            queue.Scroller!.ScrollToEnd();
            await Settle();
            double end = queue.Scroller.VerticalOffset;
            Assert.True(end > 200, "la coda si può scorrere: " + end);
            Shell.RemoveFromQueue(new[] { Player.Queue.Rest[0] }); // la stessa coda, più corta di una riga: si resta lì
            await Settle();
            Assert.InRange(queue.Scroller.VerticalOffset, end - 60, end);

            Shell.Play(Library.Tracks, 23, "Prova"); // l'ultimo: insieme alla coda nuova arrivano subito i brani simili
            Player.Pause();
            await Settle();
            Assert.Equal(("Brani simili [Ferma qui]", 0.0), (Headings(queue).Single(), queue.Scroller.VerticalOffset));
        });

        [Fact]
        public void Ascoltare_riempie_le_playlist_automatiche_che_non_si_possono_modificare() => Run(async () =>
        {
            foreach (string title in new[] { "Alba", "Brina", "Cenere" }) Song(title + ".mp3", title, "Tizio");
            await Open(3);
            Crate.Select("playlist");
            await Settle();
            var page = Crate.Page;
            var list = Field<SplitView>(page, "_view").List;
            var tracks = Field<TrackList>(page, "_tracks");
            TextBlock detail = Field<TextBlock>(page, "_detail"), empty = Field<TextBlock>(page, "_empty");
            Assert.Equal(new[] { "Aggiunti di recente", "Più ascoltati", "Mai ascoltati" }, list.Items.Cast<Playlist>().Select(p => p.Name));
            Assert.Equal(("Aggiunti di recente", 3), (((Playlist)list.SelectedItem).Name, Titles(tracks).Length));
            Assert.EndsWith(". Si aggiorna da sola", detail.Text);
            Assert.False(Core.Automatic.Never.EndsGroup); // sotto non c'è altro: niente riga
            list.SelectedItem = Core.Automatic.Most;
            Assert.StartsWith("Qui compariranno i brani che ascolti di più", empty.Text);

            // Quello che il contatore sente arriva fin qui, e resta sul disco.
            var heard = Field<Action<Track, int>>(Field<ListeningCounter>(Core, "_counter"), "_heard");
            heard(Find("Brina"), 1);
            heard(Find("Cenere"), 2);
            Crate.Select("brani");
            Crate.Select("playlist");
            await Settle();
            Assert.Equal(new[] { "Cenere", "Brina" }, Titles(tracks));
            Assert.EndsWith(". Il conteggio resta su questo PC", detail.Text);
            Core.Listening.Flush();
            Assert.Equal(2, File.ReadAllLines(AppPaths.Listening).Length);
            list.SelectedItem = Core.Automatic.Never;
            Assert.Equal(new[] { "Alba" }, Titles(tracks));

            // Si ascoltano e basta.
            var name = Field<TextBox>(page, "_name");
            Assert.True(name.IsReadOnly && !name.Focusable && !Field<Button>(page, "_remove").IsVisible && tracks.Removed == null && tracks.Reordered == null && tracks.Received == null);
            var item = (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(Core.Automatic.Never);
            item.Focus();
            Press(Key.Delete);
            Press(Key.F2);
            Assert.Equal(3, list.Items.Count);
            var menu = Menus.ForAutomatic(Shell, Core.Automatic.Never, Shell.Library.Tracks);
            Assert.DoesNotContain("Rinomina", Names(menu));

            // Se piace così, se ne fa una playlist vera: da lì in poi non cambia più da sola.
            Entry(menu, "Nuova playlist con questi brani").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, Entry(menu, "Nuova playlist con questi brani")));
            await Settle();
            Assert.Equal(("Nuova playlist", 3), (((Playlist)list.SelectedItem).Name, Titles(tracks).Length));
            Assert.True(Core.Automatic.Never.EndsGroup && !name.IsReadOnly && name.Focusable && Field<Button>(page, "_remove").IsVisible && tracks.Removed != null && tracks.Reordered != null && tracks.Received != null);
        });

        [Theory]
        [InlineData("Cuffie (Sony WH-1000XM4)", "Cuffie", "Sony WH-1000XM4")]
        [InlineData("Altoparlanti / Auricolari (IDT High Definition Audio CODEC)", "Altoparlanti / Auricolari", "IDT High Definition Audio CODEC")]
        [InlineData("Altoparlanti (Realtek(R) Audio)", "Altoparlanti", "Realtek(R) Audio")]
        [InlineData("DAC", "DAC", "")]
        public void Il_nome_di_un_uscita_si_divide_in_due(string output, string kind, string model) => Assert.Equal((kind, model), Menus.Name(output));
    }
}
