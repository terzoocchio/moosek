using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Moosek.Library;
using Moosek.Playback;
using Moosek.Tags;
using Xunit;

namespace Moosek.Tests
{
    public class DuplicatesTests
    {
        private static Track T(string path, string title, int number = 0, int seconds = 200, int kbps = 192, string artist = "Muse", string album = "Absolution", int year = 0) =>
            new Track(@"C:\M\" + path) { Title = title, Number = number, Artist = artist, Album = album, Year = year, DurationMs = seconds * 1000, Size = kbps * 125L * seconds, TagsRead = true };

        private static string Show(IEnumerable<DuplicateSet> sets) => string.Join("; ", sets.Select(s => s.Drop.Substring(5) + " > " + s.Keep.Substring(5) + " " + s.Pairs.Count + (s.Rest > 0 ? "+" + s.Rest : "")));

        [Fact]
        public void Due_cartelle_con_lo_stesso_album_sono_una_sola_decisione()
        {
            var tracks = Enumerable.Range(1, 12).SelectMany(i => new[] { T($@"Muse\Absolution\{i:00}.mp3", "Canzone " + i, i, 200 + i), T($@"Varie\Muse\{i}.mp3", "Canzone " + i, i, 200 + i) }).Append(T(@"Varie\Muse\13.mp3", "Bonus", 13)).ToList();
            Assert.Equal(@"Muse\Absolution > Varie\Muse 12", Show(Duplicates.Find(tracks))); // resta la cartella con un brano in più
            var turned = Duplicates.Find(tracks).Single().Turned();
            Assert.Equal((@"C:\M\Muse\Absolution", 12), (turned.Keep, turned.Pairs.Count));
        }

        [Fact]
        public void Resta_la_copia_migliore()
        {
            Assert.Equal(@"a > b 1", Show(Duplicates.Find(new[] { T(@"a\x.mp3", "Time", kbps: 320), T(@"b\x.flac", "Time", kbps: 800) }))); // senza perdita
            Assert.Equal(@"b > a 1", Show(Duplicates.Find(new[] { T(@"a\x.mp3", "Time", kbps: 256), T(@"b\x.mp3", "Time", kbps: 128) })));
            Assert.Equal(@"a > b 1", Show(Duplicates.Find(new[] { T(@"a\x.mp3", "Time"), T(@"b\x.mp3", "Time", year: 2003) }))); // dati più completi
            Assert.Equal(@"Muse (1) > Muse vecchi 1", Show(Duplicates.Find(new[] { T(@"Muse (1)\x.mp3", "Time"), T(@"Muse vecchi\x.mp3", "Time") })));
            Assert.Equal(@"a > a 1", Show(Duplicates.Find(new[] { T(@"a\Time (1).mp3", "Time"), T(@"a\Time.mp3", "Time") })));
            Assert.Equal(@"C:\M\a\Time (1).mp3", Duplicates.Find(new[] { T(@"a\Time (1).mp3", "Time"), T(@"a\Time.mp3", "Time") }).Single().Pairs.Single().Drop.Path);
        }

        [Fact]
        public void Le_edizioni_dello_stesso_disco_si_riconoscono()
        {
            Assert.Single(Duplicates.Find(new[] { T(@"a\x.mp3", "Panic", album: "The World Won't Listen"), T(@"b\x.mp3", "Panic (2011 Remaster)", album: "The World Won’t Listen (Remastered)") }));
            Assert.Single(Duplicates.Find(new[] { T(@"a\x.mp3", "Time"), T(@"b\x.mp3", "Time", album: "") })); // un brano sciolto
        }

        [Fact]
        public void Queste_non_sono_doppioni()
        {
            Assert.Empty(Duplicates.Find(new[] { T(@"a\x.mp3", "Time"), T(@"b\x.mp3", "Time", album: "Hullabaloo") })); // un altro disco
            Assert.Empty(Duplicates.Find(new[] { T(@"a\x.mp3", "Time"), T(@"b\x.mp3", "Time", seconds: 260) }));       // un'altra versione
            Assert.Empty(Duplicates.Find(new[] { T(@"a\1.mp3", "Interlude", 1, 30), T(@"a\7.mp3", "Interlude", 7, 30) }));
            Assert.Empty(Duplicates.Find(new[] { T(@"a\1.mp3", "Intro", artist: "Artista sconosciuto"), T(@"b\1.mp3", "Intro", artist: "Artista sconosciuto") }));
            Assert.Empty(Duplicates.Find(new[] { T(@"a\1.mp3", "Track 1"), T(@"b\1.mp3", "Track 1") }));
        }

        [Fact]
        public void Con_tre_copie_ne_resta_una()
        {
            var sets = Duplicates.Find(new[] { T(@"a\x.mp3", "Time"), T(@"b\x.flac", "Time", kbps: 900), T(@"c\x.mp3", "Time", kbps: 320) });
            Assert.Equal("a > b 1; c > b 1", Show(sets));
        }

        [Fact]
        public void Una_raccolta_fatta_di_brani_di_altri_dischi_non_e_una_copia()
        {
            // Tre brani della raccolta portano il nome dell'album da cui vengono: togliendoli, resterebbe zoppa.
            var album = Enumerable.Range(1, 12).Select(i => T($@"1987\{i:00}.mp3", "Canzone " + i, i, 200 + i));
            var best = Enumerable.Range(1, 12).Select(i => T($@"1995\{i:00}.mp3", "Canzone " + (i < 4 ? i : 50 + i), i, 200 + i, album: i < 4 ? "Absolution" : "Altro " + i));
            Assert.Empty(Duplicates.Find(album.Concat(best).ToList()));
        }

        [Fact]
        public void Un_disco_completo_non_si_divide_per_qualche_brano_migliore()
        {
            IEnumerable<Track> Folder(string name, int count, int kbps) => Enumerable.Range(1, count).Select(i => T($@"{name}\{i:00}.mp3", "Canzone " + i, i, 200 + i, kbps));
            Assert.Equal("Boys 1996 > Boys 6", Show(Duplicates.Find(Folder("Boys", 18, 166).Concat(Folder("Boys 1996", 6, 198)).ToList())));
            Assert.Equal("Boys > Boys 1996 17+1", Show(Duplicates.Find(Folder("Boys", 18, 128).Concat(Folder("Boys 1996", 17, 320)).ToList()))); // manca solo un'aggiunta: conta la qualità
            Assert.Equal(1, Duplicates.Find(Folder("Boys", 18, 166).Concat(Folder("Boys 1996", 6, 198)).ToList()).Single().Turned().Rest / 12); // al contrario ne resterebbero dodici
        }

        [Fact]
        public void Lo_stesso_disco_scritto_in_due_modi_resta_una_decisione_sola()
        {
            IEnumerable<Track> Folder(string name, int kbps, int other) => Enumerable.Range(1, 15).Select(i => T($@"{name}\{i:00}.mp3", "Canzone " + i, i, 200 + i, i > 13 ? other : kbps, album: i > 13 ? "Absolution, Volume 1" : "Absolution"));
            Assert.Equal("a > b 15", Show(Duplicates.Find(Folder("a", 192, 256).Concat(Folder("b", 256, 192)).ToList())));
        }

        [Fact]
        public void Due_dischi_con_lo_stesso_intermezzo_non_sono_doppioni()
        {
            Assert.Empty(Duplicates.Find(new[] { T(@"a\CD1\01 - Intro.mp3", "Intro", 1, 30), T(@"a\CD2\01 - Intro.mp3", "Intro", 1, 30) }));
            // Lo stesso titolo, sciolto, non fa da ponte fra due dischi diversi.
            Assert.Equal("c > a 1", Show(Duplicates.Find(new[] { T(@"a\x.mp3", "Time"), T(@"b\x.mp3", "Time", album: "Hullabaloo"), T(@"c\x.mp3", "Time", album: "", kbps: 128) }).Take(1)));
        }

        [Fact]
        [Trait("Gruppo", "tempi")]
        public void Diecimila_brani_si_confrontano_in_fretta()
        {
            var tracks = Enumerable.Range(0, 10000).Select(i => T($@"d{i / 12}\{i}.mp3", "Canzone " + i % 7000, i % 12 + 1, 180 + i % 90, artist: "Artista " + i % 7000 / 24, album: "Album " + i % 7000 / 12)).ToList();
            double cost = Signal.Best(4, 300, () => Duplicates.Find(tracks));
            Assert.True(cost < 300, cost + " ms");
        }
    }

    public class FileNamesTests
    {
        private static Track T(string path, string title, int number = 0, string artist = "Muse", string album = "Absolution", int year = 2003, int disc = 0, string albumArtist = "") =>
            new Track(@"C:\M\" + path) { Title = title, Number = number, Artist = artist, Album = album, Year = year, Disc = disc, AlbumArtist = albumArtist, TagsRead = true };

        private static string[] Plan(bool folders, params Track[] tracks) =>
            FileNames.Plan(Catalog.Build(tracks), tracks, new[] { @"C:\M" }, folders).Groups.SelectMany(g => g.Moves).Select(m => m.To.Substring(5)).ToArray();

        [Fact]
        public void Il_nome_viene_dalle_etichette()
        {
            var track = T(@"varie\time is running out.mp3", "Time Is Running Out", 3);
            Assert.Equal(new[] { @"Muse\Absolution (2003)\03 - Time Is Running Out.mp3" }, Plan(true, track));
            Assert.Equal(new[] { @"varie\03 - Time Is Running Out.mp3" }, Plan(false, track));
            Assert.Empty(Plan(true, T(@"Muse\Absolution (2003)\03 - Time Is Running Out.mp3", "Time Is Running Out", 3)));
            Assert.Equal(new[] { @"Muse\Absolution (2003)\03 - Time Is Running Out.mp3" }, Plan(true, T(@"muse\absolution (2003)\03 - Time Is Running Out.mp3", "Time Is Running Out", 3))); // tutto minuscolo no: si vede che è trascurato
            Assert.Equal(new[] { @"Muse\Absolution\Time.mp3" }, Plan(true, T(@"x\a.mp3", "Time", year: 0)));
        }

        [Fact]
        public void I_dischi_e_le_raccolte_hanno_il_loro_posto()
        {
            Assert.Equal(new[] { @"Muse\Absolution (2003)\CD1\01 - A.mp3", @"Muse\Absolution (2003)\CD2\01 - B.mp3" }, Plan(true, T(@"x\a.mp3", "A", 1, disc: 1), T(@"x\b.mp3", "B", 1, disc: 2)));
            Assert.Equal(new[] { @"Muse\Absolution (2003)\CD1\01 - A.mp3", @"Muse\Absolution (2003)\CD2\01 - B.mp3" }, Plan(true, T(@"x\cd1\a.mp3", "A", 1), T(@"x\cd 2\b.mp3", "B", 1)).OrderBy(p => p)); // lo dice la cartella
            Assert.Equal(new[] { @"x\1-01 - A.mp3", @"x\2-01 - B.mp3" }, Plan(false, T(@"x\a.mp3", "A", 1, disc: 1), T(@"x\b.mp3", "B", 1, disc: 2)));

#if !MAC
            // Il file si chiama già come si deve, ma va nel suo disco: la riga lo dice.
            var tracks = new[] { T(@"Muse\Absolution (2003)\01 - A.mp3", "A", 1, disc: 1), T(@"Muse\Absolution (2003)\01 - B.mp3", "B", 1, disc: 2) };
            var row = new Moosek.UI.NameRow(FileNames.Plan(Catalog.Build(tracks), tracks, new[] { @"C:\M" }, folders: true).Groups.Single(), folder => folder);
            Assert.Equal(("01 - A.mp3", @"CD1\01 - A.mp3"), (row.Title, row.NewTitle));
#endif
            Assert.Equal(new[] { @"Artisti vari\Pop (2003)\01 - A.mp3", @"Artisti vari\Pop (2003)\02 - B.mp3" }, Plan(true, T(@"x\a.mp3", "A", 1, album: "Pop"), T(@"x\b.mp3", "B", 2, "Blur", "Pop")));
            Assert.Empty(Plan(true, T(@"Artisti vari\Pop (2003)\01 - Muse - A.mp3", "A", 1, album: "Pop"), T(@"Artisti vari\Pop (2003)\02 - B.mp3", "B", 2, "Blur", "Pop"))); // in una raccolta il nome può dire anche chi suona
        }

        [Theory]
        [InlineData(@"Sigur Ros\Takk (2005)\01 - Takk....mp3", "Takk...", "Sigur Rós", "Takk...")]
        [InlineData(@"Sigur Rós\Takk... (2005)\01 - Takk.mp3", "Takk...", "Sigur Rós", "Takk...")]
        [InlineData(@"David Bowie\Heroes (2005)\01 - Heroes.mp3", "\"Heroes\"", "David Bowie", "\"Heroes\"")]
        [InlineData(@"ACDC\TNT (2005)\01 - What's Next to the Moon_.mp3", "What's Next to the Moon?", "AC/DC", "T.N.T.")]
        [InlineData(@"AC_DC\T.N.T (2005)\01 - R-A-F.mp3", "R/A/F", "AC/DC", "T.N.T.")]
        [InlineData(@"Death In June\With teeth (2005)\01 - Lest We Forget.mp3", "Lest We Forget", "Death in June", "With Teeth")]
        [InlineData(@"Isis\Celestial (2005)\01 - SGNL01.mp3", "SGNL>01", "Isis", "Celestial")]
        [InlineData(@"Marnero\La malora (2005)\01 - Cosi\u0300 come la morte.mp3", "Così come la morte", "Marnero", "La malora")]
        [InlineData(@"Rammstein\Rosenrot (2005)\01 - B.mp3", "B********", "Rammstein", "Rosenrot")]
        public void Un_nome_che_dice_le_stesse_cose_va_gia_bene(string path, string title, string artist, string album) => Assert.Empty(Plan(true, T(path.Replace("\\u0300", "\u0300"), title, 1, artist, album, 2005)));

        [Theory]
        [InlineData(@"x\01 - time is running out.mp3", "Time Is Running Out")]
        [InlineData(@"x\01 - Time_Is_Running_Out.mp3", "Time Is Running Out")]
        [InlineData(@"x\01 - TimeIsRunningOut.mp3", "Time Is Running Out")]
        [InlineData(@"x\01. Time Is Running Out.mp3", "Time Is Running Out")]
        [InlineData(@"x\1 - Time Is Running Out.mp3", "Time Is Running Out")]
        [InlineData(@"x\01 - Time Is Runing Out.mp3", "Time Is Running Out")]
        [InlineData(@"x\01 - Muse - Time Is Running Out.mp3", "Time Is Running Out")]
        public void Un_nome_scritto_male_invece_no(string path, string title) => Assert.Equal(new[] { @"x\01 - Time Is Running Out.mp3" }, Plan(false, T(path, title, 1)));

        [Fact]
        public void Un_album_va_nella_cartella_che_ha_gia()
        {
            // L'artista ha già la sua cartella, scritta un po' diversa: non se ne apre un'altra.
            Assert.Equal(new[] { @"Death In June\Nada! (1985)\01 - The Honour of Silence.mp3" }, Plan(true,
                T(@"Death In June\Brown Book (1987)\01 - Heilige.mp3", "Heilige", 1, "Death In June", "Brown Book", 1987),
                T(@"scaricati\a.mp3", "The Honour of Silence", 1, "Death in June", "Nada!", 1985)));
            // Una cartella curata va bene anche se l'etichetta grida; e se i brani scrivono l'artista in due modi, basta che uno sia il suo.
            Assert.Empty(Plan(true, T(@"In Tormentata Quiete\Cromagia (2010)\01 - Blu.mp3", "Blu", 1, "IN TORMENTATA QUIETE", "Cromagia", 2010)));
            Assert.Empty(Plan(true, T(@"marlene kuntz\Spore (1999)\01 - A.mp3", "A", 1, "Marlene Kuntz", "Spore", 1999), T(@"marlene kuntz\Senza peso (2003)\01 - B.mp3", "B", 1, "marlene kuntz", "Senza peso", 2003)));
            Assert.Equal(new[] { @"Marlene Kuntz\Spore (1999)\01 - A.mp3", @"Marlene Kuntz\Senza peso (2003)\CD2\01 - B.mp3" }, // il disco è al suo posto, ma la cartella dell'artista cambia per tutti
                Plan(true, T(@"marlene kuntz\Spore (1999)\01 - A.mp3", "A", 1, "Marlene Kuntz", "Spore", 1999, 1), T(@"marlene kuntz\Senza peso (2003)\CD2\01 - B.mp3", "B", 1, "Marlene Kuntz", "Senza peso", 2003, 2)).Reverse());
            // E così l'album: il brano rimasto fuori raggiunge gli altri.
            Assert.Equal(new[] { @"David Bowie\Heroes (1977)\03 - C.mp3" }, Plan(true,
                T(@"David Bowie\Heroes (1977)\01 - A.mp3", "A", 1, "David Bowie", "\"Heroes\"", 1977),
                T(@"David Bowie\Heroes (1977)\02 - B.mp3", "B", 2, "David Bowie", "\"Heroes\"", 1977),
                T(@"scaricati\c.mp3", "C", 3, "David Bowie", "\"Heroes\"", 1977)));
            // Se i brani non sono d'accordo sull'anno, va bene anche quello della cartella.
            Assert.Empty(Plan(true, T(@"Muse\Absolution (2008)\01 - A.mp3", "A", 1, year: 2008), T(@"Muse\Absolution (2008)\02 - B.mp3", "B", 2, year: 2003)));
            Assert.Equal(2, Plan(true, T(@"Muse\Absolution (2009)\01 - A.mp3", "A", 1, year: 2008), T(@"Muse\Absolution (2009)\02 - B.mp3", "B", 2, year: 2003)).Length);
        }

        [Fact]
        public void Il_disco_gia_al_suo_posto_non_si_sposta()
        {
            Assert.Empty(Plan(true, T(@"Muse\Absolution (2003)\01 - A.mp3", "A", 1, disc: 1), T(@"Muse\Absolution (2003)\CD2\01 - B.mp3", "B", 1, disc: 2))); // il primo fuori, il secondo nella sua cartella
            Assert.Empty(Plan(true, T(@"Muse\Absolution (2003)\Disc 2\01 - B.mp3", "B", 1, disc: 2))); // gli altri dischi non ci sono, ma questo resta il secondo
            Assert.Equal(new[] { @"Muse\Absolution (2003)\CD1\01 - A.mp3", @"Muse\Absolution (2003)\CD2\01 - B.mp3" },
                Plan(true, T(@"Muse\Absolution (2003)\1.mp3", "A", 1, disc: 1), T(@"Muse\Absolution (2003)\2.mp3", "B", 1, disc: 2))); // mescolati, no
        }

        [Fact]
        public void Un_titolo_tagliato_non_accorcia_il_nome()
        {
            const string cut = "Balls To The Wall (Pillow Figh"; // trenta lettere, come nelle vecchie etichette
            Assert.Empty(Plan(false, T(@"x\04 - Balls To The Wall (Pillow Fight Mix).mp3", cut, 4)));
            Assert.Equal(new[] { @"x\04 - Balls To The Wall (Pillow Fight Mix).mp3" }, Plan(false, T(@"x\04 Balls To The Wall (Pillow Fight Mix).mp3", cut, 4)));
            string title = "Lizard: " + string.Join(" ", Enumerable.Repeat("Prince Rupert", 12)); // lunghissimo: il file ne dice quanto ci sta
            Assert.Empty(Plan(false, T(@"x\05 - " + title.Replace(":", " -").Substring(0, 150) + ".mp3", title, 5)));
            Assert.Single(Plan(false, T(@"x\05 - Lizard.mp3", title, 5)));
        }

        [Theory]
        [InlineData("AC/DC", "AC-DC")]
        [InlineData("Lest We Forget: The Best Of", "Lest We Forget - The Best Of")]
        [InlineData("What Difference Does It Make?", "What Difference Does It Make")]
        [InlineData("\"Heroes\"", "'Heroes'")]
        [InlineData("The Singles 86>98", "The Singles 86-98")]
        [InlineData("6:00", "6-00")]
        [InlineData("S.P.A.C.E.", "S.P.A.C.E")] // Windows toglie i punti in fondo a una cartella
        [InlineData("...And Justice for All", "...And Justice for All")]
        [InlineData("?", "_")]
        [InlineData("Con", "Con_")]
        [InlineData("Più  in   là", "Più in là")]
        public void I_caratteri_che_Windows_non_ammette_diventano_altro(string text, string name) => Assert.Equal(name, FileNames.Component(text, 100));

        [Fact]
        public void Un_nome_troppo_lungo_si_accorcia()
        {
            string to = Plan(true, T(@"x\a.mp3", new string('a', 300), 1, new string('b', 200), new string('c', 200))).Single();
            Assert.InRange(@"C:\M\".Length + to.Length, 200, 240);
            Assert.EndsWith(".mp3", to);
        }

        [Fact]
        public void Chi_non_ha_i_dati_non_si_sposta()
        {
            Assert.Empty(Plan(true, T(@"x\a.mp3", "A", 1, "Artista sconosciuto", ""), T(@"y\b.mp3", "", 0, "", "")));
            Assert.Equal(new[] { @"x\01 - A.mp3" }, Plan(true, T(@"x\a.mp3", "A", 1, "Artista sconosciuto"))); // l'album c'è, l'artista no: solo il nome del file
            Assert.Equal(new[] { @"Muse\Absolution (2003)\01 - A.mp3", @"Muse\Absolution (2003)\b.mp3" }, Plan(true, T(@"x\a.mp3", "A", 1), T(@"x\b.mp3", ""))); // senza titolo tiene il suo nome, ma resta con gli altri
        }

        [Fact]
        public void Le_canzoni_sciolte_prendono_il_nome_di_chi_le_suona()
        {
            Assert.Equal(new[] { @"varie\Muse - Time.mp3" }, Plan(true, T(@"varie\x.mp3", "Time", album: "")));
            Assert.Empty(Plan(true, T(@"varie\x.mp3", "Time", 4, album: ""))); // ha un numero: è di un album che non si conosce
            Assert.Equal(new[] { @"Muse\Time.mp3" }, Plan(true, T(@"Muse\x.mp3", "Time", album: ""))); // chi suona lo dice già la cartella
            Assert.Empty(Plan(true, T(@"Muse\Muse - Time.mp3", "Time", album: ""), T(@"Muse\Uno.mp3", "Uno", album: "")));
        }

        [Fact]
        public void In_una_cartella_mista_il_nome_dice_anche_chi_suona()
        {
            // "03 - Time" qui non direbbe più di chi è, e il numero è quello di un altro disco.
            var mixed = new[] { T(@"varie\Muse - Time.mp3", "Time", 3), T(@"varie\blur_song 2.mp3", "Song 2", 2, "Blur", "Blur", 1997), T(@"varie\x.mp3", "Creep", 2, "Radiohead", "Pablo Honey", 1993) };
            Assert.Equal(new[] { @"varie\Blur - Song 2.mp3", @"varie\Radiohead - Creep.mp3" }, Plan(false, mixed));
            Assert.Contains(@"Radiohead\Pablo Honey (1993)\02 - Creep.mp3", Plan(true, mixed)); // con le cartelle, ognuno va nel suo album

            // Se i file hanno la loro numerazione, è quella della cartella.
            var numbered = new[] { T(@"Festival\01 - Muse - Time.mp3", "Time", 3), T(@"Festival\02 blur song 2.mp3", "Song 2", 9, "Blur", "Blur", 1997), T(@"Festival\03 - x.mp3", "Creep", 2, "Radiohead", "Pablo Honey", 1993) };
            Assert.Equal(new[] { @"Festival\02 - Blur - Song 2.mp3", @"Festival\03 - Radiohead - Creep.mp3" }, Plan(false, numbered));

            Assert.Empty(Plan(false, T(@"Festival\01 - Time.mp3", "Time", 3), T(@"Festival\02 - Song 2.mp3", "Song 2", 9, "Blur", "Blur", 1997))); // un nome che va già bene resta

            // Un ospite in mezzo a un album non cambia i nomi degli altri.
            Assert.Equal(new[] { @"x\01 - A.mp3", @"x\02 - B.mp3", @"x\Blur - C.mp3" }, Plan(false, T(@"x\a.mp3", "A", 1), T(@"x\b.mp3", "B", 2), T(@"x\c.mp3", "C", 5, "Blur", "Blur", 1997)).OrderBy(p => p));
        }

        private static readonly Track[] Pair = { T(@"x\13 - Intro (2).mp3", "Intro", 13), T(@"x\13 - Intro.mp3", "Intro", 13) };

        [Fact]
        public void Due_file_non_prendono_mai_lo_stesso_nome()
        {
            Assert.Equal(new[] { @"Muse\Absolution (2003)\Intro.mp3", @"Muse\Absolution (2003)\Intro (2).mp3" }, Plan(true, T(@"x\a.mp3", "Intro"), T(@"x\b.mp3", "Intro")).Reverse());
            Assert.Equal(new[] { @"x\Muse - Time (2).mp3" }, Plan(true, T(@"x\b.mp3", "Time", album: ""), T(@"x\Muse - Time.mp3", "Altro", 3, album: "")));
            Assert.Equal(new[] { @"Muse\Absolution (2003)\13 - Intro (2).mp3", @"Muse\Absolution (2003)\13 - Intro.mp3" }, // cambia la cartella, ma ognuno tiene il suo
                FileNames.Plan(Catalog.Build(Pair), Pair, new[] { @"C:\M" }, true).Groups.SelectMany(g => g.Moves).OrderByDescending(m => m.Track.Path.Length).Select(m => m.To.Substring(5)));
        }

        [Fact]
        public void Il_numero_che_c_e_solo_nel_nome_non_si_perde()
        {
            Assert.Equal(new[] { @"x\08 - Brain Damage.mp3" }, Plan(false, T(@"x\8.Brain_Damage.mp3", "Brain Damage")));
            Assert.Equal(new[] { @"x\12 - Rammlied.mp3", @"x\13 - Haifisch.mp3" }, Plan(false, T(@"x\12 Rammlied.mp3", "Rammlied"), T(@"x\13 Haifisch.mp3", "Haifisch"))); // ce l'hanno tutti: è la traccia
            Assert.Equal(new[] { @"x\99 Red Balloons.mp3" }, Plan(false, T(@"x\99 red balloons.mp3", "99 Red Balloons")));
            Assert.Empty(Plan(true, T(@"varie\03 - x.mp3", "Time", album: "")));
        }

        [Fact]
        public void Il_disco_si_scrive_solo_se_ce_n_e_piu_d_uno()
        {
            Assert.Equal(new[] { @"Muse\Absolution (2003)\01 - A.mp3" }, Plan(true, T(@"x\a.mp3", "A", 1, disc: 1)));
            Assert.Equal(new[] { @"x\01 - A.mp3", @"x\02 - B.mp3" }, Plan(false, T(@"x\a.mp3", "A", 1, disc: 1), T(@"x\b.mp3", "B", 2))); // chi non lo dice è con gli altri
            Assert.Equal(new[] { @"Muse\Absolution (2003)\CD1\01 - A.mp3", @"Muse\Absolution (2003)\CD1\02 - B.mp3", @"Muse\Absolution (2003)\CD2\01 - C.mp3" },
                Plan(true, T(@"x\a.mp3", "A", 1, disc: 1), T(@"x\b.mp3", "B", 2), T(@"y\c.mp3", "C", 1, disc: 2)).OrderBy(p => p));
        }

        [Fact]
        public void Le_copie_di_troppo_aspettano_e_non_si_rubano_il_nome()
        {
            var one = T(@"x\01 - Muse - Time.mp3", "Time", 1);
            var two = T(@"x\01 - Time.mp3", "Time", 1);
            var other = T(@"x\b.mp3", "Butterflies", 2);
            var tracks = new[] { one, two, other };
            var plan = FileNames.Plan(Catalog.Build(tracks), tracks, new[] { @"C:\M" }, false, new HashSet<Track> { two }).Groups.SelectMany(g => g.Moves).Select(m => m.To.Substring(5));
            Assert.Equal(new[] { @"x\02 - Butterflies.mp3" }, plan); // il primo prenderebbe il posto dell'altro: prima si sceglie quale tenere
        }

        [Fact]
        public void Una_seconda_copia_dell_album_resta_dov_e()
        {
            var plan = Plan(true, T(@"a\1.mp3", "A", 1), T(@"a\2.mp3", "B", 2), T(@"b\1.mp3", "A", 1));
            Assert.Equal(new[] { @"Muse\Absolution (2003)\01 - A.mp3", @"Muse\Absolution (2003)\02 - B.mp3" }, plan);
            Assert.Equal(3, Plan(true, T(@"a\1.mp3", "A", 1), T(@"a\2.mp3", "B", 2), T(@"b\3.mp3", "C", 3)).Length); // l'altra metà dello stesso album, invece, si unisce
        }

        [Fact]
        public void Un_file_fuori_dalla_libreria_non_si_tocca() => Assert.Empty(FileNames.Plan(Catalog.Build(new[] { T("a.mp3", "A", 1) }), new[] { T("a.mp3", "A", 1) }, new[] { @"D:\Altro" }, true).Groups);
    }

    [Trait("Gruppo", "libreria")]
    public class AudioShapeTests
    {
        [Theory]
        [InlineData("rumore.mp3")]
        [InlineData("rumore.flac")]
        [InlineData("rumore.m4a")]
        [InlineData("rumore.wv")]
        public void Le_etichette_non_cambiano_la_musica(string sample)
        {
            using var temp = new TempFolder();
            string one = Signal.Copy(sample, temp.Path), two = temp.File("altra" + Path.GetExtension(sample));
            File.Copy(one, two);
            TagWriter.Write(two, new TagEdit { Title = "Un titolo lungo", Artist = "Qualcuno", Lyrics = new string('x', 9000) });
            Assert.True(AudioShape.IsSameMusic(one, two, whole: false));
            Assert.True(AudioShape.IsSameMusic(one, two, whole: true));
            var bytes = File.ReadAllBytes(two);
            bytes[bytes.Length * 3 / 5] ^= 0xFF; // un byte solo, in mezzo all'audio
            File.WriteAllBytes(two, bytes);
            Assert.False(AudioShape.IsSameMusic(one, two, whole: true));
        }

        [Fact]
        public void Dove_le_etichette_stanno_in_mezzo_vale_solo_il_file_intero()
        {
            using var temp = new TempFolder();
            string one = Signal.Copy("rumore.ogg", temp.Path), two = temp.File("altra.ogg");
            File.Copy(one, two);
            Assert.True(AudioShape.IsSameMusic(one, two, whole: true));
            TagWriter.Write(two, new TagEdit { Title = "Altro" });
            Assert.False(AudioShape.IsSameMusic(one, two, whole: true)); // nel dubbio, no
            Assert.False(AudioShape.IsSameMusic(Signal.Sample("tono.mp3"), Signal.Sample("rumore.mp3"), whole: false));
        }
    }

    [Trait("Gruppo", "libreria")]
    public class RecycleBinTests
    {
        [Fact]
        public void Va_nel_Cestino_e_torna_al_suo_posto()
        {
            using var temp = new TempFolder();
            string file = Signal.Copy("impulso.m4a", temp.Path), folder = temp.File("Album"), missing = temp.File("mai esistito.mp3");
            Directory.CreateDirectory(folder);
            Signal.Copy("impulso.mp3", folder);
            var bin = new RecycleBin();
            var taken = bin.Take(new[] { file, folder, missing });
            Assert.Equal(3, taken.Count);
            Assert.Null(taken.Single(t => t.Path == missing).Inside);
            Assert.False(File.Exists(file) || Directory.Exists(folder));
            foreach (var item in taken.Where(t => t.Path != missing))
            {
                string inside = item.Inside!;
                Assert.True(File.Exists(inside) || Directory.Exists(inside));
#if MAC
                bin.Return(item);
                Assert.False(File.Exists(inside) || Directory.Exists(inside));
#else
                string note = Path.Combine(Path.GetDirectoryName(inside)!, "$I" + Path.GetFileName(inside).Substring(2));
                Assert.True(File.Exists(note));
                bin.Return(item);
                Assert.False(File.Exists(note)); // nel Cestino non resta traccia di queste prove
#endif
            }
            Assert.Equal(new FileInfo(Signal.Sample("impulso.m4a")).Length, new FileInfo(file).Length);
            Assert.True(File.Exists(Path.Combine(folder, "impulso.mp3")));
            Assert.Throws<IOException>(() => bin.Return(taken.Single(t => t.Path == file)));
        }

#if !MAC // sul Mac anche un file aperto può andare nel Cestino
        [Fact]
        public void Un_file_in_uso_resta_dov_e_e_gli_altri_vanno()
        {
            using var temp = new TempFolder();
            string busy = Signal.Copy("impulso.m4a", temp.Path), free = Signal.Copy("impulso.mp3", temp.Path);
            var bin = new RecycleBin();
            IReadOnlyList<Recycled> taken;
            using (new FileStream(busy, FileMode.Open, FileAccess.Read, FileShare.Read)) taken = bin.Take(new[] { busy, free });
            Assert.True(File.Exists(busy));
            Assert.Null(taken.Single(t => t.Path == busy).Inside);
            bin.Return(taken.Single(t => t.Path == free));
            Assert.True(File.Exists(free));
        }
#endif
    }

    /// <summary>Un cestino finto: una cartella.</summary>
    internal sealed class FakeBin : IRecycleBin
    {
        private readonly string _folder;
        public readonly List<string> Asked = new List<string>();
        public string? Refuses;
        public FakeBin(string folder) { _folder = folder; Directory.CreateDirectory(folder); }

        public IReadOnlyList<Recycled> Take(IReadOnlyList<string> paths) => paths.Select(path =>
        {
            Asked.Add(path);
            if (Refuses != null && path.Contains(Refuses)) return new Recycled(path, null);
            string inside = Path.Combine(_folder, Guid.NewGuid().ToString("N"));
            if (Directory.Exists(path)) Directory.Move(path, inside); else File.Move(path, inside);
            return new Recycled(path, inside);
        }).ToList();

        public void Return(Recycled item)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(item.Path)!);
            if (Directory.Exists(item.Inside)) Directory.Move(item.Inside!, item.Path); else File.Move(item.Inside!, item.Path);
        }
    }

    [Trait("Gruppo", "libreria")]
    public class FileKeeperTests : IDisposable
    {
        private readonly TempFolder _temp = new TempFolder();
        private readonly FakeUi _ui = new FakeUi();
        private readonly string _music;
        private readonly LibraryService _library;
        private readonly PlaylistStore _playlists;
        private readonly TagService _tags;
        private readonly PlayQueue _queue = new PlayQueue();
        private readonly ListeningLog _log;
        private readonly FakeBin _bin;
        private readonly FileKeeper _keeper;
        private readonly List<(string From, string To)> _told = new List<(string, string)>();
        private static readonly DateTime Day = new DateTime(2026, 12, 28, 21, 30, 0, DateTimeKind.Utc);

        public FileKeeperTests()
        {
            _music = _temp.File("Musica");
            Directory.CreateDirectory(_music);
            var overrides = new Overrides(_temp.File("modifiche.json"));
            _library = new LibraryService(_ui.Post, () => new[] { _music }, _temp.File("libreria.bin"), overrides);
            _playlists = new PlaylistStore(_temp.File("Playlist"), _library.Find);
            _library.Moved += _playlists.FilesMoved;
            _tags = new TagService(_ui.Post, overrides, null, _library.TagsChanged);
            _log = new ListeningLog(_temp.File("ascolti.txt"));
            _library.Moved += _log.Move;
            _bin = new FakeBin(_temp.File("Cestino"));
            _keeper = new FileKeeper(_library, _playlists, _tags, _queue, _log, _bin, () => new[] { _music }, _ui.Post, (path, action, becomes) => action(), moves => { lock (_told) _told.AddRange(moves); });
        }

        public void Dispose() { _library.Dispose(); _temp.Dispose(); }

        private Track Add(string relative, string title, int number = 0, string artist = "Muse", string album = "Absolution", int year = 2003, string sample = "impulso.m4a")
        {
            string path = Path.Combine(_music, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Copy(Signal.Sample(sample), path);
            TagWriter.Write(path, new TagEdit { Title = title, Artist = artist, Album = album, Number = number, Year = year });
            return new Track(path);
        }

        private void Write(string relative, string text = "x") { Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(_music, relative))!); File.WriteAllText(Path.Combine(_music, relative), text); }

        private int _seen;
        private void Scan()
        {
            _library.Rescan();
            _ui.Until(() => _library.ScansCompleted > _seen, "scansione");
            _seen = _library.ScansCompleted;
            _ui.Until(() => _library.Catalog.Albums.SelectMany(a => a.Tracks).Count() == _library.Tracks.Count(t => t.Album.Length > 0), "album");
        }

        private EditOutcome Run(Task<EditOutcome> work)
        {
            _ui.Until(() => work.IsCompleted, "lavoro");
            _ui.Drain();
            return work.Result;
        }

        private Track Find(string relative) => _library.Find(Path.Combine(_music, relative)) ?? throw new Exception("Non c'è: " + relative + "\n" + Tree());
        private string Tree() => string.Join("\n", Directory.GetFileSystemEntries(_music, "*", SearchOption.AllDirectories).Where(e => File.Exists(e) || Directory.GetFileSystemEntries(e).Length == 0).Select(e => e.Substring(_music.Length + 1) + (Directory.Exists(e) ? "\\" : "")).OrderBy(e => e, StringComparer.OrdinalIgnoreCase));
        private List<NamingGroup> Names(bool folders = true) => FileNames.Plan(_library.Catalog, _library.Tracks, new[] { _music }, folders).Groups;

        [Fact]
        public void I_file_prendono_il_nome_dei_loro_dati_e_si_torna_indietro()
        {
            Add(@"Muse - Absolution\a.m4a", "Apocalypse Please", 1);
            Add(@"Muse - Absolution\b.m4a", "Time Is Running Out", 2);
            Write(@"Muse - Absolution\cover.jpg");
            Write(@"Muse - Absolution\b.lrc", "[00:01.00]parole");
            Write(@"Muse - Absolution\Libretto\pagina 1.png");
            Write(@"lista.m3u8", "Muse - Absolution\\a.m4a");
            Scan();
            string before = Tree();
            var track = Find(@"Muse - Absolution\b.m4a");
            var playlist = _playlists.Create("Mia", new[] { track.Path });
            _log.Add(track.Path, 3, Day);
            Assert.EndsWith(@"Muse - Absolution\cover.jpg", track.CoverFile);

            var outcome = Run(_keeper.Rename(Names()));
            Assert.Empty(outcome.Errors);
            Assert.Equal(2, outcome.Saved);
            Assert.Equal(string.Join("\n", "lista.m3u8", @"Muse\Absolution (2003)\01 - Apocalypse Please.m4a", @"Muse\Absolution (2003)\02 - Time Is Running Out.lrc",
                @"Muse\Absolution (2003)\02 - Time Is Running Out.m4a", @"Muse\Absolution (2003)\cover.jpg", @"Muse\Absolution (2003)\Libretto\pagina 1.png"), Tree());
            Assert.Same(track, Find(@"Muse\Absolution (2003)\02 - Time Is Running Out.m4a"));
            Assert.EndsWith(@"Muse\Absolution (2003)\cover.jpg", track.CoverFile);
            Assert.Equal(track.Path, playlist.Paths.Single());
            Assert.Equal(3, _log.Of(track.Path).Times);
            Assert.Contains(_told, m => m.To == track.Path);
            Assert.Empty(Names()); // adesso va tutto bene

            Scan(); // i controlli trovano ciò che si aspettano
            Assert.Same(track, Find(@"Muse\Absolution (2003)\02 - Time Is Running Out.m4a"));

            Assert.Empty(Run(outcome.Undo!()).Errors);
            Assert.Equal(before, Tree());
            Assert.Same(track, Find(@"Muse - Absolution\b.m4a"));
            Assert.Equal(track.Path, playlist.Paths.Single());
            Assert.Equal(3, _log.Of(track.Path).Times);
            Assert.EndsWith(@"Muse - Absolution\cover.jpg", track.CoverFile);
        }

        [Fact]
        public void Due_brani_si_possono_scambiare_il_nome()
        {
            Add(@"x\01 - A.m4a", "B", 2);
            Add(@"x\02 - B.m4a", "A", 1);
            Scan();
            Track one = Find(@"x\01 - A.m4a"), two = Find(@"x\02 - B.m4a");
            var playlist = _playlists.Create("Mia", new[] { one.Path, two.Path });
            var outcome = Run(_keeper.Rename(Names(folders: false)));
            Assert.Empty(outcome.Errors);
            Assert.Equal("x\\01 - A.m4a\nx\\02 - B.m4a", Tree());
            Assert.Same(two, Find(@"x\01 - A.m4a"));
            Assert.Same(one, Find(@"x\02 - B.m4a"));
            Assert.Equal(new[] { one.Path, two.Path }, playlist.Paths);
            using (var file = TagFormat.Open(one.Path)) Assert.Equal("B", file.Tag.Title); // il file giusto, non solo il nome giusto
            Run(outcome.Undo!());
            Assert.Same(one, Find(@"x\01 - A.m4a"));
            Assert.Equal(new[] { one.Path, two.Path }, playlist.Paths);
        }

        [Fact]
        public void Le_maiuscole_delle_cartelle_si_correggono()
        {
            Add(@"muse\absolution (2003)\01 - Time.m4a", "Time", 1);
            Add(@"muse\altro.m4a", "Altro", album: "");
            Scan();
            var outcome = Run(_keeper.Rename(Names()));
            Assert.Equal("Muse\\Absolution (2003)\\01 - Time.m4a\nMuse\\Muse - Altro.m4a", Tree());
            Assert.Empty(Names());
            Run(outcome.Undo!());
            Assert.Equal("muse\\absolution (2003)\\01 - Time.m4a\nmuse\\altro.m4a", Tree());
        }

        [Fact]
        public void Un_posto_occupato_non_si_sovrascrive()
        {
            Add(@"x\a.m4a", "A", 1);
            Scan();
            var plan = Names(folders: false);
            Write(@"x\01 - A.m4a", "un altro file"); // comparso dopo l'anteprima
            var outcome = Run(_keeper.Rename(plan));
            Assert.Equal((0, 1), (outcome.Saved, outcome.Errors.Count));
            Assert.Null(outcome.Undo);
            Assert.Equal("un altro file", File.ReadAllText(Path.Combine(_music, @"x\01 - A.m4a")));
            Assert.True(File.Exists(Path.Combine(_music, @"x\a.m4a")));
        }

        [Fact]
        public void Se_qualcosa_resta_la_copertina_resta_con_lui()
        {
            Add(@"misto\a.m4a", "A", 1);
            Add(@"misto\b.m4a", "", album: "", artist: "");
            Write(@"misto\cover.jpg");
            Scan();
            Run(_keeper.Rename(Names()));
            Assert.Equal("misto\\b.m4a\nmisto\\cover.jpg\nMuse\\Absolution (2003)\\01 - A.m4a", Tree());
        }

        [Fact]
        public void Una_cartella_con_i_suoi_due_dischi_va_via_intera()
        {
            Add(@"Absolution doppio\CD1\a.m4a", "A", 1);
            Add(@"Absolution doppio\CD2\b.m4a", "B", 1);
            Write(@"Absolution doppio\cover.jpg");
            Write(@"Absolution doppio\CD1\note.txt");
            Scan();
            string before = Tree();
            var outcome = Run(_keeper.Rename(Names()));
            Assert.Equal(string.Join("\n", @"Muse\Absolution (2003)\CD1\01 - A.m4a", @"Muse\Absolution (2003)\CD1\note.txt", @"Muse\Absolution (2003)\CD2\01 - B.m4a", @"Muse\Absolution (2003)\cover.jpg"), Tree());
            Run(outcome.Undo!());
            Assert.Equal(before, Tree());
        }

        [Fact]
        public void Da_una_cartella_qualsiasi_partono_solo_i_brani_e_cio_che_si_riconosce()
        {
            Add(@"Scaricati\a.m4a", "A", 1);
            Write(@"Scaricati\folder.jpg");
            Write(@"Scaricati\Muse - Absolution.log");
            Write(@"Scaricati\fattura.pdf");
            Write(@"Scaricati\password.txt");
            Write(@"Scaricati\Lavoro\relazione.docx");
            Scan();
            string before = Tree();
            var outcome = Run(_keeper.Rename(Names()));
            Assert.Equal(string.Join("\n", @"Muse\Absolution (2003)\01 - A.m4a", @"Muse\Absolution (2003)\folder.jpg", @"Muse\Absolution (2003)\Muse - Absolution.log",
                @"Scaricati\fattura.pdf", @"Scaricati\Lavoro\relazione.docx", @"Scaricati\password.txt"), Tree());
            Assert.Empty(Run(outcome.Undo!()).Errors);
            Assert.Equal(before, Tree());
        }

        [Fact]
        public void La_copertina_che_si_vede_segue_i_brani_anche_se_ha_un_nome_qualsiasi()
        {
            Add(@"Scaricati\a.m4a", "A", 1);
            Write(@"Scaricati\500x500.jpg");
            Scan();
            Assert.EndsWith("500x500.jpg", Find(@"Scaricati\a.m4a").CoverFile);
            Run(_keeper.Rename(Names()));
            Assert.Equal("Muse\\Absolution (2003)\\01 - A.m4a\nMuse\\Absolution (2003)\\500x500.jpg", Tree());
        }

        [Fact]
        public void La_copertina_segue_i_brani_anche_dentro_la_cartella_dell_artista()
        {
            Add(@"Muse\a.m4a", "A", 1);
            Write(@"Muse\cover.jpg");
            Write(@"Muse\biglietti.pdf");
            Scan();
            string before = Tree();
            var outcome = Run(_keeper.Rename(Names()));
            Assert.Equal(string.Join("\n", @"Muse\Absolution (2003)\01 - A.m4a", @"Muse\Absolution (2003)\cover.jpg", @"Muse\biglietti.pdf"), Tree());
            Run(outcome.Undo!());
            Assert.Equal(before, Tree());
        }

        [Fact]
        public void Con_altri_dischi_accanto_l_immagine_e_dell_artista_e_resta()
        {
            Add(@"Muse\a.m4a", "A", 1);
            Add(@"Muse\Showbiz (1999)\01 - B.m4a", "B", 1, album: "Showbiz", year: 1999);
            Write(@"Muse\folder.jpg");
            Scan();
            Run(_keeper.Rename(Names()));
            Assert.Equal(string.Join("\n", @"Muse\Absolution (2003)\01 - A.m4a", @"Muse\folder.jpg", @"Muse\Showbiz (1999)\01 - B.m4a"), Tree());
        }

        [Fact]
        public void Un_album_che_si_chiama_come_chi_lo_suona_scende_di_una_cartella()
        {
            Add(@"Muse\a.m4a", "A", 1, album: "Muse", year: 1999);
            Write(@"Muse\cover.jpg");
            Write(@"Muse\Libretto\pagina 1.png");
            Scan();
            Run(_keeper.Rename(Names()));
            Assert.Equal(string.Join("\n", @"Muse\Libretto\pagina 1.png", @"Muse\Muse (1999)\01 - A.m4a", @"Muse\Muse (1999)\cover.jpg"), Tree()); // può essere la cartella di tutti i suoi dischi
        }

        [Fact]
        public void Un_file_di_playlist_trovato_continua_a_funzionare()
        {
            Add(@"x\a.m4a", "A", 1);
            Add(@"x\b.m4a", "B", 2);
            Write("scelta.m3u8", "x\\b.m4a");
            Scan();
            _playlists.Load(_library.PlaylistFiles);
            Run(_keeper.Rename(Names()));
            var playlist = Assert.Single(_playlists.Items);
            Assert.True(playlist.IsOwn);
            Assert.EndsWith(@"Muse\Absolution (2003)\02 - B.m4a", Assert.Single(playlist.Paths));
            Assert.Equal("x\\b.m4a", File.ReadAllText(Path.Combine(_music, "scelta.m3u8"))); // l'originale non si riscrive
        }

        private (Track Drop, Track Keep, bool Exact)[] Pairs(bool exact) => Duplicates.Find(_library.Tracks).SelectMany(s => s.Pairs).Select(p => (p.Drop, p.Keep, exact)).ToArray();

        private void Twice()
        {
            foreach (string folder in new[] { "Buona", "Doppione (1)" })
            {
                Add(folder + @"\1.m4a", "Uno", 1);
                Add(folder + @"\2.m4a", "Due", 2);
                Write(folder + @"\cover.jpg");
            }
            Add(@"Altro\3.m4a", "Tre", 3, album: "Showbiz");
            Scan();
        }

        [Fact]
        public void Una_copia_intera_va_nel_Cestino_con_la_sua_cartella_e_tutto_passa_all_altra()
        {
            Twice();
            string before = Tree();
            Track drop = Find(@"Doppione (1)\1.m4a"), keep = Find(@"Buona\1.m4a"), other = Find(@"Altro\3.m4a");
            var playlist = _playlists.Create("Mia", new[] { drop.Path, other.Path, keep.Path });
            _log.Add(drop.Path, 2, Day); _log.Add(keep.Path, 5, Day.AddDays(1));
            _library.Overrides.KeepLyrics(drop.Path, "parole mie");
            _library.Overrides.SetLyricsLead(keep.Path, 1500); // un testo spostato non vale come un testo scritto
            _queue.Start(new[] { other, drop }, 0, "Prova");

            var outcome = Run(_keeper.Recycle(Pairs(exact: true)));
            Assert.Empty(outcome.Errors);
            Assert.Equal(2, outcome.Saved);
            Assert.Equal(new[] { Path.Combine(_music, "Doppione (1)") }, _bin.Asked);
            Assert.Equal("Altro\\3.m4a\nBuona\\1.m4a\nBuona\\2.m4a\nBuona\\cover.jpg", Tree());
            Assert.Equal(3, _library.Tracks.Count);
            Assert.Equal(new[] { other.Path, keep.Path }, playlist.Paths);
            Assert.Equal((7, Day.AddDays(1)), _log.Of(keep.Path));
            Assert.Equal("parole mie", _library.Overrides.Lyrics(keep.Path));
            Assert.Same(keep, _queue.Upcoming.Single().Track);
            Scan();
            Assert.Equal(3, _library.Tracks.Count);

            Assert.Empty(Run(outcome.Undo!()).Errors);
            Assert.Equal(before, Tree());
            Assert.Same(drop, Find(@"Doppione (1)\1.m4a"));
            Assert.Equal(new[] { drop.Path, other.Path, keep.Path }, playlist.Paths);
            Assert.Equal((2, 5), (_log.Of(drop.Path).Times, _log.Of(keep.Path).Times));
            Assert.Equal("parole mie", _library.Overrides.Lyrics(drop.Path));
            Assert.Null(_library.Overrides.Lyrics(keep.Path));
            Assert.Equal((0, 1500), (_library.Overrides.LyricsLead(drop.Path), _library.Overrides.LyricsLead(keep.Path)));
            Assert.Same(drop, _queue.Upcoming.Single().Track);
            Scan();
            Assert.Equal(5, _library.Tracks.Count);
        }

        [Fact]
        public void Nel_Cestino_non_va_cio_che_non_e_dell_album()
        {
            Add(@"Buona\1.m4a", "Uno", 1);
            Add(@"Scaricati\1.m4a", "Uno", 1);
            Write(@"Scaricati\cover.jpg");
            Write(@"Scaricati\Vacanze\front.jpg");
            Scan();
            var outcome = Run(_keeper.Recycle(new[] { (Find(@"Scaricati\1.m4a"), Find(@"Buona\1.m4a"), true) }));
            Assert.Equal(new[] { Path.Combine(_music, @"Scaricati\1.m4a") }, _bin.Asked);
            Assert.Equal("Buona\\1.m4a\nScaricati\\cover.jpg\nScaricati\\Vacanze\\front.jpg", Tree());
            Run(outcome.Undo!());
            Directory.Delete(Path.Combine(_music, @"Scaricati\Vacanze"), true);
            Write(@"Scaricati\password.txt");
            Run(_keeper.Recycle(new[] { (Find(@"Scaricati\1.m4a"), Find(@"Buona\1.m4a"), true) }));
            Assert.EndsWith(@"Scaricati\1.m4a", _bin.Asked.Last());
        }

        [Fact]
        public void Se_la_cartella_ha_il_nome_dell_album_va_via_con_le_sue_note()
        {
            Add(@"Buona\1.m4a", "Uno", 1);
            Add(@"Muse - Absolution (copia)\1.m4a", "Uno", 1);
            Write(@"Muse - Absolution (copia)\note.txt");
            Write(@"Muse - Absolution (copia)\Scans\pagina 1.png");
            Scan();
            Run(_keeper.Recycle(new[] { (Find(@"Muse - Absolution (copia)\1.m4a"), Find(@"Buona\1.m4a"), true) }));
            Assert.Equal(new[] { Path.Combine(_music, "Muse - Absolution (copia)") }, _bin.Asked);
        }

        [Fact]
        public void Una_cartella_dentro_l_altra_va_via_e_torna_una_volta_sola()
        {
            Add(@"Buona\1.m4a", "Uno", 1);
            Add(@"Buona\2.m4a", "Due", 2);
            Add(@"Doppia\Extra\1.m4a", "Uno", 1);
            Add(@"Doppia\2.m4a", "Due", 2);
            Scan();
            string before = Tree();
            var outcome = Run(_keeper.Recycle(new[] { (Find(@"Doppia\Extra\1.m4a"), Find(@"Buona\1.m4a"), true), (Find(@"Doppia\2.m4a"), Find(@"Buona\2.m4a"), true) }));
            Assert.Equal(new[] { Path.Combine(_music, "Doppia") }, _bin.Asked);
            var undone = Run(outcome.Undo!());
            Assert.Empty(undone.Errors);
            Assert.Equal(2, undone.Saved);
            Assert.Equal(before, Tree());
        }

        [Fact]
        public void Il_testo_accanto_a_una_copia_passa_all_altra()
        {
            Twice();
            Write(@"Doppione (1)\1.lrc", "[00:01.00]uno");
            Write(@"Doppione (1)\2.lrc", "[00:01.00]due");
            Write(@"Buona\2.lrc", "[00:01.00]il mio");
            string before = Tree();
            var outcome = Run(_keeper.Recycle(Pairs(exact: true)));
            Assert.Equal(string.Join("\n", @"Altro\3.m4a", @"Buona\1.lrc", @"Buona\1.m4a", @"Buona\2.lrc", @"Buona\2.m4a", @"Buona\cover.jpg"), Tree());
            Assert.Equal("[00:01.00]il mio", File.ReadAllText(Path.Combine(_music, @"Buona\2.lrc")));
            Run(outcome.Undo!());
            Assert.Equal(before, Tree());
            Assert.Equal("[00:01.00]uno", File.ReadAllText(Path.Combine(_music, @"Doppione (1)\1.lrc")));

            _bin.Refuses = "Doppione"; // se la copia non se ne va, il suo testo resta con lei
            Assert.Equal(0, Run(_keeper.Recycle(Pairs(exact: true))).Saved);
            Assert.Equal(before, Tree());
        }

        [Fact]
        public void Un_testo_che_serve_a_due_file_non_segue_quello_che_se_ne_va()
        {
            Add(@"x\Uno.m4a", "Uno", 1);
            Add(@"x\Uno.mp3", "Uno", 1, sample: "impulso.mp3");
            Write(@"x\Uno.lrc", "[00:01.00]uno");
            Scan();
            Run(_keeper.Recycle(new[] { (Find(@"x\Uno.mp3"), Find(@"x\Uno.m4a"), false) }));
            Assert.Equal("x\\Uno.lrc\nx\\Uno.m4a", Tree());
            Run(_keeper.Recycle(new[] { (Find(@"x\Uno.m4a"), Add(@"y\Uno.m4a", "Uno", 1), false) }));
            Assert.Equal("y\\Uno.lrc\ny\\Uno.m4a", Tree()); // adesso è solo suo, e passa con lui
        }

        [Fact]
        public void Lo_stesso_file_visto_da_un_altra_strada_non_e_una_copia()
        {
            Add(@"Vera\1.m4a", "Uno", 1);
            Scan();
            string link = _temp.File("Altra strada");
#if MAC
            Directory.CreateSymbolicLink(link, Path.Combine(_music, "Vera"));
#else
            using (var make = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + Path.Combine(_music, "Vera") + "\"") { CreateNoWindow = true, UseShellExecute = false })!) make.WaitForExit();
#endif
            try
            {
                var outcome = Run(_keeper.Recycle(new[] { (new Track(Path.Combine(link, "1.m4a")), Find(@"Vera\1.m4a"), true) }));
                Assert.Equal((0, "È lo stesso file."), (outcome.Saved, outcome.Errors.Single().Message));
                Assert.Empty(_bin.Asked);
            }
            finally { Directory.Delete(link); }
        }

        [Fact]
        public void Una_copia_che_non_e_uguale_resta()
        {
            Twice();
            var track = Find(@"Doppione (1)\1.m4a");
            var bytes = File.ReadAllBytes(track.Path);
            int audio = System.Text.Encoding.ASCII.GetString(bytes).IndexOf("mdat", StringComparison.Ordinal) + 40;
            bytes[audio] ^= 0xFF;
            File.WriteAllBytes(track.Path, bytes);
            var outcome = Run(_keeper.Recycle(Pairs(exact: true)));
            Assert.Equal((1, track), (outcome.Saved, outcome.Errors.Single().Track));
            Assert.Equal("Altro\\3.m4a\nBuona\\1.m4a\nBuona\\2.m4a\nBuona\\cover.jpg\nDoppione (1)\\1.m4a\nDoppione (1)\\cover.jpg", Tree());
        }

        [Fact]
        public void Se_l_altra_copia_e_sparita_questa_non_si_tocca()
        {
            Twice();
            var pairs = Pairs(exact: false);
            File.Delete(Find(@"Buona\1.m4a").Path);
            var outcome = Run(_keeper.Recycle(pairs));
            Assert.Equal((1, "Uno"), (outcome.Saved, outcome.Errors.Single().Track.Title));
            Assert.True(File.Exists(Path.Combine(_music, @"Doppione (1)\1.m4a")));
        }

        [Fact]
        public void Una_copia_resta_sempre_anche_se_le_scelte_si_contraddicono()
        {
            Twice();
            Track a = Find(@"Buona\1.m4a"), b = Find(@"Doppione (1)\1.m4a");
            var outcome = Run(_keeper.Recycle(new[] { (a, b, true), (b, a, true), (a, b, true) }));
            Assert.Equal((0, 2), (outcome.Saved, outcome.Errors.Count));
            Assert.Empty(_bin.Asked);
        }

        [Fact]
        public void Il_brano_in_ascolto_non_va_via_e_nemmeno_cio_che_il_Cestino_rifiuta()
        {
            Twice();
            Write(@"Doppione (1)\tesi.docx"); // qui c'è dell'altro: la cartella resta
            var playing = Find(@"Doppione (1)\1.m4a");
            _queue.Start(new[] { playing, Find(@"Doppione (1)\2.m4a") }, 0, "Prova");
            _bin.Refuses = "2.m4a";
            var outcome = Run(_keeper.Recycle(Pairs(exact: true)));
            Assert.Equal((0, 2), (outcome.Saved, outcome.Errors.Count));
            Assert.Null(outcome.Undo);
            Assert.Equal(5, _library.Tracks.Count);
            Assert.EndsWith(@"Doppione (1)\2.m4a", _queue.Upcoming.Single().Track.Path); // la coda è tornata com'era
            Assert.True(File.Exists(Path.Combine(_music, @"Doppione (1)\tesi.docx")));
        }
    }
}
