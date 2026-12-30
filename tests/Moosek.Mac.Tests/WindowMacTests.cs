using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Moosek.Audio;
using Moosek.Library;
using Moosek.Tags;
using Moosek.UI;
using Xunit;
using Track = Moosek.Library.Track;

[assembly: AvaloniaTestApplication(typeof(Moosek.Tests.HeadlessMoosek))]
[assembly: CollectionBehavior(DisableTestParallelization = true)] // il profilo di Moosek è uno per processo

namespace Moosek.Tests
{
    public static class HeadlessMoosek
    {
        [System.Runtime.CompilerServices.ModuleInitializer]
        internal static void Prepare() => Program.Prepare(); // serve anche alle prove senza finestra

        public static AppBuilder BuildAvaloniaApp()
        {
            return AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
        }
    }

    /// <summary>
    /// La finestra per Mac, usata come la userebbe una persona: tasti e clic veri, file veri in una cartella temporanea,
    /// senza scheda sonora e senza internet. Un passo che non riesce non ferma gli altri, e di ognuno resta un'immagine.
    /// </summary>
    public sealed class WindowMacTests : IDisposable
    {
        private readonly TempFolder _temp = new TempFolder();
        private readonly List<string> _wrong = new List<string>();
        private readonly string _photos = Environment.GetEnvironmentVariable("MOOSEK_FOTO") ?? "";
        private MainWindow _window = null!;
        private Core _core = null!;

        public WindowMacTests() => AppPaths.UseFolder(_temp.File("profilo"));
        public void Dispose() => _temp.Dispose();

        private Shell Shell => _window.Shell;
        private CrateView Crate => _window.Crate;
        private object? Focused => _window.FocusManager!.GetFocusedElement();

        private async Task Until(Func<bool> condition, string what, double seconds = 40)
        {
            for (var clock = Stopwatch.StartNew(); !condition(); await Task.Delay(15))
                if (clock.Elapsed.TotalSeconds > seconds) throw new TimeoutException("Mai successo: " + what);
            await Settle();
        }

        private static async Task Settle()
        {
            for (int i = 0; i < 3; i++) { await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); await Task.Delay(20); }
        }

        private async Task Press(Key key, RawInputModifiers with = RawInputModifiers.None, string? text = null)
        {
            _window.KeyPress(key, with, PhysicalKey.None, text);
            _window.KeyRelease(key, with, PhysicalKey.None, text);
            await Settle();
        }

        private async Task Click(Control target, int times = 1, MouseButton button = MouseButton.Left)
        {
            var at = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), _window) ?? throw new InvalidOperationException("Non si vede: " + target);
            _window.MouseMove(at);
            for (int i = 0; i < times; i++) { _window.MouseDown(at, button); _window.MouseUp(at, button); }
            await Settle();
        }

        private async Task Step(string name, Func<Task> run)
        {
            try { await run(); }
            catch (Exception e) { _wrong.Add(name + ": " + (e is TimeoutException || e is Xunit.Sdk.XunitException ? e.Message : e.ToString())); }
            await Task.Delay(500); // i colori e i fogli finiscono di muoversi
            await Settle();
            if (_photos.Length == 0) return;
            Directory.CreateDirectory(_photos);
            using var frame = _window.CaptureRenderedFrame();
            frame?.Save(Path.Combine(_photos, name + ".png"));
        }

        private T Find<T>(Func<T, bool>? which = null) where T : Control => _window.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.IsEffectivelyVisible && (which == null || which(c))) ?? throw new InvalidOperationException("Non c'è: " + typeof(T).Name);
        private TrackList List => Crate.Page.View.GetVisualDescendants().OfType<TrackList>().Concat(Crate.Page.View is TrackList self ? new[] { self } : Array.Empty<TrackList>()).First();
        private Track Song(string title) => _core.Library.Tracks.First(t => t.DisplayTitle == title);
        private static string TitleInFile(string path) { var track = new Track(path); TagReader.Fill(track); return track.Title; }

        [AvaloniaFact(Timeout = 300000)]
        [Trait("Gruppo", "finestra")]
        public async Task Si_usa_dall_inizio_alla_fine()
        {
            string music = Directory.CreateDirectory(_temp.File("Musica")).FullName;
            int songs = Showcase.Fill(music);
            _core = new Core(a => Dispatcher.UIThread.Post(a), new AudioEngine(rate => new SilentOutput(rate)), new FakeWeb(), new FakeBin(_temp.File("cestino")));
            _core.Settings.Folders = new List<string> { music };
            _core.Settings.Theme = "chiaro";
            _core.Start();
            _window = new MainWindow(_core);
            _window.Show();
            var player = _core.Player;

            await Step("01-brani", async () =>
            {
                await Until(() => _core.Library.Tracks.Count == songs && _core.Library.Catalog.Albums.Count == 12, songs + " brani in dodici album");
                Assert.Equal(songs, List.Rows.Count);
                Assert.True(List.GetRealizedContainers().Count() < 40, "crea solo le righe che si vedono");
            });
            await Step("02-doppio-clic", async () =>
            {
                List.Reveal(Song("Quasi estate"));
                await Settle();
                await Click(_window.GetVisualDescendants().OfType<ListBoxItem>().First(i => i.DataContext is TrackRow row && row.Track == Song("Quasi estate")), times: 2);
                await Until(() => player.IsPlaying && player.Current == Song("Quasi estate"), "suona il brano su cui si è fatto doppio clic");
                await Until(() => Find<LyricsView>().IsSynced, "il testo sincronizzato");
                Assert.NotEqual(SleeveColors.Idle, Tints.Colors);
            });
            await Step("03-spazio", async () =>
            {
                await Press(Key.Space, text: " ");
                await Until(() => !player.IsPlaying, "lo spazio mette in pausa");
                await Press(Key.Space, text: " ");
                await Until(() => player.IsPlaying, "lo spazio riprende");
                await Press(Key.Right, RawInputModifiers.Shift);
                await Until(() => player.Position.TotalSeconds >= 5, "avanti di cinque secondi");
            });
            await Step("04-album", async () =>
            {
                await Press(Key.D2, RawInputModifiers.Meta);
                Assert.IsType<AlbumsPage>(Crate.Page);
                await Until(() => _window.GetVisualDescendants().OfType<AlbumTile>().Count(t => t.IsEffectivelyVisible) >= 8, "le copertine");
            });
            await Step("05-un-album", async () =>
            {
                await Click(Find<AlbumTile>(t => t.Album!.Title == "Binari"));
                Assert.Equal("Binari", Assert.IsType<AlbumPage>(Crate.Page).Album.Title);
                Assert.Equal(7, List.Rows.OfType<TrackRow>().Count());
            });
            await Step("06-tastiera-nell-elenco", async () =>
            {
                List.FocusFirst();
                await Settle();
                await Press(Key.Down);
                await Press(Key.Enter);
                await Until(() => player.Current?.DisplayTitle == "Binario tronco", "Invio suona il secondo brano");
                await Press(Key.Right, RawInputModifiers.Meta);
                await Until(() => player.Current?.DisplayTitle == "Coincidenze", "⌘→ passa al successivo");
            });
            await Step("07-indietro", async () => { await Press(Key.Escape); Assert.IsType<AlbumsPage>(Crate.Page); });
            await Step("08-artisti", async () =>
            {
                await Press(Key.D3, RawInputModifiers.Meta);
                Assert.IsType<ArtistsPage>(Crate.Page);
                await Settle();
                Assert.Contains(List.Rows, r => r is AlbumRow);
                Assert.All(_window.GetVisualDescendants().OfType<ListBox>().Where(l => l.IsEffectivelyVisible), l => Assert.All(l.GetVisualDescendants().OfType<ListBoxItem>(), i => Assert.True(i.Bounds.Width <= l.Bounds.Width, "una riga è più larga del suo elenco")));
            });
            await Step("09-nuova-playlist", async () =>
            {
                Shell.NewPlaylist(_core.Library.Tracks.Take(3).ToList());
                await Until(() => Crate.Page is PlaylistsPage && Focused is TextBox, "si può scrivere subito il nome");
                _window.KeyTextInput("Per_il viaggio");
                await Press(Key.Enter);
                await Until(() => _core.Playlists.Items.Any(p => p.Name == "Per_il viaggio"), "la playlist prende il nome");
                Assert.Equal(3, List.Rows.OfType<TrackRow>().Count());
            });
            await Step("10-riordino", async () =>
            {
                var before = List.Rows.OfType<TrackRow>().Select(r => r.Track).ToList();
                List.FocusFirst();
                await Settle();
                await Press(Key.Down, RawInputModifiers.Alt);
                Assert.Equal(new[] { before[1], before[0], before[2] }, List.Rows.OfType<TrackRow>().Select(r => r.Track));
                await Press(Key.Z, RawInputModifiers.Meta);
                await Until(() => List.Rows.OfType<TrackRow>().Select(r => r.Track).SequenceEqual(before), "⌘Z rimette l'ordine di prima");
            });
            await Step("11-ricerca", async () =>
            {
                await Press(Key.S, text: "s");
                await Settle();
                _window.KeyTextInput("ale");
                await Settle();
                Assert.Equal("sale", Crate.Query);
                Assert.IsType<SearchPage>(Crate.Page);
                Assert.Contains(List.Rows.OfType<TrackRow>(), r => r.Track.DisplayTitle == "Sale");
            });
            await Step("12-ricerca-chiusa", async () => { await Press(Key.Escape); Assert.Equal("", Crate.Query); });
            await Step("13-modifica", async () =>
            {
                await Press(Key.D1, RawInputModifiers.Meta);
                List.Reveal(Song("Limatura"));
                await Press(Key.E, RawInputModifiers.Meta);
                Assert.IsType<EditSheet>(Crate.Sheet);
                await Until(() => Focused is TextBox, "il titolo pronto da scrivere");
            });
            await Step("14-salva-e-annulla", async () =>
            {
                string path = Song("Limatura").Path;
                await Press(Key.A, RawInputModifiers.Meta);
                _window.KeyTextInput("Limatura fine");
                await Press(Key.S, RawInputModifiers.Meta);
                await Until(() => TitleInFile(path) == "Limatura fine" && _core.Library.Tracks.Any(t => t.DisplayTitle == "Limatura fine"), "il titolo nuovo nel file");
                Assert.False(Crate.HasSheet);
                List.FocusFirst();
                await Settle();
                await Press(Key.Z, RawInputModifiers.Meta);
                await Until(() => TitleInFile(path) == "Limatura", "⌘Z rimette il titolo di prima");
            });
            await Step("15-impostazioni", async () => { await Press(Key.OemComma, RawInputModifiers.Meta); Assert.IsType<SettingsSheet>(Crate.Sheet); });
            await Step("16-equalizzatore", async () =>
            {
                await Press(Key.T, RawInputModifiers.Meta);
                Assert.IsType<EqualizerSheet>(Crate.Sheet);
                Shell.SetBands(EqualizerPresets.All[2].Gains);
                await Settle();
                Assert.True(_core.Settings.Equalizer);
            });
            await Step("17-coda-e-scuro", async () =>
            {
                await Press(Key.Escape);
                Assert.False(Crate.HasSheet);
                Shell.PlayInOrder(Song("Alta marea").AlbumGroup!.Tracks, "Sale");
                await Click(Find<RadioButton>(r => r.Content as string == "Coda"));
                _window.SetTheme("scuro");
                await Settle();
                Assert.True(Tints.IsDark);
                Assert.True(_window.Sleeve.GetVisualDescendants().OfType<TrackList>().Single().Rows.Count > 1);
            });
            await Step("18-menu", async () =>
            {
                List.Reveal(Song("Boa 14"));
                await Settle();
                await Click(_window.GetVisualDescendants().OfType<ListBoxItem>().First(i => i.DataContext is TrackRow row && row.Track == Song("Boa 14") && i.FindAncestorOfType<CrateView>() != null), button: MouseButton.Right);
            });
            await Step("19-stretta", async () =>
            {
                await Press(Key.Escape);
                (_window.Width, _window.Height) = (_window.MinWidth, _window.MinHeight);
                await Settle();
                await Press(Key.D3, RawInputModifiers.Meta);
                await Settle();
                Assert.Equal(_window.ClientSize.Width, _window.Sleeve.Bounds.Width + Crate.Bounds.Width, 1.0); // niente esce dal bordo
            });
            _window.Close();
            _core.Dispose();
            Assert.True(_wrong.Count == 0, string.Join("\n\n", _wrong));
        }

        [AvaloniaFact(Timeout = 60000)]
        [Trait("Gruppo", "finestra")]
        public async Task Senza_musica_invita_a_scegliere_una_cartella()
        {
            _core = new Core(a => Dispatcher.UIThread.Post(a), new AudioEngine(rate => new SilentOutput(rate)), new FakeWeb(), new FakeBin(_temp.File("cestino")));
            _core.Settings.Folders = new List<string> { Directory.CreateDirectory(_temp.File("vuota")).FullName };
            _core.Start();
            _window = new MainWindow(_core);
            _window.Show();
            await Step("20-vuota", () => Until(() => _window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == "Qui non c'è ancora musica"), "l'invito"));
            _window.Close();
            _core.Dispose();
            Assert.True(_wrong.Count == 0, string.Join("\n", _wrong));
        }

        [Fact]
        public void Le_licenze_ci_sono_tutte()
        {
            var names = typeof(Shell).Assembly.GetManifestResourceNames();
            foreach (string name in new[] { "Avalonia", "DotNet", "HarfBuzz", "SkiaSharp", "TagLibSharp", "National Park", "Phosphor" }) Assert.Contains("Moosek.Licenze." + name + ".txt", names);
        }
    }
}
