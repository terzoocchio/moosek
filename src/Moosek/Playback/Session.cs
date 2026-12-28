using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Moosek.Library;

namespace Moosek.Playback
{
    /// <summary>Quello che si stava ascoltando, da ritrovare alla prossima apertura.</summary>
    internal sealed class Session
    {
        private const int Limit = 1000, Before = 100; // della coda di "tutti i brani" basta la parte vicina
        private readonly string _context, _current;
        private readonly List<string> _manual, _order;
        private readonly List<int> _places;
        private readonly int _at;
        private readonly bool _aside, _ends;
        private readonly TimeSpan _position;

        private Session(Json data)
        {
            List<string> Paths(string name) => data[name].Items.Select(i => i.Text).ToList();
            (_context, _current, _manual, _order) = (data["da"].Text, data["brano"].Text, Paths("aggiunti"), Paths("ordine"));
            _places = data["originale"].Items.Select(i => (int)Math.Max(0, Math.Min(int.MaxValue, i.Number))).ToList();
            _at = (int)Math.Max(-1, Math.Min(_order.Count - 1, data["posto"].Number));
            _aside = data["aParte"].True;
            _ends = data["finisce"].True;
            _position = TimeSpan.FromSeconds(Math.Max(0, Math.Min(1e6, data["posizione"].Number)));
        }

        /// <returns>Null se non c'è o non si legge.</returns>
        public static Session? Read(string path)
        {
            try { return new Session(Json.Parse(File.ReadAllText(path))); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is FormatException) { return null; }
        }

        /// <summary>Tutti i file che nomina: quello in ascolto, poi ciò che viene dopo, infine ciò che c'era prima.</summary>
        public IEnumerable<string> Paths => new[] { _current }.Concat(_manual).Concat(_order.Skip(_at + 1)).Concat(_order.Take(_at + 1)).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase);

        public static void Save(string path, PlayQueue queue, TimeSpan position) => Write(path, Describe(queue, position));

        public static void Write(string path, string session)
        {
            try { AtomicFile.Write(path, session); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }

        /// <summary>La sessione come testo. Separata dalla scrittura, che può andare in sottofondo.</summary>
        public static string Describe(PlayQueue queue, TimeSpan position)
        {
            var state = queue.Save();
            int from = Math.Max(0, state.At - Before);
            // I brani simili si scelgono ogni volta. Se in mezzo c'è qualcosa messo da chi ascolta, torna dopo l'album.
            var near = state.Order.Concat(state.Similar.Where(i => !i.IsSuggested)).Skip(from).Take(Limit).ToList();
            var data = new Dictionary<string, object?>
            {
                ["da"] = state.ContextName,
                ["brano"] = state.Current?.Track.Path,
                ["posizione"] = position.TotalSeconds,
                ["aggiunti"] = state.Manual.Select(i => i.Track.Path),
                ["ordine"] = near.Select(i => i.Track.Path),
                ["posto"] = state.At - from,
                // Il brano in ascolto non è quello a cui è arrivato l'album: l'aveva aggiunto l'utente, o ci è tornato indietro.
                ["aParte"] = state.At < 0 || state.At >= state.Order.Count || state.Order[state.At] != state.Current,
                ["finisce"] = state.Ends
            };
            if (queue.Shuffle) // per ritrovare l'ordine dell'album quando si toglierà il casuale
            {
                var places = new Dictionary<QueueItem, int>();
                for (int i = 0; i < state.Source.Count; i++) places[state.Source[i]] = i;
                data["originale"] = near.Select(i => places.TryGetValue(i, out int place) ? place : int.MaxValue);
            }
            return Json.Write(data);
        }

        /// <returns>A che punto si era del brano, o null se non c'è nulla da riprendere.</returns>
        public TimeSpan? Restore(PlayQueue queue, Func<string, Track?> find)
        {
            var current = find(_current);
            if (current == null) return null;
            var context = new List<(QueueItem Item, int Place)>();
            int at = -1;
            QueueItem? now = null;
            for (int i = 0; i < _order.Count; i++)
            {
                if (!(find(_order[i]) is Track track)) continue; // il file non c'è più
                var item = new QueueItem(track, false);
                context.Add((item, i < _places.Count ? _places[i] : i));
                if (i <= _at) at = context.Count - 1;
                if (i == _at && !_aside) now = item;
            }
            queue.Restore(new PlayQueue.State
            {
                ContextName = _context, Current = now ?? new QueueItem(current, true), At = at, Ends = _ends,
                Manual = _manual.Select(find).Where(t => t != null).Select(t => new QueueItem(t!, true)).ToList(),
                Order = context.Select(c => c.Item).ToList(), Source = context.OrderBy(c => c.Place).Select(c => c.Item).ToList()
            });
            return _position;
        }
    }
}
