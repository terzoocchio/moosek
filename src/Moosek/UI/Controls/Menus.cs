using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Moosek.Library;
using Track = Moosek.Library.Track;

namespace Moosek.UI
{
    /// <summary>I menu del tasto destro. Le voci cambiano con ciò che si è scelto, l'ordine no.</summary>
    internal static class Menus
    {
        public static ContextMenu ForTracks(Shell shell, IReadOnlyList<Track> tracks, Action play, string? removeLabel, Action remove)
        {
            var menu = new ContextMenu();
            Listening(menu, shell, tracks, play);
            var first = tracks[0];
            bool sameAlbum = first.AlbumGroup != null && tracks.All(t => t.AlbumGroup == first.AlbumGroup), sameArtist = first.KnownArtist.Length > 0 && tracks.All(t => t.ArtistKey == first.ArtistKey);
            if (sameAlbum || sameArtist) menu.Items.Add(new Separator());
            if (sameAlbum) menu.Items.Add(Item("Vai all'album", null, () => shell.OpenAlbumOf(first)));
            if (sameArtist) menu.Items.Add(Item("Vai all'artista", null, () => shell.OpenArtistOf(first)));
            Data(menu, shell, tracks);
            menu.Items.Add(Item("Mostra nella cartella", "Folder", () => shell.ShowInFolder(first)));
            if (removeLabel == null) return menu;
            menu.Items.Add(new Separator());
            menu.Items.Add(Item(removeLabel, "Close", remove, "Canc"));
            return menu;
        }

        public static ContextMenu ForAlbum(Shell shell, Album album)
        {
            var menu = new ContextMenu();
            Listening(menu, shell, album.Tracks, () => shell.PlayInOrder(album.Tracks, album.Title));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Vai all'artista", null, () => shell.OpenArtist(album.Artist), enabled: !album.IsCompilation));
            Data(menu, shell, album.Tracks);
            menu.Items.Add(Item("Mostra nella cartella", "Folder", () => shell.ShowInFolder(album.Tracks[0])));
            return menu;
        }

        public static ContextMenu ForArtist(Shell shell, Artist artist)
        {
            var menu = new ContextMenu();
            Listening(menu, shell, artist.Tracks, () => shell.PlayInOrder(artist.Tracks, artist.Name));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Modifica dettagli", "Edit", () => shell.Edit(artist.Tracks)));
            return menu;
        }

        public static ContextMenu ForPlaylist(Shell shell, Playlist playlist, IReadOnlyList<Track> tracks, Action rename)
        {
            var menu = new ContextMenu();
            menu.Items.Add(Item("Riproduci", "Play", () => shell.PlayInOrder(tracks, playlist.Name), enabled: tracks.Count > 0));
            menu.Items.Add(Item("Riproduci a caso", "Shuffle", () => shell.PlayShuffled(tracks, playlist.Name), enabled: tracks.Count > 0));
            menu.Items.Add(Item("Aggiungi alla coda", "Queue", () => shell.Enqueue(tracks), enabled: tracks.Count > 0));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Rinomina", "Edit", rename, "F2"));
            menu.Items.Add(Item(playlist.IsOwn ? "Elimina la playlist" : "Nascondi la playlist", playlist.IsOwn ? "Trash" : "Close", () => shell.RemovePlaylist(playlist)));
            return menu;
        }

        private static void Listening(ItemsControl menu, Shell shell, IReadOnlyList<Track> tracks, Action play)
        {
            menu.Items.Add(Item("Riproduci", "Play", play, "Invio"));
            menu.Items.Add(Item("Riproduci dopo", "Next1", () => shell.PlayNext(tracks), "Ctrl+Invio"));
            menu.Items.Add(Item("Aggiungi alla coda", "Queue", () => shell.Enqueue(tracks)));
            var lists = Item("Aggiungi a playlist", "Playlist", null);
            lists.Items.Add(Item("Nuova playlist", "Plus", () => shell.NewPlaylist(tracks)));
            if (shell.Core.Playlists.Items.Count > 0) lists.Items.Add(new Separator());
            foreach (var playlist in shell.Core.Playlists.Items) lists.Items.Add(Item(playlist.Name, null, () => shell.AddToPlaylist(playlist, tracks)));
            menu.Items.Add(lists);
        }

        private static void Data(ItemsControl menu, Shell shell, IReadOnlyList<Track> tracks)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Modifica dettagli", "Edit", () => shell.Edit(tracks), "Ctrl+E"));
            menu.Items.Add(Item("Cerca dati online", "Cloud", () => shell.Edit(tracks, search: true)));
        }

        public static MenuItem Item(string text, string? icon, Action? run, string keys = "", bool enabled = true)
        {
            // Il testo va in un TextBlock: come stringa, un "_" nel nome di una playlist diventerebbe una scorciatoia.
            var item = new MenuItem { Header = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 320 }, InputGestureText = keys, IsEnabled = enabled };
            System.Windows.Automation.AutomationProperties.SetName(item, text);
            if (icon != null) item.Icon = Icon.Named(icon, 16);
            if (run != null) item.Click += (s, e) => { if (ReferenceEquals(e.OriginalSource, item)) run(); };
            return item;
        }

        /// <param name="menu">Il menu.</param>
        /// <param name="owner">Chi lo apre; ne eredita i colori.</param>
        /// <param name="below">L'elemento sotto cui aprirlo; se manca, dov'è il puntatore.</param>
        public static void Open(ContextMenu menu, FrameworkElement owner, FrameworkElement? below)
        {
            Theme.Dress(menu, owner);
            menu.PlacementTarget = below ?? owner;
            menu.Placement = below == null ? PlacementMode.MousePoint : PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }
}
