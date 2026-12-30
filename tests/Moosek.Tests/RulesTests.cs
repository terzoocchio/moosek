using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Moosek.Library;
using Moosek.UI;
using Xunit;

namespace Moosek.Tests
{
    public class GapsTests
    {
        private static Track T(string path, string title = "T", string artist = "A", string album = "", CoverSource cover = CoverSource.None, bool read = true) =>
            new Track(@"C:\M\" + path) { Title = title, Artist = artist, Album = album, Cover = cover, TagsRead = read, Genre = "Rock", Year = 1994 };

        private static List<GapItem> Find(params Track[] tracks)
        {
            var catalog = Catalog.Build(tracks);
            catalog.Attach(tracks);
            return Gaps.Find(tracks, catalog);
        }

        [Fact]
        public void Le_copertine_si_contano_per_album_e_il_resto_brano_per_brano()
        {
            var found = Find(T(@"X\1.mp3", album: "X"), T(@"X\2.mp3", album: "X"), T(@"Y\1.mp3", title: "", album: "Y", cover: CoverSource.Embedded), T(@"Y\2.mp3", album: "Y"),
                T("solo.mp3"), T("completo.mp3", album: "Z", cover: CoverSource.Folder));
            Assert.Equal(new[] { (Gap.Cover, 2), (Gap.Album | Gap.Cover, 1), (Gap.Title, 1) }, found.Select(g => (g.Missing, g.Tracks.Count))); // in Y basta la copertina di un brano per tutti
            Assert.Equal("X", found[0].Album!.Title);
        }

        [Fact]
        public void Genere_e_anno_mancanti_vengono_dopo_il_resto()
        {
            Track a = T("a.mp3", album: "Z", cover: CoverSource.Embedded), b = T("b.mp3", album: "Z"), c = T("c.mp3", title: "", album: "Z");
            a.Genre = "";
            (b.Genre, b.Year) = ("", 0);
            Assert.Equal(new[] { Gap.Title, Gap.Genre, Gap.Genre | Gap.Year }, Find(a, b, c).Select(g => g.Missing));
        }

        [Fact]
        public void Gli_album_si_restringono_per_genere_o_per_decennio()
        {
            Track S(string album, string genre, int year, string file) { var t = T(album + @"\" + file, album: album); (t.Genre, t.Year) = (genre, year); return t; }
            var tracks = new[] { S("Uno", "Post-Rock", 1994, "1.mp3"), S("Uno", "post rock", 1994, "2.mp3"), S("Uno", "Reggae", 1994, "3.mp3"), S("Due", "Rock, Pop", 2003, "1.mp3"), S("Tre", "Other", 0, "1.mp3"), S("Quattro", "Pop", 1999, "1.mp3") };
            var albums = Catalog.Build(tracks).Albums;
            var filters = AlbumFilter.For(albums);
            Assert.Equal(new[] { "Anni 2000 1", "Anni 90 2" }, filters.Where(f => f.IsDecade).Select(f => f.Name + " " + f.Count));
            Assert.Equal(new[] { "Pop 2", "Post-Rock 1", "Rock 1" }, filters.Where(f => !f.IsDecade).Select(f => f.Name + " " + f.Count));
            Assert.Equal(new[] { "Quattro", "Uno" }, albums.Where(filters.Single(f => f.Name == "Anni 90").Accepts).Select(a => a.Title));
        }

        [Fact]
        public void Di_un_file_solo_nel_cloud_o_rovinato_non_si_sa_che_cosa_manchi()
        {
            var broken = T("rotto.mp3", title: "", artist: "");
            broken.Unreadable = true;
            Assert.Empty(Find(T("cloud.mp3", title: "", artist: "", read: false), broken));
        }
    }

    public class OddCoversTests
    {
        private static OddCover? Judge(string pictures, int[]? discs = null, string artist = "A")
        {
            var tracks = pictures.Select((p, i) => new Track($@"C:\M\X\{i}.mp3") { Title = i.ToString(), Artist = artist, Album = "X", Number = i + 1, Disc = discs?[i] ?? 0, Cover = p == '-' ? CoverSource.None : CoverSource.Embedded, TagsRead = true }).ToList();
            var catalog = Catalog.Build(tracks);
            catalog.Attach(tracks);
            // Ogni lettera è un'immagine; la minuscola è la stessa, compressa di più.
            OddCovers.Print Print(char p) => new OddCovers.Print(Enumerable.Range(0, 432).Select(i => (byte)(char.ToUpper(p) * 7919 * (i + 3) % 251 / 10 * 10 + (char.IsLower(p) ? 4 : 0))).ToArray(), char.IsLower(p) ? 10 : 99);
            return OddCovers.Judge(catalog.Albums.Single(), t => pictures[int.Parse(t.Title)] == '?' ? null : Print(pictures[int.Parse(t.Title)]));
        }

        [Theory]
        [InlineData("AAAB", "3")] [InlineData("aAAaBAC", "46")] [InlineData("AAA-B", "4")]
        [InlineData("AAAA", "")] [InlineData("AaAa", "")]   // tutte uguali
        [InlineData("AABB", "")] [InlineData("ABCD", "")] [InlineData("AAABB", "")] // non si sa quale sia giusta
        [InlineData("AAB", "")] [InlineData("AA?B", "")]    // troppo pochi per dirlo
        public void Si_segnala_solo_chi_e_diverso_da_quasi_tutti(string pictures, string expected) =>
            Assert.Equal(expected, string.Concat(Judge(pictures)?.Odd.Select(t => t.Title) ?? new string[0]));

        [Fact]
        public void L_immagine_da_mettere_e_la_migliore() => Assert.Equal("1", Judge("aAaB")!.Right[0].Title);

        [Fact]
        public void In_un_cofanetto_ogni_disco_puo_avere_la_sua()
        {
            Assert.Null(Judge("AAAAAABB", new[] { 1, 1, 1, 1, 1, 1, 2, 2 }));
            Assert.Equal("7", string.Concat(Judge("AAAAAAAB", new[] { 1, 1, 1, 1, 1, 1, 2, 2 })!.Odd.Select(t => t.Title)));
        }
    }

    public class SortingTests
    {
        private static readonly Track[] Tracks =
        {
            new Track(@"C:\1.mp3") { Title = "c", Artist = "Zeta", Album = "Uno", DurationMs = 3000, Added = 1 }, new Track(@"C:\2.mp3") { Title = "a", Artist = "Alfa", Album = "Due", DurationMs = 1000, Added = 3 },
            new Track(@"C:\3.mp3") { Title = "b", DurationMs = 2000, Added = 2 }
        };

        [Theory]
        [InlineData("titolo", false, "abc")] [InlineData("titolo", true, "cba")] [InlineData("durata", false, "abc")] [InlineData("durata", true, "cba")]
        [InlineData("aggiunti", false, "abc")] [InlineData("aggiunti", true, "cba")]
        [InlineData("artista", false, "acb")] [InlineData("artista", true, "cab")] [InlineData("album", false, "acb")] [InlineData("album", true, "cab")] // "b" non ha né artista né album: resta in fondo
        public void Chi_non_ha_il_dato_va_in_fondo_nei_due_versi(string sort, bool descending, string expected) =>
            Assert.Equal(expected, string.Concat(Catalog.Sorted(Tracks, sort, descending).Select(t => t.Title)));
    }

    public class NumberTests
    {
        [Theory]
        [InlineData("1994", 1994)] [InlineData(" 7 ", 7)] [InlineData("3/12", 3)] [InlineData("1997-05-12", 1997)] [InlineData("0", 0)]
        [InlineData("mille", null)] [InlineData("12a", null)] [InlineData("", null)] [InlineData("12345", null)] [InlineData("-3", null)]
        public void Un_numero_si_capisce_anche_se_scritto_a_modo_suo(string text, int? expected) => Assert.Equal(expected, EditSheet.ParseNumber(text));
    }

    public class LicenseTests
    {
        [Theory]
        [InlineData("TagLibSharp", "GNU LESSER GENERAL PUBLIC LICENSE")] [InlineData("National Park", "SIL OPEN FONT LICENSE")] [InlineData("Phosphor", "MIT License")]
        public void Le_licenze_di_cio_che_Moosek_contiene_viaggiano_con_lui(string what, string license)
        {
            using var text = new System.IO.StreamReader(typeof(Shell).Assembly.GetManifestResourceStream("Moosek.Licenze." + what + ".txt")!);
            Assert.Contains(license, text.ReadToEnd());
        }
    }

    [Collection("finestra")] // usa anch'essa la cartella del profilo, che è una sola per processo
    public class SingleInstanceTests
    {
        /// <summary>Un mutex appartiene a un thread: ogni Moosek ne ha uno suo, come se fossero programmi diversi.</summary>
        private static T Elsewhere<T>(System.Func<T> work)
        {
            T result = default!;
            var thread = new Thread(() => result = work());
            thread.Start();
            thread.Join();
            return result;
        }

#if !MAC // sul Mac è il sistema a tenere aperto un Moosek solo
        [Fact]
        public void Il_secondo_Moosek_passa_i_file_al_primo_e_si_ritira()
        {
            using var temp = new TempFolder();
            AppPaths.UseFolder(temp.Path);
            var arrived = new BlockingCollection<IReadOnlyList<string>>();
            using var listening = new ManualResetEventSlim();
            using var quit = new ManualResetEventSlim();
            var first = new Thread(() =>
            {
                using var instance = SingleInstance.Claim(new string[0]);
                instance!.Listen(arrived.Add);
                listening.Set();
                quit.Wait();
            });
            first.Start();
            listening.Wait();

            Assert.True(Elsewhere(() => SingleInstance.Claim(new[] { @"C:\Musica\Però è così.mp3", @"D:\b.flac" }) == null));
            Assert.True(arrived.TryTake(out var files, 3000));
            Assert.Equal(new[] { @"C:\Musica\Però è così.mp3", @"D:\b.flac" }, files);
            Parallel.For(0, 5, n => Elsewhere(() => SingleInstance.Claim(new[] { n + ".mp3" }))); // più file scelti insieme: Windows avvia un Moosek per ciascuno
            Assert.Equal(new[] { "0.mp3", "1.mp3", "2.mp3", "3.mp3", "4.mp3" }, Enumerable.Range(0, 5).Select(_ => { Assert.True(arrived.TryTake(out var one, 3000)); return one.Single(); }).OrderBy(f => f));
            Assert.True(Elsewhere(() => SingleInstance.Claim(new string[0]) == null));
            Assert.True(arrived.TryTake(out files, 3000));
            Assert.Empty(files);

            quit.Set();
            first.Join();
            Assert.True(Elsewhere(() => { using var next = SingleInstance.Claim(new string[0]); return next != null; }));
        }
#endif
    }
}
