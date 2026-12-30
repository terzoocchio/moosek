using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Moosek.Library;
using Moosek.Tags;
using Moosek.UI;
using Xunit;
using static Moosek.Tests.Hands;
using Track = Moosek.Library.Track;

namespace Moosek.Tests
{
    /// <summary>"Da sistemare": le quattro parti, ciascuna fino al file e ritorno.</summary>
    [Collection("finestra"), Trait("Gruppo", "finestra")]
    public class WindowFixTests : WindowCase
    {
        public WindowFixTests(UiThread ui) : base(ui) { }

        private string Tagged(string relative, string title, string artist, string album, int number = 0, string sample = "tono.mp3", int year = 0, string genre = "")
        {
            string path = Song(relative, sample: sample);
            TagWriter.Write(path, new TagEdit { Title = title, Artist = artist, Album = album, Number = number, Year = year, Genre = genre });
            return path;
        }

        private async Task OpenPart(string name)
        {
            Press(ModifierKeys.Control, Key.D5, Window);
            await Settle();
            var page = (FixPage)Crate.Page;
            page.Open(name);
            await Until(() => page.Part.Name == name && page.Part.IsLoaded, name + " è pronta");
            await Settle();
        }

        private static string[] Tabs(CrateView crate) => All<RadioButton>(crate).Where(b => b.GroupName == "Parti").Select(TextOf).ToArray();
        private static string[] Ways(FixPart part) => All<RadioButton>(part.View).Where(b => b.IsVisible).Select(TextOf).ToArray();
        private static string Status(FixPart part) => Field<TextBlock>(part, "_status").Text;
        private static CheckBox AllTick(FixPart part) => Field<CheckBox>(part, "_all");
        private static ListBox ListOf(FixPart part) => Field<ListBox>(part, "_list");
        private static string ApplyText(FixPart part) => TextOf(Field<Button>(part, "_apply"));

        private static ListBoxItem Focus(FixPart part, int index)
        {
            var list = ListOf(part);
            list.SelectedIndex = index;
            list.UpdateLayout();
            var item = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(index);
            item.Focus();
            return item;
        }

        [Fact]
        public void La_sezione_c_e_sempre_ma_il_numero_dice_solo_che_cosa_manca() => Run(async () =>
        {
            for (int i = 1; i <= 3; i++) Tagged($@"Disco\{i}.mp3", $"0{i} - Brano {(char)('A' + i)}", "Tizio", "Disco", i, year: 2001, genre: "Rock");
            File.Copy(Signal.Sample("tono.mp3"), Path.Combine(Music, "Disco", "senza niente.mp3"));
            await Open(4);
            await Until(() => Crate.FixTab.IsVisible && Crate.FixCount.Text == "2", "la copertina dell'album e il brano senza dati");
            Press(ModifierKeys.Control, Key.D5, Window);
            await Settle();
            Assert.Equal(("sistemare", "Dati mancanti"), (Crate.SectionName, Fix.Name));
            await Until(() => Tabs(Crate).SequenceEqual(new[] { "Dati mancanti 2", "Scritti male 3", "Doppioni", "Copertine", "Nomi dei file" }), "quante cose ci sono in ogni parte: " + string.Join("; ", Tabs(Crate)));
            Assert.Equal("2", Crate.FixCount.Text);
        });

        [Fact]
        public void Una_copertina_che_non_c_entra_si_cambia_e_si_ripensa() => Run(async () =>
        {
            byte[] red = TagTests.Jpeg(200, 200, System.Windows.Media.Colors.Red), small = TagTests.Jpeg(60, 60, System.Windows.Media.Colors.Red), blue = TagTests.Jpeg(100, 100, System.Windows.Media.Colors.Blue);
            var paths = Enumerable.Range(1, 5).Select(i => Tagged($@"Tizio\Disco\0{i} - Brano {(char)('A' + i)}.mp3", "Brano " + (char)('A' + i), "Tizio", "Disco", i, year: 2001, genre: "Rock")).ToList();
            for (int i = 0; i < 5; i++) TagWriter.Write(paths[i], new TagEdit { Cover = i == 3 ? blue : i == 1 ? small : red });
            await Open(5);
            await OpenPart("Copertine");
            await Until(() => !Status(Fix).StartsWith("Guardo"), "guardate tutte");
            var row = Assert.Single(Fix.Shown);
            Assert.Equal(("Brano E", "Tizio, Disco", "Ce l'hanno 4 brani su 5"), (row.Title, row.Detail, row.NewDetail)); // quella piccola è la stessa immagine
            Assert.True(row.IsChosen);
            Assert.Equal("Cambia copertina a 1 brano", ApplyText(Fix));
            byte[] green = TagTests.Jpeg(100, 100, System.Windows.Media.Colors.Lime);
            var pictured = row.Picture;
            await Shell.Save(new[] { (Find("Brano E"), new TagEdit { Cover = green }) }); // un'altra, sbagliata anche lei: la riga la deve mostrare
            await Until(() => Fix.Shown.Count == 1 && Fix.Shown[0].Picture != pictured, "immagine nuova");
            await Shell.Save(new[] { (Find("Brano E"), new TagEdit { Cover = blue }) });
            await Until(() => TagReader.ReadCover(paths[3])!.SequenceEqual(blue) && !Status(Fix).StartsWith("Guardo"), "di nuovo blu");
            Click(Fix.View, "Cambia copertina a 1 brano");
            await Until(() => TagReader.ReadCover(paths[3])!.SequenceEqual(red), "copertina cambiata");
            await Until(() => Fix.Shown.Count == 0 && Status(Fix).StartsWith("In ogni album"), "non c'è più niente");
            await Shell.Undo();
            await Until(() => TagReader.ReadCover(paths[3])!.SequenceEqual(blue) && Fix.Shown.Count == 1, "com'era prima");
        });

        [Fact]
        public void Quando_e_tutto_a_posto_lo_dice() => Run(async () =>
        {
            for (int i = 1; i <= 3; i++) Tagged($@"Tizio\Disco\0{i} - Brano {(char)('A' + i)}.mp3", "Brano " + (char)('A' + i), "Tizio", "Disco", i, year: 2001, genre: "Rock");
            File.WriteAllBytes(Path.Combine(Music, "Tizio", "Disco", "cover.jpg"), TagTests.Jpeg(300, 300, System.Windows.Media.Colors.Teal));
            await Open(3);
            await Until(() => Crate.FixTab.IsVisible, "la sezione c'è");
            Assert.Equal("", Crate.FixCount.Text);
            await OpenPart("Dati mancanti");
            Assert.StartsWith("Non manca nulla", Status(Fix));
            await OpenPart("Scritti male");
            Assert.StartsWith("Non c'è nulla da correggere", Status(Fix));
            await OpenPart("Doppioni");
            Assert.Equal("Nessun brano sta in due posti.", Status(Fix));
            await OpenPart("Nomi dei file");
            Assert.Equal("I nomi corrispondono già ai dati.", Status(Fix));
            Assert.Equal((false, false), (Field<Button>(Fix, "_apply").IsVisible, AllTick(Fix).IsVisible));
        });

        [Fact]
        public void Un_dato_scritto_male_si_corregge_nel_file_e_si_annulla() => Run(async () =>
        {
            var files = Enumerable.Range(1, 3).Select(i => Tagged($@"Disco\{"abcd"[i]}.mp3", $"0{i} - Brano {(char)('A' + i)}", "Tizio", "Disco")).ToList();
            for (int i = 0; i < 4; i++) Tagged($@"Altro\{i}.mp3", "Pezzo " + i, i == 0 ? "sigur ros" : "Sigur Rós", "Altro", i + 1);
            await Open(7);
            await OpenPart("Scritti male");
            Assert.Equal(new[] { "sigur ros > Sigur Rós", "01 - Brano B > Brano B", "02 - Brano C > Brano C", "03 - Brano D > Brano D" }, Fix.Shown.Select(r => r.Title + " > " + r.NewTitle));
            Assert.Equal(("Artista di 1 brano", "Tizio, Disco"), (Fix.Shown[0].Detail, Fix.Shown[1].Detail));
            Assert.Equal("Il numero ha già il suo posto. Si aggiunge: traccia 1", Fix.Shown[1].NewDetail); // si vede anche ciò che si scrive in più
            Assert.Equal(new[] { "Tutto 4", "Artisti 1", "Titoli 3" }, Ways(Fix));
            Assert.Equal("Correggi 4", ApplyText(Fix)); // già spuntati

            All<RadioButton>(Fix.View).Single(b => TextOf(b) == "Titoli 3").IsChecked = true;
            await Settle();
            Assert.Equal((3, "Correggi 3"), (Fix.Shown.Count, ApplyText(Fix)));
            Fix.Shown[2].IsChosen = false;
            Assert.Equal("Correggi 2", ApplyText(Fix));
            Assert.Null(AllTick(Fix).IsChecked);
            Click(Fix.View, "Correggi 2"); // solo quelli che si vedono, e solo gli spuntati
            await Until(() => Notice == "2 brani modificati", "scrittura");
            Assert.Equal(new[] { "Brano B", "Brano C", "03 - Brano D" }, files.Select(TitleInFile));
            Assert.Equal(new[] { 1, 2, 0 }, new[] { "Brano B", "Brano C", "03 - Brano D" }.Select(t => Find(t).Number));
            Assert.Contains(Library.Tracks, t => t.Artist == "sigur ros");
            await Until(() => Fix.Shown.Count == 1, "resta solo quello che non si è voluto");
            Assert.False(Fix.Shown[0].IsChosen);

            Click(Toast, "Annulla");
            await Until(() => TitleInFile(files[0]) == "01 - Brano B" && Fix.Shown.Count == 3, "tutto come prima");
            Assert.Equal(0, Find("01 - Brano B").Number);
        });

        [Fact]
        public void Con_la_tastiera_si_apre_si_spunta_e_si_lascia_cosi() => Run(async () =>
        {
            for (int i = 0; i < 9; i++) Tagged($@"Disco\{i}.mp3", "Pezzo " + (char)('A' + i), i < 2 ? "sigur ros" : "Sigur Rós", "Disco", i + 1);
            for (int i = 1; i <= 3; i++) Tagged($@"Altro\{i}.mp3", $"0{i} - Brano {(char)('A' + i)}", "Tizio", "Altro", i);
            await Open(12);
            await OpenPart("Scritti male");
            Assert.Equal(4, Fix.Shown.Count);
            var row = Fix.Shown[0];
            Focus(Fix, 0);
            typeof(MainWindow).GetField("_focusByKeyboard", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(Window, true); // ci si è arrivati con le frecce

            Assert.Null(row.Lines);
            Press(Key.Right);
            Assert.Equal(new[] { "Pezzo A, Disco > artista Sigur Rós", "Pezzo B, Disco > artista Sigur Rós" }, row.Lines!.Select(l => l.Before + " > " + l.After));
            await Settle();
            Assert.Contains(All<TextBlock>(ListOf(Fix)), t => t.IsVisible && t.Text == "Pezzo B, Disco");
            Press(Key.Left);
            Assert.False(row.IsOpen);
            Press(Key.Enter);
            Assert.True(row.IsOpen);
            Press(Key.Space);
            Assert.Equal((false, (object?)null), (row.IsChosen, Player.Current));
            Press(Key.Space);

            Press(Key.Delete); // va bene così com'è
            Assert.Equal("Resta così: sigur ros", Notice);
            Assert.Equal(new[] { "Tutto 3", "Titoli 3", "Lasciati così 1" }, Ways(Fix));
            Assert.Equal("Scritti male 3", Tabs(Crate)[1]);
            Assert.Equal((0, "Correggi 3"), (ListOf(Fix).SelectedIndex, ApplyText(Fix))); // chi scorre con le frecce resta dov'era
            Assert.True(ListOf(Fix).IsKeyboardFocusWithin);
            Close();

            await Open(12);
            await OpenPart("Scritti male");
            Assert.Equal(3, Fix.Shown.Count); // se ne ricorda anche dopo
            All<RadioButton>(Fix.View).Single(b => TextOf(b) == "Lasciati così 1").IsChecked = true;
            await Settle();
            Assert.Equal(("sigur ros", false, false), (Fix.Shown.Single().Title, Fix.Shown[0].CanChoose, Field<Button>(Fix, "_apply").IsVisible));
            Focus(Fix, 0);
            Press(Key.Delete);
            Assert.Equal("Di nuovo da sistemare: sigur ros", Notice);
            Assert.Equal((4, "Correggi 4"), (Fix.Shown.Count, ApplyText(Fix)));
            Press(ModifierKeys.Control, Key.Z);
            await Settle();
            Assert.Equal(3, Fix.Shown.Count);
        });

        [Fact]
        public void Le_copie_identiche_vanno_nel_cestino_e_tornano() => Run(async () =>
        {
            var kept = Enumerable.Range(1, 3).Select(i => Tagged($@"Disco\{i}.mp3", "Brano " + (char)('A' + i), "Tizio", "Disco", i, genre: "Rock", year: 1999)).ToList();
            var copies = Enumerable.Range(1, 3).Select(i => Tagged($@"Disco (1)\{i}.mp3", "Brano " + (char)('A' + i), "Tizio", "Disco", i)).ToList();
            Tagged(@"Uno\a.flac", "Sola", "Caio", "Altro", 1, sample: "tono.flac"); // la stessa canzone in due formati: uguale all'orecchio, ma non si può garantire
            Tagged(@"Due\a.mp3", "Sola", "Caio", "Altro", 1);
            await Open(8);
            Shell.Play(new[] { Find("Sola", @"Uno\a.flac") }, 0, "Prova");
            Shell.Enqueue(Library.Tracks.Where(t => t.Path == copies[1]).ToList());
            Player.Pause(); // il campione dura due secondi: da solo passerebbe al brano in coda
            await OpenPart("Doppioni");
            await Until(() => Fix.Shown.Count == 2 && Fix.Shown.All(r => ((DuplicateRow)r).IsKnown), "le ha confrontate");
            DuplicateRow same = Fix.Shown.Cast<DuplicateRow>().Single(r => r.Title == "Disco"), other = Fix.Shown.Cast<DuplicateRow>().Single(r => r.Title == "Sola");
            Assert.Equal(("Resta Disco", "Nel Cestino Disco (1)", "Audio identico", true), (same.NewTitle, same.NewDetail, same.StateText, same.IsChosen));
            Assert.Equal(("Resta Uno, FLAC", "Altro formato", false), (other.NewTitle, other.StateText, other.IsChosen));
            Assert.Matches(@"^Nel Cestino Due, MP3 \d+ kbps$", other.NewDetail);
            Assert.Equal(new[] { "Tutto 2", "Identici 1", "Diversi 1" }, Ways(Fix));
            Assert.Equal("Sposta 3 brani nel Cestino", ApplyText(Fix));

            // Ci si ripensa: resta l'altra. E poi ancora.
            All<Button>(ListOf(Fix)).First(b => b.IsVisible && b.DataContext == same && TextOf(b) == "Tieni l'altra").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, All<Button>(ListOf(Fix)).First(b => b.IsVisible && b.DataContext == same && TextOf(b) == "Tieni l'altra")));
            Assert.Equal(("Resta Disco (1)", "Nel Cestino Disco", true), (same.NewTitle, same.NewDetail, same.IsChosen));
            Library.TagsChanged(); // la libreria si rifà, la scelta resta
            await Task.Delay(300);
            await Until(() => Fix.Shown.Count == 2, "elenco rifatto");
            Assert.Equal("Resta Disco (1)", same.NewTitle);
            same.Turn();
            Assert.Equal("Resta Disco", same.NewTitle);

            Click(Fix.View, "Sposta 3 brani nel Cestino");
            await Until(() => Notice == "3 brani spostati nel Cestino", "fatto");
            Assert.False(Directory.Exists(Path.Combine(Music, "Disco (1)")));
            Assert.All(kept, f => Assert.True(File.Exists(f)));
            Assert.Equal(new[] { kept[1] }, Player.Queue.UpNext.Select(i => i.Track.Path)); // la coda è passata all'altra copia
            await Until(() => Library.Tracks.Count == 5 && Fix.Shown.Count == 1, "in libreria ne resta una");

            Click(Toast, "Annulla");
            await Until(() => copies.All(File.Exists) && Library.Tracks.Count == 8, "sono tornate");
            await Until(() => Fix.Shown.Count == 2, "di nuovo doppioni");
        });

        [Fact]
        public void I_file_prendono_il_nome_dai_dati_e_lo_ridanno() => Run(async () =>
        {
            string a = Tagged("a.mp3", "Alba", "Tizio", "Disco", 1, year: 2001), b = Tagged("b.mp3", "Brina: atto primo", "Tizio", "Disco", 2, year: 2001);
            Tagged(@"Zeta\x.mp3", "0" + "3 - Cenere", "Caio", "Zeta", 3);
            await Open(3);
            Shell.Play(new[] { Find("Alba"), Find("Brina: atto primo") }, 0, "Prova");
            Player.Queue.Repeat = Moosek.Playback.RepeatMode.One; // dura tre secondi: a computer lento, prima della fine della prova sarebbe già alla prossima
            await Until(() => Player.IsPlaying && Player.Position > TimeSpan.FromMilliseconds(200), "in ascolto");
            await OpenPart("Scritti male");
            await OpenPart("Nomi dei file");
            await Until(() => Fix.Shown.Count == 2, "due cartelle");
            Assert.Equal(("a.mp3", "in Musica, e un altro", "01 - Alba.mp3"), (Fix.Shown[0].Title, Fix.Shown[0].Detail, Fix.Shown[0].NewTitle));
            Assert.Equal(("Rinomina", false), (ApplyText(Fix), Field<Button>(Fix, "_apply").IsEnabled)); // niente è già spuntato
            Assert.Contains(All<Button>(Fix.View), h => h.IsVisible && TextOf(h) == "Un dato è scritto male: prima conviene correggerlo");

            Fix.Shown[0].IsChosen = true;
            Click(Fix.View, "Rinomina 2 file");
            await Until(() => Notice == "2 file rinominati", "fatto");
            string a2 = Path.Combine(Music, "01 - Alba.mp3"), b2 = Path.Combine(Music, "02 - Brina - atto primo.mp3");
            Assert.True(File.Exists(a2) && File.Exists(b2) && !File.Exists(a) && !File.Exists(b));
            Assert.Equal((a2, true), (Player.Current!.Path, Player.IsPlaying)); // la musica non se n'è accorta
            await Until(() => Fix.Shown.Count == 1, "resta l'altra cartella");

            All<RadioButton>(Fix.View).Single(r => TextOf(r) == "File e cartelle").IsChecked = true;
            await Until(() => Fix.Shown.Count == 2 && Fix.Shown.Any(r => r.NewTitle == @"Tizio\Disco (2001)"), "anche le cartelle");
            AllTick(Fix).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.All(Fix.Shown, r => Assert.True(r.IsChosen));
            Click(Fix.View, "Rinomina 3 file");
            await Until(() => Notice == "3 file rinominati", "fatto");
            Assert.True(File.Exists(Path.Combine(Music, "Tizio", "Disco (2001)", "01 - Alba.mp3")));
            Assert.Equal("I nomi corrispondono già ai dati.", await Eventually(() => Status(Fix), s => s.StartsWith("I nomi")));

            await Shell.Undo();
            await Shell.Undo();
            Assert.True(File.Exists(a) && File.Exists(b));
            Assert.Equal(new[] { "Musica", "Zeta" }, new[] { Music }.Concat(Directory.GetDirectories(Music)).Select(Path.GetFileName));
        });

        [Fact]
        public void Un_file_che_non_si_puo_spostare_resta_dov_era_e_si_dice() => Run(async () =>
        {
            Tagged("a.mp3", "Alba", "Tizio", "Disco", 1);
            string busy = Tagged("b.mp3", "Brina", "Tizio", "Disco", 2);
            await Open(2);
            await OpenPart("Nomi dei file");
            await Until(() => Fix.Shown.Count == 1, "una cartella");
            using (new FileStream(busy, FileMode.Open, FileAccess.Read, FileShare.Read)) // un altro programma lo tiene
            {
                Fix.Shown[0].IsChosen = true;
                Click(Fix.View, "Rinomina 2 file");
                await Until(() => Toast.IsShown && Notice.Contains("Brina"), "lo dice");
                Assert.Equal("1 file rinominato. «Brina» è rimasto dov'era. Lo sta usando un altro programma.", Notice);
            }
            Assert.True(File.Exists(busy) && File.Exists(Path.Combine(Music, "01 - Alba.mp3")));
            await Shell.Undo();
            Assert.True(File.Exists(Path.Combine(Music, "a.mp3")));
        });

        [Fact]
        public void Se_lo_spazio_e_poco_una_cosa_sta_sotto_l_altra() => Run(async () =>
        {
            Net.On("deezer.com/search?", "{\"data\":[{\"id\":11,\"title\":\"Bohemian Rhapsody\",\"duration\":2,\"artist\":{\"name\":\"Queen\"},\"album\":{\"id\":22,\"title\":\"Greatest Hits\"}}]}")
                .On("deezer.com/track/11", "{\"id\":11,\"track_position\":1,\"disk_number\":1,\"release_date\":\"1981-10-26\"}")
                .On("deezer.com/album/22", "{\"id\":22,\"release_date\":\"1981-10-26\",\"artist\":{\"name\":\"Queen\"}}");
            Song("Queen - Bohemian Rhapsody.mp3");
            await Open(1, width: 1180);
            await OpenPart("Dati mancanti");
            Click(Fix.View, "Cerca online");
            await Until(() => Fix.Shown[0].IsSure, "proposta");
            await Settle();
            var panel = All<FixPanel>(Fix.View).Single();
            Assert.False(panel.IsStacked);
            double wide = panel.ActualHeight;
            Window.Width = 780;
            await Settle();
            Assert.True(panel.IsStacked);
            Assert.InRange(panel.ActualHeight, wide + 20, wide + 60);
            Rect Where(string text) { var block = All<TextBlock>(panel).Single(t => t.IsVisible && t.Text == text); return new Rect(block.TranslatePoint(new Point(), panel), block.RenderSize); }
            Rect before = Where("Queen, manca il titolo, l'artista, l'album e la copertina"), after = Where("Queen, album Greatest Hits, 1981"), state = Where("Sicura"), act = Where("Scegli");
            Assert.True(after.Top >= before.Bottom - 0.5, $"{before} {after}");
            Assert.Equal(before.Left, after.Left, 1);
            Assert.True(state.Left >= after.Right - 0.5 && state.Right <= panel.ActualWidth && act.Right <= panel.ActualWidth && act.Bottom <= state.Top, $"{after} {state} {act}");
        });

        private Track Find(string title, string relative) => Library.Tracks.Single(t => t.Title == title && t.Path == Path.Combine(Music, relative));

        private static async Task<T> Eventually<T>(Func<T> value, Func<T, bool> right)
        {
            await Until(() => right(value()), "il valore giusto; adesso è " + value());
            return value();
        }
    }
}
