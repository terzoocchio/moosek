using System;
using System.Collections.Generic;
using System.Linq;

namespace Moosek.Library
{
    /// <summary>Le playlist che si compilano da sole. Si calcolano quando le si guarda, non di continuo.</summary>
    internal sealed class SmartPlaylists
    {
        private const int RecentCount = 200, MostCount = 100;
        private readonly ListeningLog _log;

        public SmartPlaylists(ListeningLog log)
        {
            _log = log;
            Items = new[] { Recent, Most, Never };
        }

        public Playlist Recent { get; } = new Playlist { Name = "Aggiunti di recente", IsAutomatic = true };
        public Playlist Most { get; } = new Playlist { Name = "Più ascoltati", IsAutomatic = true };
        public Playlist Never { get; } = new Playlist { Name = "Mai ascoltati", IsAutomatic = true };
        public IReadOnlyList<Playlist> Items { get; }

        public void Update(IReadOnlyCollection<Track> tracks, Catalog catalog)
        {
            Fill(Recent, Catalog.Sorted(tracks, "aggiunti", false).Take(RecentCount));

            var heard = tracks.Select(t => (Track: t, Log: _log.Of(t.Path))).Where(t => t.Log.Times > 0).ToList();
            Fill(Most, heard.OrderByDescending(t => t.Log.Times).ThenByDescending(t => t.Log.Last).Take(MostCount).Select(t => t.Track));

            // Gli artisti sono già in ordine, e i loro brani pure: non c'è niente da ordinare.
            var known = new HashSet<Track>(heard.Select(t => t.Track));
            var never = catalog.Artists.SelectMany(a => a.Tracks).Where(known.Add).ToList();
            never.AddRange(tracks.Where(known.Add)); // chi non ha artista va in fondo
            Fill(Never, never);
        }

        private static void Fill(Playlist playlist, IEnumerable<Track> tracks)
        {
            playlist.Paths = tracks.Select(t => t.Path).ToList();
            playlist.Refresh();
        }
    }
}
