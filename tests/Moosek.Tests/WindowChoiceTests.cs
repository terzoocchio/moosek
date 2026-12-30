using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Moosek.Library;
using Moosek.Tags;
using Moosek.UI;
using Xunit;
using static Moosek.Tests.Hands;

namespace Moosek.Tests
{
    /// <summary>Le cose scelte da chi ascolta: preferiti, playlist con regole, album ristretti, testo spostato.</summary>
    [Collection("finestra"), Trait("Gruppo", "finestra")]
    public class WindowChoiceTests : WindowCase
    {
        public WindowChoiceTests(UiThread ui) : base(ui) { }

        private static void Pick(ContextMenu menu, string text)
        {
            var item = menu.Items.OfType<MenuItem>().FirstOrDefault(i => i.Header as string == text || i.Header is DependencyObject header && TextOf(header).StartsWith(text, StringComparison.Ordinal));
            Assert.True(item != null, "Nel menu non c'è «" + text + "»: " + string.Join(" | ", menu.Items.OfType<MenuItem>().Select(i => i.Header)));
            item!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
        }

        private string[] InFavorites => Core.Playlists.Items.Where(p => p.Name == Core.Settings.Favorites).SelectMany(p => p.Paths).Select(Path.GetFileNameWithoutExtension).ToArray();

        [Fact]
        public void I_preferiti_si_mettono_si_tolgono_e_si_ripensano() => Run(async () =>
        {
            Song("Alba.mp3", "Alba", "Tizio"); Song("Brina.mp3", "Brina", "Tizio");
            await Open(2);
            Shell.Play(new[] { Find("Alba") }, 0, "Prova");
            await Settle();
            Player.Pause();
            var heart = Sleeve.FavoriteButton;
            Assert.Equal("Aggiungi ai preferiti", System.Windows.Automation.AutomationProperties.GetName(heart));
            Press(ModifierKeys.Control, Key.D, Crate);
            Assert.Equal(new[] { "Alba" }, InFavorites);
            Assert.Equal("Togli dai preferiti", System.Windows.Automation.AutomationProperties.GetName(heart));
            await Shell.Undo();
            Assert.Empty(Core.Playlists.Items);
            heart.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, heart));
            Shell.ToggleFavorite(new[] { Find("Alba"), Find("Brina") }); // uno c'è già: si aggiunge l'altro, non si toglie niente
            Assert.Equal(new[] { "Alba", "Brina" }, InFavorites);
            Shell.ToggleFavorite(new[] { Find("Alba") });
            Assert.Equal(new[] { "Brina" }, InFavorites);
            Assert.StartsWith("Aggiungi", System.Windows.Automation.AutomationProperties.GetName(heart));

            Shell.RenamePlaylist(Core.Playlists.Items.Single(), "Del cuore"); // con un altro nome sono sempre loro
            Assert.StartsWith("Aggiungi", System.Windows.Automation.AutomationProperties.GetName(heart)); // Alba non c'è
            Shell.Play(new[] { Find("Brina") }, 0, "Prova");
            Shell.RenamePlaylist(Core.Playlists.Items.Single(), "Preferiti miei");
            Assert.StartsWith("Togli", System.Windows.Automation.AutomationProperties.GetName(heart));
            Shell.RenamePlaylist(Core.Playlists.Items.Single(), "Del cuore");
            Shell.ToggleFavorite(new[] { Find("Alba") });
            Assert.Equal("Del cuore", Assert.Single(Core.Playlists.Items).Name);
            Close();
            await Open(2);
            Assert.True(Shell.IsFavorite(Find("Alba")));
            await Settle();
        });

        [Fact]
        public void Una_playlist_con_regole_si_compila_da_sola() => Run(async () =>
        {
            Song("Alba.mp3", "Alba", "Tizio"); Song("Brina.mp3", "Brina", "Tizio");
            string jazz = Song("Cenere.mp3", "Cenere", "Tizio");
            TagWriter.Write(jazz, new TagEdit { Genre = "Jazz", Year = 1959 });
            await Open(3);
            var sheet = new RulesSheet(Shell);
            Shell.Stage.OpenSheet(sheet);
            await Settle();
            Assert.Contains("Scegli almeno una regola", TextOf(sheet.View));
            Box(Crate, "Dall'anno").Text = "200";
            Assert.Contains("quattro cifre", TextOf(sheet.View));
            Box(Crate, "Dall'anno").Text = "";
            Pick(sheet.GenreMenu(), "Rock");
            Assert.Contains("2 brani", TextOf(sheet.View));
            Click(Crate, "Crea");
            await Settle();
            var playlist = Assert.Single(Core.Playlists.Items);
            var list = Field<TrackList>(Crate.Page, "_tracks");
            Assert.Equal("Rock", playlist.Name);
            Assert.Equal(new[] { "Alba", "Brina" }, Titles(list));
            Assert.Null(list.Reordered);

            Song("Dafne.mp3", "Dafne", "Tizio");
            Library.Rescan();
            await Until(() => Titles(list).Length == 3, "brano nuovo entrato da solo");
            var rules = PlaylistRules.Parse("al=1960")!;
            Shell.ChangeRules(playlist, rules);
            await Settle();
            Assert.Equal(new[] { "Cenere" }, Titles(list));
            await Shell.Undo();
            await Settle();
            Assert.Equal(new[] { "Alba", "Brina", "Dafne" }, Titles(list));
            Close();
            await Open(4);
            await Until(() => Core.Playlists.Items.Count == 1, "playlist riletta");
            Assert.Equal("Rock", Core.Playlists.Items[0].Rules!.Genre);
        });

        [Fact]
        public void Gli_album_si_filtrano_e_Indietro_li_rimostra() => Run(async () =>
        {
            Song(@"Uno\a.mp3", "Alba", "Tizio", "Uno");
            TagWriter.Write(Song(@"Due\b.mp3", "Brina", "Caio", "Due"), new TagEdit { Genre = "Jazz", Year = 1959 });
            await Open(2);
            Crate.AlbumsTab.IsChecked = true;
            await Settle();
            var page = (AlbumsPage)Crate.Page;
            string[] Shown() => All<AlbumTile>(page.View).Where(t => t.IsVisible && t.Album != null).Select(t => t.Album!.Title).OrderBy(t => t).ToArray();
            Assert.Equal(new[] { "Due", "Uno" }, Shown());
            string Label() => TextOf(All<TextBlock>(Field<Button>(page, "_filterButton")).Single(b => b.ActualWidth > 0));
            Assert.Equal("Filtra", Label());
            Pick(page.FilterMenu(), "Jazz");
            await Settle();
            Assert.Equal(new[] { "Due" }, Shown());
            Assert.Equal("Jazz", Label());
            Assert.Equal(("Brina", "Jazz"), (page.Playable.Item1.Single().Title, page.Playable.Item2));
            Press(Key.Back, Crate);
            await Settle();
            Assert.Equal(new[] { "Due", "Uno" }, Shown());
        });

        [Fact]
        public void Il_testo_si_anticipa_e_resta_anticipato() => Run(async () =>
        {
            string path = Song("a.flac", "Alba", "Tizio", sample: "variabile.flac");
            File.WriteAllText(Path.ChangeExtension(path, ".lrc"), string.Concat(Enumerable.Range(0, 30).Select(i => $"[00:{i / 2:00}.{i % 2 * 5}0]Riga {i}\n")));
            await Open(1);
            Shell.Play(Library.Tracks, 0, "Prova");
            Player.Pause();
            Player.Seek(TimeSpan.FromSeconds(10.2));
            var lyrics = Field<LyricsView>(Sleeve, "_lyrics");
            await Until(() => Field<int>(lyrics, "_current") == 20, "riga del momento");
            const ModifierKeys Both = ModifierKeys.Control | ModifierKeys.Shift;
            Press(Both, Key.Left, Sleeve);
            Press(Both, Key.Left, Sleeve);
            Assert.Equal((22, 1000), (Field<int>(lyrics, "_current"), Library.Overrides.LyricsLead(path)));
            await Shell.Undo();
            Assert.Equal(21, Field<int>(lyrics, "_current"));
            Press(Both, Key.Right, Sleeve);
            Assert.Equal(20, Field<int>(lyrics, "_current"));
            Press(Both, Key.Right, Sleeve);
            Assert.Equal(-500, new Overrides(AppPaths.Overrides).LyricsLead(path)); // è già salvato
        });
    }
}
