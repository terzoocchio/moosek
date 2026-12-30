using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using Moosek.Audio;
using Moosek.Library;
using Moosek.Playback;
using Track = Moosek.Library.Track;

namespace Moosek.UI
{
    /// <summary>I menu del tasto destro, e quello delle opzioni di ascolto. Le voci cambiano con ciò che si è scelto, l'ordine no.</summary>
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
            if (playlist.Rules != null) menu.Items.Add(Item("Cambia le regole", "Filter", () => shell.Stage.OpenSheet(new RulesSheet(shell, playlist))));
            menu.Items.Add(Item("Rinomina", "Edit", rename, "F2"));
            menu.Items.Add(Item(playlist.IsOwn ? "Elimina la playlist" : "Nascondi la playlist", playlist.IsOwn ? "Trash" : "Close", () => shell.RemovePlaylist(playlist)));
            return menu;
        }

        /// <summary>Una playlist che si compila da sola: si ascolta, e se piace così com'è se ne fa una copia.</summary>
        public static ContextMenu ForAutomatic(Shell shell, Playlist playlist, IReadOnlyList<Track> tracks)
        {
            var menu = new ContextMenu();
            bool any = tracks.Count > 0;
            menu.Items.Add(Item("Riproduci", "Play", () => shell.PlayInOrder(tracks, playlist.Name), enabled: any));
            menu.Items.Add(Item("Riproduci a caso", "Shuffle", () => shell.PlayShuffled(tracks, playlist.Name), enabled: any));
            menu.Items.Add(Item("Aggiungi alla coda", "Queue", () => shell.Enqueue(tracks), enabled: any));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Nuova playlist con questi brani", "Plus", () => shell.NewPlaylist(tracks), enabled: any));
            return menu;
        }

        // ---- Opzioni di ascolto

        /// <summary>Quando fermarsi, dove si sente, e le due cose che Moosek fa da solo.</summary>
        public static ContextMenu ForListening(Shell shell)
        {
            var menu = new ContextMenu();
            var stop = Item(shell.Core.Sleep.IsOn ? WhenItStops(shell) : "Ferma la musica", "Moon", null);
            StopPoints(stop, shell);
            menu.Items.Add(stop);
            var output = Item("Uscita audio", "VolumeHigh", null);
            Outputs(output, shell);
            menu.Items.Add(output);
            menu.Items.Add(Item("Equalizzatore", "Equalizer", () => shell.Stage.OpenSheet(new EqualizerSheet(shell)), "Ctrl+T", detail: shell.Settings.Equalizer ? EqualizerPresets.NameOf(EqualizerPresets.Parse(shell.Settings.Bands)) ?? "su misura" : "spento"));
            var fade = Item("Dissolvenza", "Crossfade", null, detail: CrossfadeText(shell.Settings.Crossfade));
            Crossfades(fade, shell);
            menu.Items.Add(fade);
            menu.Items.Add(new Separator());
            menu.Items.Add(Toggle("Volume uniforme", shell.Settings.EvenVolume, shell.SetEvenVolume));
            menu.Items.Add(Toggle("Continua con brani simili", shell.Settings.KeepPlaying, shell.SetKeepPlaying));
            return menu;
        }

        /// <summary>Solo la dissolvenza, per le impostazioni.</summary>
        public static ContextMenu ForCrossfade(Shell shell)
        {
            var menu = new ContextMenu();
            Crossfades(menu, shell);
            return menu;
        }

        public static string CrossfadeText(int seconds) => seconds <= 0 ? "spenta" : Text.Count(seconds, "secondo", "secondi");

        private static void Crossfades(ItemsControl menu, Shell shell)
        {
            foreach (int seconds in new[] { 0, 3, 6, 10 }) menu.Items.Add(Choice(seconds == 0 ? "Spenta" : CrossfadeText(seconds), "", shell.Settings.Crossfade == seconds, () => shell.SetCrossfade(seconds)));
        }

        /// <summary>Solo l'uscita audio, per le impostazioni.</summary>
        public static ContextMenu ForOutputs(Shell shell)
        {
            var menu = new ContextMenu();
            Outputs(menu, shell);
            return menu;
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
            // "A fine album" ha senso solo se dopo questo brano ce n'è un altro dello stesso album.
            var album = player.Current?.AlbumGroup;
            if (album != null && player.Queue.Repeat != RepeatMode.One && player.Queue.Peek()?.Track.AlbumGroup == album || player.StopAt == StopPoint.AlbumEnd)
                menu.Items.Add(Choice("A fine album", "", player.StopAt == StopPoint.AlbumEnd, () => sleep.StopAt(StopPoint.AlbumEnd)));
        }

        private static void Outputs(ItemsControl menu, Shell shell)
        {
            string chosen = shell.Settings.Output;
            var devices = AudioDevices.List();
            menu.Items.Add(Choice("Quella di Windows", "", chosen.Length == 0, () => shell.SetOutput(null)));
            if (devices.Count > 0 || chosen.Length > 0) menu.Items.Add(new Separator());
            foreach (var device in devices)
            {
                var (kind, model) = Name(device.Name);
                menu.Items.Add(Choice(kind, model, chosen == device.Id, () => shell.SetOutput(device)));
            }
            if (chosen.Length == 0 || devices.Exists(d => d.Id == chosen)) return;
            var gone = Choice(Name(shell.Settings.OutputName).Kind, "scollegata", true, () => { }); // appena si ricollega, la musica torna lì
            gone.IsEnabled = false;
            menu.Items.Add(gone);
        }

        /// <summary>Windows chiama un'uscita "Cuffie (Sony WH-1000XM4)": prima che cos'è, poi il modello.</summary>
        internal static (string Kind, string Model) Name(string output)
        {
            int open = output.IndexOf(" (", StringComparison.Ordinal);
            return open > 0 && output.EndsWith(")", StringComparison.Ordinal) ? (output.Substring(0, open), output.Substring(open + 2, output.Length - open - 3)) : (output, "");
        }

        internal static MenuItem Choice(string text, string detail, bool chosen, Action run)
        {
            var item = Item(text, chosen ? "Check" : null, run, detail: detail);
            item.IsCheckable = true; // lo si vede dal segno; così lo sa anche chi si fa leggere lo schermo
            item.IsChecked = chosen;
            return item;
        }

        private static MenuItem Toggle(string text, bool on, Action<bool> set) => Choice(text, "", on, () => set(!on));

        private static void Listening(ItemsControl menu, Shell shell, IReadOnlyList<Track> tracks, Action play)
        {
            menu.Items.Add(Item("Riproduci", "Play", play, "Invio"));
            menu.Items.Add(Item("Riproduci dopo", "Next1", () => shell.PlayNext(tracks), "Ctrl+Invio"));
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
            menu.Items.Add(Item("Modifica dettagli", "Edit", () => shell.Edit(tracks), "Ctrl+E"));
            menu.Items.Add(Item("Cerca dati online", "Cloud", () => shell.Edit(tracks, search: true)));
        }

        public static MenuItem Item(string text, string? icon, Action? run, string keys = "", bool enabled = true, string detail = "")
        {
            // Il testo va in un TextBlock: come stringa, un "_" nel nome di una playlist diventerebbe una scorciatoia.
            var label = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 320 };
            if (detail.Length > 0)
            {
                var small = new Run("  " + detail) { FontSize = 12.5 };
                small.SetResourceReference(TextElement.ForegroundProperty, "Dim");
                label.Inlines.Add(small);
                label.MaxWidth = 400;
            }
            var item = new MenuItem { Header = label, InputGestureText = keys, IsEnabled = enabled };
            System.Windows.Automation.AutomationProperties.SetName(item, detail.Length > 0 ? text + ", " + detail : text);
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
