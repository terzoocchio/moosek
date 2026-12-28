using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Moosek.Audio;
using Moosek.Library;
using Moosek.Playback;
using Moosek.Tags;
using Moosek.UI;
using Xunit;
using static Moosek.Tests.Hands;

namespace Moosek.Tests
{
    /// <summary>Quello che si fa ogni giorno, dall'apertura alla chiusura.</summary>
    [Collection("finestra"), Trait("Gruppo", "finestra")]
    public class WindowTests : WindowCase
    {
        public WindowTests(UiThread ui) : base(ui) { }

        [Fact]
        public void Col_dito_si_scorrono_brani_album_e_impostazioni() => Run(async () =>
        {
            for (int i = 0; i < 40; i++) Song($@"Disco {i}\{i}.mp3", "Brano " + i, "Artista " + i, "Album " + i);
            await Open(40);
            async Task<double> Swipe(FrameworkElement on, double by)
            {
                var scroll = All<ScrollViewer>(on).First(s => s.IsVisible && s.ScrollableHeight > 0);
                double before = scroll.VerticalOffset;
                await new Finger(Window).Swipe(on.TranslatePoint(new Point(on.ActualWidth / 2, on.ActualHeight * 0.6), Window), new Vector(0, by));
                await Settle();
                return scroll.VerticalOffset - before;
            }
            Assert.InRange(await Swipe(List, -200), 120, 280);
            Assert.InRange(await Swipe(List, 100), -160, -50);
            Crate.Select("album");
            await Settle();
            Assert.InRange(await Swipe((FrameworkElement)Crate.Page.View, -200), 120, 280);
            Window.OpenSheet(new SettingsSheet(Shell));
            await Task.Delay(300);
            Assert.InRange(await Swipe(Field<Border>(Crate, "SheetPlace"), -150), 1, 280);
        });

        [Fact]
        public void Alla_riapertura_ritrova_brano_coda_sezione_e_finestra() => Run(async () =>
        {
            foreach (string name in new[] { "Alba", "Brina", "Cenere", "Duna" }) Song(name + ".mp3", name, "Tizio", "Disco");
            await Open(4);
            Assert.Equal(new[] { "Alba", "Brina", "Cenere", "Duna" }, Titles(List));
            Shell.Play(new[] { Find("Alba"), Find("Brina"), Find("Cenere") }, 1, "Prova");
            await Until(() => Player.IsPlaying && Player.Position > TimeSpan.FromMilliseconds(300), "in ascolto");
            Assert.Equal("Brina, Tizio - Moosek", Window.Title);
            Shell.Enqueue(new[] { Find("Duna") });
            Assert.Equal("In coda: Duna", Notice);
            Player.Pause();
            Assert.False(Player.IsPlaying);
            await Until(() => Player.Engine.IsSettled, "motore fermo");
            Crate.Select("album");
            Window.Width = 1010;
            await Settle();
            var left = Player.Position;
            Close();

            await Open(4);
            await Until(() => Player.Current != null, "sessione ripresa");
            Assert.Equal(("Brina", false), (Player.Current!.Title, Player.IsPlaying));
            Assert.InRange(Player.Position.TotalSeconds, left.TotalSeconds - 0.05, left.TotalSeconds + 0.05);
            Assert.Equal(new[] { "Duna" }, Player.Queue.UpNext.Select(i => i.Track.Title));
            Assert.Equal(new[] { "Cenere" }, Player.Queue.Rest.Select(i => i.Track.Title));
            Assert.Equal(("album", 1010), (Crate.SectionName, Window.Width));
        });

        [Fact]
        public void Anche_un_file_fuori_dalla_libreria_si_ritrova_alla_riapertura() => Run(async () =>
        {
            Song("a.mp3", "Alba", "Tizio");
            string outside = Signal.Copy("variabile.mp3", Temp.Path);
            await Open(1);
            Window.Import(new[] { outside }, false);
            await Until(() => Player.Current?.Path == outside && Player.Position > TimeSpan.FromMilliseconds(200), "in ascolto");
            Shell.Enqueue(new[] { Find("Alba") });
            Close();
            await Open(1);
            await Until(() => Player.Current != null, "sessione ripresa");
            Assert.Equal((outside, false, "Alba"), (Player.Current!.Path, Player.IsPlaying, Assert.Single(Player.Queue.UpNext).Track.Title));
            Assert.True(Player.Position > TimeSpan.FromMilliseconds(200));
        });

        [Fact]
        public void Si_modifica_si_salva_nel_file_e_si_annulla() => Run(async () =>
        {
            string path = Song("a.mp3", "Vechio titolo", "Tizio", "Disco");
            await Open(1);
            Shell.Edit(Library.Tracks);
            await Settle();
            Assert.True(Crate.HasSheet);
            var title = Box(Crate, "Titolo");
            Assert.Equal("Vechio titolo", title.Text);
            Assert.True(title.IsKeyboardFocused);
            Assert.False(All<Button>(Crate).Single(b => TextOf(b) == "Salva").IsEnabled); // niente da salvare
            title.Text = "Vecchio titolo";
            Box(Crate, "Anno").Text = "mille";
            Click(Crate, "Salva");
            Assert.Equal("«mille» non è un numero", Notice);
            Assert.True(Crate.HasSheet);
            Box(Crate, "Anno").Text = "1994-05-01";
            Click(Crate, "Salva");
            await Until(() => TitleInFile(path) == "Vecchio titolo", "titolo nel file");
            await Until(() => Notice == "Modificato: Vecchio titolo", "avviso");
            Assert.False(Crate.HasSheet);
            Assert.Equal(1994, Library.Tracks[0].Year);
            await Until(() => Titles(List)[0] == "Vecchio titolo", "titolo nell'elenco");

            Click(Toast, "Annulla");
            await Until(() => TitleInFile(path) == "Vechio titolo", "titolo di prima nel file");
            await Until(() => Library.Tracks[0].Year == 0, "anno di prima");
        });

        [Fact]
        public void Con_piu_brani_si_scrive_solo_nei_campi_toccati() => Run(async () =>
        {
            Song("a.mp3", "Uno", "Tizio", "Disco"); Song("b.mp3", "Due", "Caio", "Disco");
            await Open(2);
            Shell.Edit(Library.Tracks);
            await Settle();
            Assert.Throws<Xunit.Sdk.XunitException>(() => Box(Crate, "Titolo")); // un titolo uguale per tutti non avrebbe senso
            Assert.Equal(("", "(valori diversi)"), (Box(Crate, "Artista").Text, (string)Box(Crate, "Artista").Tag));
            Box(Crate, "Genere").Text = "Rock";
            Click(Crate, "Salva");
            await Until(() => Notice == "2 brani modificati", "avviso");
            Assert.Equal(new[] { ("Caio", "Rock"), ("Tizio", "Rock") }, Library.Tracks.Select(t => (t.Artist, t.Genre)).OrderBy(t => t.Artist));
        });

        [Fact]
        public void Chiudere_il_foglio_non_fa_perdere_cio_che_si_e_scritto() => Run(async () =>
        {
            Song("a.mp3", "Uno", "Tizio");
            await Open(1);
            Shell.Edit(Library.Tracks);
            await Settle();
            Box(Crate, "Titolo").Text = "Scritto a metà";
            Press(Key.Escape, Box(Crate, "Titolo"));
            Assert.False(Crate.HasSheet);
            Assert.Equal("Modifiche non salvate", Notice);
            Click(Toast, "Riapri");
            await Settle();
            Assert.Equal("Scritto a metà", Box(Crate, "Titolo").Text);
            Click(Crate, "Annulla"); // questa volta lo si butta davvero
            Assert.False(Crate.HasSheet);
            Assert.False(Toast.IsShown && Notice == "Modifiche non salvate");
        });

        [Fact]
        public void Da_sistemare_cerca_propone_scrive_e_annulla() => Run(async () =>
        {
            string untitled = Song("Queen - Bohemian Rhapsody.mp3");
            Song(@"Opera\1.mp3", "Primo", "Queen", "A Night At The Opera"); Song(@"Opera\2.mp3", "Secondo", "Queen", "A Night At The Opera");
            Net.On("deezer.com/search/album", "{\"data\":[{\"title\":\"A Night At The Opera\",\"cover_xl\":\"https://cdn-images.dzcdn.net/grande.jpg\",\"cover_medium\":\"https://cdn-images.dzcdn.net/piccola.jpg\",\"artist\":{\"name\":\"Queen\"}}]}")
                .On("deezer.com/search?", "{\"data\":[{\"id\":11,\"title\":\"Bohemian Rhapsody\",\"duration\":2,\"artist\":{\"name\":\"Queen\"},\"album\":{\"id\":22,\"title\":\"Greatest Hits\",\"cover_medium\":\"https://cdn-images.dzcdn.net/piccola.jpg\",\"cover_xl\":\"https://cdn-images.dzcdn.net/grande.jpg\"}}]}")
                .On("deezer.com/track/11", "{\"id\":11,\"track_position\":1,\"disk_number\":1,\"release_date\":\"1981-10-26\"}")
                .On("deezer.com/album/22", "{\"id\":22,\"release_date\":\"1981-10-26\",\"artist\":{\"name\":\"Queen\"},\"genres\":{\"data\":[{\"name\":\"Rock\"}]}}")
                .On("dzcdn.net", TagTests.Jpeg(300, 300, Colors.Red));
            await Open(3);
            await Until(() => Crate.FixTab.IsVisible, "la sezione compare se serve");
            await Until(() => Crate.FixCount.Text == "2", "conteggio");
            Crate.Select("sistemare");
            await Settle();
            var rows = Field<List<FixRow>>(Crate.Page, "_shown");
            Assert.Equal(new[] { "Queen, 2 brani", "Queen, manca il titolo, l'artista, l'album e la copertina" }, rows.Select(r => r.Detail));
            Click(Crate, "Cerca online");
            await Until(() => rows.All(r => r.State == FixState.Safe), "proposte");
            Assert.Equal(new[] { "A Night At The Opera / Queen", "Bohemian Rhapsody / Queen, album Greatest Hits, 1981" }, rows.Select(r => r.ProposalTitle + " / " + r.ProposalDetail));
            await Until(() => TextOf(Field<Button>(Crate.Page, "_apply")) == "Applica 2", "le proposte sicure sono già scelte");
            Click(Crate, "Applica 2");
            await Until(() => Notice == "3 brani sistemati", "scrittura");

            var saved = new Track(untitled);
            TagReader.Fill(saved);
            Assert.Equal(("Bohemian Rhapsody", "Queen", "Greatest Hits", 1981, "Rock", CoverSource.Embedded), (saved.Title, saved.Artist, saved.Album, saved.Year, saved.Genre, saved.Cover));
            string cover = Path.Combine(Music, "Opera", "cover.jpg");
            Assert.True(File.Exists(cover));
            await Until(() => Field<List<FixRow>>(Crate.Page, "_shown").Count == 0, "non manca più nulla");

            Click(Toast, "Annulla");
            await Until(() => !File.Exists(cover) && TitleInFile(untitled) == "", "tutto come prima");
            await Until(() => Field<List<FixRow>>(Crate.Page, "_shown").Count == 2, "di nuovo da sistemare");
        });

        [Fact]
        public void Una_playlist_nasce_cambia_nome_si_riordina_e_si_ripensa() => Run(async () =>
        {
            foreach (string title in new[] { "Alba", "Brina", "Cenere" }) Song(title + ".mp3", title, "Tizio");
            await Open(3);
            Shell.NewPlaylist(new[] { Find("Alba"), Find("Brina"), Find("Cenere") });
            await Settle();
            var name = Box(Crate, "Nome della playlist");
            Assert.True(name.IsKeyboardFocused);
            Assert.Equal("Nuova playlist", name.SelectedText); // si scrive il nome senza cancellare quello provvisorio
            name.Text = "Viaggio";
            Press(Key.Enter, name);
            var playlist = Assert.Single(Core.Playlists.Items);
            Assert.Equal(("Viaggio", "Viaggio.m3u8"), (playlist.Name, Path.GetFileName(playlist.File)));

            var list = Field<TrackList>(Crate.Page, "_tracks");
            var rows = list.Rows.OfType<TrackRow>().ToList();
            list.Reordered!(new[] { rows[2] }, rows[0]);
            Assert.Equal(new[] { "Cenere", "Alba", "Brina" }, Titles(list));
            list.Received!(new[] { Find("Brina") }, list.Rows.OfType<TrackRow>().First());
            Assert.Equal(new[] { "Brina", "Cenere", "Alba", "Brina" }, Titles(list));
            list.SelectedItem = list.Rows.OfType<TrackRow>().Last();
            Press(Key.Delete, list);
            Assert.Equal(new[] { "Brina", "Cenere", "Alba" }, Titles(list)); // solo quella scelta, non l'altra uguale
            for (int i = 0; i < 3; i++) await Shell.Undo();
            Assert.Equal(new[] { "Alba", "Brina", "Cenere" }, Titles(list));
            Assert.Equal(new[] { "Alba", "Brina", "Cenere" }, PlaylistFile.Read(playlist.File).Select(Path.GetFileNameWithoutExtension));

            Shell.RemovePlaylist(playlist);
            Assert.Empty(Core.Playlists.Items);
            Assert.False(File.Exists(playlist.File));
            Click(Toast, "Annulla");
            await Until(() => Core.Playlists.Items.Count == 1 && File.Exists(playlist.File), "playlist ritrovata");
        });

        [Fact]
        public void Mentre_si_scrive_il_nome_di_una_playlist_la_libreria_puo_cambiare() => Run(async () =>
        {
            Song("Alba.mp3", "Alba", "Tizio");
            await Open(1);
            Shell.NewPlaylist(Library.Tracks);
            await Settle();
            var name = Box(Crate, "Nome della playlist");
            name.Text = "Metà no";
            name.CaretIndex = 4;
            Song("Brina.mp3", "Brina", "Tizio");
            Library.Rescan();
            await Until(() => Library.Tracks.Count == 2, "brano nuovo");
            await Until(() => Crate.FixCount.Text.Length > 0 || Library.Catalog.Artists.Single().Tracks.Count == 2, "elenchi aggiornati");
            await Settle();
            Assert.Equal((true, "Metà no", 4), (name.IsKeyboardFocused, name.Text, name.CaretIndex));
            Assert.Equal("Nuova playlist", Core.Playlists.Items[0].Name);
            Press(Key.Enter, name);
            Assert.Equal("Metà no", Core.Playlists.Items[0].Name);
        });

        [Fact]
        public void I_file_scomparsi_di_una_playlist_si_contano_e_non_si_cercano_all_infinito() => Run(async () =>
        {
            string here = Song("Alba.mp3", "Alba", "Tizio"), outside = Signal.Copy("tono.mp3", Temp.Path);
            Song("Brina.mp3", "Brina", "Tizio");
            Directory.CreateDirectory(AppPaths.Playlists);
            File.WriteAllLines(Path.Combine(AppPaths.Playlists, "Vecchia.m3u8"), new[] { "#EXTM3U", here, @"C:\non c'è\più.mp3", outside, @"C:\non c'è\più.mp3" });
            await Open(2);
            await Until(() => Core.Playlists.Items.Count == 1, "playlist letta");
            Crate.Select("playlist");
            var detail = Field<TextBlock>(Crate.Page, "_detail");
            await Until(() => detail.Text.Contains("2 file non si trovano più"), "conteggio");
            var list = Field<TrackList>(Crate.Page, "_tracks");
            Assert.Equal(new[] { "Alba", "tono" }, Titles(list));
            var shown = list.Rows;
            await Task.Delay(250);
            Assert.Same(shown, list.Rows);
        });

        [Fact]
        public void Scrivere_cerca_e_i_tasti_fanno_quello_che_promettono() => Run(async () =>
        {
            Song("a.mp3", "Alba chiara", "Vasco Rossi", "Non siamo mica gli americani"); Song("b.mp3", "Brina", "Tizio", "Disco"); Song("c.mp3", "Cenere", "Tizio", "Disco");
            await Open(3);
            Crate.Page.TakeFocus();
            Type("v");
            Assert.Equal("v", Crate.SearchBox.Text);
            Assert.True(Crate.SearchBox.IsKeyboardFocused);
            Crate.SearchBox.Text = "vasco";
            await Settle();
            Assert.Equal(new[] { "Alba chiara" }, Titles(List));
            Press(Key.Down, Crate.SearchBox);
            Assert.Equal("Alba chiara", List.SelectedTracks.Single().Title);
            Press(Key.Enter);
            await Until(() => Player.IsPlaying, "in ascolto");
            Press(Key.Space);
            await Until(() => !Player.IsPlaying, "pausa con lo spazio");
            Press(Key.Escape);
            Assert.Equal(("", 3), (Crate.SearchBox.Text, Titles(List).Length));

            Shell.OpenAlbumOf(Find("Brina"));
            await Settle();
            Assert.Equal(new[] { "Brina", "Cenere" }, Titles(List));
            Press(Key.Back);
            Assert.Equal(3, Titles(List).Length);
            List.Reveal(Find("Brina"));
            Crate.Page.TakeFocus();
            Song("d.mp3", "Aurora", "Tizio"); // la libreria cambia mentre si scorre con le frecce
            Library.Rescan();
            await Until(() => Titles(List).Length == 4, "brano nuovo in elenco");
            Assert.Equal("Brina", ((TrackRow)((RowItem)Keyboard.FocusedElement).DataContext).Track.Title);
            Press(Key.F2);
            Assert.True(Crate.HasSheet);
            await Settle();
            Assert.Equal("Brina", Box(Crate, "Titolo").Text);
            Press(Key.Escape);
            Assert.False(Crate.HasSheet);
            Press(Key.F11);
            Assert.Equal((SleeveShape.Wide, false), (Sleeve.Shape, Crate.IsVisible));
            Press(Key.Escape, Window);
            Assert.Equal((SleeveShape.Tall, true), (Sleeve.Shape, Crate.IsVisible));
        });

        [Fact]
        public void Le_scorciatoie_con_Ctrl_e_Maiusc_fanno_quello_che_dicono() => Run(async () =>
        {
            const ModifierKeys ctrl = ModifierKeys.Control, shift = ModifierKeys.Shift;
            foreach (string title in new[] { "Alba", "Brina", "Cenere" }) Song(title + ".mp3", title, "Tizio", "Disco", "variabile.mp3");
            await Open(3);
            Shell.Play(new[] { Find("Alba"), Find("Brina"), Find("Cenere") }, 0, "Prova");
            await Until(() => Player.IsPlaying, "in ascolto");
            Crate.Page.TakeFocus();
            Press(ctrl, Key.Right);
            await Until(() => Player.Current!.Title == "Brina", "brano successivo");
            Press(ctrl, Key.Left);
            await Until(() => Player.Current!.Title == "Alba" && Player.IsPlaying, "brano precedente");
            Player.Pause(); // il campione dura pochi secondi: da solo passerebbe al brano dopo
            Press(shift, Key.Right);
            Assert.InRange(Player.Position.TotalSeconds, 5, 7);
            Press(shift, Key.Left);
            Assert.InRange(Player.Position.TotalSeconds, 0, 2);
            Player.Volume = 0.5;
            Press(ctrl, Key.Up);
            Assert.Equal(0.55, Player.Volume, 3);
            Press(ctrl, Key.Down);
            Assert.Equal(0.5, Player.Volume, 3);

            foreach (var (key, section) in new[] { (Key.D2, "album"), (Key.D3, "artisti"), (Key.NumPad4, "playlist"), (Key.D1, "brani") })
            {
                Press(ctrl, key, Window);
                Assert.Equal(section, Crate.SectionName);
            }
            await Settle();
            List.Reveal(Find("Cenere"));
            Crate.Page.TakeFocus();
            Press(ctrl, Key.Enter);
            Assert.Equal("Cenere", Assert.Single(Player.Queue.UpNext).Track.Title);
            Press(ctrl, Key.Z);
            await Until(() => Player.Queue.UpNext.Count == 0, "coda di prima");
            Press(ctrl, Key.L);
            Assert.Equal("Alba", List.SelectedTracks.Single().Title);

            Press(ctrl, Key.E);
            Assert.True(Crate.HasSheet);
            await Settle();
            Press(ctrl, Key.Right, Box(Crate, "Titolo")); // mentre si scrive, Ctrl+Destra salta una parola
            Assert.Equal("Alba", Player.Current!.Title);
            Press(Key.Escape, Box(Crate, "Titolo"));
            Assert.False(Crate.HasSheet);
            Press(ctrl, Key.OemComma, Window);
            Assert.True(Crate.HasSheet);
            Press(Key.Escape, Window);
            Assert.False(Crate.HasSheet);

            Press(ctrl, Key.F, Window);
            Assert.True(Crate.SearchBox.IsKeyboardFocused);
            Press(ctrl, Key.M, Window);
            await Settle();
            Assert.Equal((400d, true), (Window.ActualWidth, Window.Topmost));
            Press(ctrl, Key.M, Window);
            await Settle();
            Assert.Equal((1180d, false, true), (Window.ActualWidth, Window.Topmost, Crate.IsVisible));
        });

        [Fact]
        public void La_finestra_cambia_forma_e_torna_dov_era() => Run(async () =>
        {
            Song("a.mp3", "Alba", "Tizio", "Disco");
            await Open(1);
            foreach (var (width, height, shape, crate) in new[] { (640d, 700d, SleeveShape.Tall, false), (420d, 148d, SleeveShape.Compact, false), (900d, 380d, SleeveShape.Compact, true), (1180d, 760d, SleeveShape.Tall, true) })
            {
                (Window.Width, Window.Height) = (width, height);
                await Settle();
                Assert.Equal((shape, crate), (Sleeve.Shape, Crate.IsVisible));
            }
            var before = new Rect(Window.Left, Window.Top, Window.ActualWidth, Window.ActualHeight);
            Window.ToggleMini();
            await Settle();
            Assert.Equal((400d, 148d, true, SleeveShape.Compact), (Window.ActualWidth, Window.ActualHeight, Window.Topmost, Sleeve.Shape));
            Shell.Edit(Library.Tracks); // chiedere qualcosa che sta nello Scaffale riporta la finestra intera
            await Settle();
            Assert.True(Crate.HasSheet);
            Assert.False(Window.Topmost);
            Assert.Equal((before.Width, before.Height), (Window.ActualWidth, Window.ActualHeight));
        });

        [Fact]
        public void Ogni_pagina_si_disegna_in_ogni_tema_senza_errori_nascosti() => Run(async () =>
        {
            Song(@"A\1.mp3", "Alba", "Tizio", "Disco"); Song(@"A\2.mp3", "Brina", "Tizio", "Disco"); Song("Senza etichette.mp3");
            await Open(3);
            Shell.Play(Library.Tracks, 0, "Tutti i brani");
            await Until(() => Player.IsPlaying, "in ascolto");
            Player.Pause();
            Shell.NewPlaylist(Library.Tracks);
            Traces.Clear();
            foreach (string theme in new[] { "scuro", "chiaro" })
            {
                Window.SetTheme(theme);
                foreach (string section in new[] { "brani", "album", "artisti", "playlist", "sistemare" }) { Crate.Select(section); await Settle(); }
                Shell.OpenAlbumOf(Find("Alba")); await Settle();
                Shell.OpenArtist("Tizio"); await Settle();
                Crate.StartSearch("a"); await Settle();
                Window.OpenSheet(new SettingsSheet(Shell)); await Settle();
                Window.OpenEditor(Library.Tracks, false); await Settle();
                Window.CloseSheet();
                Sleeve.QueueTab.IsChecked = true; await Settle();
                Window.ToggleFull(); await Settle();
                Sleeve.LyricsTab.IsChecked = true; await Settle();
                Window.ToggleFull(); await Settle();
                var menu = Menus.ForTracks(Shell, Library.Tracks, () => { }, "Togli", () => { });
                Menus.Open(menu, Crate, null); await Settle();
                menu.IsOpen = false;
            }
            // Un elemento creato prima di entrare nella finestra non trova ancora i colori della sua metà: li trova appena entra.
            var brushes = Window.Resources.MergedDictionaries.SelectMany(d => d.Keys.OfType<string>()).Select(k => "ResourceKey='" + k + "'").ToList();
            Assert.Contains("ResourceKey='Ink'", brushes);
            Assert.Empty(Traces.Where(t => !brushes.Exists(t.Contains)));
        });

        [Fact]
        public void I_file_aperti_da_fuori_si_ascoltano_insieme_e_in_ordine() => Run(async () =>
        {
            Song("a.mp3", "Alba", "Tizio");
            string one = Temp.File("1 primo.mp3"), two = Temp.File("2 secondo.mp3"), other = Directory.CreateDirectory(Temp.File("Altra")).FullName, list = Temp.File("Festa.m3u");
            foreach (string path in new[] { one, two, Path.Combine(other, "Nuovo.mp3") }) File.Copy(Signal.Sample("tono.mp3"), path);
            File.WriteAllLines(list, new[] { "2 secondo.mp3", "1 primo.mp3" });
            await Open(1);
            Window.OpenFromOutside(new[] { two }); // Windows avvia Moosek una volta per ogni file scelto, in ordine sparso
            Window.OpenFromOutside(new[] { one });
            await Until(() => Player.Current != null, "in ascolto");
            Assert.Equal((one, two), (Player.Current!.Path, Assert.Single(Player.Queue.Rest).Track.Path));

            Window.Import(new[] { other }, false);
            Assert.Equal("Aggiunta alla libreria: Altra", Notice);
            await Until(() => Library.Tracks.Count == 2, "brano della nuova cartella");
            Window.Import(new[] { other }, false);
            Assert.Equal("Questa cartella è già in libreria", Notice);
            await Shell.Undo();
            await Until(() => Library.Tracks.Count == 1, "cartella tolta");

            Window.Import(new[] { list }, false);
            Assert.Equal(("Festa", 2), (Core.Playlists.Items.Single().Name, Core.Playlists.Items.Single().Paths.Count));
            Window.Import(new[] { typeof(WindowTests).Assembly.Location }, false);
            Assert.Equal("Moosek non riconosce questo file", Notice);
        });

        [Fact]
        public void Annulla_su_un_avviso_riguarda_quell_avviso() => Run(async () =>
        {
            Song("a.mp3", "Alba", "Tizio"); Song("b.mp3", "Brina", "Tizio");
            await Open(2);
            Shell.Play(new[] { Find("Alba") }, 0, "Prova");
            await Until(() => Player.IsPlaying, "in ascolto");
            Shell.NewPlaylist(new[] { Find("Alba") });
            await Settle();
            Shell.Enqueue(new[] { Find("Brina") });
            Shell.RenamePlaylist(Core.Playlists.Items[0], "Altro nome"); // si annulla con Ctrl+Z, ma non mostra avvisi
            Click(Toast, "Annulla");
            Assert.Empty(Player.Queue.UpNext);
            Assert.Equal("Altro nome", Core.Playlists.Items[0].Name);
            await Shell.Undo();
            Assert.Equal("Nuova playlist", Core.Playlists.Items[0].Name);
            await Shell.Undo();
            Assert.Empty(Core.Playlists.Items);
            await Shell.Undo();
            Assert.Equal("Non c'è nulla da annullare", Notice);
        });
    }
}
