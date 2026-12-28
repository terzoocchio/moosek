using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Moosek.Audio;
using Moosek.Library;
using Moosek.Tags;
using Xunit;

namespace Moosek.Tests
{
    [Trait("Gruppo", "tag")]
    public class TagTests : IDisposable
    {
        private readonly TempFolder _temp = new TempFolder();
        public void Dispose() => _temp.Dispose();

        internal static byte[] Jpeg(int width, int height, Color color)
        {
            var pixels = Enumerable.Repeat(new[] { color.B, color.G, color.R, (byte)255 }, width * height).SelectMany(p => p).ToArray();
            var encoder = new JpegBitmapEncoder { QualityLevel = 90 };
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4)));
            var stream = new MemoryStream();
            encoder.Save(stream);
            return stream.ToArray();
        }

        private static Track Read(string path)
        {
            var track = new Track(path) { Size = new FileInfo(path).Length };
            TagReader.Fill(track);
            return track;
        }

        private static string Hash(byte[] bytes) { using var sha = SHA256.Create(); return BitConverter.ToString(sha.ComputeHash(bytes)); }

        [Theory]
        [InlineData("tono.mp3")] [InlineData("impulso-vbr.mp3")] [InlineData("tono.m4a")] [InlineData("tono-alac.m4a")] [InlineData("tono.flac")] [InlineData("tono.wma")]
        [InlineData("tono-mono.wav")] [InlineData("rumore.ogg")] [InlineData("rumore.opus")] [InlineData("rumore.wv")] [InlineData("rumore.aiff")]
        public void Si_scrivono_tutti_i_campi_e_l_audio_resta_identico(string sample)
        {
            string path = Signal.Copy(sample, _temp.Path);
            var audio = Signal.DecodeLeft(path);
            var cover = Jpeg(40, 40, Colors.Teal);
            var edit = new TagEdit
            {
                Title = "Perché no? – prova", Artist = "AC/DC", Album = "Città vuota", AlbumArtist = "Artisti vari", Genre = "Rock italiano",
                Year = 1987, Number = 7, Disc = 2, Cover = cover, Lyrics = "Prima riga\nSeconda riga"
            };
            TagWriter.Write(path, edit);

            var track = Read(path);
            Assert.Equal(("Perché no? – prova", "AC/DC", "Città vuota"), (track.Title, track.Artist, track.Album));
            Assert.Equal(("Artisti vari", "Rock italiano", 1987, 7, 2), (track.AlbumArtist, track.Genre, track.Year, track.Number, track.Disc));
            Assert.Equal(CoverSource.Embedded, track.Cover);
            Assert.Equal(Hash(cover), Hash(TagReader.ReadCover(path)!));
            Assert.Equal("Prima riga\nSeconda riga", TagReader.ReadLyrics(path).Plain?.Replace("\r\n", "\n").Replace('\r', '\n'));
            Assert.InRange(track.DurationMs, audio.Length / 48.0 - 200, audio.Length / 44.1 + 200);
            Assert.Equal(audio, Signal.DecodeLeft(path));
            Assert.Equal(new[] { Path.GetFileName(path) }, Directory.GetFiles(_temp.Path).Select(Path.GetFileName));
        }

        [Theory]
        [InlineData("tono.mp3")] [InlineData("tono.m4a")] [InlineData("tono.flac")] [InlineData("rumore.ogg")]
        public void Si_cambiano_solo_i_campi_richiesti_e_si_possono_svuotare(string sample)
        {
            string path = Signal.Copy(sample, _temp.Path);
            TagWriter.Write(path, new TagEdit { Title = "Uno", Artist = "Due", Album = "Tre", Year = 2001, Number = 3, Cover = Jpeg(8, 8, Colors.Red) });
            TagWriter.Write(path, new TagEdit { Title = "Nuovo", Year = 0, RemoveCover = true });
            var track = Read(path);
            Assert.Equal(("Nuovo", "Due", "Tre", 0, 3, CoverSource.None), (track.Title, track.Artist, track.Album, track.Year, track.Number, track.Cover));
        }

        [Fact]
        public void Le_etichette_che_Moosek_non_conosce_restano()
        {
            string path = Signal.Copy("tono.flac", _temp.Path);
            using (var file = TagLib.File.Create(path))
            {
                ((TagLib.Ogg.XiphComment)file.GetTag(TagLib.TagTypes.Xiph, true)).SetField("RATING", "5");
                file.Tag.Composers = new[] { "Bach" };
                file.Save();
            }
            TagWriter.Write(path, new TagEdit { Title = "Aria" });
            using var after = TagLib.File.Create(path);
            Assert.Equal("5", ((TagLib.Ogg.XiphComment)after.GetTag(TagLib.TagTypes.Xiph)).GetFirstField("RATING"));
            Assert.Equal("Bach", after.Tag.FirstComposer);
        }

        [Fact]
        public void Se_la_scrittura_fallisce_l_originale_resta_intatto()
        {
            string path = Signal.Copy("tono.mp3", _temp.Path);
            var before = File.ReadAllBytes(path);

            File.SetAttributes(path, FileAttributes.ReadOnly);
            var error = Assert.Throws<TagWriteException>(() => TagWriter.Write(path, new TagEdit { Title = "X" }));
            Assert.Contains("sola lettura", error.Message);
            File.SetAttributes(path, FileAttributes.Normal);

            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.Contains("un altro programma", Assert.Throws<TagWriteException>(() => TagWriter.Write(path, new TagEdit { Title = "X" })).Message);

            Assert.Equal(before, File.ReadAllBytes(path));
            Assert.Single(Directory.GetFiles(_temp.Path));
        }

        [Fact]
        public void Se_lo_scambio_si_ferma_a_meta_il_brano_non_va_perso()
        {
            string path = Signal.Copy("tono.mp3", _temp.Path);
            var audio = Signal.DecodeLeft(path);
            // Su certi dischi può succedere: Windows ha già tolto l'originale e non riesce a mettere la copia al suo posto.
            TagWriter.Write(path, new TagEdit { Title = "Salvo" }, (p, swap) => { File.Delete(p); throw new IOException("prova", unchecked((int)0x80070498)); });
            Assert.Equal("Salvo", Read(path).Title);
            Assert.Equal(audio, Signal.DecodeLeft(path));
            Assert.Single(Directory.GetFiles(_temp.Path));
        }

        [Fact]
        public void Una_copia_rimasta_l_unica_non_si_cancella_mai()
        {
            string path = Signal.Copy("tono.mp3", _temp.Path);
            var error = Assert.Throws<TagWriteException>(() => TagWriter.Write(path, new TagEdit { Title = "Salvo" }, (p, swap) =>
            {
                File.Delete(p);
                Directory.CreateDirectory(p); // il suo posto è occupato: non c'è modo di rimetterla lì
                throw new IOException("prova", unchecked((int)0x80070498));
            }));
            string left = Assert.Single(Directory.GetFiles(_temp.Path));
            Assert.Contains(Path.GetFileName(left), error.Message);
            File.Copy(left, _temp.File("ritrovata.mp3"));
            Assert.Equal("Salvo", Read(_temp.File("ritrovata.mp3")).Title);
        }

        [Fact]
        public void Se_l_utente_sposta_il_file_mentre_si_salva_non_nasce_un_doppione()
        {
            string path = Signal.Copy("tono.mp3", _temp.Path), moved = _temp.File("altrove.mp3");
            var before = File.ReadAllBytes(path);
            Assert.Throws<TagWriteException>(() => TagWriter.Write(path, new TagEdit { Title = "X" }, (p, swap) => { File.Move(p, moved); swap(); }));
            Assert.Equal(new[] { moved }, Directory.GetFiles(_temp.Path));
            Assert.Equal(before, File.ReadAllBytes(moved));
        }

        [Theory]
        [InlineData("tono.mp3")] [InlineData("tono.flac")] [InlineData("rumore.ogg")] [InlineData("rumore.opus")] [InlineData("rumore.wv")]
        public void Si_toglie_anche_una_copertina_che_non_dichiara_di_esserlo(string sample)
        {
            string path = Signal.Copy(sample, _temp.Path);
            using (var file = TagLib.File.Create(path))
            {
                file.Tag.Pictures = new TagLib.IPicture[] { new TagLib.Picture(new TagLib.ByteVector(Jpeg(8, 8, Colors.Red))) { Type = TagLib.PictureType.Other, MimeType = "image/jpeg", Description = "" } };
                file.Save();
            }
            Assert.Equal(CoverSource.Embedded, Read(path).Cover);
            TagWriter.Write(path, new TagEdit { RemoveCover = true });
            Assert.Equal(CoverSource.None, Read(path).Cover);
        }

        [Fact]
        public void Un_file_che_non_e_quello_che_dice_non_viene_toccato()
        {
            string path = _temp.File("finto.flac");
            File.WriteAllBytes(path, Enumerable.Range(0, 5000).Select(i => (byte)i).ToArray());
            var before = File.ReadAllBytes(path);
            Assert.Throws<TagWriteException>(() => TagWriter.Write(path, new TagEdit { Title = "X" }));
            Assert.Equal(before, File.ReadAllBytes(path));
            Assert.Single(Directory.GetFiles(_temp.Path));
        }

        [Fact]
        public void Si_scrive_anche_mentre_il_file_e_in_lettura_da_Moosek()
        {
            string path = Signal.Copy("tono.mp3", _temp.Path);
            using var decoder = AudioDecoder.Open(path);
            decoder.Read(new float[2000], 0, 2000);
            TagWriter.Write(path, new TagEdit { Title = "In ascolto" });
            Assert.Equal("In ascolto", Read(path).Title);
            Assert.Equal(2000, decoder.Read(new float[2000], 0, 2000));
        }

        [Fact]
        public void La_data_di_creazione_resta_quella_dell_originale()
        {
            string path = Signal.Copy("tono.mp3", _temp.Path);
            var created = new DateTime(2011, 5, 4, 3, 2, 1, DateTimeKind.Utc);
            File.SetCreationTimeUtc(path, created);
            TagWriter.Write(path, new TagEdit { Title = "X" });
            Assert.Equal(created, File.GetCreationTimeUtc(path));
        }

        [Fact]
        public void Un_formato_senza_etichette_viene_letto_con_FFmpeg_e_le_modifiche_restano_in_Moosek()
        {
            string path = Signal.Copy("rumore.tta", _temp.Path);
            Assert.False(TagWriter.CanWrite(path));
            var overrides = new Overrides(_temp.File("modifiche.json"));
            overrides.Set(path, new TagEdit { Title = "Mio", Year = 1999 });
            overrides.Set(path, new TagEdit { Artist = "Io \"quello\"" });

            var track = new Track(path) { Size = new FileInfo(path).Length };
            TagReader.Fill(track);
            if (Ffmpeg.IsAvailable) Assert.InRange(track.DurationMs, 2450, 2550);
            new Overrides(_temp.File("modifiche.json")).Apply(track);
            Assert.Equal(("Mio", "Io \"quello\"", 1999), (track.Title, track.Artist, track.Year));
        }

        [Fact]
        public void Per_sapere_se_una_copertina_c_e_non_la_si_carica()
        {
            string path = Signal.Copy("tono.mp3", _temp.Path);
            var cover = new byte[2000000];
            (cover[0], cover[1], cover[2]) = (0xFF, 0xD8, 0xFF);
            TagWriter.Write(path, new TagEdit { Title = "Titolo", Cover = cover });
            Read(path); // la prima volta si preparano anche le classi
            long before = GC.GetAllocatedBytesForCurrentThread();
            var track = Read(path);
            Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 200000); // con migliaia di file fa la differenza tra secondi e minuti
            Assert.Equal(("Titolo", CoverSource.Embedded), (track.Title, track.Cover));
            Assert.Equal(cover.Length, TagReader.ReadCover(path)!.Length);
        }

        [Fact]
        public void Un_allegato_che_non_e_un_immagine_non_fa_da_copertina()
        {
            string path = Signal.Copy("tono.mp3", _temp.Path);
            using (var file = TagLib.File.Create(path))
            {
                file.Tag.Title = "Titolo";
                file.Tag.Pictures = new TagLib.IPicture[] { new TagLib.Picture(new TagLib.ByteVector(new byte[500])) { Type = TagLib.PictureType.NotAPicture, MimeType = "text/plain", Description = "note" } };
                file.Save();
            }
            using (var file = TagLib.File.Create(path)) Assert.Single(file.Tag.Pictures);
            var track = Read(path);
            Assert.Equal(("Titolo", CoverSource.None), (track.Title, track.Cover));
        }

        [Fact]
        public void Un_file_illeggibile_si_segnala_senza_errori()
        {
            string path = _temp.File("rotto.mp3");
            File.WriteAllBytes(path, new byte[0]);
            var track = Read(path);
            Assert.True(track.Unreadable);
            Assert.Null(TagReader.ReadCover(path));
            Assert.Equal((null, null), TagReader.ReadLyrics(path));
        }

        [Fact]
        public void L_inverso_di_una_modifica_riporta_i_valori_di_prima()
        {
            string path = Signal.Copy("tono.flac", _temp.Path);
            var red = Jpeg(8, 8, Colors.Red);
            TagWriter.Write(path, new TagEdit { Title = "Prima", Album = "A", Cover = red });
            var edit = new TagEdit { Title = "Dopo", Genre = "Jazz", Cover = Jpeg(8, 8, Colors.Blue) };
            var undo = edit.Inverse(Read(path), TagReader.ReadCover(path), null);
            TagWriter.Write(path, edit);
            TagWriter.Write(path, undo);
            var track = Read(path);
            Assert.Equal(("Prima", "A", ""), (track.Title, track.Album, track.Genre));
            Assert.Equal(Hash(red), Hash(TagReader.ReadCover(path)!));
            Assert.Null(undo.Album); // non era stato toccato
        }
    }

    public class JsonWriterTests
    {
        [Fact]
        public void Quello_che_si_scrive_si_rilegge()
        {
            var data = new Dictionary<string, object?>
            {
                ["testo"] = "a\"b\\c\n\u0001é", ["n"] = 1.5, ["intero"] = 12345678901L, ["vero"] = true, ["nullo"] = null,
                ["lista"] = new List<object?> { "x", 2, new Dictionary<string, object?> { ["y"] = "z" } }
            };
            var back = Json.Parse(Json.Write(data));
            Assert.Equal("a\"b\\c\n\u0001é", back["testo"].Text);
            Assert.Equal((1.5, 12345678901d, true), (back["n"].Number, back["intero"].Number, back["vero"].True));
            Assert.Equal("z", back["lista"][2]["y"].Text);
            Assert.Equal("", back["nullo"].Text);
        }
    }
}
