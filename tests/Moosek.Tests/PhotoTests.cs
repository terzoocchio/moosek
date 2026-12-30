using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Moosek.Library;
using Moosek.Playback;
using Moosek.UI;
using Xunit;
using Xunit.Abstractions;
using static Moosek.Tests.Hands;
using Track = Moosek.Library.Track;

namespace Moosek.Tests
{
    /// <summary>
    /// Le pagine di Moosek in una cartella di immagini, da guardare dopo aver cambiato l'aspetto di qualcosa: qui dentro
    /// nessuno controlla se sono belle. Si fanno a richiesta, con la libreria finta (Gruppo=foto) o con quella vera (Gruppo=vera).
    /// </summary>
    public abstract class Photos : WindowCase
    {
        private readonly IDisposable _still = Pretend("ClientAreaAnimation", false); // niente movimenti: quello che si vede è già arrivato al suo posto

        private readonly ITestOutputHelper _log;
        private readonly HashSet<string> _folders = new HashSet<string>();

        protected Photos(UiThread ui, ITestOutputHelper log) : base(ui) => _log = log;

        public override void Dispose()
        {
            foreach (string folder in _folders) _log.WriteLine(folder);
            base.Dispose();
            _still.Dispose();
        }

        /// <summary>La sottocartella dove vanno le immagini.</summary>
        protected abstract string Place { get; }
        /// <summary>Quante righe deve mostrare almeno ogni parte di "Da sistemare". Nella libreria finta c'è un caso di ognuna.</summary>
        protected virtual int FewestRows => 0;
        /// <summary>Apre la libreria da fotografare.</summary>
        private protected abstract Task OpenLibrary(string theme, bool messy = false);

        [Theory, InlineData("chiaro"), InlineData("scuro")]
        public void Ogni_pagina(string theme) => Run(async () =>
        {
            await OpenLibrary(theme);
            await Shot(theme, "01 brani, niente in ascolto");
            var album = await PlayRecord();
            await Shot(theme, "02 brani");
            foreach (string section in new[] { "album", "artisti", "playlist", "sistemare" })
            {
                Crate.Select(section);
                await Shot(theme, "03 " + section);
            }
            Window.OpenAlbum(album, null);
            await Shot(theme, "04 un album");
            Crate.Select("album");
            var albums = (AlbumsPage)Crate.Page;
            albums.Back(); // dall'album alla griglia
            await ShotOfMenu(albums.FilterMenu(), Field<Button>(albums, "_filterButton"), "", theme, "04 filtro degli album");
            Shell.ToggleFavorite(new[] { album.Tracks[0], album.Tracks[2] });
            Shell.NewPlaylist(PlaylistRules.Parse("genere=" + Uri.EscapeDataString(album.Tracks[0].Genre) + ";dal=1990")!);
            await Shot(theme, "04 playlist con regole");
            Window.OpenSheet(new RulesSheet(Shell, Core.Playlists.Items.First(p => p.Rules != null)));
            await Shot(theme, "07 regole");
            Window.CloseSheet();
            Crate.StartSearch(album.Artist.Substring(0, 3));
            await Shot(theme, "05 ricerca");
            Crate.Select("brani");
            Window.OpenEditor(new[] { album.Tracks[0] }, false);
            await Shot(theme, "06 modifica");
            Window.OpenSheet(new SettingsSheet(Shell));
            await Shot(theme, "07 impostazioni");
            Shell.SetBands(new double[] { 4, 3, 2, 0, -1, -1, 1, 2, 3, 3 });
            Window.OpenSheet(new EqualizerSheet(Shell));
            await Shot(theme, "07 equalizzatore");
            Shell.SetEqualizer(false);
            Window.CloseSheet();
            Sleeve.QueueTab.IsChecked = true;
            await Shot(theme, "08 coda");
            Shell.Play(album.Tracks, album.Tracks.Count - 1, album.Title);
            Player.Pause();
            await Shot(theme, "09 coda, brani simili");
            await PlayRecord();
            foreach (string item in new[] { "Ferma", "Uscita", "Dissolvenza" }) await ShotOfMenu(Menus.ForListening(Shell), Sleeve.OptionsButton, item, theme, "10 opzioni di ascolto, " + item.ToLowerInvariant());
            Core.Sleep.Start(TimeSpan.FromMinutes(30));
            Sleeve.LyricsTab.IsChecked = true;
            await Shot(theme, "11 timer");
            ((SleeveView.IFrame)Window).ToggleFull();
            await Shot(theme, "12 a tutta finestra");
        });

        [Fact]
        public void Ogni_misura() => Run(async () =>
        {
            await OpenLibrary("chiaro");
            await PlayRecord();
            foreach (var (name, width, height) in new[] { ("grande", 1600, 900), ("bassa", 900, 560), ("stretta", 640, 700), ("mini", 420, 148) })
            {
                (Window.Width, Window.Height) = (width, height);
                await Shot("misure", name);
            }
        });

        [Fact]
        public void Da_sistemare() => Run(async () =>
        {
            await OpenLibrary("chiaro", messy: true);
            Crate.Select("sistemare");
            var page = (FixPage)Crate.Page;
            foreach (string part in new[] { "Dati mancanti", "Scritti male", "Doppioni", "Copertine", "Nomi dei file" })
            {
                page.Open(part);
                await Until(() => part != "Copertine" || !Field<TextBlock>(page.Part, "_status").Text.StartsWith("Guardo"), "copertine guardate");
                await Until(() => page.Part.IsLoaded && page.Part.Shown.OfType<DuplicateRow>().All(r => r.IsKnown), part, 90);
                Assert.InRange(page.Part.Shown.Count, FewestRows, int.MaxValue);
                await Shot("sistemare", part);
                if (page.Part.Shown.FirstOrDefault(r => r.HasLines) is FixRow row)
                {
                    row.IsOpen = true;
                    await Shot("sistemare", part + ", una riga aperta");
                }
                Window.Width = 780;
                await Shot("sistemare", part + ", stretta");
                Window.Width = 1180;
            }
        });

        /// <summary>Come si vede con il contrasto elevato, senza cambiare le impostazioni di Windows.</summary>
        [Fact]
        public void Con_il_contrasto_elevato() => Run(async () =>
        {
            using var contrast = Pretend("HighContrast", true);
            await OpenLibrary("chiaro", messy: true);
            Theme.SetMode("chiaro");
            var album = await PlayRecord();
            await Shot("contrasto", "brani");
            Crate.Select("artisti");
            await Shot("contrasto", "artisti");
            Crate.Select("sistemare");
            ((FixPage)Crate.Page).Open("Scritti male");
            await Until(() => ((FixPage)Crate.Page).Part.IsLoaded, "scritti male");
            await Shot("contrasto", "scritti male");
            Window.OpenEditor(new[] { album.Tracks[0] }, false);
            await Shot("contrasto", "modifica");
            Window.OpenSheet(new SettingsSheet(Shell));
            await Shot("contrasto", "impostazioni");
            await ShotOfMenu(Menus.ForListening(Shell), Sleeve.OptionsButton, "Uscita", "contrasto", "opzioni di ascolto");
        });

        /// <summary>Fa credere a questo programma che in Windows un'impostazione sia diversa. Con Dispose torna a chiederla a Windows.</summary>
        private static IDisposable Pretend(string setting, bool value)
        {
            const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Static;
            var known = (BitArray)typeof(SystemParameters).GetField("_cacheValid", Hidden)!.GetValue(null)!;
            int slot = (int)Enum.Parse(typeof(SystemParameters).GetNestedType("CacheSlot", BindingFlags.NonPublic)!, setting);
            typeof(SystemParameters).GetField("_" + char.ToLowerInvariant(setting[0]) + setting.Substring(1), Hidden)!.SetValue(null, value);
            known[slot] = true;
            return new Pretence(() => known[slot] = false);
        }

        private sealed class Pretence : IDisposable
        {
            private readonly Action _end;
            public Pretence(Action end) => _end = end;
            public void Dispose() => _end();
        }

        /// <summary>Mette su un disco con la copertina, da un brano abbastanza lungo da non finire mentre si fotografa.</summary>
        private async Task<Album> PlayRecord()
        {
            var album = Library.Catalog.Albums.OrderBy(a => a.Title != "Quasi estate").First(a => a.Tracks.Count > 6 && a.CoverTrack != null && a.CoverTrack.Cover != CoverSource.None);
            await Play(album.Tracks.FirstOrDefault(t => t.Size > 1_000_000) ?? album.Tracks[0]);
            return album;
        }

        private protected async Task Play(Track song, double seconds = 0)
        {
            Shell.Play(song.AlbumGroup!.Tracks, song.AlbumGroup.Tracks.ToList().IndexOf(song), song.Album);
            if (seconds > 0) Player.Seek(TimeSpan.FromSeconds(seconds));
            await Until(() => Player.Engine.Now.Playing, "in ascolto");
            for (var clock = Stopwatch.StartNew(); Core.Analysis.Find(song.Path) == null && clock.Elapsed.TotalSeconds < 20;) await Task.Delay(20); // la forma d'onda aspetta che il computer sia libero: se lo è troppo poco, si vede senza
        }

        private async Task ShotOfMenu(ContextMenu menu, FrameworkElement below, string item, string folder, string name)
        {
            Menus.Open(menu, below, below);
            await Settle();
            if (item.Length > 0) menu.Items.OfType<MenuItem>().First(i => (System.Windows.Automation.AutomationProperties.GetName(i) ?? "").StartsWith(item)).IsSubmenuOpen = true;
            await Shot(folder, name);
            menu.IsOpen = false;
            await Settle();
        }

        /// <summary>Fotografa la finestra. I menu aperti stanno in finestre loro, e vanno in immagini a parte.</summary>
        private protected async Task Shot(string folder, string name)
        {
            await Settle();
            await Task.Delay(250); // la copertina grande e i suoi colori
            await Until(() => (int)CoversLoading.GetValue(null)! == 0, "copertine caricate");
            _folders.Add(folder = Project.Results(Path.Combine(Place, folder)));
            Save((FrameworkElement)VisualTreeHelper.GetChild(Window, 0), Path.Combine(folder, name + ".png"), Sharpness);
            int menu = 0;
            var window = new WindowInteropHelper(Window).Handle;
            foreach (var source in PresentationSource.CurrentSources.OfType<HwndSource>().Where(s => s.Handle != window))
                if (source.RootVisual is FrameworkElement popup && popup.IsVisible && popup.ActualWidth > 0) Save(popup, Path.Combine(folder, $"{name}, menu {++menu}.png"), Sharpness);
        }

        private static readonly FieldInfo CoversLoading = typeof(CoverLoader).GetField("_running", BindingFlags.NonPublic | BindingFlags.Static)!;

        /// <summary>Quanti punti per ogni unità di misura della finestra.</summary>
        protected double Sharpness { get; set; } = 1;

        private static void Save(FrameworkElement element, string path, double sharpness)
        {
            var picture = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth * sharpness), (int)Math.Ceiling(element.ActualHeight * sharpness), 96 * sharpness, 96 * sharpness, PixelFormats.Pbgra32);
            picture.Render(element);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(picture));
            using var file = File.Create(path);
            encoder.Save(file);
        }
    }

    /// <summary>Con la libreria finta: le stesse immagini su ogni PC, comprese quelle del README.</summary>
    [Collection("finestra"), Trait("Gruppo", "foto")]
    public sealed class PhotoTests : Photos
    {
        public PhotoTests(UiThread ui, ITestOutputHelper log) : base(ui, log) { }

        protected override string Place => "foto";
        protected override int FewestRows => 1;

        private protected override async Task OpenLibrary(string theme, bool messy = false)
        {
            int songs = Showcase.Fill(Music) + (messy ? Showcase.Mess(Music) : 0);
            await Open(songs);
            Window.SetTheme(theme);
            foreach (var track in Library.Tracks.Where(t => t.DurationMs < 10000)) // i file sono tutti di due secondi: nell'elenco se ne vedono di verosimili
            {
                track.DurationMs = (135 + track.Title.Sum(c => c * 31) % 210) * 1000; // dal titolo: uguali a ogni giro, e in due copie dello stesso brano
                track.Refresh();
            }
            Library.TagsChanged();
            var all = Library.Tracks.Select(t => t.Path).OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var (name, every, from) in new[] { ("Viaggio di notte", 5, 1), ("Cucina", 7, 3), ("Per correre", 4, 2) }) Core.Playlists.Create(name, all.Where((_, i) => i % every == from));
            await Settle();
        }

        /// <summary>Hanno già il nome che portano in docs/immagini: se vanno bene, basta copiarle lì.</summary>
        [Fact]
        public void Le_immagini_del_README() => Run(async () =>
        {
            await OpenLibrary("chiaro");
            await Play(Find("Quasi estate"), 65.6);
            Crate.Select("album");
            await Shot("readme", "moosek");
            ((SleeveView.IFrame)Window).ToggleFull();
            await Shot("readme", "moosek-testo");
            ((SleeveView.IFrame)Window).ToggleFull();
            Window.SetTheme("scuro");
            await Play(Find("Notte di San Rocco"), 131);
            Sleeve.QueueTab.IsChecked = true;
            await Shot("readme", "moosek-scuro");
            Shell.SetBands(new double[] { 4, 3, 2, 0, -1, -1, 1, 2, 3, 3 });
            Window.OpenSheet(new EqualizerSheet(Shell));
            await Shot("readme", "moosek-equalizzatore");
        });

        /// <summary>Il doppio più fitte, da mettere dentro le grafiche per i social.</summary>
        [Fact]
        public void Le_immagini_per_i_social() => Run(async () =>
        {
            Sharpness = 2;
            await OpenLibrary("chiaro");
            VisualTreeHelper.SetRootDpi(Window, new DpiScale(2, 2)); // anche le copertine si leggono grandi il doppio
            await Play(Find("Quasi estate"), 65.6);
            Shell.ToggleFavorite(new[] { Find("Quasi estate") });
            Crate.Notifications.Visibility = Visibility.Hidden;
            Crate.Select("album");
            await Shot("social", "album");
            ((SleeveView.IFrame)Window).ToggleFull();
            await Shot("social", "testo");
            ((SleeveView.IFrame)Window).ToggleFull();
            Shell.NewPlaylist(PlaylistRules.Parse("dal=2015;al=2019;ascolti=mai")!);
            await Settle();
            Window.OpenSheet(new RulesSheet(Shell, Core.Playlists.Items.First(p => p.Rules != null)));
            await Shot("social", "regole");
            Window.CloseSheet();
            Window.SetTheme("scuro");
            await Play(Find("Notte di San Rocco"), 131);
            Crate.Select("brani");
            Sleeve.QueueTab.IsChecked = true;
            await Shot("social", "scuro");
            Shell.SetBands(new double[] { 4, 3, 2, 0, -1, -1, 1, 2, 3, 3 });
            Window.OpenSheet(new EqualizerSheet(Shell));
            await Shot("social", "equalizzatore");
            Window.CloseSheet();
            Window.SetTheme("chiaro");
            (Window.Width, Window.Height) = (420, 148);
            await Shot("social", "mini");
        });

        [Fact]
        public void L_immagine_social_di_Da_sistemare() => Run(async () =>
        {
            Sharpness = 2;
            await OpenLibrary("chiaro", messy: true);
            VisualTreeHelper.SetRootDpi(Window, new DpiScale(2, 2));
            await Play(Find("Controluce"));
            Player.Pause();
            Crate.Select("sistemare");
            var page = (FixPage)Crate.Page;
            page.Open("Scritti male");
            await Until(() => page.Part.IsLoaded, "scritti male");
            await Shot("social", "sistemare");
        });

        [Fact]
        public void L_immagine_di_Da_sistemare() => Run(async () =>
        {
            await OpenLibrary("chiaro", messy: true);
            await Play(Find("Controluce"));
            Player.Pause();
            Crate.Select("sistemare");
            var page = (FixPage)Crate.Page;
            page.Open("Scritti male");
            await Until(() => page.Part.IsLoaded, "scritti male");
            await Shot("readme", "moosek-in-ordine");
        });

        [Fact]
        public void Senza_musica() => Run(async () =>
        {
            await Open(0);
            foreach (string section in new[] { "brani", "album", "artisti", "playlist" })
            {
                Crate.Select(section);
                await Shot("vuota", section);
            }
            Crate.StartSearch("ciao");
            await Shot("vuota", "ricerca");
        });
    }

    /// <summary>
    /// Con la libreria di chi usa questo PC: lì ci sono i titoli lunghi e le copertine strane che in quella finta mancano.
    /// Si guarda soltanto. Moosek lavora su una copia dell'indice, non rilegge le cartelle e nessuno preme i pulsanti che scrivono.
    /// </summary>
    [Collection("finestra"), Trait("Gruppo", "vera")]
    public sealed class RealPhotoTests : Photos
    {
        public RealPhotoTests(UiThread ui, ITestOutputHelper log) : base(ui, log) { }

        protected override string Place => @"vera\foto";

        private protected override async Task OpenLibrary(string theme, bool messy = false)
        {
            RealLibrary.CopyIndex(AppPaths.Index);
            Show(core =>
            {
                (core.Settings.Folders, core.Settings.Theme, core.Settings.OnlineLyrics) = (RealLibrary.Folders, theme, false);
                core.Library.Hold(CancellationToken.None); // l'indice basta
            });
            await Until(() => Library.IsLoaded && Library.Tracks.Count > 0, "libreria vera");
            await Settle();
        }
    }
}
