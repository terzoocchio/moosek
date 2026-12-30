using System;
using System.Collections.Generic;
using System.Linq;
using Moosek.Library;
using Moosek.Online;
using Moosek.Tags;
using Xunit;

namespace Moosek.Tests
{
    /// <summary>I casi sono quelli incontrati in una libreria vera, cresciuta in vent'anni.</summary>
    public class UntidyTests
    {
        private static Track T(string title, int number = 0, string artist = "Artista", string album = "Album", string file = "", string folder = @"C:\M\Disco", string genre = "", int disc = 0) =>
            new Track(folder + "\\" + (file.Length > 0 ? file : "x" + Guid.NewGuid().ToString("N").Substring(0, 6)) + ".mp3") { Title = title, Number = number, Artist = artist, Album = album, Genre = genre, Disc = disc, TagsRead = true };

        private static List<UntidyItem> Find(UntidyKind kind, params Track[] tracks) => Untidy.Find(tracks).Where(i => i.Kind == kind).ToList();
        private static string? Title(Track track) => Find(UntidyKind.Title, track).SingleOrDefault()?.After;

        [Theory]
        [InlineData("01 - Father Lucifer", 1, "Father Lucifer")]
        [InlineData("06_-_Raspberry_Swirl", 6, "Raspberry Swirl")]
        [InlineData("02_Palazzo Masdoni", 2, "Palazzo Masdoni")]
        [InlineData("10_Fin", 10, "Fin")]
        [InlineData("101 - The Construkction Of Light", 101, "The Construkction Of Light")]
        [InlineData("204 - 46 & 2", 204, "46 & 2")]
        [InlineData("07. Otherside", 7, "Otherside")]
        [InlineData("7) Otherside", 7, "Otherside")]
        [InlineData("01 Oggi s'è perso", 0, "Oggi s'è perso")]
        [InlineData("Il pappone.mp3", 4, "Il pappone")]
        [InlineData("Panic (2011 Remaster)", 3, "Panic")]
        [InlineData("Track  Listing", 3, "Track Listing")]
        [InlineData("01_La Vita Funziona Da  Se'", 1, "La Vita Funziona Da Se'")]
        public void Ripulisce_i_titoli(string title, int number, string clean) => Assert.Equal(clean, Title(T(title, number)));

        [Theory]
        [InlineData("40 Km", 15)]
        [InlineData("1.19", 6)]
        [InlineData("1.19", 1)]
        [InlineData("11 settembre 2001", 9)]
        [InlineData("50 Million Year Trip (Downside Up)", 3)]
        [InlineData("14 Yeah", 14)]
        [InlineData("6:00", 1)]
        [InlineData("00:16", 8)]
        [InlineData("20 Minutes / 40 Years", 6)]
        [InlineData("7 Days, 7 Weeks", 7)]
        [InlineData("976-EVIL", 10)]
        [InlineData("99 - Red Balloons", 4)]
        [InlineData("007 Theme", 7)]
        [InlineData("21st Century Schizoid Man", 1)]
        [InlineData("Track 3", 3)]
        [InlineData("What_s this", 3)]
        [InlineData("Don't Cry (alt. lyrics)", 3)]
        [InlineData("Heroes (Live)", 3)]
        public void I_titoli_giusti_non_si_toccano(string title, int number) => Assert.Null(Title(T(title, number)));

        [Fact]
        public void Il_numero_tolto_dal_titolo_va_al_suo_posto()
        {
            var edit = Find(UntidyKind.Title, T("01 Oggi s'è perso")).Single().Edits.Single().Edit;
            Assert.Equal(("Oggi s'è perso", 1, (int?)null), (edit.Title, edit.Number, edit.Disc));
            edit = Find(UntidyKind.Title, T("3-02 - Reflection", 3)).Single().Edits.Single().Edit; // disco e traccia
            Assert.Equal(("Reflection", 2, 3), (edit.Title, edit.Number, edit.Disc));
            Assert.Null(Find(UntidyKind.Title, T("05 - Paranoia", 5)).Single().Edits.Single().Edit.Number); // era già giusto
        }

        [Fact]
        public void Un_numero_senza_trattino_si_toglie_solo_se_lo_fa_tutto_l_album()
        {
            var album = new[] { T("1 Uno", 1), T("2 Due", 2), T("3 Tre", 3), T("4 Quattro", 4) };
            Assert.Equal(new[] { "Due", "Quattro", "Tre", "Uno" }, Find(UntidyKind.Title, album).Select(i => i.After).OrderBy(t => t));
            Assert.Empty(Find(UntidyKind.Title, Enumerable.Range(1, 9).Select(i => T(i + " Ghosts I", i)).ToArray())); // qui il numero è il titolo
            Assert.Empty(Find(UntidyKind.Title, T("1 Uno", 1), T("Due", 2), T("Tre", 3)));
        }

        [Theory]
        [InlineData("01 - Nemesi - Intro", 1, "Nemesi", "Intro")]
        [InlineData("6 - Der Noir - Another Day", 6, "Der Noir", "Another Day")]
        [InlineData("Otiòp -  La Spada Di Damocle", 2, "Otiop", "La Spada Di Damocle")]
        [InlineData("05-laura-im_so_fucked_up", 0, "L'aura", "Im so fucked up")]
        [InlineData("Nemesi - Live", 1, "Nemesi", null)]
        [InlineData("Muse - Uprising", 1, "Radiohead", null)]
        public void L_artista_ripetuto_nel_titolo_si_toglie(string title, int number, string artist, string? clean) => Assert.Equal(clean, Title(T(title, number, artist)));

        [Fact]
        public void Se_i_titoli_dell_album_sono_nomi_di_file_lo_sono_anche_dal_dieci_in_poi()
        {
            var album = new[] { "02-laura-one", "09-laura-im_with_you", "01-laura-le_vent", "11-laura-hey_hey", "12-laura-the_doors" }.Select(t => T(t, artist: "L'aura")).ToArray();
            Assert.Equal("1 Le vent, 2 One, 9 Im with you, 11 Hey hey, 12 The doors", string.Join(", ", Find(UntidyKind.Title, album).Select(i => (i.Edits.Single().Edit.Number, i.After)).OrderBy(i => i.Number).Select(i => i.Number + " " + i.After)));
            Assert.Null(Title(T("99 - Red Balloons"))); // da solo può essere il titolo
            var spaced = new[] { T("01 Uno", 1), T("02 Due", 2), T("03 Tre", 3), T("10 sale", 10), T("11 vipere"), T("50 Million Year Trip", 5) };
            Assert.Equal(new[] { "Due", "Tre", "Uno", "sale", "vipere" }, Find(UntidyKind.Title, spaced).Select(i => i.After).OrderBy(t => t, StringComparer.Ordinal));
        }

        [Fact]
        public void Il_nome_del_file_dice_che_cos_e_il_numero()
        {
            var kyuss = new[] { T("Thumb", 1, file: "01 Thumb"), T("Green Machine", 2, file: "02 Green Machine"), T("800", 9, file: "09 800"), T("14 Yeah", 14, file: "14 Yeah") };
            Assert.Equal("Yeah", Find(UntidyKind.Title, kyuss).Single().After); // gli altri file cominciano col loro numero: anche questo
            Assert.Null(Title(T("14 Years", 14, file: "14 - 14 Years")));
            Assert.Equal("thats all", Title(T("13 - thats all", file: "michael buble - 13 - thats all")));
        }

        [Fact]
        public void Un_numero_che_fa_parte_del_titolo_resta_anche_se_e_quello_della_traccia()
        {
            Assert.Null(Title(T("7 Rings", 7, file: "7 Rings")));
            Assert.Null(Title(T("4 Minutes", 4, file: "4 Minutes (feat. Justin Timberlake)")));
            Assert.Empty(Find(UntidyKind.Title, T("The Hollow", 1, file: "The Hollow"), T("Magdalena", 2, file: "Magdalena"), T("3 Libras", 3, file: "3 Libras")));
            Assert.Empty(Find(UntidyKind.Title, T("The Hollow", 1, file: "01 The Hollow"), T("Magdalena", 2, file: "02 Magdalena"), T("3 Libras", 3, file: "3 Libras"))); // il suo sarebbe "03"
        }

        [Fact]
        public void L_artista_che_manca_si_prende_dal_titolo_se_la_libreria_lo_conosce()
        {
            var found = Find(UntidyKind.Title, T("Il mio nome", artist: "Francesco Renga"), T("09 - francesco renga - Paura", 9, ""), T("Vento - Paura", 3, "")).Single();
            Assert.Equal("Paura", found.After);
            Assert.Equal("Francesco Renga", found.Edits.Single().Edit.Artist);
        }

        [Fact]
        public void Un_artista_scritto_in_piu_modi_ne_prende_uno()
        {
            var tracks = Enumerable.Range(0, 5).Select(i => T("a" + i, artist: "Queens of the Stone Age"))
                .Concat(Enumerable.Range(0, 2).Select(i => T("b" + i, artist: "Queens Of The Stone Age")))
                .Concat(Enumerable.Range(0, 11).Select(i => T("c" + i, artist: "the streets")))
                .Concat(Enumerable.Range(0, 7).Select(i => T("d" + i, artist: "The Streets")))
                .Concat(new[] { T("e", artist: "L'aura"), T("f", artist: "Laura"), T("g", artist: "Nadàr Solo"), T("h", artist: "Nadàr Solo") })
                .Concat(Enumerable.Range(0, 3).Select(i => T("i" + i, artist: "Nadar Solo"))).ToArray();
            tracks[0].AlbumArtist = "queens of the stone age";
            var found = Find(UntidyKind.Artist, tracks).ToDictionary(i => i.Before, i => (i.After, i.Edits.Count));
            Assert.Equal(4, found.Count);
            Assert.Equal(("Queens of the Stone Age", 2), found["Queens Of The Stone Age"]);
            Assert.Equal(("Queens of the Stone Age", 1), found["queens of the stone age"]);
            Assert.Equal(("The Streets", 11), found["the streets"]); // tutto minuscolo vale la metà
            Assert.Equal(("Nadàr Solo", 3), found["Nadar Solo"]); // gli accenti si perdono, non si aggiungono
            var albumArtist = Find(UntidyKind.Artist, tracks).Single(i => i.Before == "queens of the stone age").Edits.Single().Edit;
            Assert.Equal((null, "Queens of the Stone Age"), (albumArtist.Artist, albumArtist.AlbumArtist));
        }

        [Fact]
        public void I_nomi_fatti_solo_di_segni_non_sono_tutti_lo_stesso()
        {
            Assert.Empty(Find(UntidyKind.Artist, T("Must Be the Moon", artist: "!!!"), T("Hello, Is This Thing On?", artist: "!!!"), T("Trapped Under Ice Floes", artist: "+/-"), T("This Is a Trick", artist: "†††")));
            Assert.Equal("!!!", Find(UntidyKind.Artist, T("a", artist: "!!!"), T("b", artist: "!!!"), T("c", artist: "! ! !")).SingleOrDefault()?.After ?? "!!!");
            Assert.Empty(Find(UntidyKind.Album, T("a", 1, album: "()"), T("b", 2, album: "÷")));
        }

        [Fact]
        public void Un_album_scritto_in_piu_modi_nella_stessa_cartella_ne_prende_uno()
        {
            Track[] Folder(string folder, params (string Album, int Count)[] forms) => forms.SelectMany(f => Enumerable.Range(0, f.Count).Select(i => T("t" + i, album: f.Album, folder: @"C:\M\" + folder))).ToArray();
            string One(params (string, int)[] forms) => string.Join("; ", Find(UntidyKind.Album, Folder("x", forms)).Select(i => i.Before + " > " + i.After + " " + i.Edits.Count));
            Assert.Equal("In utero > In Utero 1", One(("In Utero", 11), ("In utero", 1)));
            Assert.Equal("Boys for Pele (Deluxe Edition) > Boys for Pele 1", One(("Boys for Pele", 18), ("Boys for Pele (Deluxe Edition)", 1)));
            Assert.Equal("Heroes > \"Heroes\" 1", One(("\"Heroes\"", 9), ("Heroes", 1)));
            Assert.Equal("The Blues Brothers > Blues Brothers 2", One(("Blues Brothers", 9), ("The Blues Brothers", 2)));
            Assert.Equal("", One(("Vol. 9 & 10 (IX - I See You Hearin' Me)", 6), ("Vol. 9 & 10 (X - I Heart Disco)", 8))); // sono due metà, non due modi
            Assert.Equal("", One(("Live", 5), ("Demo", 5)));
            Assert.Empty(Find(UntidyKind.Album, Folder("uno", ("In Utero", 5)).Concat(Folder("due", ("In utero", 5))).ToArray())); // cartelle diverse: può essere un'altra edizione
        }

        [Fact]
        public void Il_disco_scritto_nel_nome_dell_album_va_al_suo_posto()
        {
            var found = Find(UntidyKind.Album, T("a", album: "Una donna, una storia (CD1)"), T("b", album: "Una donna, una storia (CD 2)"), T("c", album: "Una donna, una storia", disc: 1), T("d", album: "Mellon Collie [Disc 2]", folder: @"C:\M\Altro"));
            Assert.Equal(3, found.Count);
            Assert.Equal(new[] { ("Mellon Collie", (int?)2), ("Una donna, una storia", 1), ("Una donna, una storia", 2) }, found.Select(i => (i.After, i.Edits.Single().Edit.Disc)).OrderBy(i => i));
            var twice = Find(UntidyKind.Album, Enumerable.Range(0, 18).Select(i => T("t" + i, album: "The Singles 86>98")).Append(T("u", album: "Singles 86-98 (CD2)")).ToArray()).Single();
            Assert.Equal(("The Singles 86>98", 2), (twice.After, twice.Edits.Single().Edit.Disc));
        }

        [Fact]
        public void Il_nome_dell_edizione_si_toglie_dall_album_ma_Remasters_e_un_titolo()
        {
            Assert.Equal("Spiderland", Find(UntidyKind.Album, T("a", album: "Spiderland (2014 Remastered Edition)")).Single().After);
            Assert.Empty(Find(UntidyKind.Album, T("a", album: "Remasters")));
        }

        [Fact]
        public void I_generi_si_scrivono_in_un_modo_solo_e_quelli_che_non_dicono_niente_si_tolgono()
        {
            var tracks = new List<Track>();
            void Add(string genre, int count) => tracks.AddRange(Enumerable.Range(0, count).Select(i => T("t", genre: genre)));
            Add("Alternative Rock", 5); Add("Alt. Rock", 3); Add("AlternRock", 1); Add("Rock", 9); Add("rock", 1); Add("Other", 4); Add("Sconosciuto", 2); Add("Screamo ,  Punk", 2); Add("Psychadelic Rock", 2); Add("(129)", 1); Add("Folk/rock", 3); Add("Dark Wave,  Punk", 2); Add("Darkwave", 6);
            var found = Find(UntidyKind.Genre, tracks.ToArray()).ToDictionary(i => i.Before, i => i.After);
            Assert.Equal(10, found.Count);
            Assert.Equal(("Alternative Rock", "Alternative Rock", "Rock"), (found["Alt. Rock"], found["AlternRock"], found["rock"]));
            Assert.Equal(("Folk/Rock", "Darkwave, Punk"), (found["Folk/rock"], found["Dark Wave,  Punk"])); // anche dentro un elenco
            Assert.Equal(("", "", "Screamo, Punk"), (found["Other"], found["Sconosciuto"], found["Screamo ,  Punk"]));
            Assert.Equal(("Psychedelic Rock", "Hardcore"), (found["Psychadelic Rock"], found["(129)"]));
        }

        /// <summary>Una cartella: di ogni file il numero nel nome (zero se non c'è), quello nell'etichetta e l'album.</summary>
        private static Track[] Disc(string folder, params (int File, int Tag, string Album)[] files) =>
            files.Select((f, i) => T("Canzone " + (char)('a' + i), f.Tag, album: f.Album, file: (f.File > 0 ? f.File.ToString("00") + " - " : "") + "Canzone " + (char)('a' + i), folder: @"C:\M\" + folder)).ToArray();

        private static string Show(IEnumerable<UntidyItem> items) => string.Join("; ", items.Select(i => i.Before + " > " + i.After + ": " + string.Join(", ", i.Edits.Select(e => e.Track.FileName.Substring(0, 2) + "=" + e.Edit.Number))));

        [Fact]
        public void Un_brano_con_l_album_di_un_altro_disco_torna_con_gli_altri()
        {
            var awake = Disc("Dream Theater - Awake", (1, 1, "Awake"), (2, 2, "Awake"), (3, 3, "Awake"), (4, 5, "Gaze Into the Prism"), (5, 5, "The Rudess Experiment"), (6, 7, "Awake Demos 1994"), (7, 7, "Awake"), (8, 8, "Awake"));
            foreach (var track in awake.Where(t => t.Album == "Awake")) { track.Year = 1994; track.AlbumArtist = "Dream Theater"; track.Disc = 1; }
            awake[3].Year = 2003; awake[3].AlbumArtist = "Various Artists"; awake[3].Disc = 2;
            var item = Find(UntidyKind.Album, awake).Single();
            Assert.Equal("Awake Demos 1994 e altri 2 > Awake: 04=4, 05=, 06=6", Show(new[] { item }));
            Assert.Equal("Nella stessa cartella 5 brani sono di questo album", item.Why);
            var edit = item.Edits[0].Edit;
            Assert.Equal(("Awake", 1994, "Dream Theater", 1), (edit.Album, edit.Year, edit.AlbumArtist, edit.Disc));
        }

        [Fact]
        public void Il_nome_della_cartella_vale_piu_della_maggioranza()
        {
            var folder = Disc(@"Discografia\(1970) Emozioni", (1, 3, "I singoli 1966-1972"), (2, 1, "I singoli 1966-1972"), (3, 3, "I singoli 1966-1972"), (4, 13, "I singoli 1966-1972"), (5, 5, "Emozioni"), (6, 6, "Emozioni"), (7, 11, "Lucio Battisti"));
            var item = Find(UntidyKind.Album, folder).Single();
            Assert.Equal("I singoli 1966-1972 e altri 1 > Emozioni: 01=1, 02=2, 03=, 04=4, 07=7", Show(new[] { item }));
            Assert.Equal("È il nome della cartella", item.Why);
            var live = Disc("King Crimson & Tool - Live In San Diego, August 8th 2001", (0, 1, "Live In San Diego, August 15th 2000"), (0, 4, "Live In San Diego, August 15th 2000"), (0, 7, "Live In San Diego, August 15th 2000"), (0, 1, "Live In San Diego, August 8th 2001"), (0, 2, "Live In San Diego, August 8th 2001"));
            Assert.Equal("Live In San Diego, August 8th 2001", Find(UntidyKind.Album, live).Single().After); // il nome più vicino, non il più usato
            var renga = Disc("Francesco Renga 2001", (1, 1, "Francesco Renga"), (2, 2, "Francesco Renga"), (3, 3, "Francesco Renga"), (4, 1, "Francesco Renga 2001"), (5, 1, "Francesco Renga 2001"));
            foreach (var track in renga) track.Artist = "Francesco Renga";
            Assert.Equal("Francesco Renga", Find(UntidyKind.Album, renga).Single().After); // un anno non è un nome
            // La cartella dice "El Diablo", le etichette tutt'altro: chi ha ragione non si sa.
            Assert.Empty(Find(UntidyKind.Album, Disc("(1990) El Diablo", (1, 1, "Viva Litfiba"), (2, 2, "Viva Litfiba"), (3, 10, "Viva Litfiba"), (4, 7, "Viva Litfiba"), (5, 7, "Viva Litfiba due"), (6, 3, "Viva Litfiba due"))));
        }

        [Fact]
        public void Dove_i_dischi_sono_davvero_piu_d_uno_non_si_tocca_niente()
        {
            Assert.Empty(Find(UntidyKind.Album, Disc("Klimt 1918 - Sentimentale Jugend", (1, 1, "Jugend"), (2, 2, "Jugend"), (3, 3, "Jugend"), (1, 1, "Sentimentale"), (2, 2, "Sentimentale")))); // due numerazioni
            var all = Disc("Ligabue", (0, 1, "Giro d'Italia"), (0, 2, "Giro d'Italia"), (0, 3, "Giro d'Italia"), (0, 4, "Miss Mondo"), (0, 5, "Buon compleanno Elvis"), (0, 1, "Ligabue"), (0, 2, "Ligabue"));
            foreach (var track in all) track.Artist = "Ligabue";
            Assert.Empty(Find(UntidyKind.Album, all)); // la cartella dell'artista, non dell'album che si chiama come lui
            Assert.Empty(Find(UntidyKind.Album, Disc("Doppio EP", (1, 1, "Uno"), (2, 2, "Uno"), (3, 3, "Uno"), (4, 4, "Uno"), (5, 5, "Uno"), (6, 6, "Uno"), (7, 7, "Uno"), (8, 8, "Uno"), (9, 9, "Uno"), (10, 1, "Due"), (11, 2, "Due"), (12, 3, "Due")))); // il secondo ricomincia da uno
            var film = Disc("Mamma Mia! The Movie", (1, 1, "Mamma Mia!"), (2, 2, "Mamma Mia!"), (3, 3, "Mamma Mia!"), (4, 4, "Mamma Mia!"), (5, 11, "Gold"));
            film[4].Artist = "ABBA";
            Assert.Empty(Find(UntidyKind.Album, film)); // aggiunta a mano, di un altro artista
        }

        [Fact]
        public void L_album_che_manca_si_prende_dai_vicini()
        {
            var folder = Disc("Nadàr Solo - Fame", (1, 1, "Fame"), (2, 2, "Fame"), (3, 3, ""), (4, 4, "Fame"), (5, 5, "Unknown Album"));
            Assert.Equal("senza album > Fame: 03=, 05=", Show(Find(UntidyKind.Album, folder)));
        }

        [Fact]
        public void A_chi_non_ha_album_si_aggiunge_solo_cio_che_manca()
        {
            var folder = Disc("Nadàr Solo - Fame", (1, 1, "Fame"), (2, 2, "Fame"), (3, 9, ""), (4, 4, "Fame"), (5, 0, ""));
            foreach (var track in folder) track.Year = 2009;
            folder[2].Year = 2007; folder[2].Disc = 2; folder[4].Year = 0;
            var edits = Find(UntidyKind.Album, folder).Single().Edits.Select(e => e.Edit).ToList();
            Assert.Equal(("Fame", null, null, null), (edits[0].Album, edits[0].Year, edits[0].Number, edits[0].Disc)); // i suoi dati li ha già
            Assert.Equal(("Fame", 2009, 5), (edits[1].Album, edits[1].Year, edits[1].Number));
        }

        [Fact]
        public void Le_canzoni_sciolte_di_una_cartella_non_diventano_una_raccolta()
        {
            Track Loose(string file, string title, string artist, string album, int number) { var t = T(title, number, artist, album, file, @"C:\M\Estate Italiana"); t.Year = album.Length > 0 ? 2010 : 1984; return t; }
            var mixed = new[] { Loose("Uno", "Uno", "Tizio", "Estate Italiana", 0), Loose("Due", "Due", "Caio", "Estate Italiana", 0), Loose("Vasco - Vita", "Vita", "Vasco", "", 7), Loose("Mina - Parole", "Parole", "Mina", "", 3), Loose("Dalla - Caruso", "Caruso", "Dalla", "", 5) };
            Assert.Empty(Find(UntidyKind.Album, mixed));
            // Se però i file sono numerati, ognuno ha il suo posto nella raccolta.
            var numbered = new[] { Loose("01 - Uno", "Uno", "Tizio", "Estate Italiana", 1), Loose("02 - Due", "Due", "Caio", "Estate Italiana", 2), Loose("03 - Vita", "Vita", "Vasco", "", 0), Loose("04 - Parole", "Parole", "Mina", "Estate Italiana", 4) };
            var edit = Find(UntidyKind.Album, numbered).Single().Edits.Single().Edit;
            Assert.Equal(("Estate Italiana", 3, null), (edit.Album, edit.Number, edit.Year));
            // Un ospite senza album nella cartella di qualcun altro, senza numeri, resta sciolto.
            var guest = Disc("Nadàr Solo - Fame", (0, 1, "Fame"), (0, 2, "Fame"), (0, 3, "Fame"), (0, 0, ""));
            guest[3].Artist = "Un altro";
            Assert.Empty(Find(UntidyKind.Album, guest));
            guest[3].Artist = ""; // non si sa di chi è: vale il nome della cartella
            Assert.Equal("Fame", Find(UntidyKind.Album, guest).Single().After);
        }

        [Theory]
        [InlineData("The Fragile (Right) (1999)", "The Fragile", "Nine Inch Nails", true)]
        [InlineData("Diary of Dreams - Elegies in Darkness", "Elegies in Darkness (Deluxe Edition)", "Diary of Dreams", true)]
        [InlineData("Slipknot - Slipknot (10th Anniversary Edition)", "Slipknot", "Slipknot", true)]
        [InlineData("(1969) Lucio Battisti", "Lucio Battisti", "Lucio Battisti", true)]
        [InlineData("Sigur Ros - Takk... [FLAC]", "Takk…", "Sigur Rós", true)]
        [InlineData("1989", "1989", "Taylor Swift", true)]
        [InlineData("Muse", "Absolution", "Muse", false)] // la cartella dell'artista
        [InlineData("Scaricati", "Absolution", "Muse", false)]
        [InlineData("Le mie canzoni dell'estate 2005", "Estate", "Bruno Martino", false)]
        [InlineData("Live a casa di Marco", "Live", "Muse", false)]
        [InlineData("Muse", "", "Muse", false)]
        public void Si_capisce_se_una_cartella_porta_il_nome_dell_album(string folder, string album, string artist, bool expected) => Assert.Equal(expected, FolderAlbum.IsNamedAfter(folder, T("x", 1, artist, album)));

        [Fact]
        public void I_numeri_mancanti_o_ripetuti_si_leggono_dai_nomi_dei_file()
        {
            var item = Find(UntidyKind.Number, Disc("Creed - Weathered", (1, 1, "Weathered"), (2, 2, "Weathered"), (3, 3, "Weathered"), (4, 1, "Weathered"), (5, 0, "Weathered"))).Single();
            Assert.Equal("04=4, 05=5", Show(new[] { item }).Split(':')[1].Trim());
            Assert.Equal(("Numeri di «Weathered»", "Da 1 a 5"), (item.Before, item.After));

            Assert.Empty(Find(UntidyKind.Number, Disc("x", (1, 1, "A"), (2, 2, "A"), (3, 3, "A"), (4, 4, "A"))));  // a posto
            Assert.Empty(Find(UntidyKind.Number, Disc("x", (1, 2, "A"), (2, 1, "A"), (3, 4, "A"), (4, 3, "A"))));  // un'altra edizione, ma completa
            Assert.Empty(Find(UntidyKind.Number, Disc("x", (0, 0, "A"), (0, 0, "A"), (0, 0, "A"), (0, 0, "A"))));  // nessuno lo sa
            Assert.Empty(Find(UntidyKind.Number, Disc("x", (5, 1, "A"), (6, 2, "A"), (7, 3, "A"), (8, 0, "A")).Concat(Disc("x", (1, 1, "B"), (2, 2, "B"), (3, 3, "B"), (4, 4, "B"))).ToArray())); // il secondo album di una cartella ha la sua numerazione
            var two = Disc("x", (1, 1, "A"), (2, 2, "A"), (3, 1, "A"), (4, 2, "A"));
            two[2].Disc = two[3].Disc = 2; two[0].Disc = two[1].Disc = 1;
            Assert.Empty(Find(UntidyKind.Number, two)); // due dischi in una cartella
        }

        [Fact]
        public void Un_numero_di_un_altro_disco_torna_in_fila()
        {
            var folder = Disc("Nine Inch Nails - Fragile", (1, 1, "Fragile"), (2, 2, "Fragile"), (3, 3, "Fragile"), (4, 4, "Fragile"));
            folder[1].Disc = 2; folder[1].Number = 14;
            var edit = Find(UntidyKind.Number, folder).Single().Edits.Single().Edit;
            Assert.Equal((2, 0), (edit.Number, edit.Disc));
            var bare = Enumerable.Range(1, 12).Select(i => T("Canzone", 0, file: i.ToString("00") + " Canzone")).ToArray(); // "12 Canzone": è la traccia, perché un numero ce l'hanno tutti
            Assert.Equal(Enumerable.Range(1, 12).Cast<int?>(), Find(UntidyKind.Number, bare).Single().Edits.Select(e => e.Edit.Number));
        }

        [Fact]
        public void Dei_file_non_letti_non_si_dice_niente()
        {
            var track = T("01 - Titolo", 1);
            track.TagsRead = false;
            Assert.Empty(Untidy.Find(new[] { track }));
        }

        [Fact]
        public void Due_correzioni_dello_stesso_brano_diventano_una_sola_scrittura()
        {
            var merged = new TagEdit { Title = "A", Number = 2 }.With(new TagEdit { Album = "B", Number = 9, Disc = 1 });
            Assert.Equal(("A", "B", 2, 1), (merged.Title, merged.Album, merged.Number, merged.Disc));
        }

        [Fact]
        [Trait("Gruppo", "tempi")]
        public void Diecimila_brani_si_controllano_in_fretta()
        {
            var tracks = Enumerable.Range(0, 10000).Select(i => T("Canzone numero " + i, i % 14, "Artista " + i % 400, "Album " + i % 700, folder: @"C:\M\" + i % 700, genre: i % 3 == 0 ? "Rock" : "Pop/Rock")).ToList();
            double cost = Signal.Best(4, 300, () => Untidy.Find(tracks));
            Assert.True(cost < 300, cost + " ms");
        }
    }

    public class PlaceholderTests
    {
        [Theory]
        [InlineData("")]
        [InlineData("-")]
        [InlineData("?")]
        [InlineData("Unknown")]
        [InlineData("Track 3")]
        [InlineData("Track  03")]
        [InlineData("Traccia 12")]
        [InlineData("Audio Track 01")]
        public void Questi_titoli_valgono_come_vuoti(string title) => Assert.True(Placeholder.IsTitle(title));

        [Theory]
        [InlineData("1979")]
        [InlineData("Untitled")]
        [InlineData("Senza Titolo")]
        [InlineData("!!!")]
        [InlineData("Track of the Cat")]
        [InlineData("Titolo di coda")]
        public void Questi_no(string title) => Assert.False(Placeholder.IsTitle(title));

        [Fact]
        public void Artista_e_album_sconosciuti_mancano_e_si_cercano()
        {
            var track = new Track(@"C:\M\Nirvana - Lithium.mp3") { Title = "Track 5", Artist = "Artista sconosciuto", Album = "Unknown Album", Genre = "Other", TagsRead = true, DurationMs = 257000 };
            Assert.Equal(Gap.Title | Gap.Artist | Gap.Album | Gap.Cover | Gap.Year, Gaps.Of(track)); // il genere c'è, anche se non dice niente: di quello si occupa «Scritti male»
            var wanted = Wanted.From(track);
            Assert.Equal(("Lithium", "Nirvana", ""), (wanted.Title, wanted.Artist, wanted.Album));
            var edit = new Candidate { Title = "Lithium", Artist = "Nirvana", Album = "Nevermind", Genre = "Grunge", Year = 1991, Number = 5 }.Fill(track);
            Assert.Equal(("Lithium", "Nirvana", "Nevermind", "Grunge", 1991, 5), (edit.Title, edit.Artist, edit.Album, edit.Genre, edit.Year, edit.Number));
            Assert.False(Placeholder.IsAlbum("Untitled"));
            Assert.False(Placeholder.IsArtist("Vari"));
        }
    }
}
