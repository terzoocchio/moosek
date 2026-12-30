using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Moosek.Library;
using Moosek.Tags;
using Xunit;
using Xunit.Abstractions;

namespace Moosek.Tests
{
    /// <summary>Ciò che Moosek sa della musica di chi usa questo PC. Si legge soltanto, e si lavora su una copia.</summary>
    internal static class RealLibrary
    {
        private static readonly string Index = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Moosek", "libreria.bin");

        /// <summary>Le cartelle di musica scritte nelle impostazioni.</summary>
        public static List<string> Folders => Settings.Load(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Moosek", "impostazioni.json")).Folders;

        public static void CopyIndex(string target)
        {
            if (!File.Exists(Index)) throw new FileNotFoundException("Su questo PC Moosek non è mai stato aperto: non c'è una libreria vera da guardare", Index);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(Index, target);
        }
    }

    /// <summary>
    /// Che cosa proporrebbe «Da sistemare» sulla libreria vera, prima che lo veda chi la usa: le regole si giudicano sui dati veri.
    /// Scrive dei resoconti e tiene quelli della volta prima, così si confronta che cosa cambia con una modifica alle regole.
    /// </summary>
    [Trait("Gruppo", "vera")]
    public sealed class RealRulesTests : IDisposable
    {
        private readonly TempFolder _temp = new TempFolder();
        private readonly ITestOutputHelper _log;
        private readonly List<Track> _tracks;
        private readonly List<string> _folders = RealLibrary.Folders;

        public RealRulesTests(ITestOutputHelper log)
        {
            _log = log;
            RealLibrary.CopyIndex(_temp.File("libreria.bin"));
            _tracks = LibraryIndex.Load(_temp.File("libreria.bin"))!;
        }

        public void Dispose() => _temp.Dispose();

        private void Report(string name, string summary, IEnumerable<string> lines)
        {
            string path = Path.Combine(Project.Results("vera"), name + ".txt"), old = Path.Combine(Project.Results("vera"), name + ".prima.txt");
            if (File.Exists(path)) { File.Delete(old); File.Move(path, old); }
            File.WriteAllLines(path, new[] { _tracks.Count + " brani. " + summary, "" }.Concat(lines));
            _log.WriteLine(summary + " > " + path);
        }

        private string Short(string path) => _folders.Where(f => path.StartsWith(f + "\\", StringComparison.OrdinalIgnoreCase)).Select(f => path.Substring(f.Length + 1)).FirstOrDefault() ?? path;

        [Fact]
        public void Dati_scritti_male()
        {
            var items = Untidy.Find(_tracks);
            List<string> lines = items.GroupBy(i => i.Kind).SelectMany(kind => new[] { $"== {kind.Key}: {kind.Count()}" }.Concat(kind.Select(i => $"  {i.Edits.Count,3}  [{i.Before}] > [{i.After}]   {i.Why}   {Short(i.Edits[0].Track.Path)}"))).ToList();
            // Quelli lasciati stare che somigliano a un errore: qui si vede se una regola è troppo prudente.
            var touched = new HashSet<Track>(items.SelectMany(i => i.Edits.Select(e => e.Track)));
            var doubtful = _tracks.Where(t => !touched.Contains(t) && t.Title.Length > 0 && (char.IsDigit(t.Title[0]) || t.Title.Contains("_") || t.Title.Contains(" - ") && Placeholder.IsArtist(t.Artist))).ToList();
            lines.Add($"== Lasciati stare, da guardare: {doubtful.Count}");
            lines.AddRange(doubtful.Select(t => $"       [{t.Title}] traccia {t.Number}, {t.Artist}   {Short(t.Path)}"));
            Report("scritti-male", $"{items.Count} proposte per {items.Sum(i => i.Edits.Count)} brani", lines);
        }

        [Fact]
        public void Doppioni()
        {
            var sets = Duplicates.Find(_tracks);
            Stopwatch patience = Stopwatch.StartNew();
            string Compare(DuplicateSet set)
            {
                if (patience.Elapsed.TotalSeconds > 50) return "non confrontati";
                int same = 0, other = 0, gone = 0;
                foreach ((Track drop, Track keep) in set.Pairs)
                    try { if (AudioShape.IsSameMusic(drop.Path, keep.Path, false)) same++; else other++; }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is TagLib.CorruptFileException) { gone++; }
                return $"uguali {same}, diversi {other}, illeggibili {gone}";
            }
            Report("doppioni", $"{sets.Count} doppioni, {sets.Sum(s => s.Pairs.Count)} copie", sets.Select(s =>
                $"{s.Pairs.Count,3} copie, {s.Rest} altri brani   {Compare(s)}\r\n     via   {Short(s.Drop)}  ({s.Pairs[0].Drop.Extension} {Duplicates.Kbps(s.Pairs[0].Drop):0})\r\n     resta {Short(s.Keep)}  ({s.Pairs[0].Keep.Extension} {Duplicates.Kbps(s.Pairs[0].Keep):0})"));
        }

        /// <summary>Un album ogni tanti, per stare in un minuto; accanto a ogni proposta le due immagini, perché qui giudicano gli occhi.</summary>
        [Fact]
        public void Copertine_fuori_posto()
        {
            var catalog = Catalog.Build(_tracks);
            catalog.Attach(_tracks);
            var albums = catalog.Albums.Where(OddCovers.IsWorthLooking).OrderBy(a => StableHash.Of(a.Key), StringComparer.Ordinal).ToList();
            string pictures = Path.Combine(Project.Results("vera"), "copertine");
            if (Directory.Exists(pictures)) Directory.Delete(pictures, true);
            Directory.CreateDirectory(pictures);
            var lines = new List<string>();
            var clock = Stopwatch.StartNew();
            int seen = 0, read = 0;
            foreach (var album in albums)
            {
                if (clock.Elapsed.TotalSeconds > 50) break;
                seen++;
                read += album.Tracks.Count;
                if (!(OddCovers.Judge(album, t => TagReader.ReadCover(t.Path) is byte[] bytes ? CoverStore.PrintOf(bytes) : null) is OddCover odd)) continue;
                int number = lines.Count + 1;
                File.WriteAllBytes(Path.Combine(pictures, number + " adesso.jpg"), TagReader.ReadCover(odd.Odd[0].Path)!);
                File.WriteAllBytes(Path.Combine(pictures, number + " come gli altri.jpg"), TagReader.ReadCover(odd.Right[0].Path)!);
                lines.Add($"{number,3}. {odd.Odd.Count} su {odd.Odd.Count + odd.Right.Count}   {album.Artist}, {album.Title}: {string.Join("; ", odd.Odd.Take(4).Select(t => t.DisplayTitle))}");
            }
            Report("copertine", $"{lines.Count} proposte in {seen} album su {albums.Count}, {clock.ElapsedMilliseconds / Math.Max(1, read)} ms per brano", lines);
        }

        [Theory, InlineData(false, "nomi"), InlineData(true, "nomi-e-cartelle")]
        public void Nomi_dei_file(bool folders, string name)
        {
            var catalog = Catalog.Build(_tracks);
            catalog.Attach(_tracks);
            var copies = new HashSet<Track>(Duplicates.Find(_tracks).SelectMany(d => d.Pairs.Select(p => p.Drop)));
            var plan = FileNames.Plan(catalog, _tracks, _folders, folders, copies);
            Report(name, $"{plan.Groups.Sum(g => g.Moves.Count)} file in {plan.Groups.Count} cartelle, {plan.WithoutData} senza dati, {plan.Copies} copie", plan.Groups.SelectMany(g => g.Moves).Select(m => Short(m.Track.Path) + "\r\n     > " + Short(m.To)));
        }
    }

    /// <summary>
    /// Quanto ci mette il vero Moosek.exe sulla libreria vera: aprirsi, leggerla da capo, suonare. Mette a confronto quello appena
    /// compilato con quello consegnato. A richiesta e da solo (Gruppo=misure), a computer tranquillo; dura circa un minuto.
    /// </summary>
    [Trait("Gruppo", "misure")]
    public sealed class SpeedTests : IDisposable
    {
        private readonly TempFolder _temp = new TempFolder();
        private readonly ITestOutputHelper _log;
        private readonly string _built;

        public SpeedTests(ITestOutputHelper log)
        {
            _log = log;
            _built = RealProgram.CopyTo(_temp.File("compilato"), "Moosek.exe");
        }

        public void Dispose() => _temp.Dispose();

        private string Profile(string name, bool withIndex)
        {
            string profile = _temp.File(name);
            RealProgram.Prepare(profile, RealLibrary.Folders.ToArray());
            if (withIndex) RealLibrary.CopyIndex(Path.Combine(profile, "cache", "libreria.bin"));
            return profile;
        }

        private static double Cpu(RealProgram program) { program.Process.Refresh(); return program.Process.TotalProcessorTime.TotalMilliseconds; }
        private static double Median(IEnumerable<double> values) { var sorted = values.OrderBy(v => v).ToList(); return sorted[sorted.Count / 2]; }

        [Fact]
        public void Sulla_libreria_vera() => RealProgram.OnItsDesktop(() =>
        {
            var programs = new List<(string Name, string Exe, string Profile, List<double> Window, List<double> Cpu)> { ("compilato", _built, Profile("a", true), new List<double>(), new List<double>()) };
            if (Project.Delivered("Moosek.exe") is string delivered && !File.ReadAllBytes(delivered).SequenceEqual(File.ReadAllBytes(_built))) programs.Add(("consegnato", delivered, Profile("b", true), new List<double>(), new List<double>()));
            for (int round = -1; round < 5; round++) // il primo giro non conta: Windows non ha ancora letto niente
                foreach (var one in programs)
                {
                    var clock = Stopwatch.StartNew();
                    using var program = RealProgram.Start(one.Exe, $"--profilo \"{one.Profile}\"");
                    RealProgram.Until(() => program.Window != IntPtr.Zero, "la finestra");
                    double seen = clock.Elapsed.TotalMilliseconds;
                    Thread.Sleep(1500);
                    double cpu = Cpu(program);
                    program.Close();
                    if (round >= 0) { one.Window.Add(seen); one.Cpu.Add(cpu); }
                }
            foreach (var one in programs) _log.WriteLine($"apertura, {one.Name}: finestra dopo {Median(one.Window):0} ms, processore {Median(one.Cpu):0} ms");

            string fresh = Profile("nuovo", false), index = Path.Combine(fresh, "cache", "libreria.bin"), song = _temp.File("brano.wav");
            using (var program = RealProgram.Start(_built, $"--profilo \"{fresh}\""))
            {
                var clock = Stopwatch.StartNew();
                while (!File.Exists(index) && clock.Elapsed.TotalSeconds < 120) Thread.Sleep(100);
                _log.WriteLine($"prima lettura di tutta la libreria: {clock.Elapsed.TotalSeconds:0.0} s, processore {Cpu(program) / 1000:0.0} s, {new FileInfo(index).Length / 1024} KB di indice");
                program.Close();
            }

            Showcase.WriteSong(song);
            using (var program = RealProgram.Start(_built, $"--profilo \"{programs[0].Profile}\" \"{song}\""))
            {
                program.WaitForTitle("brano");
                Thread.Sleep(8000); // la forma d'onda e il volume si misurano una volta sola
                double before = Cpu(program);
                var clock = Stopwatch.StartNew();
                Thread.Sleep(10000);
                _log.WriteLine($"in ascolto: {(Cpu(program) - before) / clock.Elapsed.TotalMilliseconds:0.0%} di un processore, {program.Process.PrivateMemorySize64 >> 20} MB");
                program.Close();
            }
            Assert.False(File.Exists(Path.Combine(programs[0].Profile, "cache", "errori.txt")), "Moosek ha registrato degli errori");
        });
    }
}
