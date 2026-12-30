using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Moosek.Library;
using Xunit;
using Xunit.Abstractions;

namespace Moosek.Tests
{
    public class FileNameParserTests
    {
        [Theory]
        [InlineData("01 - Bollicine", null, "Bollicine", 1)]
        [InlineData("01. Vasco Rossi - Bollicine", "Vasco Rossi", "Bollicine", 1)]
        [InlineData("Vasco Rossi - Bollicine", "Vasco Rossi", "Bollicine", 0)]
        [InlineData("Vasco Rossi - 01 - Bollicine", "Vasco Rossi", "Bollicine", 1)]
        [InlineData("Queen_-_Bohemian_Rhapsody", "Queen", "Bohemian Rhapsody", 0)]
        [InlineData("Adele - Hello (Official Music Video)", "Adele", "Hello", 0)]
        [InlineData("Coldplay - Yellow [Official Video] HD", "Coldplay", "Yellow", 0)]
        [InlineData("Daft Punk - One More Time (128 kbit_AAC)", "Daft Punk", "One More Time", 0)]
        [InlineData("99 Luftballons", null, "99 Luftballons", 0)]
        [InlineData("Nena - 99 Luftballons", "Nena", "99 Luftballons", 0)]
        [InlineData("07 rings", null, "rings", 7)]
        [InlineData("AC-DC - Thunderstruck", "AC-DC", "Thunderstruck", 0)]
        [InlineData("Eminem ft. Rihanna - Love The Way You Lie (Lyrics) (320 kbps)", "Eminem ft. Rihanna", "Love The Way You Lie", 0)]
        [InlineData("Rick Astley - Never Gonna Give You Up-dQw4w9WgXcQ", "Rick Astley", "Never Gonna Give You Up", 0)]
        [InlineData("Rick Astley - Never Gonna Give You Up [dQw4w9WgXcQ]", "Rick Astley", "Never Gonna Give You Up", 0)]
        [InlineData("Boogie Down - Self-Destruction", "Boogie Down", "Self-Destruction", 0)]
        [InlineData("Lucio Battisti – Emozioni (1)", "Lucio Battisti", "Emozioni", 0)]
        [InlineData("Mina - Se telefonando (Live)", "Mina", "Se telefonando (Live)", 0)]
        [InlineData("1-05 Paranoid Android", null, "Paranoid Android", 5)]
        [InlineData("www.musicagratis.it - Zucchero - Diamante", "Zucchero", "Diamante", 0)]
        [InlineData("Track 01", null, null, 1)]
        [InlineData("Traccia 7", null, null, 7)]
        [InlineData("", null, null, 0)]
        public void Ricava_artista_titolo_e_numero(string name, string? artist, string? title, int number)
        {
            var guess = FileNameParser.Parse(name);
            Assert.Equal((artist, title, number), (guess.Artist, guess.Title, guess.Number));
        }

        [Fact]
        public void Nessun_nome_per_quanto_strano_ferma_la_lettura()
        {
            foreach (string name in new[] { "\u0661\u0662 - \u0627\u0633\u0645 - \u0639\u0646\u0648\u0627\u0646", "\u0663. \u0639\u0646\u0648\u0627\u0646", "\uFF10\uFF11 - A - B", "A - \uFF10\uFF11 - B", "(\u0661\u0662)", "0\uFF11\uFF12 x", "", " ", "-", "- -", "()", "[", "001 - - -", "\uD83C" })
            {
                FileNameParser.Parse(name);
                FileNameParser.CleanTitle(name);
            }
            Assert.Equal(0, FileNameParser.Parse("\u0661\u0662 - A - B").Number); // cifre arabe: non sono un numero di traccia, sono un nome
            var random = new Random(11);
            const string alphabet = "aB1 09\u0663\uFF10-\u2013_.()[]{}'&#@\u00E9\u6F22\uD83C\uDFB5\t\u2116\u00BD";
            for (int i = 0; i < 20000; i++)
            {
                string name = new string(Enumerable.Range(0, random.Next(16)).Select(_ => alphabet[random.Next(alphabet.Length)]).ToArray());
                FileNameParser.Parse(name);
                FileNameParser.CleanTitle(name);
            }
        }

        [Fact]
        public void Con_quattro_parti_riconosce_anche_l_album()
        {
            var guess = FileNameParser.Parse("Pink Floyd - The Wall - 05 - Hey You");
            Assert.Equal(("Pink Floyd", "The Wall", 5, "Hey You"), (guess.Artist, guess.Album, guess.Number, guess.Title));
        }

        [Theory]
        [InlineData("Hello (Official Video)", "Hello")] [InlineData("Heroes (2017 Remaster)", "Heroes")]
        [InlineData("Time - 2011 Remastered Version", "Time")] [InlineData("Alive (Live)", "Alive (Live)")]
        [InlineData("Umbrella (feat. JAY-Z)", "Umbrella")] [InlineData("(I Can't Get No) Satisfaction", "(I Can't Get No) Satisfaction")]
        public void Il_titolo_da_cercare_perde_solo_il_superfluo(string title, string expected) =>
            Assert.Equal(expected, FileNameParser.CleanTitle(title));
    }

    public class TextTests
    {
        [Theory]
        [InlineData("Perché", "perche")] [InlineData("Beyoncé", "beyonce")] [InlineData("Sigur Rós", "sigur ros")]
        [InlineData("L’ora dell’amore", "l'ora dell'amore")] [InlineData("  Doppio   spazio ", "doppio spazio")] [InlineData("Straße", "strasse")]
        [InlineData("Мумий", "мумии")] [InlineData("Ænima", "aenima")] [InlineData("Mötley Crüe", "motley crue")] [InlineData("", "")]
        public void Le_differenze_che_nessuno_digita_spariscono(string text, string expected) => Assert.Equal(expected, Text.Fold(text));

        [Theory]
        [InlineData("Eminem feat. Rihanna", "Eminem")] [InlineData("Jovanotti ft Ben Harper", "Jovanotti")] [InlineData("Mina (con Celentano)", "Mina (con Celentano)")]
        [InlineData("Drake Featuring Rihanna", "Drake")] [InlineData("A (feat. B)", "A")] [InlineData("Daft Punk", "Daft Punk")] [InlineData("Lefty Frizzell", "Lefty Frizzell")]
        public void L_artista_principale_e_quello_prima_di_feat(string artist, string expected) => Assert.Equal(expected, Text.MainArtist(artist));

        [Fact]
        public void L_ordine_ignora_l_articolo_inglese()
        {
            var names = new[] { "The Beatles", "Zucchero", "ABBA", "Beck", "883" };
            Assert.Equal(new[] { "883", "ABBA", "The Beatles", "Beck", "Zucchero" }, names.OrderBy(Text.SortKey, StringComparer.Ordinal));
        }
    }

    public class CatalogTests
    {
        private static Track T(string path, string title, string artist, string album, string albumArtist = "", int number = 0, int disc = 0, int year = 0) =>
            new Track(@"C:\M\" + path) { Title = title, Artist = artist, Album = album, AlbumArtist = albumArtist, Number = number, Disc = disc, Year = year };

        private static IEnumerable<Track> Record(string folder, int year, params string[] titles) => titles.Select((t, i) => T(folder + "\\" + (i + 1) + ".mp3", t, "Killing Joke", "Killing Joke", "", i + 1, 0, year));

        [Fact]
        public void Due_dischi_con_lo_stesso_nome_restano_due()
        {
            var first = Record("1980", 1980, "Requiem", "Wardance", "Tomorrow's World", "Bloodsport").ToList();
            var second = Record("2003", 2003, "The Death & Resurrection Show", "Total Invasion", "Asteroid", "Implant").ToList();
            var stray = T(@"sparsi\a.mp3", "Implant (demo)", "Killing Joke", "Killing Joke", "", 11, 0, 2003); // sta con quelli del suo anno
            var catalog = Catalog.Build(first.Concat(second).Append(stray).ToList());
            Assert.Equal(new[] { 1980, 2003 }, catalog.Albums.Select(a => a.Year).OrderBy(y => y));
            Assert.Equal(new[] { 4, 5 }, catalog.Albums.OrderBy(a => a.Year).Select(a => a.Tracks.Count));
            Assert.Equal(2, catalog.Albums.Select(a => a.Key).Distinct().Count());
            Assert.Equal(new[] { 1980, 2003 }, catalog.Artists.Single().Albums.Select(a => a.Year));

            Assert.Single(Catalog.Build(first.Concat(Record("copia", 2005, "Requiem", "Wardance", "Tomorrow's World", "Bloodsport")).ToList()).Albums); // gli stessi titoli: è la ristampa
            Assert.Single(Catalog.Build(first.Concat(Record("Killing Joke cd2", 1980, "Change", "Primitive", "Pssyche", "Nervous System")).ToList()).Albums); // lo stesso anno: è il secondo disco
            Assert.Single(Catalog.Build(first.Concat(Record("altro", 0, "Change", "Primitive", "Pssyche", "Nervous System")).ToList()).Albums); // senza anno non si può dire
        }

        [Fact]
        public void Un_album_si_ordina_per_disco_e_traccia()
        {
            var catalog = Catalog.Build(new[] { T(@"X\CD2\1.mp3", "d", "A", "X", "", 1, 2), T(@"X\CD1\2.mp3", "b", "A", "X", "", 2, 1), T(@"X\CD1\1.mp3", "a", "A", "X", "", 1, 1) });
            var album = Assert.Single(catalog.Albums);
            Assert.Equal(new[] { "a", "b", "d" }, album.Tracks.Select(t => t.Title));
            Assert.Equal("A", album.Artist);
        }

        [Fact]
        public void Una_compilation_resta_intera_anche_senza_artista_dell_album()
        {
            var catalog = Catalog.Build(new[] { T(@"Hits\1.mp3", "a", "A", "Hits"), T(@"Hits\2.mp3", "b", "B", "Hits"), T(@"Hits\3.mp3", "c", "C", "Hits") });
            var album = Assert.Single(catalog.Albums);
            Assert.Equal(3, album.Tracks.Count);
            Assert.True(album.IsCompilation);
        }

        [Fact]
        public void In_una_cartella_unica_i_Greatest_Hits_di_artisti_diversi_restano_separati()
        {
            var tracks = new List<Track> { T("1.mp3", "a", "Queen", "Greatest Hits"), T("2.mp3", "b", "ABBA", "Greatest Hits"), T("3.mp3", "c", "ABBA", "greatest hits") };
            for (int i = 0; i < 20; i++) tracks.Add(T($"altro{i}.mp3", "t" + i, "Z" + i, "Album " + i));
            var albums = Catalog.Build(tracks).Albums.Where(a => a.Title.StartsWith("Greatest")).ToList();
            Assert.Equal(new[] { ("ABBA", 2), ("Queen", 1) }, albums.Select(a => (a.Artist, a.Tracks.Count)).OrderBy(a => a.Artist));
        }

        [Fact]
        public void Chi_non_ha_l_artista_dell_album_lo_eredita_dai_compagni_di_cartella()
        {
            var catalog = Catalog.Build(new[] { T(@"X\1.mp3", "a", "A", "X", "A"), T(@"X\2.mp3", "b", "A feat. B", "X"), T(@"X\3.mp3", "c", "C", "X", "A") });
            Assert.Equal(3, Assert.Single(catalog.Albums).Tracks.Count);
        }

        [Fact]
        public void Gli_artisti_si_uniscono_a_prescindere_da_maiuscole_accenti_e_feat()
        {
            var catalog = Catalog.Build(new[] { T("1.mp3", "a", "Beyoncé", "X"), T("2.mp3", "b", "beyonce", "X"), T("3.mp3", "c", "Beyoncé feat. JAY-Z", "Y") });
            var artist = Assert.Single(catalog.Artists);
            Assert.Equal(("Beyoncé", 3, 2), (artist.Name, artist.Tracks.Count, artist.Albums.Count));
        }

        [Fact]
        public void Senza_album_o_artista_non_si_inventano_gruppi()
        {
            var catalog = Catalog.Build(new[] { T("boh.mp3", "", "", "") });
            Assert.Empty(catalog.Albums);
            Assert.Empty(catalog.Artists);
        }
    }

    public class SearchTests
    {
        private readonly ITestOutputHelper _log;
        public SearchTests(ITestOutputHelper log) => _log = log;

        private static Track T(string title, string artist, string album = "") => new Track(@"C:\M\" + title + ".mp3") { Title = title, Artist = artist, Album = album };

        [Fact]
        public void Tutte_le_parole_devono_comparire_in_qualunque_campo()
        {
            var tracks = new[] { T("Bollicine", "Vasco Rossi"), T("Vita spericolata", "Vasco Rossi"), T("Rossi", "Altro") };
            Assert.Equal(new[] { "Bollicine" }, Search.Run(tracks, "vasco boll").Select(t => t.Title));
            Assert.Equal(3, Search.Run(tracks, "rossi").Count);
            Assert.Empty(Search.Run(tracks, "xyz"));
        }

        [Fact]
        public void Accenti_e_maiuscole_non_contano()
        {
            Assert.Single(Search.Run(new[] { T("Perché lo fai", "Marco Masini") }, "PERCHE"));
            Assert.Single(Search.Run(new[] { T("Perche lo fai", "Marco Masini") }, "perché"));
        }

        [Fact]
        public void Prima_chi_comincia_cosi_poi_chi_ha_la_parola_poi_il_resto()
        {
            var tracks = new[] { T("Il tramonto", "Z"), T("Alba", "Z"), T("Una nuova alba", "Z"), T("Malbanese", "Z"), T("Qualcosa", "Albano") };
            Assert.Equal(new[] { "Alba", "Qualcosa", "Una nuova alba", "Malbanese" }, Search.Run(tracks, "alba").Select(t => t.Title));
        }

        [Fact]
        public void Trova_dal_nome_del_file_chi_non_ha_etichette() =>
            Assert.Single(Search.Run(new[] { new Track(@"C:\M\Lucio Dalla - Caruso.mp3") }, "caruso dalla"));

        [Fact]
        [Trait("Gruppo", "tempi")]
        public void Diecimila_brani_si_cercano_entro_un_fotogramma()
        {
            Random random = new Random(1);
            Func<string> word = () => new string(Enumerable.Range(0, random.Next(3, 10)).Select(_ => (char)(97 + random.Next(26))).ToArray());
            var tracks = Enumerable.Range(0, 10000).Select(i => new Track($@"C:\M\{word()}\{word()}.mp3") { Title = word() + " " + word(), Artist = word() + " " + word(), Album = word() }).ToList();
            Search.Run(tracks, "riscaldamento");
            double worst = 0;
            foreach (string query in new[] { "a", "ab", "abc", "e o", "ra to lu" })
            {
                int found = 0;
                double time = Signal.Best(8, 16, () => found = Search.Run(tracks, query).Count);
                worst = Math.Max(worst, time);
                _log.WriteLine($"'{query}': {found} brani in {time:0.0} ms");
            }
            Assert.True(worst < 16, $"{worst:0.0} ms");
        }
    }

    public class PlaylistFileTests
    {
        [Fact]
        public void M3u_risolve_percorsi_relativi_assoluti_e_uri()
        {
#if MAC
            const string root = "/d.mp3";
            Assert.Equal(new[] { "/C/M/sotto/a.mp3" }, PlaylistFile.Parse("sotto" + (char)92 + "a.mp3", "/C/M/lista.m3u")); // scritta su Windows
#else
            const string root = @"C:\d.mp3";
#endif
            string text = "#EXTM3U\r\n#EXTINF:200,Artista - Titolo\r\nsotto\\a.mp3\r\n..\\b.mp3\r\nD:\\x\\c.mp3\r\nfile:///D:/x/con%20spazio.mp3\r\nhttp://radio.example/s\r\n\r\n\\d.mp3\r\n";
            Assert.Equal(new[] { @"C:\M\sotto\a.mp3", @"C:\b.mp3", @"D:\x\c.mp3", @"D:\x\con spazio.mp3", root }, PlaylistFile.Parse(text, @"C:\M\lista.m3u"));
        }

        [Fact]
        public void Pls_e_wpl()
        {
            Assert.Equal(new[] { @"C:\M\a.mp3", @"C:\M\b.mp3" }, PlaylistFile.Parse("[playlist]\nFile2=b.mp3\nTitle1=x\nFile1=a.mp3\nNumberOfEntries=2", @"C:\M\l.pls"));
            Assert.Equal(new[] { @"C:\M\a & b.mp3" }, PlaylistFile.Parse("<?wpl version=\"1.0\"?><smil><body><seq><media src=\"..\\a &amp; b.mp3\" cid=\"{1}\"/></seq></body></smil>", @"C:\M\p\l.wpl"));
        }

        [Fact]
        public void Un_pls_scritto_male_da_quello_che_si_capisce()
        {
            string text = "File1=C:\\a.mp3\nFile\u0663=C:\\b.mp3\nFile99999999999999999999=C:\\c.mp3\nFile2=C:\\d.mp3";
            Assert.Equal(new[] { @"C:\a.mp3", @"C:\d.mp3" }, PlaylistFile.Parse(text, @"C:\x.pls"));
        }

        [Fact]
        public void Un_m3u_vecchio_con_gli_accenti_in_ansi_si_legge_giusto()
        {
            using var temp = new TempFolder();
            File.WriteAllBytes(temp.File("vecchia.m3u"), System.Text.Encoding.GetEncoding(1252).GetBytes("Perché.mp3\r\n"));
            File.WriteAllText(temp.File("nuova.m3u"), "Perché.mp3\r\n", new System.Text.UTF8Encoding(false));
            Assert.Equal("Perché.mp3", Path.GetFileName(PlaylistFile.Read(temp.File("vecchia.m3u")).Single()));
            Assert.Equal("Perché.mp3", Path.GetFileName(PlaylistFile.Read(temp.File("nuova.m3u")).Single()));
        }

        [Fact]
        public void Quello_che_si_scrive_si_rilegge_uguale()
        {
            using var temp = new TempFolder();
#if MAC
            const string other = "/Volumes/nas/musica/y.flac";
#else
            const string other = @"\\nas\musica\y.flac";
#endif
            var tracks = new[] { new Track(@"C:\M\Città.mp3") { Title = "Città", Artist = "X", DurationMs = 61500 }, new Track(other) };
            PlaylistFile.Write(temp.File("p.m3u8"), tracks.Select(t => (t.Path, (Track?)t)));
            Assert.Equal(tracks.Select(t => t.Path), PlaylistFile.Read(temp.File("p.m3u8")));
            Assert.Contains("#EXTINF:62,X - Città", File.ReadAllText(temp.File("p.m3u8")));
        }

        [Theory]
        [InlineData("Estate 2026", "Estate 2026")] [InlineData("AC/DC: il meglio?", "AC-DC - il meglio")] [InlineData("  ... ", "Playlist")] [InlineData("con", "con_")] [InlineData("fine.", "fine")]
        public void Il_nome_diventa_un_nome_di_file_valido(string name, string expected) => Assert.Equal(expected, PlaylistFile.SafeName(name));
    }

    public class LibraryIndexTests
    {
        private readonly ITestOutputHelper _log;
        public LibraryIndexTests(ITestOutputHelper log) => _log = log;
        private static Track Full(int i) => new Track($@"C:\Musica\Città {i % 50}\brano {i}.mp3")
        {
            Size = 1000 + i, Modified = 637000000000000000 + i, Added = 5, Title = "Titolo " + i, Artist = "Artista " + i % 300, Album = "Album " + i % 700,
            AlbumArtist = i % 3 == 0 ? "Vari" : "", Genre = "Pop", Year = 1990 + i % 30, Number = i % 20, Disc = 1, DurationMs = 200000 + i,
            Cover = (CoverSource)(i % 3), TagsRead = true
        };

        [Fact]
        public void Si_rilegge_quello_che_si_e_scritto()
        {
            using var temp = new TempFolder();
            string path = temp.File("libreria.bin");
            var tracks = Enumerable.Range(0, 300).Select(Full).ToList();
            tracks[7].TagsRead = false;
            tracks[8].Unreadable = true;
            LibraryIndex.Save(path, tracks);
            var back = LibraryIndex.Load(path)!;
            Assert.Equal(300, back.Count);
            for (int i = 0; i < 300; i++)
            {
                Track a = tracks[i], b = back[i];
                Assert.Equal((a.Path, a.Size, a.Modified, a.Added, a.Title, a.Artist, a.Album), (b.Path, b.Size, b.Modified, b.Added, b.Title, b.Artist, b.Album));
                Assert.Equal((a.AlbumArtist, a.Genre, a.Year, a.Number, a.Disc, a.DurationMs), (b.AlbumArtist, b.Genre, b.Year, b.Number, b.Disc, b.DurationMs));
                Assert.Equal((a.Cover, a.TagsRead, a.Unreadable), (b.Cover, b.TagsRead, b.Unreadable));
            }
            Assert.False(File.Exists(path + ".tmp"));
        }

        [Fact]
        public void Un_indice_mancante_o_rovinato_non_fa_danni()
        {
            using var temp = new TempFolder();
            string path = temp.File("libreria.bin");
            Assert.Null(LibraryIndex.Load(path));
            LibraryIndex.Save(path, Enumerable.Range(0, 50).Select(Full).ToList());
            var bytes = File.ReadAllBytes(path);
            File.WriteAllBytes(path, bytes.Take(bytes.Length - 10).ToArray());
            Assert.Null(LibraryIndex.Load(path));
            bytes[bytes.Length / 2] ^= 0x55;
            File.WriteAllBytes(path, bytes);
            Assert.Null(LibraryIndex.Load(path));
            File.WriteAllBytes(path, new byte[0]);
            Assert.Null(LibraryIndex.Load(path));
        }

        [Fact]
        [Trait("Gruppo", "tempi")]
        public void Diecimila_brani_si_caricano_in_un_lampo()
        {
            using var temp = new TempFolder();
            string path = temp.File("libreria.bin");
            LibraryIndex.Save(path, Enumerable.Range(0, 10000).Select(Full).ToList());
            double load = Signal.Best(5, 200, () => LibraryIndex.Load(path)), total = Signal.Best(5, 200, () => Catalog.Build(LibraryIndex.Load(path)!));
            _log.WriteLine($"lettura {load:0} ms, con album, artisti e ordine {total:0} ms");
            Assert.True(total < 200, total + " ms");
        }
    }
}
