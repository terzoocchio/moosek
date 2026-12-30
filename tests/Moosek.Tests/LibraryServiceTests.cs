using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Moosek.Library;
using Moosek.Tags;
#if MAC
using Avalonia.Media;
#else
using System.Windows.Media;
#endif
using Xunit;

namespace Moosek.Tests
{
    /// <summary>Al posto del thread dell'interfaccia: esegue le azioni accodate finché la condizione non è vera.</summary>
    internal sealed class FakeUi
    {
        private readonly BlockingCollection<Action> _queue = new BlockingCollection<Action>();
        public void Post(Action action) => _queue.Add(action);
        public void Drain() { while (_queue.TryTake(out var action)) action(); }
        public void Until(Func<bool> condition, string what = "condizione", int seconds = 180) // chi lavora con poca precedenza, a computer occupato, aspetta il suo turno
        {
            var limit = Stopwatch.StartNew();
            while (!condition())
            {
                if (limit.Elapsed.TotalSeconds > seconds) throw new TimeoutException("Mai successo: " + what);
                if (_queue.TryTake(out var action, 20)) action();
            }
        }
    }

    [Trait("Gruppo", "libreria")]
    public class LibraryServiceTests : IDisposable
    {
        private readonly TempFolder _temp = new TempFolder();
        private readonly FakeUi _ui = new FakeUi();
        private readonly string _music;
        private readonly List<string> _folders = new List<string>();
        private LibraryService _library;

        public LibraryServiceTests()
        {
            _music = _temp.File("Musica");
            Directory.CreateDirectory(_music);
            _folders.Add(_music);
            _library = Open();
        }

        private LibraryService Open() => new LibraryService(_ui.Post, () => _folders.ToArray(), _temp.File("libreria.bin"), new Overrides(_temp.File("modifiche.json")));
        public void Dispose() { _library.Dispose(); _temp.Dispose(); }

        private string Add(string relative, string sample = "impulso.m4a", string title = "", string artist = "", string album = "")
        {
            string path = Path.Combine(_music, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Copy(Signal.Sample(sample), path);
            var edit = new TagEdit { Title = title, Artist = artist, Album = album };
            if (title.Length > 0) TagWriter.Write(path, edit);
            return path;
        }

        private void Scan()
        {
            _library.Rescan();
            _ui.Until(() => _library.ScansCompleted > _seen, "scansione");
            _seen = _library.ScansCompleted;
        }
        private int _seen;

        [Fact]
        public void Trova_i_brani_nelle_sottocartelle_e_ignora_il_resto()
        {
            Add(@"A\uno.m4a", title: "Uno", artist: "X", album: "A");
            Add(@"A\due.mp3", "impulso.mp3");
            File.WriteAllText(Path.Combine(_music, "A", "note.txt"), "x");
            File.WriteAllText(Path.Combine(_music, "A", "~moosek-123.mp3"), "x");
            File.WriteAllText(Path.Combine(_music, "A", "._uno.mp3"), "x");
            File.WriteAllText(Path.Combine(_music, "lista.m3u"), @"A\uno.m4a");
            Scan();
            Assert.Equal(new[] { "due", "Uno" }, _library.Tracks.Select(t => t.DisplayTitle).OrderBy(t => t, StringComparer.OrdinalIgnoreCase));
            Assert.Equal("Uno", _library.Find(Path.Combine(_music, @"a\UNO.m4a"))!.Title);
            _ui.Until(() => _library.Catalog.Albums.Count == 1, "album"); // l'ordinamento arriva poco dopo i brani
            Assert.Equal("A", _library.Catalog.Albums[0].Title);
            Assert.Equal("lista.m3u", Path.GetFileName(Assert.Single(_library.PlaylistFiles)));
        }

        [Fact]
        public void Si_accorge_di_file_aggiunti_cambiati_spostati_e_tolti()
        {
            string one = Add("uno.m4a", title: "Uno"), two = Add("due.m4a", title: "Due"), three = Add("tre.m4a", title: "Tre");
            Scan();
            Track first = _library.Find(one)!, second = _library.Find(two)!;
            var moves = new List<(string From, string To)>();
            _library.Moved += list => moves.AddRange(list);

            TagWriter.Write(one, new TagEdit { Title = "Uno bis" });
            string moved = Path.Combine(_music, "altrove", "due rinominato.m4a");
            Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
            File.Move(two, moved);
            File.Delete(three);
            Add("quattro.m4a", title: "Quattro");
            Scan();

            Assert.Same(first, _library.Find(one));
            Assert.Equal("Uno bis", first.Title);
            Assert.Same(second, _library.Find(moved));
            Assert.Equal((two, moved), Assert.Single(moves));
            Assert.Equal(new[] { "Due", "Quattro", "Uno bis" }, _library.Tracks.Select(t => t.Title).OrderBy(t => t));
        }

        [Fact]
        public void Le_cartelle_con_il_punto_o_il_dollaro_davanti_possono_essere_dischi()
        {
            Add(@"Metallica\...And Justice for All\one.m4a", title: "One");
            Add(@"$uicideboy$\paris.m4a", title: "Paris");
            Add(@".38 Special\hold on.m4a", title: "Hold On");
            Add(@".stversions\vecchio.m4a", title: "Vecchio");
            Add(@"$RECYCLE.BIN\buttato.m4a", title: "Buttato");
            Scan();
            Assert.Equal(new[] { "Hold On", "One", "Paris" }, _library.Tracks.Select(t => t.Title).OrderBy(t => t));
        }

        [Fact]
        public void Le_maiuscole_cambiate_fuori_da_Moosek_si_vedono()
        {
            string path = Add(@"disco\uno.m4a", title: "Uno");
            Scan();
            var track = _library.Find(path)!;
            Directory.Move(Path.Combine(_music, "disco"), Path.Combine(_music, "x"));
            Directory.Move(Path.Combine(_music, "x"), Path.Combine(_music, "Disco"));
            Scan();
            Assert.Same(track, Assert.Single(_library.Tracks));
            Assert.Equal(Path.Combine(_music, @"Disco\uno.m4a"), track.Path);
        }

        [Fact]
        public void Una_cartella_rinominata_si_annuncia_tutta_insieme()
        {
            for (int i = 0; i < 4; i++) Add($@"Disco\{i}.m4a", title: "T" + i);
            Scan();
            var announced = new List<int>();
            _library.Moved += list => announced.Add(list.Count);
            Directory.Move(Path.Combine(_music, "Disco"), Path.Combine(_music, "Disco nuovo"));
            Scan();
            Assert.Equal(new[] { 4 }, announced);
            Assert.All(_library.Tracks, t => Assert.Contains("Disco nuovo", t.Path));
        }

        [Fact]
        public void Una_copia_di_lavoro_dimenticata_si_toglie_solo_se_il_brano_c_e()
        {
            string Copy(string name, int days)
            {
                string path = Path.Combine(_music, "~moosek-" + name + ".tmp");
                File.WriteAllText(path, "copia");
                File.SetCreationTimeUtc(path, DateTime.UtcNow.AddDays(-days));
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-days));
                return path;
            }
            Add("uno.m4a", title: "Uno");
            Add("due.m4a", title: "Due");
            string old = Copy("uno.m4a", 3), inUse = Copy("due.m4a", 0), only = Copy("sparito.m4a", 3);
            Scan();
            Assert.False(File.Exists(old));
            Assert.True(File.Exists(inUse)); // può essere un salvataggio in corso
            Assert.True(File.Exists(only)); // il brano non c'è: questa è l'unica copia
            Assert.Equal(2, _library.Tracks.Count);
        }

        [Fact]
        public void Anche_un_disco_intero_puo_essere_una_cartella_di_musica()
        {
            string drive = Path.GetPathRoot(_music)!;
            Assert.Equal(new[] { drive.TrimEnd('\\') }, FileWalker.Outermost(new[] { _music, drive }));
#if !MAC
            Assert.Equal(new[] { drive.TrimEnd('\\') }, FileWalker.Outermost(new[] { drive.TrimEnd('\\') })); // "C:" da solo, per Windows, sarebbe la cartella corrente
#endif
        }

        [Fact]
        public void Un_disco_scollegato_non_svuota_la_libreria_ma_una_cartella_tolta_si()
        {
            Add("uno.m4a", title: "Uno");
            Scan();
            Directory.Move(_music, _music + "-staccata");
            Scan();
            Assert.Single(_library.Tracks);
            Directory.Move(_music + "-staccata", _music);
            _folders.Clear();
            Scan();
            Assert.Empty(_library.Tracks);
        }

        [Fact]
        public void Alla_riapertura_mostra_subito_l_indice_e_non_rilegge_i_file()
        {
            string path = Add("uno.m4a", title: "Uno", artist: "X", album: "A");
            Scan();
            _library.Find(path)!.Genre = "segno"; // se rileggesse il file, sparirebbe
            _library.TagsChanged();
            _library.Dispose();

            _library = Open();
            _library.Start();
            _ui.Until(() => _library.IsLoaded, "indice");
            Assert.Equal("segno", Assert.Single(_library.Tracks).Genre);
            Assert.Single(_library.Catalog.Albums);
            _ui.Until(() => _library.ScansCompleted > 0, "scansione");
            Assert.Equal("segno", Assert.Single(_library.Tracks).Genre);
        }

        [Fact]
        public void La_data_di_aggiunta_racconta_quando_un_brano_e_arrivato()
        {
            var years = new DateTime(2019, 5, 1, 12, 0, 0, DateTimeKind.Utc);
            string old = Add("vecchio.m4a", title: "Vecchio");
            File.SetCreationTimeUtc(old, years);
            Scan();
            Assert.Equal(years.Ticks, _library.Find(old)!.Added); // la prima volta vale la data del file

            _library.Dispose(); // la volta dopo: uno nuovo di ieri, e uno vecchio portato qui adesso
            File.SetLastWriteTimeUtc(_temp.File("libreria.bin"), DateTime.UtcNow.AddDays(-7));
            var yesterday = DateTime.UtcNow.AddDays(-1);
            string fresh = Add("di ieri.m4a", title: "Di ieri"), brought = Add("ritrovato.m4a", title: "Ritrovato");
            File.SetCreationTimeUtc(fresh, yesterday);
            File.SetCreationTimeUtc(brought, years);
            _library = Open();
            _seen = 0;
            _library.Start();
            _ui.Until(() => _library.ScansCompleted > 0 && _library.Tracks.Count == 3, "brani nuovi");
            Assert.Equal(years.Ticks, _library.Find(old)!.Added);
            Assert.Equal(yesterday.Ticks, _library.Find(fresh)!.Added);
            Assert.InRange(new DateTime(_library.Find(brought)!.Added), DateTime.UtcNow.AddMinutes(-2), DateTime.UtcNow.AddMinutes(1));
        }

        [Fact]
        public void La_libreria_della_prima_versione_si_legge_ancora_e_ritrova_le_date_giuste()
        {
            var years = new DateTime(2012, 3, 4, 5, 6, 7, DateTimeKind.Utc);
            string path = Add("uno.m4a", title: "Uno");
            File.SetCreationTimeUtc(path, years);
            Scan();
            _library.Find(path)!.Title = "Letto dall'indice"; // così si vede che il file non è stato riletto
            _library.Dispose();

            // La prima versione scriveva lo stesso file con un'altra firma, e il giorno della lettura al posto di quello del brano.
            string index = _temp.File("libreria.bin");
            var bytes = File.ReadAllBytes(index);
            Assert.Equal("MOOSEK03", System.Text.Encoding.ASCII.GetString(bytes, 0, 8));
            bytes[7] = (byte)'2';
            ulong hash = 14695981039346656037;
            for (int i = 0; i < bytes.Length - 8; i++) hash = (hash ^ bytes[i]) * 1099511628211;
            BitConverter.GetBytes(hash).CopyTo(bytes, bytes.Length - 8);
            File.WriteAllBytes(index, bytes);

            _library = Open();
            _library.Start();
            _ui.Until(() => _library.ScansCompleted > 0, "scansione");
            var track = _library.Find(path)!;
            Assert.Equal(("Letto dall'indice", years.Ticks), (track.Title, track.Added));
        }

        [Fact]
        public void La_copertina_nella_cartella_vale_per_l_album_ma_non_per_una_cartella_mista()
        {
            Add(@"Album\1.m4a", title: "a", artist: "X", album: "A");
            Add(@"Album\CD2\2.m4a", title: "b", artist: "X", album: "A");
            Add(@"Mista\3.m4a", title: "c", artist: "X", album: "B");
            Add(@"Mista\4.m4a", title: "d", artist: "Y", album: "C");
            var image = TagTests.Jpeg(20, 20, Colors.Red);
            foreach (string folder in new[] { "Album", "Mista" }) File.WriteAllBytes(Path.Combine(_music, folder, "Folder.jpg"), image);
            Scan();
            var covers = _library.Tracks.ToDictionary(t => t.Title, t => t.CoverFile.Length > 0 ? Path.GetFileName(Path.GetDirectoryName(t.CoverFile)) : "");
            Assert.Equal(("Album", "Album", "", ""), (covers["a"], covers["b"], covers["c"], covers["d"]));

            File.Delete(Path.Combine(_music, "Album", "Folder.jpg"));
            Scan();
            Assert.All(_library.Tracks, t => Assert.Equal(CoverSource.None, t.Cover));
        }

        [Fact]
        public void La_copertina_si_mette_nella_cartella_solo_se_ospita_un_album_solo()
        {
            Add(@"Disco\uno.m4a", title: "Uno", artist: "X", album: "Disco"); Add(@"Disco\due.m4a", title: "Due", artist: "X", album: "Disco");
            Add(@"Misto\tre.m4a", title: "Tre", artist: "X", album: "Altro"); Add(@"Misto\quattro.m4a", title: "Quattro", artist: "Y", album: "Diverso");
            Scan();
            List<Track> In(string album) => _library.Tracks.Where(t => t.Album == album).ToList();
            Assert.True(Moosek.UI.AlbumCovers.OwnsFolder(_library, In("Disco")));
            Assert.False(Moosek.UI.AlbumCovers.OwnsFolder(_library, In("Altro")));
            Assert.False(Moosek.UI.AlbumCovers.OwnsFolder(_library, In("Disco").Concat(In("Altro")).ToList()));
        }

        [Fact]
        public void Un_file_nuovo_compare_da_solo()
        {
            Scan();
            _library.Watch();
            Add("nuovo.m4a", title: "Nuovo");
            _ui.Until(() => _library.Tracks.Count == 1, "file nuovo in libreria");
        }

        [Fact]
        public void Un_file_fuori_dalla_libreria_si_puo_comunque_caricare()
        {
            string path = _temp.File("sciolto.m4a");
            File.Copy(Signal.Sample("tono.m4a"), path);
            var track = _library.Load(path).Result!;
            Assert.InRange(track.DurationMs, 1900, 2100);
            Assert.Same(track, _library.Load(path).Result);
            Assert.Empty(_library.Tracks);
            Assert.Null(_library.Load(_temp.File("assente.mp3")).Result);
        }

        [Theory]
        [InlineData(0x20, false)] [InlineData(0x400020, true)] [InlineData(0x1000, true)] [InlineData(0x400, false)]
        public void Riconosce_i_file_che_stanno_solo_nel_cloud(uint attributes, bool cloud) => Assert.Equal(cloud, FileWalker.IsCloudOnly(attributes));
    }

    [Trait("Gruppo", "libreria")]
    public class PlaylistStoreTests : IDisposable
    {
        private readonly TempFolder _temp = new TempFolder();
        private readonly PlaylistStore _store;
        public PlaylistStoreTests() => _store = new PlaylistStore(_temp.File("Playlist"), path => null);
        public void Dispose() => _temp.Dispose();

        private PlaylistStore Reopen(params string[] found) { var s = new PlaylistStore(_temp.File("Playlist"), path => null); s.Load(found); return s; }

        [Fact]
        public void Si_crea_si_rinomina_e_si_ritrova()
        {
            var list = _store.Create("AC/DC: il meglio?", new[] { @"C:\a.mp3" });
            _store.Create("Zeta", new string[0]);
            Assert.Equal("AC/DC: il meglio?", Reopen().Items[0].Name);
            _store.Rename(list, "Mattina");
            _store.Update(list, new List<string> { @"C:\a.mp3", @"C:\b.mp3" });
            var again = Reopen();
            Assert.Equal(new[] { "Mattina", "Zeta" }, again.Items.Select(p => p.Name));
            Assert.Equal(2, again.Items[0].Paths.Count);
        }

        [Fact]
        public void Due_playlist_con_lo_stesso_nome_non_si_sovrascrivono()
        {
            _store.Create("Auto", new[] { @"C:\a.mp3" });
            _store.Create("Auto", new[] { @"C:\b.mp3" });
            Assert.Equal(new[] { "Auto", "Auto 2" }, Reopen().Items.Select(p => p.Name));
        }

        [Fact]
        public void Si_elimina_e_si_ripensa()
        {
            var list = _store.Create("Auto", new[] { @"C:\a.mp3" });
            _store.Delete(list);
            Assert.Empty(Reopen().Items);
            _store.Restore(list);
            Assert.Equal(@"C:\a.mp3", Reopen().Items.Single().Paths.Single());
        }

        [Fact]
        public void Una_playlist_trovata_nelle_cartelle_non_si_modifica_mai_se_ne_fa_una_copia()
        {
            string file = _temp.File("vecchia.m3u");
            File.WriteAllText(file, "a.mp3\r\n");
            var store = Reopen(file);
            var found = store.Items.Single();
            Assert.False(found.IsOwn);
            var mine = store.Update(found, new List<string> { _temp.File("a.mp3"), _temp.File("b.mp3") });
            Assert.True(mine.IsOwn);
            Assert.Equal("a.mp3\r\n", File.ReadAllText(file));
            var again = Reopen(file); // la copia prende il posto dell'originale
            Assert.Equal(("vecchia", true, 2), (again.Items.Single().Name, again.Items.Single().IsOwn, again.Items.Single().Paths.Count));
        }

        [Fact]
        public void Un_file_trovato_che_non_dice_nulla_di_nuovo_non_diventa_una_playlist()
        {
            string At(string relative) { string path = _temp.File(relative); Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, ""); return path; }
            string List(string relative, params string[] entries) { string path = At(relative); File.WriteAllLines(path, entries); return path; }
            string one = At(@"Disco\1.mp3"), two = At(@"Disco\2.mp3"), other = At(@"Altrove\3.mp3");
            string whole = List(@"Disco\tutto.m3u", "1.mp3", "2.mp3", "sparito.mp3"), some = List(@"Disco\preferiti.m3u", "2.mp3"), mixed = List(@"Disco\misto.m3u", "1.mp3", "2.mp3", other), dead = List("vecchia.m3u", "a.mp3", "b.mp3");
            _store.Load(new[] { whole, some, mixed, dead }, null, new[] { one, two, other });
            Assert.Equal(new[] { "misto", "preferiti" }, _store.Items.Select(p => p.Name)); // l'album intero c'è già, e un elenco di soli assenti non si può ascoltare
            _store.Load(new[] { whole, some, mixed, dead }, new[] { mixed }, new[] { one, two, other });
            Assert.Equal(new[] { "preferiti" }, _store.Items.Select(p => p.Name));
        }

        [Fact]
        public void Cio_che_si_crea_mentre_si_leggono_i_file_non_va_perso()
        {
            string file = _temp.File("trovata.m3u");
            File.WriteAllLines(file, new[] { @"C:\a.mp3" });
            var ui = new FakeUi();
            var before = System.Threading.SynchronizationContext.Current;
            System.Threading.SynchronizationContext.SetSynchronizationContext(new UiContext(ui));
            try
            {
                var loading = _store.LoadAsync(new[] { file }, new string[0], new[] { @"C:\a.mp3" });
                _store.Create("Mia", new[] { @"C:\b.mp3" });
                ui.Until(() => loading.IsCompleted, "lettura");
                Assert.Equal(new[] { "Mia", "trovata" }, _store.Items.Select(p => p.Name));
                var mine = _store.Items[0];
                loading = _store.LoadAsync(new string[0], new string[0], new string[0]);
                ui.Until(() => loading.IsCompleted, "seconda lettura");
                Assert.Same(mine, Assert.Single(_store.Items)); // chi la sta guardando non perde il segno
            }
            finally { System.Threading.SynchronizationContext.SetSynchronizationContext(before); }
        }

        private sealed class UiContext : System.Threading.SynchronizationContext
        {
            private readonly FakeUi _ui;
            public UiContext(FakeUi ui) => _ui = ui;
            public override void Post(System.Threading.SendOrPostCallback d, object? state) => _ui.Post(() => d(state));
        }

        [Fact]
        public void Se_un_file_si_sposta_le_playlist_lo_seguono()
        {
            _store.Create("Auto", new[] { @"C:\a.mp3", @"C:\b.mp3" });
            _store.FilesMoved(new[] { (@"c:\A.mp3", @"C:\nuova\a.mp3") });
            Assert.Equal(new[] { @"C:\nuova\a.mp3", @"C:\b.mp3" }, Reopen().Items.Single().Paths);
            _store.FilesMoved(new[] { (@"C:\nuova\a.mp3", @"C:\b.mp3"), (@"C:\b.mp3", @"C:\nuova\a.mp3") }); // si sono scambiati il nome
            Assert.Equal(new[] { @"C:\b.mp3", @"C:\nuova\a.mp3" }, Reopen().Items.Single().Paths);
        }
    }

    public class SettingsTests
    {
        [Fact]
        public void Le_impostazioni_si_ritrovano_e_un_file_rotto_riporta_ai_valori_iniziali()
        {
            using var temp = new TempFolder();
            string path = temp.File("impostazioni.json");
            var settings = Settings.Load(path);
            Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), Assert.Single(settings.Folders));
            settings.Folders.Add(@"D:\Musica");
            settings.Volume = 0.35; settings.Theme = "scuro"; settings.WindowWidth = 1234; settings.Shuffle = true;
            settings.Save();
            var back = Settings.Load(path);
            Assert.Equal((2, 0.35, "scuro", 1234.0, true), (back.Folders.Count, back.Volume, back.Theme, back.WindowWidth, back.Shuffle));
            File.WriteAllText(path, "{ \"volume\": ");
            Assert.Equal("auto", Settings.Load(path).Theme);
        }
    }
}
