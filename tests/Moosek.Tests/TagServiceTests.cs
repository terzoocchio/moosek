using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
#if MAC
using Avalonia.Media;
#else
using System.Windows.Media;
#endif
using Moosek.Library;
using Moosek.Tags;
using Xunit;
#if MAC
// Le immagini, sul Mac, le legge Avalonia: servono le sue prove, che la avviano.
using PictureFact = Avalonia.Headless.XUnit.AvaloniaFactAttribute;
#else
using PictureFact = Xunit.FactAttribute;
#endif

namespace Moosek.Tests
{
    [Trait("Gruppo", "tag")]
    public class TagServiceTests : IDisposable
    {
        private readonly TempFolder _temp = new TempFolder();
        private readonly FakeUi _ui = new FakeUi();
        private readonly TagService _service;
        private int _changes;

        public TagServiceTests() => _service = new TagService(_ui.Post, new Overrides(_temp.File("modifiche.json")), null, () => _changes++);
        public void Dispose() => _temp.Dispose();

        private Track Song(string name, string sample = "impulso.m4a")
        {
            string path = _temp.File(name);
            File.Copy(Signal.Sample(sample), path);
            var info = new FileInfo(path);
            var track = new Track(path) { Size = info.Length, Modified = info.LastWriteTimeUtc.Ticks };
            TagReader.Fill(track);
            return track;
        }

        private EditOutcome Run(System.Threading.Tasks.Task<EditOutcome> work)
        {
            _ui.Until(() => work.IsCompleted, "modifica");
            _ui.Drain();
            return work.Result;
        }

        [Fact]
        public void Modifica_molti_file_e_annulla()
        {
            var tracks = new[] { Song("1.m4a"), Song("2.mp3", "impulso.mp3"), Song("3.flac", "impulso.flac") };
            var outcome = Run(_service.Apply(tracks.Select(t => (t, new TagEdit { Album = "Disco", Year = 1999, Cover = TagTests.Jpeg(10, 10, Colors.Red) })).ToList()));
            Assert.Equal((3, 0), (outcome.Saved, outcome.Errors.Count));
            Assert.All(tracks, t => Assert.Equal(("Disco", 1999, CoverSource.Embedded), (t.Album, t.Year, t.Cover)));
            Assert.All(tracks, t => Assert.Equal(new FileInfo(t.Path).Length, t.Size)); // la scansione non deve crederli cambiati
            Assert.All(tracks, t => Assert.Equal(File.GetLastWriteTimeUtc(t.Path).Ticks, t.Modified));

            var undone = Run(outcome.Undo!());
            Assert.Equal(3, undone.Saved);
            Assert.All(tracks, t => Assert.Equal(("", 0, CoverSource.None), (t.Album, t.Year, t.Cover)));
            Assert.Equal(2, _changes);
        }

        [Fact]
        public void Un_file_che_non_si_puo_scrivere_non_ferma_gli_altri()
        {
            var tracks = new[] { Song("1.m4a"), Song("2.m4a"), Song("3.m4a") };
            File.SetAttributes(tracks[1].Path, FileAttributes.ReadOnly);
            var outcome = Run(_service.Apply(tracks.Select(t => (t, new TagEdit { Title = "X" })).ToList()));
            File.SetAttributes(tracks[1].Path, FileAttributes.Normal);
            Assert.Equal(2, outcome.Saved);
            Assert.Same(tracks[1], Assert.Single(outcome.Errors).Track);
            Assert.Equal(new[] { "X", "", "X" }, tracks.Select(t => t.Title));
        }

        [Fact]
        public void Un_testo_che_non_si_riesce_a_salvare_non_ne_toglie_il_precedente()
        {
            var overrides = new Overrides(_temp.File("testi.json"));
            var service = new TagService(_ui.Post, overrides, null, () => { });
            Track kept = Song("1.m4a"), never = Song("2.m4a");
            Run(service.Apply(new[] { (kept, new TagEdit { Lyrics = "Il primo" }) }));
            foreach (var track in new[] { kept, never }) File.SetAttributes(track.Path, FileAttributes.ReadOnly);
            var failed = Run(service.Apply(new[] { kept, never }.Select(t => (t, new TagEdit { Lyrics = "Il secondo" })).ToList()));
            foreach (var track in new[] { kept, never }) File.SetAttributes(track.Path, FileAttributes.Normal);
            Assert.Equal((0, 2), (failed.Saved, failed.Errors.Count));
            Assert.Equal("Il primo", overrides.Lyrics(kept.Path)); // vale ancora più di quello che si trova online
            Assert.Null(overrides.Lyrics(never.Path));
        }

        [Fact]
        public void Chi_ha_gia_quei_valori_non_viene_riscritto()
        {
            var track = Song("1.m4a");
            Run(_service.Apply(new[] { (track, new TagEdit { Title = "X" }) }));
            long before = track.Modified;
            var outcome = Run(_service.Apply(new[] { (track, new TagEdit { Title = "X" }) }));
            Assert.Equal((0, before), (outcome.Saved, File.GetLastWriteTimeUtc(track.Path).Ticks));
            Assert.Null(outcome.Undo);
        }

        [Fact]
        public void Senza_etichette_scrivibili_il_file_non_si_tocca()
        {
            var track = Song("1.tta", "rumore.tta");
            var before = File.ReadAllBytes(track.Path);
            var outcome = Run(_service.Apply(new[] { (track, new TagEdit { Title = "Mio", Cover = TagTests.Jpeg(10, 10, Colors.Red) }) }));
            Assert.Equal(1, outcome.Saved);
            Assert.Equal(("Mio", CoverSource.Own), (track.Title, track.Cover));
            Assert.Equal(before, File.ReadAllBytes(track.Path));
            Run(outcome.Undo!());
            Assert.Equal(("", CoverSource.None), (track.Title, track.Cover));
        }

        [Fact]
        public void Anche_il_testo_scritto_per_un_formato_senza_etichette_resta()
        {
            var track = Song("1.tta", "rumore.tta");
            var overrides = new Overrides(_temp.File("altre.json"));
            var service = new TagService(_ui.Post, overrides, null, () => { });
            var first = Run(service.Apply(new[] { (track, new TagEdit { Lyrics = "La mia\nstrofa" }) }));
            Assert.Equal("La mia\nstrofa", new Overrides(_temp.File("altre.json")).Lyrics(track.Path));
            var second = Run(service.Apply(new[] { (track, new TagEdit { Lyrics = "Un'altra" }) }));
            Run(second.Undo!());
            Assert.Equal("La mia\nstrofa", overrides.Lyrics(track.Path));
            Run(first.Undo!());
            Assert.Equal("", overrides.Lyrics(track.Path));
            Assert.Null(overrides.Lyrics(_temp.File("mai toccato.tta")));
        }

        [Theory]
        [InlineData("impulso.flac")] [InlineData("impulso.mp3")] [InlineData("impulso.m4a")]
        public void Annullare_rida_anche_piu_artisti_e_piu_generi(string sample)
        {
            string path = _temp.File("due" + Path.GetExtension(sample));
            File.Copy(Signal.Sample(sample), path);
            using (var file = TagLib.File.Create(path))
            {
                file.Tag.Performers = new[] { "Uno", "Due" };
                file.Tag.AlbumArtists = new[] { "Tre", "Quattro" };
                file.Tag.Genres = new[] { "Pop", "Rock" };
                file.Save();
            }
            var track = new Track(path) { Size = 1 };
            TagReader.Fill(track);
            string artist = track.Artist;
            var outcome = Run(_service.Apply(new[] { (track, new TagEdit { Artist = "Altro", AlbumArtist = "Altri", Genre = "Jazz" }) }));
            Assert.Equal(("Altro", "Altri", "Jazz"), (track.Artist, track.AlbumArtist, track.Genre));
            Run(outcome.Undo!());
            Assert.Equal(artist, track.Artist);
            using var after = TagLib.File.Create(path);
            Assert.Equal(new[] { "Uno", "Due" }, after.Tag.Performers);
            Assert.Equal(new[] { "Tre", "Quattro" }, after.Tag.AlbumArtists);
            Assert.Equal(new[] { "Pop", "Rock" }, after.Tag.Genres);
        }

        [Fact]
        public void Chiudendo_si_finisce_il_file_in_corso_e_ci_si_ferma_li()
        {
            using var writing = new System.Threading.ManualResetEventSlim();
            using var go = new System.Threading.ManualResetEventSlim();
            var service = new TagService(_ui.Post, new Overrides(_temp.File("modifiche.json")), (path, swap) => { writing.Set(); go.Wait(); swap(); }, () => { });
            var tracks = new[] { Song("1.m4a"), Song("2.m4a"), Song("3.m4a") };
            var work = service.Apply(tracks.Select(t => (t, new TagEdit { Title = "X" })).ToList());
            writing.Wait();
            var stopping = System.Threading.Tasks.Task.Run(() => service.Stop(TimeSpan.FromSeconds(20)));
            Assert.False(stopping.Wait(150)); // aspetta chi sta scrivendo
            go.Set();
            Assert.True(stopping.Wait(5000) && stopping.Result);
            Assert.Equal(1, work.Result.Saved);
            Assert.Equal(new[] { "X", null, null }, tracks.Select(t => { using var file = TagLib.File.Create(t.Path); return file.Tag.Title; }));
            Assert.Equal(3, Directory.GetFiles(_temp.Path).Length); // nessuna copia lasciata a metà
        }

        [Fact]
        public void La_copertina_nella_cartella_non_tocca_i_brani_e_si_annulla()
        {
            var tracks = new[] { Song("1.m4a"), Song("2.m4a") };
            long size = new FileInfo(tracks[0].Path).Length;
            var outcome = Run(_service.SaveFolderCover(tracks, TagTests.Jpeg(30, 30, Colors.Blue)));
            string image = _temp.File("cover.jpg");
            Assert.True(File.Exists(image));
            Assert.All(tracks, t => Assert.Equal((CoverSource.Folder, image), (t.Cover, t.CoverFile)));
            Assert.Equal(size, new FileInfo(tracks[0].Path).Length);
            Run(outcome.Undo!());
            Assert.False(File.Exists(image));
            Assert.All(tracks, t => Assert.Equal(CoverSource.None, t.Cover));
        }

        [Fact]
        public void Una_copertina_gia_presente_nella_cartella_non_viene_sovrascritta()
        {
            var track = Song("1.m4a");
            File.WriteAllText(_temp.File("cover.jpg"), "dell'utente");
            var outcome = Run(_service.SaveFolderCover(new[] { track }, TagTests.Jpeg(30, 30, Colors.Blue)));
            Assert.Equal("dell'utente", File.ReadAllText(_temp.File("cover.jpg")));
            Assert.Equal(_temp.File("cover (Moosek).jpg"), track.CoverFile);
            Assert.Equal(1, outcome.Saved);
        }
    }

    [Trait("Gruppo", "tag")]
    public class CoverStoreTests
    {
        [PictureFact]
        public void Un_immagine_rovinata_vale_come_nessuna_immagine()
        {
            using var temp = new TempFolder();
            var store = new CoverStore(temp.File("copertine"));
            var good = TagTests.Jpeg(300, 300, Colors.Green);
            var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52, 0, 0, 0, 9, 9, 9 };
            var random = new Random(5);
            var bad = new List<byte[]> { new byte[0], new byte[] { 0xFF, 0xD8 }, good.Take(20).ToArray(), good.Take(200).ToArray(), png, new byte[] { 0x42, 0x4D, 1, 2, 3, 4 }, System.Text.Encoding.ASCII.GetBytes("GIF89a....") };
            for (int i = 0; i < 60; i++) bad.Add(good.Select((b, at) => at > 1 && random.Next(good.Length) < 40 ? (byte)random.Next(256) : b).ToArray());
            int n = 0;
            foreach (var image in bad)
            {
                string file = temp.File("cover" + n++ + ".jpg");
                File.WriteAllBytes(file, image);
                CoverStore.Decode(image, 100);
                CoverStore.Prepare(image);
                store.Thumb(new Track(temp.File("x.mp3")) { Cover = CoverSource.Folder, CoverFile = file }, 80);
            }
            Assert.Null(CoverStore.Decode(png, 100));
        }

        [PictureFact]
        public void La_miniatura_si_crea_una_volta_e_segue_i_cambi()
        {
            using var temp = new TempFolder();
            var store = new CoverStore(temp.File("copertine"));
            string path = Signal.Copy("tono.mp3", temp.Path);
            TagWriter.Write(path, new TagEdit { Cover = TagTests.Jpeg(600, 600, Colors.Red) });
            var track = new Track(path) { Modified = 1 };
            TagReader.Fill(track);
            var small = store.Thumb(track, 40)!;
            Assert.Equal(40, Images.Size(small).Width);
#if !MAC
            Assert.True(small.IsFrozen);
#endif
            Assert.Single(Directory.GetFiles(temp.File("copertine")));
            Assert.Equal(200, Images.Size(store.Thumb(track, 200)!).Width);
            Assert.Single(Directory.GetFiles(temp.File("copertine")));
            track.Modified = 2; // copertina cambiata
            store.Thumb(track, 40);
            Assert.Equal(2, Directory.GetFiles(temp.File("copertine")).Length);
        }

        [PictureFact]
        public void Un_immagine_rotta_o_assente_non_da_errori()
        {
            using var temp = new TempFolder();
            var store = new CoverStore(temp.File("copertine"));
            Assert.Null(store.Thumb(new Track(@"C:\niente.mp3"), 40));
            File.WriteAllText(temp.File("rotta.jpg"), "non sono un'immagine");
            Assert.Null(store.Thumb(new Track(@"C:\niente.mp3") { Cover = CoverSource.Folder, CoverFile = temp.File("rotta.jpg") }, 40));
        }

        [PictureFact]
        public void Una_foto_enorme_si_riduce_e_un_formato_insolito_diventa_jpeg()
        {
            var small = TagTests.Jpeg(300, 200, Colors.Red);
            Assert.Same(small, CoverStore.Prepare(small));
            var huge = CoverStore.Decode(CoverStore.Prepare(TagTests.Jpeg(2400, 1200, Colors.Red))!, 0)!;
            Assert.Equal((1200, 600), Images.Size(huge));
            Assert.Equal(new byte[] { 0xFF, 0xD8 }, CoverStore.Prepare(Images.Bmp(300, 200, Colors.Red))!.Take(2));
            Assert.Null(CoverStore.Prepare(new byte[] { 1, 2, 3, 4, 5 }));
        }

        [PictureFact]
        public void Chi_non_ha_copertina_usa_quella_del_suo_album()
        {
            Track with = new Track(@"C:\a\1.mp3") { Title = "1", Album = "A", Artist = "X", Cover = CoverSource.Embedded }, without = new Track(@"C:\a\2.mp3") { Title = "2", Album = "A", Artist = "X" };
            var catalog = Catalog.Build(new[] { with, without });
            catalog.Attach(new[] { with, without });
            Assert.Same(with, CoverStore.SourceFor(without));
            Assert.Null(CoverStore.SourceFor(new Track(@"C:\b.mp3")));
        }
    }
}
