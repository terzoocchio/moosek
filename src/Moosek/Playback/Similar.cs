using System;
using System.Collections.Generic;
using System.Linq;
using Moosek.Library;

namespace Moosek.Playback
{
    /// <summary>
    /// Sceglie nella libreria brani affini a un altro, guardando genere, epoca e artista. Niente internet: basta quello che
    /// i file dicono di sé.
    /// </summary>
    internal static class Similar
    {
        private const int Shortest = 45000, Longest = 20 * 60000; // intermezzi e concerti interi non sono il brano che ci si aspetta dopo
        private const int Apart = 3;                              // brani tra due dello stesso artista

        /// <param name="seed">Il brano a cui somigliare.</param>
        /// <param name="library">Tutti i brani.</param>
        /// <param name="count">Quanti se ne vogliono.</param>
        /// <param name="avoid">Quelli da lasciar stare, perché sentiti da poco.</param>
        /// <param name="plays">Quante volte si è ascoltato un brano: a parità di tutto, meglio quelli che piacciono.</param>
        /// <param name="random">Il caso, che rende diversa ogni volta.</param>
        public static List<Track> Pick(Track seed, IReadOnlyCollection<Track> library, int count, Func<Track, bool> avoid, Func<Track, int> plays, Random random)
        {
            var likeness = new Likeness(seed, library);
            var candidates = new List<(double Score, Track Track)>();
            foreach (var track in library)
            {
                if (track == seed || !track.TagsRead || track.Unreadable || track.DurationMs < Shortest || track.DurationMs > Longest || avoid(track)) continue;
                double score = random.NextDouble() + 3 * likeness.Of(track) + 0.4 * Math.Min(10, plays(track)) / 10;
                if (seed.Year > 0 && track.Year > 0) score += 1.2 * Math.Exp(-Math.Abs(track.Year - seed.Year) / 8.0);
                if (track.ArtistKey.Length > 0 && track.ArtistKey == seed.ArtistKey) score += 0.8;
                candidates.Add((score, track));
            }
            candidates.Sort((a, b) => b.Score.CompareTo(a.Score));

            var picked = new List<Track>();
            var songs = new HashSet<string> { Song(seed) };
            var artists = new List<string> { seed.ArtistKey };
            while (picked.Count < count)
            {
                // Il migliore il cui artista non si è appena sentito; se restano sempre gli stessi, quello sentito meno di recente.
                int at = -1;
                for (int apart = Apart; apart >= 0 && at < 0; apart--)
                {
                    var recent = artists.Skip(Math.Max(0, artists.Count - apart)).ToList();
                    at = candidates.FindIndex(c => !recent.Contains(c.Track.ArtistKey) && !songs.Contains(Song(c.Track)));
                }
                if (at < 0) break;
                var track = candidates[at].Track;
                candidates.RemoveAt(at);
                songs.Add(Song(track));
                artists.Add(track.ArtistKey);
                picked.Add(track);
            }
            return picked;
        }

        /// <summary>La stessa canzone può stare in due album.</summary>
        private static string Song(Track track) => track.ArtistKey + "\n" + track.TitleKey;

        /// <summary>
        /// Quanto i generi di un brano somigliano a quelli di partenza, da 0 a 1. Le parole comuni contano poco: "rock" lo dicono
        /// in tanti, "stoner" in pochi. Chi non ha genere prende quelli che ha di solito il suo artista.
        /// </summary>
        private sealed class Likeness
        {
            private readonly Dictionary<string, string[]> _words = new Dictionary<string, string[]>(StringComparer.Ordinal);
            private readonly Dictionary<string, double> _weights = new Dictionary<string, double>(StringComparer.Ordinal);
            private readonly Dictionary<string, Dictionary<string, int>> _artists = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal); // per artista, i generi e quante volte
            private readonly Dictionary<string, double> _genres = new Dictionary<string, double>(StringComparer.Ordinal), _byArtist = new Dictionary<string, double>(StringComparer.Ordinal);
            private readonly Dictionary<string, double> _wanted;

            public Likeness(Track seed, IReadOnlyCollection<Track> library)
            {
                var counts = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var track in library)
                {
                    if (track.Genre.Length == 0) continue;
                    counts.TryGetValue(track.Genre, out int n);
                    counts[track.Genre] = n + 1;
                    if (track.ArtistKey.Length == 0) continue;
                    if (!_artists.TryGetValue(track.ArtistKey, out var genres)) _artists[track.ArtistKey] = genres = new Dictionary<string, int>(StringComparer.Ordinal);
                    genres.TryGetValue(track.Genre, out n);
                    genres[track.Genre] = n + 1;
                }
                var common = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var pair in counts)
                    foreach (string word in Words(pair.Key)) { common.TryGetValue(word, out int n); common[word] = n + pair.Value; }
                foreach (var pair in common) _weights[pair.Key] = Math.Log(1 + library.Count / (double)pair.Value);
                var known = Profile(Words(seed.Genre));
                _wanted = known.Count > 0 ? known : ArtistProfile(seed.ArtistKey);
            }

            public double Of(Track track)
            {
                if (_wanted.Count == 0) return 0;
                bool own = track.Genre.Length > 0 && Words(track.Genre).Length > 0;
                var done = own ? _genres : _byArtist;
                string key = own ? track.Genre : track.ArtistKey;
                if (!done.TryGetValue(key, out double value)) done[key] = value = Cosine(_wanted, own ? Profile(Words(key)) : ArtistProfile(key));
                return value;
            }

            private string[] Words(string genre)
            {
                if (!_words.TryGetValue(genre, out var words))
                    _words[genre] = words = Genres.Split(genre).Where(part => !Genres.IsMeaningless(part)).SelectMany(Genres.Words).Distinct().ToArray();
                return words;
            }

            private Dictionary<string, double> Profile(IEnumerable<string> words) => words.ToDictionary(w => w, w => _weights.TryGetValue(w, out double weight) ? weight : 1, StringComparer.Ordinal);

            private Dictionary<string, double> ArtistProfile(string artist)
            {
                var sum = new Dictionary<string, double>(StringComparer.Ordinal);
                if (artist.Length == 0 || !_artists.TryGetValue(artist, out var genres)) return sum;
                foreach (var pair in genres)
                    foreach (var word in Profile(Words(pair.Key))) { sum.TryGetValue(word.Key, out double value); sum[word.Key] = value + word.Value * pair.Value; }
                return sum;
            }

            private static double Cosine(Dictionary<string, double> a, Dictionary<string, double> b)
            {
                double dot = 0;
                foreach (var pair in b) if (a.TryGetValue(pair.Key, out double value)) dot += value * pair.Value;
                return dot == 0 ? 0 : dot / Math.Sqrt(a.Values.Sum(v => v * v) * b.Values.Sum(v => v * v));
            }
        }
    }

    /// <summary>Quando la coda sta per finire la prolunga con brani simili, così la musica non si ferma a metà serata.</summary>
    internal sealed class Continuation
    {
        private const int Size = 15, Few = 6, Memory = 200;
        private readonly Player _player;
        private readonly Func<IReadOnlyCollection<Track>> _library;
        private readonly Func<Track, int> _plays;
        private readonly Random _random = new Random();
        private readonly HashSet<Track> _chosen = new HashSet<Track>();
        private Track? _seed; // quello scelto da chi ascolta: si somiglia sempre a lui, per non allontanarsi un passo alla volta
        private bool _on, _busy;

        public Continuation(Player player, Func<IReadOnlyCollection<Track>> library, Func<Track, int> plays)
        {
            _player = player;
            _library = library;
            _plays = plays;
            player.StateChanged += () => { if (player.IsPlaying) Fill(); }; // arriva anche quando cambia la coda
            player.Prolong = Fill;
        }

        public bool IsOn
        {
            get => _on;
            set
            {
                if (_on == value) return;
                _on = value;
                if (!value) _player.Queue.DropSimilar();
                else if (_player.IsPlaying) Fill();
            }
        }

        private void Fill()
        {
            var queue = _player.Queue;
            if (!_on || _busy || !queue.WantsSimilar || queue.Similar.Count >= Few) return;
            var current = queue.Current!.Track;
            if (_seed == null || !_chosen.Contains(current)) { _seed = current; _chosen.Clear(); }
            var recent = new HashSet<Track>(queue.Past.Skip(Math.Max(0, queue.Past.Count - Memory)).Concat(queue.Upcoming).Select(i => i.Track)) { current };
            var all = new HashSet<Track>(recent);
            all.UnionWith(queue.Context.Select(i => i.Track));
            all.UnionWith(_chosen);
            var picked = Similar.Pick(_seed, _library(), Size - queue.Similar.Count, all.Contains, _plays, _random);
            if (picked.Count == 0) picked = Similar.Pick(_seed, _library(), Size - queue.Similar.Count, recent.Contains, _plays, _random); // una libreria piccola: si risente qualcosa
            if (picked.Count == 0) return;
            _chosen.UnionWith(picked);
            _busy = true;
            try { queue.AddSimilar(picked); }
            finally { _busy = false; }
        }
    }
}
