using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Moosek.Audio;
using Moosek.Library;
using Moosek.Playback;

namespace Moosek.UI
{
    /// <summary>I menu del tasto destro, e quello delle opzioni di ascolto. Le voci cambiano con ciò che si è scelto, l'ordine no.</summary>
    internal static class Menus
    {
        public static ContextMenu ForTracks(Shell shell, IReadOnlyList<Track> tracks, Action play, string? removeLabel, Action remove, Action<int>? shift)
        {
            var menu = new ContextMenu();
            Listening(menu, shell, tracks, play);
            var first = tracks[0];
            bool sameAlbum = first.AlbumGroup != null && tracks.All(t => t.AlbumGroup == first.AlbumGroup), sameArtist = first.KnownArtist.Length > 0 && tracks.All(t => t.ArtistKey == first.ArtistKey);
            if (sameAlbum || sameArtist) menu.Items.Add(new Separator());
            if (sameAlbum) menu.Items.Add(Item("Vai all'album", null, () => shell.OpenAlbumOf(first)));
            if (sameArtist) menu.Items.Add(Item("Vai all'artista", null, () => shell.OpenArtistOf(first)));
            Data(menu, shell, tracks);
            menu.Items.Add(Item("Mostra nel Finder", "Folder", () => shell.ShowInFolder(first)));
            if (removeLabel == null && shift == null) return menu;
            menu.Items.Add(new Separator());
            if (shift != null)
            {
                menu.Items.Add(Item("Sposta su", "Up", () => shift(-1), "⌥↑"));
                menu.Items.Add(Item("Sposta giù", "Down", () => shift(1), "⌥↓"));
            }
            if (removeLabel != null) menu.Items.Add(Item(removeLabel, "Close", remove, "⌫"));
            return menu;
        }

        public static ContextMenu ForAlbum(Shell shell, Album album)
        {
            var menu = new ContextMenu();
            Listening(menu, shell, album.Tracks, () => shell.PlayInOrder(album.Tracks, album.Title));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Vai all'artista", null, () => shell.OpenArtist(album.Artist), enabled: !album.IsCompilation));
            Data(menu, shell, album.Tracks);
            menu.Items.Add(Item("Mostra nel Finder", "Folder", () => shell.ShowInFolder(album.Tracks[0])));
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
            bool any = tracks.Count > 0;
            menu.Items.Add(Item("Riproduci", "Play", () => shell.PlayInOrder(tracks, playlist.Name), enabled: any));
            menu.Items.Add(Item("Riproduci a caso", "Shuffle", () => shell.PlayShuffled(tracks, playlist.Name), enabled: any));
            menu.Items.Add(Item("Aggiungi alla coda", "Queue", () => shell.Enqueue(tracks), enabled: any));
            menu.Items.Add(new Separator());
            if (playlist.IsAutomatic) { menu.Items.Add(Item("Nuova playlist con questi brani", "Plus", () => shell.NewPlaylist(tracks), enabled: any)); return menu; }
            menu.Items.Add(Item("Rinomina", "Edit", rename, "F2"));
            menu.Items.Add(Item(playlist.IsOwn ? "Elimina la playlist" : "Nascondi la playlist", playlist.IsOwn ? "Trash" : "Close", () => shell.RemovePlaylist(playlist)));
            return menu;
        }

        // ---- Opzioni di ascolto

        /// <summary>Quando fermarsi, dove si sente, e le due cose che Moosek fa da solo.</summary>
        public static ContextMenu ForListening(Shell shell)
        {
            var menu = new ContextMenu();
            var settings = shell.Settings;
            var stop = Item(shell.Core.Sleep.IsOn ? WhenItStops(shell) : "Ferma la musica", "Moon", null);
            StopPoints(stop, shell);
            menu.Items.Add(stop);
            var output = Item("Uscita audio", "VolumeHigh", null);
            Outputs(output, shell);
            menu.Items.Add(output);
            menu.Items.Add(Item("Equalizzatore", "Equalizer", () => shell.Stage.OpenSheet(new EqualizerSheet(shell)), "⌘T", detail: settings.Equalizer ? EqualizerPresets.NameOf(EqualizerPresets.Parse(settings.Bands)) ?? "su misura" : "spento"));
            var fade = Item("Dissolvenza", "Crossfade", null, detail: CrossfadeText(settings.Crossfade));
            Crossfades(fade, shell);
            menu.Items.Add(fade);
            menu.Items.Add(new Separator());
            menu.Items.Add(Choice("Volume uniforme", "", settings.EvenVolume, () => shell.SetEvenVolume(!settings.EvenVolume)));
            menu.Items.Add(Choice("Continua con brani simili", "", settings.KeepPlaying, () => shell.SetKeepPlaying(!settings.KeepPlaying)));
            return menu;
        }

        public static string CrossfadeText(int seconds) => seconds <= 0 ? "spenta" : Text.Count(seconds, "secondo", "secondi");
        public static ContextMenu ForCrossfade(Shell shell) { var menu = new ContextMenu(); Crossfades(menu, shell); return menu; }
        public static ContextMenu ForOutputs(Shell shell) { var menu = new ContextMenu(); Outputs(menu, shell); return menu; }

        private static void Crossfades(ItemsControl menu, Shell shell)
        {
            foreach (int seconds in new[] { 0, 3, 6, 10 }) menu.Items.Add(Choice(seconds == 0 ? "Spenta" : CrossfadeText(seconds), "", shell.Settings.Crossfade == seconds, () => shell.SetCrossfade(seconds)));
        }

        /// <summary>"Si ferma tra 23 minuti".</summary>
        public static string WhenItStops(Shell shell)
        {
            int minutes = shell.Core.Sleep.MinutesLeft;
            return "Si ferma " + (minutes == 1 ? "tra un minuto" : minutes > 1 ? "tra " + minutes + " minuti" : shell.Player.StopAt == StopPoint.AlbumEnd ? "a fine album" : "a fine brano");
        }

        private static void StopPoints(ItemsControl menu, Shell shell)
        {
            var sleep = shell.Core.Sleep;
            var player = shell.Player;
            if (sleep.IsOn)
            {
                menu.Items.Add(Item("Non fermarla", "Close", sleep.Cancel));
                menu.Items.Add(new Separator());
            }
            foreach (int minutes in new[] { 15, 30, 45, 60 }) menu.Items.Add(Item(minutes == 60 ? "Tra un'ora" : "Tra " + minutes + " minuti", null, () => sleep.Start(TimeSpan.FromMinutes(minutes))));
            menu.Items.Add(new Separator());
            menu.Items.Add(Choice("A fine brano", "", player.StopAt == StopPoint.TrackEnd, () => sleep.StopAt(StopPoint.TrackEnd)));
            var album = player.Current?.AlbumGroup; // "a fine album" ha senso solo se dopo questo brano ce n'è un altro dello stesso album
            if (album != null && player.Queue.Repeat != RepeatMode.One && player.Queue.Peek()?.Track.AlbumGroup == album || player.StopAt == StopPoint.AlbumEnd)
                menu.Items.Add(Choice("A fine album", "", player.StopAt == StopPoint.AlbumEnd, () => sleep.StopAt(StopPoint.AlbumEnd)));
        }

        private static void Outputs(ItemsControl menu, Shell shell)
        {
            string chosen = shell.Settings.Output;
            var devices = AudioDevices.List();
            menu.Items.Add(Choice("Quella del Mac", "", chosen.Length == 0, () => shell.SetOutput(null)));
            if (devices.Count > 0 || chosen.Length > 0) menu.Items.Add(new Separator());
            foreach (var device in devices) menu.Items.Add(Choice(device.Name, "", chosen == device.Id, () => shell.SetOutput(device)));
            if (chosen.Length == 0 || devices.Exists(d => d.Id == chosen)) return;
            var gone = Choice(shell.Settings.OutputName, "scollegata", true, () => { }); // appena si ricollega, la musica torna lì
            gone.IsEnabled = false;
            menu.Items.Add(gone);
        }

        // ---- Voci

        private static void Listening(ItemsControl menu, Shell shell, IReadOnlyList<Track> tracks, Action play)
        {
            menu.Items.Add(Item("Riproduci", "Play", play, "Invio"));
            menu.Items.Add(Item("Riproduci dopo", "Next1", () => shell.PlayNext(tracks), "⌘Invio"));
            menu.Items.Add(Item("Aggiungi alla coda", "Queue", () => shell.Enqueue(tracks)));
            var lists = Item("Aggiungi a playlist", "Playlist", null);
            lists.Items.Add(Item("Nuova playlist", "Plus", () => shell.NewPlaylist(tracks)));
            var open = shell.Core.Playlists.Items.Where(p => !p.IsFixed).ToList();
            if (open.Count > 0) lists.Items.Add(new Separator());
            foreach (var playlist in open) lists.Items.Add(Item(playlist.Name, null, () => shell.AddToPlaylist(playlist, tracks)));
            menu.Items.Add(lists);
            bool loved = tracks.All(shell.IsFavorite);
            menu.Items.Add(Item(loved ? "Togli dai preferiti" : "Aggiungi ai preferiti", loved ? "HeartFull" : "Heart", () => shell.ToggleFavorite(tracks)));
        }

        private static void Data(ItemsControl menu, Shell shell, IReadOnlyList<Track> tracks)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Modifica dettagli", "Edit", () => shell.Edit(tracks), "⌘E"));
            menu.Items.Add(Item("Cerca dati online", "Cloud", () => shell.Edit(tracks, search: true)));
        }

        internal static MenuItem Choice(string text, string detail, bool chosen, Action run) => Item(text, chosen ? "Check" : null, run, detail: detail);

        public static MenuItem Item(string text, string? icon, Action? run, string keys = "", bool enabled = true, string detail = "")
        {
            // Il testo va in un TextBlock: come stringa, un "_" nel nome di una playlist diventerebbe una scorciatoia.
            var row = new DockPanel();
            if (keys.Length > 0) row.Children.Add(Kit.Text(keys, 13, "Dim").At(24).Dock(Dock.Right));
            row.Children.Add(new TextBlock { Text = text, MaxWidth = 320, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis }.Dock(Dock.Left));
            if (detail.Length > 0) row.Children.Add(Kit.Text(detail, 12.5, "Dim").At(8).With(d => d.VerticalAlignment = VerticalAlignment.Center).Dock(Dock.Left));
            row.Children.Add(new Control());
            var item = new MenuItem { Header = row, IsEnabled = enabled };
            AutomationProperties.SetName(item, detail.Length > 0 ? text + ", " + detail : text);
            if (icon != null) item.Icon = new Glyph(icon, 16);
            if (run != null) item.Click += (s, e) => { if (ReferenceEquals(e.Source, item)) run(); };
            return item;
        }

        /// <param name="menu">Il menu.</param>
        /// <param name="owner">Chi lo apre; ne eredita i colori.</param>
        /// <param name="below">Sotto l'elemento, invece che dov'è il puntatore.</param>
        public static void Open(ContextMenu menu, Control owner, bool below)
        {
            menu.Placement = below ? PlacementMode.BottomEdgeAlignedLeft : PlacementMode.Pointer;
            menu.Open(owner);
        }
    }
}
