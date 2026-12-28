using System;
using System.Collections.Generic;
using System.Linq;
using Moosek.Audio;
using Moosek.Library;

namespace Moosek.Playback
{
    /// <summary>
    /// Il volume uniforme: ogni brano si porta allo stesso livello, così tra una canzone del 1970 e una di ieri non serve
    /// toccare il volume. Un album ascoltato in ordine vale come un brano solo: se una sua parte è più piano delle altre,
    /// l'ha voluto chi l'ha fatto.
    /// </summary>
    internal sealed class Leveler
    {
        private const double Target = -16;     // LUFS: la misura di Apple Music. Chi suona più piano di così di norma si può alzare senza distorcere
        private const double Headroom = -1;    // decibel che restano sopra il picco
        private const double MostRaise = 12;
        private const double Guess = -6;       // finché il brano non è misurato: la correzione tipica
        private const int AlbumLimit = 40;

        private readonly Player _player;
        private readonly TrackAnalysis _analysis;
        private volatile bool _on;

        public Leveler(Player player, TrackAnalysis analysis)
        {
            _player = player;
            _analysis = analysis;
            player.LevelOf = LevelOf;
            player.StateChanged += Prepare; // arriva anche quando cambia il brano o la coda
            analysis.Ready += (path, found) => player.Engine.Relevel();
        }

        public bool IsOn
        {
            get => _on;
            set
            {
                if (_on == value) return;
                _on = value;
                Prepare();
                _player.Engine.Relevel();
            }
        }

        /// <summary>Chiede di misurare quello che si sente, quello che verrà e il resto dell'album.</summary>
        private void Prepare()
        {
            var queue = _player.Queue;
            var tracks = new List<Track>();
            if (queue.Current != null && _on)
            {
                var next = queue.Ahead.Take(2).ToList();
                tracks.AddRange(next.Select(i => i.Track));
                tracks.AddRange(Together(queue.Current));
                if (next.Count > 0) tracks.AddRange(Together(next[0]));
            }
            var paths = tracks.Where(IsAtHand).Select(t => t.Path);
            if (queue.Current != null) paths = new[] { queue.Current.Track.Path }.Concat(paths); // il primo serve comunque: la Copertina ne disegna la forma
            _analysis.Want(paths.Distinct(StringComparer.OrdinalIgnoreCase), _player.IsPlaying);
        }

        /// <summary>I file che stanno solo nel cloud non si toccano: leggerli li scaricherebbe.</summary>
        private static bool IsAtHand(Track track) => track.TagsRead && !track.Unreadable;

        /// <summary>I brani che vanno trattati come uno solo: l'album, se lo si sta ascoltando in ordine.</summary>
        private IReadOnlyList<Track> Together(QueueItem item)
        {
            var alone = new[] { item.Track };
            var album = item.Track.AlbumGroup;
            if (album == null || album.IsCompilation || album.Tracks.Count > AlbumLimit || _player.Queue.Shuffle) return alone;
            var (before, after) = _player.Queue.Around(item);
            return before?.Track.AlbumGroup == album || after?.Track.AlbumGroup == album ? album.Tracks : (IReadOnlyList<Track>)alone;
        }

        /// <summary>Si decide adesso se il brano sta con il suo album; quanto alzare o abbassare lo si calcola quando serve, dal thread del motore.</summary>
        private Func<float> LevelOf(QueueItem item)
        {
            string own = item.Track.Path;
            var together = Together(item).Where(IsAtHand).Select(t => t.Path).ToList();
            return () =>
            {
                if (!_on) return 1;
                var parts = together.Where(p => !_analysis.HasGivenUp(p)).Select(_analysis.Find).ToList();
                if (parts.Count == 0 || parts.Any(p => p?.IsMeasured != true)) parts = new List<Analysis?> { _analysis.Find(own) }; // l'album non è ancora misurato tutto
                return parts[0]?.IsMeasured == true ? LevelFor(parts!) : (float)Math.Pow(10, Guess / 20);
            };
        }

        /// <summary>Per quanto moltiplicare questi brani, presi come un tutt'uno.</summary>
        internal static float LevelFor(IReadOnlyCollection<Analysis> parts)
        {
            double energy = 0, seconds = 0, peak = 0;
            foreach (var part in parts)
            {
                if (float.IsNegativeInfinity(part.Loudness)) continue;
                energy += part.Duration.TotalSeconds * Math.Pow(10, part.Loudness / 10);
                seconds += part.Duration.TotalSeconds;
                peak = Math.Max(peak, part.Peak);
            }
            if (energy <= 0 || peak <= 0) return 1; // solo silenzio
            double change = Target - 10 * Math.Log10(energy / seconds), room = Headroom - 20 * Math.Log10(peak);
            if (change > 0) change = Math.Min(MostRaise, Math.Min(change, Math.Max(0, room)));
            return (float)Math.Pow(10, change / 20);
        }
    }
}
