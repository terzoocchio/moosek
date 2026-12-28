using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Moosek.Library;
using Moosek.Tags;
using Moosek.UI;
using Xunit;
using static Moosek.Tests.Hands;

namespace Moosek.Tests
{
    /// <summary>I casi scomodi: chiudere mentre si scrive, file bloccati, due cose fatte in fretta, elenchi che cambiano sotto gli occhi.</summary>
    [Collection("finestra"), Trait("Gruppo", "finestra")]
    public class WindowEdgeTests : WindowCase
    {
        public WindowEdgeTests(UiThread ui) : base(ui) { }

        // ---- Chiudere e scrivere

        [Fact]
        public void Chiudere_mentre_si_scrive_non_lascia_il_lavoro_a_meta() => Run(async () =>
        {
            string path = Song("a.mp3", "Alba", "Tizio");
            await Open(1);
            bool closed = false;
            Window.Closed += (s, e) => closed = true;
            var turn = Field<SemaphoreSlim>(Core.Tags, "_turn");
            await turn.WaitAsync(); // come se si stesse scrivendo un file grande
            Shell.Play(Library.Tracks, 0, "Prova");
            _ = Shell.Save(new[] { (Find("Alba"), new TagEdit { Title = "Aurora" }) });
            Window.Close();
            Assert.Equal((false, false, false), (Window.IsVisible, closed, Player.IsPlaying));
            Window.OpenFromOutside(new string[0]); // si riapre Moosek mentre si stava ancora chiudendo: è sempre lui
            Assert.True(Window.IsVisible);
            Window.Close();
            turn.Release();
            await Until(() => closed, "chiusa");
            Assert.Equal("Aurora", TitleInFile(path));
        });

        [Fact]
        public void Se_chiudendo_un_file_non_si_puo_scrivere_la_finestra_torna_a_dirlo() => Run(async () =>
        {
            string path = Song("a.mp3", "Alba", "Tizio");
            await Open(1);
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                _ = Shell.Save(new[] { (Find("Alba"), new TagEdit { Title = "Aurora" }) });
                Window.Close();
                Assert.False(Window.IsVisible);
                await Until(() => Window.IsVisible, "di nuovo in vista");
            }
            await Settle();
            Assert.StartsWith("«Alba» non è stato salvato.", Notice);
            Assert.True(Window.IsVisible);
        });

        [Fact]
        public void Chi_aggiorna_Moosek_non_aspetta_le_scritture_in_coda() => Run(async () =>
        {
            Song("a.mp3", "Alba", "Tizio");
            await Open(1);
            bool closed = false;
            Window.Closed += (s, e) => closed = true;
            var turn = Field<SemaphoreSlim>(Core.Tags, "_turn");
            await turn.WaitAsync();
            _ = Shell.Save(new[] { (Find("Alba"), new TagEdit { Title = "Aurora" }) });
            Window.CloseAtOnce();
            Assert.True(closed);
            turn.Release();
        });

        [Fact]
        public void Cio_che_non_si_e_potuto_salvare_torna_nel_foglio() => Run(async () =>
        {
            string path = Song("a.mp3", "Alba", "Tizio");
            await Open(1);
            Shell.Edit(Library.Tracks);
            await Settle();
            Box(Crate, "Titolo").Text = "Aurora";
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Click(Crate, "Salva");
                Assert.False(Crate.HasSheet);
                await Until(() => Crate.HasSheet, "foglio riaperto");
                await Settle();
                Assert.StartsWith("«Alba» non è stato salvato.", Notice);
                Assert.Equal("Aurora", Box(Crate, "Titolo").Text);

                Click(Crate, "Salva"); // questa volta intanto si guarda altro
                Window.OpenSheet(new SettingsSheet(Shell));
                await Until(() => Notice.StartsWith("«Alba»", StringComparison.Ordinal) && Toast.IsShown && All<Button>(Toast).Any(b => TextOf(b) == "Riapri"), "offerta di riaprirlo");
            }
            Click(Toast, "Riapri");
            await Settle();
            Assert.Equal("Aurora", Box(Crate, "Titolo").Text);
            Click(Crate, "Salva");
            await Until(() => TitleInFile(path) == "Aurora", "titolo nel file");
        });

        // ---- Coda e avvisi

        [Fact]
        public void Riordinare_la_coda_si_annulla() => Run(async () =>
        {
            foreach (string title in new[] { "Alba", "Brina", "Cenere", "Duna" }) Song(title + ".mp3", title, "Tizio");
            await Open(4);
            Shell.Play(new[] { Find("Alba"), Find("Brina"), Find("Cenere") }, 0, "Prova");
            Shell.Enqueue(new[] { Find("Duna") });
            string Order() => string.Join(", ", Player.Queue.Upcoming.Select(i => i.Track.Title));
            Assert.Equal("Duna, Brina, Cenere", Order());
            var items = Player.Queue.Upcoming;
            Shell.MoveInQueue(new[] { items[2] }, items[0]);
            Assert.Equal(("Cenere, Duna, Brina", "Coda riordinata"), (Order(), Notice));
            Click(Toast, "Annulla");
            Assert.Equal("Duna, Brina, Cenere", Order());
            Assert.Equal((true, false), (Player.Queue.UpNext.Single().IsManual, Player.Queue.Rest[1].IsManual));
        });

        [Fact]
        public void La_coda_si_aggiorna_anche_mentre_non_si_vede_e_da_li_si_modifica() => Run(async () =>
        {
            foreach (string title in new[] { "Alba", "Brina", "Cenere" }) Song(title + ".mp3", title, "Tizio");
            await Open(3);
            Shell.Play(new[] { Find("Alba"), Find("Brina") }, 0, "Prova");
            Player.Pause();
            Sleeve.QueueTab.IsChecked = true;
            await Settle();
            var queue = Field<TrackList>(Sleeve, "_queue");
            Assert.Equal(new[] { "Brina" }, Titles(queue));
            Window.ToggleMini();
            await Settle();
            Shell.Enqueue(new[] { Find("Cenere") });
            Assert.Equal("In coda: Cenere", Notice);
            Window.ToggleMini();
            await Settle();
            Assert.Equal(new[] { "Cenere", "Brina" }, Titles(queue));

            List.Reveal(Find("Alba")); // scelto di là, ma il fuoco sta nella coda
            queue.SelectedItem = queue.Rows.OfType<TrackRow>().Last();
            queue.FocusFirst();
            Press(ModifierKeys.Control, Key.E);
            await Settle();
            Assert.Equal("Brina", Box(Crate, "Titolo").Text);
        });

        [Fact]
        public void C_e_un_avviso_alla_volta_da_qualunque_parte() => Run(async () =>
        {
            Song("a.mp3", "Alba", "Tizio");
            await Open(1);
            Window.Notify(new Notice { Text = "Salvo 3 di 200", Stays = true });
            Window.ToggleMini();
            await Settle();
            Window.Notify(new Notice { Text = "200 brani modificati" });
            Assert.Equal((true, false), (Sleeve.Notifications.IsShown, Crate.Notifications.IsShown));
            Window.ToggleMini();
        });

        // ---- Forma della finestra

        [Fact]
        public void Ingrandire_il_mini_player_ridà_la_finestra_grande() => Run(async () =>
        {
            Song("a.mp3", "Alba", "Tizio");
            await Open(1);
            var before = Screens.BoundsOf(new System.Windows.Interop.WindowInteropHelper(Window).Handle);
            Window.ToggleMini();
            await Settle();
            Assert.Equal(400, Window.ActualWidth);
            Window.WindowState = WindowState.Maximized;
            await Settle();
            Assert.Equal((WindowState.Maximized, false, true), (Window.WindowState, Window.Topmost, Crate.IsVisible));
            Window.WindowState = WindowState.Minimized;
            await Settle();
            Window.Remember();
            var settings = Core.Settings;
            Assert.Equal((true, before.Left, before.Top, before.Width, before.Height), (settings.Maximized, settings.WindowLeft, settings.WindowTop, settings.WindowWidth, settings.WindowHeight)); // ridotta a icona, ma era ingrandita
            Close();

            await Open(1);
            Assert.Equal(WindowState.Maximized, Window.WindowState);
            Window.WindowState = WindowState.Normal;
            await Settle();
            Assert.Equal(before, Screens.BoundsOf(new System.Windows.Interop.WindowInteropHelper(Window).Handle));
        });

        [Fact]
        public void Anche_aprendosi_su_uno_schermo_di_altra_densita_va_al_suo_posto() => Run(async () =>
        {
            Song("a.mp3", "Alba", "Tizio");
            var area = Screens.WorkArea(Screens.Main);
            var place = new Rect(area.Left + 50, area.Top + 40, 900, 600);
            await Open(1, before: window =>
            {
                // Qui gli schermi sono uguali: si finge che WPF abbia capito un altro posto.
                foreach (var (name, value) in new (string, object)[] { ("_elsewhere", true), ("_maximized", true), ("_wanted", place) })
                    typeof(MainWindow).GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(window, value);
            });
            Assert.Equal(WindowState.Maximized, Window.WindowState);
            Window.WindowState = WindowState.Normal;
            await Settle();
            Assert.Equal(place, Screens.BoundsOf(new System.Windows.Interop.WindowInteropHelper(Window).Handle));
        });

        [Fact]
        public void Una_finestra_rimasta_fuori_dagli_schermi_torna_in_vista()
        {
            var area = Screens.WorkArea(Screens.Main);
            var good = new Rect(area.Left + 20, area.Top + 20, 600, 400);
            Assert.Equal(good, Screens.Fit(good));
            foreach (var lost in new[] { new Rect(-30000, 100, 600, 400), new Rect(area.Left + 20, area.Top - 300, 600, 400), new Rect(100, 90000, 600, 400) })
            {
                var back = Screens.Fit(lost);
                Assert.Equal((new Size(600, 400), true), (back.Size, Screens.WorkArea(back).Contains(back)));
            }
            var wide = Screens.Inside(new Rect(area.Right - 300, area.Bottom - 200, 1000, 640));
            Assert.True(Screens.WorkArea(wide).Contains(wide));
        }

        // ---- Copertina e proposte online

        [Fact]
        public void Saltando_subito_al_brano_dopo_la_copertina_dell_album_c_e() => Run(async () =>
        {
            Song(@"Disco\1.mp3", "Alba", "Tizio", "Disco"); Song(@"Disco\2.mp3", "Brina", "Tizio", "Disco");
            File.WriteAllBytes(Path.Combine(Music, "Disco", "cover.jpg"), TagTests.Jpeg(400, 400, Colors.Teal));
            await Open(2);
            Assert.Equal(CoverSource.Folder, Find("Alba").Cover);
            Shell.Play(new[] { Find("Alba"), Find("Brina") }, 0, "Disco");
            Player.Next(); // l'immagine di prima si stava ancora leggendo, ed è la stessa
            await Until(() => Sleeve.NewCover.Source != null, "copertina");
            Assert.Equal("Brina", Sleeve.TitleText.Text);
        });

        [Fact]
        public void Un_testo_che_arriva_a_canzone_iniziata_si_apre_sulla_riga_giusta() => Run(async () =>
        {
            string path = Song("a.flac", "Alba", "Tizio", sample: "variabile.flac");
            File.WriteAllText(Path.ChangeExtension(path, ".lrc"), string.Concat(Enumerable.Range(0, 30).Select(i => $"[00:{i / 2:00}.{i % 2 * 5}0]Riga {i}\n")));
            await Open(1);
            Shell.Play(Library.Tracks, 0, "Prova");
            Player.Pause();
            Player.Seek(TimeSpan.FromSeconds(10.2));
            var lyrics = Field<LyricsView>(Sleeve, "_lyrics");
            await Until(() => Field<int>(lyrics, "_current") == 20, "riga del momento");
            await Settle();
            var scroll = Field<ScrollViewer>(lyrics, "_scroll");
            var line = Field<List<TextBlock>>(lyrics, "_blocks")[20];
            Assert.InRange(line.TranslatePoint(new Point(0, 0), scroll).Y, 1, scroll.ViewportHeight - line.ActualHeight);
        });

        private void Proposals() => Net
            .On("deezer.com/search?", "{\"data\":[" +
                "{\"id\":11,\"title\":\"Bohemian Rhapsody\",\"duration\":2,\"artist\":{\"name\":\"Queen\"},\"album\":{\"id\":22,\"title\":\"Greatest Hits\"}}," +
                "{\"id\":12,\"title\":\"Bohemian Rhapsody\",\"duration\":2,\"artist\":{\"name\":\"Queen\"},\"album\":{\"id\":23,\"title\":\"Live Killers\"}}]}")
            .On("deezer.com/track/11", "{\"id\":11,\"track_position\":1,\"disk_number\":1,\"release_date\":\"1981-10-26\"}")
            .On("deezer.com/track/12", "{\"id\":12,\"track_position\":7,\"disk_number\":2,\"release_date\":\"1979-06-22\"}")
            .On("deezer.com/album/22", "{\"id\":22,\"release_date\":\"1981-10-26\",\"artist\":{\"name\":\"Queen\"},\"genres\":{\"data\":[{\"name\":\"Rock\"}]}}")
            .On("deezer.com/album/23", "{\"id\":23,\"release_date\":\"1979-06-22\",\"artist\":{\"name\":\"Queen\"},\"genres\":{\"data\":[{\"name\":\"Rock\"}]}}");

        [Fact]
        public void Le_proposte_si_spuntano_con_lo_spazio_e_non_toccano_cio_che_si_e_scritto_intanto() => Run(async () =>
        {
            string path = Song("Queen - Bohemian Rhapsody.mp3");
            Proposals();
            await Open(1);
            await Until(() => Crate.FixTab.IsVisible, "la sezione compare se serve");
            Crate.Select("sistemare");
            await Settle();
            var row = Field<List<FixRow>>(Crate.Page, "_shown").Single();
            Click(Crate, "Cerca online");
            await Until(() => row.State == FixState.Safe && TextOf(Field<Button>(Crate.Page, "_apply")) == "Applica 1", "proposta già spuntata");
            Assert.Equal(("Bohemian Rhapsody", "Queen, album Greatest Hits, 1981"), (row.ProposalTitle, row.ProposalDetail));

            var list = Field<ListBox>(Crate.Page, "_list");
            list.SelectedIndex = 0;
            var item = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
            item.Focus();
            typeof(MainWindow).GetField("_focusByKeyboard", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(Window, true); // ci si è arrivati con le frecce
            Press(Key.Space);
            Assert.Equal((false, null), (row.IsChosen, Player.Current));
            Press(Key.Space);
            Assert.True(row.IsChosen);

            await Shell.Save(new[] { (row.Item.Track, new TagEdit { Title = "Il mio titolo", Year = 2020 }) });
            await Settle();
            Assert.Same(row, Field<List<FixRow>>(Crate.Page, "_shown").Single());
            Assert.Equal(("Greatest Hits", "Queen"), (row.ProposalTitle, row.ProposalDetail)); // titolo e anno non sono più affar suo
            Click(Crate, "Applica 1");
            await Until(() => Notice == "Un brano sistemato" || Notice == "1 brano sistemato", "scrittura");
            var saved = new Track(path);
            TagReader.Fill(saved);
            Assert.Equal(("Il mio titolo", 2020, "Queen", "Greatest Hits"), (saved.Title, saved.Year, saved.Artist, saved.Album));
        });

        [Fact]
        public void Di_due_proposte_scelte_in_fretta_vale_l_ultima() => Run(async () =>
        {
            Song("Queen - Bohemian Rhapsody.mp3");
            Proposals();
            var slow = new TaskCompletionSource<bool>();
            Net.Delay = url => url.Contains("track/11") ? slow.Task : Task.CompletedTask;
            await Open(1);
            Shell.Edit(Library.Tracks, search: true);
            await Until(() => Field<StackPanel>(Sheet, "_found").Children.Count == 2, "due proposte");
            foreach (string album in new[] { "Greatest Hits", "Live Killers" })
            {
                var button = Field<StackPanel>(Sheet, "_found").Children.OfType<Button>().Single(b => System.Windows.Automation.AutomationProperties.GetName(b).EndsWith(album, StringComparison.Ordinal));
                button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, button));
            }
            await Until(() => Box(Crate, "Album").Text == "Live Killers", "campi riempiti");
            slow.SetResult(true); // la risposta alla prima arriva adesso
            await Task.Delay(100);
            await Settle();
            Assert.Equal(("Live Killers", "7", "1979"), (Box(Crate, "Album").Text, Box(Crate, "Traccia").Text, Box(Crate, "Anno").Text));
            Assert.True(All<Button>(Crate).Single(b => TextOf(b) == "Salva").IsEnabled);
        });

        private object Sheet => Field<object>(Crate, "_sheet");

        // ---- Mouse, tastiera ed elenchi

        [Fact]
        public void Nel_vuoto_non_si_suona_e_dalla_testata_non_si_trascina() => Run(async () =>
        {
            Song("a.mp3", "Alba", "Tizio");
            await Open(1);
            Crate.Select("artisti");
            await Settle();
            var list = Field<SplitView>(Crate.Page, "_view").List;
            void DoubleClick(UIElement on) => list.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Control.MouseDoubleClickEvent, Source = on });
            DoubleClick(list);
            Assert.Null(Player.Current);

            var tracks = Field<TrackList>(Crate.Page, "_tracks");
            RowItem? PressOn(UIElement on)
            {
                on.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent });
                return Field<RowItem?>(tracks, "_pressed");
            }
            Assert.Null(PressOn(Field<TextBlock>(Crate.Page, "_name")));
            var row = tracks.Rows.OfType<TrackRow>().Single();
            Assert.Same(row, PressOn(All<TextBlock>((RowItem)tracks.ItemContainerGenerator.ContainerFromItem(row)).First())?.DataContext);

            DoubleClick((ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0));
            Assert.Equal("Alba", Player.Current?.Title);
        });

        [Fact]
        public void L_elenco_degli_artisti_resta_dov_e_mentre_la_libreria_cresce() => Run(async () =>
        {
            for (int i = 10; i < 60; i++) Song($"{i}.mp3", "Brano " + i, "Artista " + i);
            await Open(50);
            Crate.Select("artisti");
            await Settle();
            var scroll = TrackList.FindScroller(Field<SplitView>(Crate.Page, "_view").List)!;
            scroll.ScrollToVerticalOffset(600);
            await Settle();
            Assert.Equal(600, scroll.VerticalOffset);
            Song("60.mp3", "Brano 60", "Artista 60");
            Library.Rescan();
            await Until(() => Field<SplitView>(Crate.Page, "_view").List.Items.Count == 51, "artista nuovo");
            await Settle();
            Assert.Equal(600, scroll.VerticalOffset);
            Shell.OpenArtist("Artista 58");
            await Settle();
            Assert.True(scroll.VerticalOffset > 700, "quello scelto si porta in vista");
        });

        [Fact]
        public void Aprendo_le_impostazioni_Invio_non_toglie_una_cartella() => Run(async () =>
        {
            Song("a.mp3", "Alba", "Tizio");
            await Open(1);
            Press(ModifierKeys.Control, Key.OemComma, Window);
            await Settle();
            Assert.IsType<ScrollViewer>(Keyboard.FocusedElement);
            Press(Key.Enter);
            Assert.Equal(new[] { Music }, Core.Settings.Folders);
        });
    }
}
