using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Moosek.Audio;
using Moosek.Library;
using Moosek.Playback;
using Xunit;

namespace Moosek.Tests
{
    public class ListeningLogTests : IDisposable
    {
        private readonly TempFolder _temp = new TempFolder();
        public void Dispose() => _temp.Dispose();
        private string File => _temp.File("dati\\ascolti.txt");
        private static readonly DateTime Day = new DateTime(2026, 12, 28, 21, 30, 0, DateTimeKind.Utc);

        [Fact]
        public void Conta_gli_ascolti_e_li_ritrova()
        {
            var log = new ListeningLog(File);
            Assert.True(log.IsEmpty);
            log.Add(@"C:\M\Città\uno.mp3", 1, Day);
            log.Add(@"c:\m\città\UNO.mp3", 2, Day.AddDays(1));
            log.Add(@"C:\M\due.mp3", 1, Day);
            Assert.Equal((3, Day.AddDays(1)), log.Of(@"C:\M\Città\uno.mp3"));
            log.Flush();
            var again = new ListeningLog(File);
            Assert.Equal((3, Day.AddDays(1)), again.Of(@"C:\M\Città\uno.mp3"));
            Assert.Equal((0, DateTime.MinValue), again.Of(@"C:\M\mai.mp3"));
            Assert.False(again.IsEmpty);
        }

        [Fact]
        public void Una_riga_rovinata_non_fa_perdere_le_altre()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File)!);
            System.IO.File.WriteAllText(File, "2\t2026-12-01T10:00:00Z\tC:\\M\\uno.mp3\r\nqualcosa\r\n-5\t2026-12-01T10:00:00Z\tC:\\M\\due.mp3\r\n1\tieri\tC:\\M\\tre.mp3\r\n1\t2026-12-02T10:00:00Z\tC:\\M\\uno.mp3\r\n1\t2026-12-0");
            var log = new ListeningLog(File);
            Assert.Equal((3, new DateTime(2026, 12, 2, 10, 0, 0)), log.Of(@"C:\M\uno.mp3"));
            Assert.Equal(1, log.Of(@"C:\M\tre.mp3").Times); // la data non si capisce, l'ascolto c'è stato
            Assert.Equal(0, log.Of(@"C:\M\due.mp3").Times);
            log.Add(@"C:\M\quattro.mp3", 1, Day); // la riga a metà non si mangia quella nuova
            log.Flush();
            Assert.Equal(1, new ListeningLog(File).Of(@"C:\M\quattro.mp3").Times);
        }

        [Fact]
        public void Il_file_non_cresce_senza_fine()
        {
            var log = new ListeningLog(File);
            for (int i = 0; i < 700; i++) log.Add(@"C:\M\" + i % 3 + ".mp3", 1, Day.AddMinutes(i));
            log.Flush();
            Assert.Equal(700, System.IO.File.ReadAllLines(File).Length);
            var again = new ListeningLog(File);
            Assert.Equal(234, again.Of(@"C:\M\0.mp3").Times);
            again.Flush();
            Assert.Equal(3, System.IO.File.ReadAllLines(File).Length);
            Assert.Equal(234, new ListeningLog(File).Of(@"C:\M\0.mp3").Times);
        }

        [Fact]
        public void Gli_ascolti_seguono_i_file_e_si_sommano_se_due_diventano_uno()
        {
            var log = new ListeningLog(File);
            log.Add(@"C:\M\a.mp3", 2, Day);
            log.Add(@"C:\M\b.mp3", 3, Day.AddDays(2));
            log.Move(new[] { (@"C:\M\a.mp3", @"C:\M\b.mp3"), (@"C:\M\b.mp3", @"C:\M\c.mp3") }); // uno prende il posto dell'altro
            Assert.Equal((0, 2, 3), (log.Of(@"C:\M\a.mp3").Times, log.Of(@"C:\M\b.mp3").Times, log.Of(@"C:\M\c.mp3").Times));
            log.Move(new[] { (@"C:\M\b.mp3", @"C:\M\c.mp3") });
            Assert.Equal((5, Day.AddDays(2)), log.Of(@"C:\M\c.mp3"));
            log.Flush();
            Assert.Equal(5, new ListeningLog(File).Of(@"C:\M\c.mp3").Times);
        }
    }

    [Trait("Gruppo", "audio")]
    public class ListeningCounterTests : IDisposable
    {
        private readonly FakeUi _ui = new FakeUi();
        private readonly Player _player;
        private readonly List<(string Title, int Times)> _counted = new List<(string, int)>();
        private double _now;
        private readonly ListeningCounter _counter;

        public ListeningCounterTests()
        {
            _player = new Player(new AudioEngine(rate => new SilentOutput(rate)), _ui.Post);
            _counter = new ListeningCounter(_player, (track, times) => _counted.Add((track.Title, times)), () => _now);
        }

        public void Dispose() => _player.Dispose();
        private static Track T(string title, int seconds) => new Track(Signal.Sample("variabile.flac")) { Title = title, DurationMs = seconds * 1000 };

        [Fact]
        public void L_orologio_degli_ascolti_va_a_secondi()
        {
            // Ogni lettura sta tra due di un orologio vero: a computer occupato può passare del tempo anche tra una riga e l'altra.
            var real = System.Diagnostics.Stopwatch.StartNew();
            double Now() => real.Elapsed.TotalSeconds;
            double early = Now(), before = ListeningCounter.TimeAwake(), start = Now();
            System.Threading.Thread.Sleep(300);
            double end = Now(), after = ListeningCounter.TimeAwake(), late = Now();
            Assert.InRange(after - before, end - start - 0.05, late - early + 0.05);
        }

        [Fact]
        public void Vale_un_ascolto_chi_si_sente_almeno_per_meta()
        {
            _player.Play(new[] { T("a", 200), T("b", 200), T("c", 200), T("d", 1200) }, 0, "Prova");
            _now += 90;
            _player.Next(); // nemmeno metà
            _now += 60;
            _player.Pause();
            _now += 5000;   // in pausa il tempo non conta
            _player.Play();
            _now += 45;
            _player.Next();
            _now += 200;
            _player.Next();
            _now += 250;    // un brano di venti minuti: ne bastano quattro
            _counter.Close();
            Assert.Equal(new[] { ("b", 1), ("c", 1), ("d", 1) }, _counted);
            _counter.Close();
            Assert.Equal(3, _counted.Count);
        }

        [Fact]
        public void Un_brano_ripetuto_conta_ogni_volta()
        {
            _player.Queue.Repeat = RepeatMode.One;
            _player.Play(new[] { T("a", 100) }, 0, "Prova");
            _now += 390;
            _counter.Close();
            Assert.Equal(("a", 4), Assert.Single(_counted));
        }
    }

    public class SmartPlaylistsTests : IDisposable
    {
        private readonly TempFolder _temp = new TempFolder();
        private readonly ListeningLog _log;
        public SmartPlaylistsTests() => _log = new ListeningLog(_temp.File("ascolti.txt"));
        public void Dispose() => _temp.Dispose();

        private static List<Track> Library(int count) => Enumerable.Range(0, count).Select(i => new Track($@"C:\M\{i:000}.mp3") { Title = "T" + i, Artist = "A" + i % 7, Album = "L" + i % 7, Number = i + 1, Added = 1000 + i, TagsRead = true }).ToList();
        private static string Titles(Playlist playlist, int count = 4) => string.Join(" ", playlist.Paths.Take(count).Select(p => "T" + int.Parse(Path.GetFileNameWithoutExtension(p))));

        [Fact]
        public void Aggiunti_piu_ascoltati_e_mai_ascoltati()
        {
            var tracks = Library(300);
            var smart = new SmartPlaylists(_log);
            smart.Update(tracks, Catalog.Build(tracks));
            Assert.Equal(new[] { "Aggiunti di recente", "Più ascoltati", "Mai ascoltati" }, smart.Items.Select(p => p.Name));
            Assert.Equal((200, "T299 T298 T297 T296"), (smart.Recent.Paths.Count, Titles(smart.Recent)));
            Assert.Empty(smart.Most.Paths);
            Assert.Equal(300, smart.Never.Paths.Count);

            var day = new DateTime(2026, 12, 1);
            _log.Add(@"C:\M\005.mp3", 3, day);
            _log.Add(@"C:\M\006.mp3", 1, day);
            _log.Add(@"C:\M\007.mp3", 1, day.AddDays(1)); // a pari ascolti prima il più recente
            _log.Add(@"C:\M\non c'è più.mp3", 9, day);
            smart.Update(tracks, Catalog.Build(tracks));
            Assert.Equal("T5 T7 T6", Titles(smart.Most));
            Assert.Equal(297, smart.Never.Paths.Count);
            Assert.DoesNotContain(@"C:\M\005.mp3", smart.Never.Paths);
            Assert.All(smart.Items, p => Assert.True(p.IsAutomatic));
        }

        [Fact]
        public void I_mai_ascoltati_stanno_in_ordine_di_artista_e_album()
        {
            var tracks = Library(30);
            tracks.Add(new Track(@"C:\M\999.mp3") { Title = "Senza artista", TagsRead = true });
            var smart = new SmartPlaylists(_log);
            smart.Update(tracks, Catalog.Build(tracks));
            Assert.Equal("T0 T7 T14 T21", Titles(smart.Never));
            Assert.Equal(31, smart.Never.Paths.Count);
            Assert.EndsWith("999.mp3", smart.Never.Paths[30]);
        }
    }
}
