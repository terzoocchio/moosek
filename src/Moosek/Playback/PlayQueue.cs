using System;
using System.Collections.Generic;
using System.Linq;
using Moosek.Library;

namespace Moosek.Playback
{
    internal enum RepeatMode { None, All, One }

    /// <summary>Un posto in coda. Lo stesso brano può occuparne più d'uno.</summary>
    internal sealed class QueueItem
    {
        public Track Track { get; }
        /// <summary>Aggiunto a mano: passa davanti all'album o alla playlist in corso.</summary>
        public bool IsManual { get; set; }
        public QueueItem(Track track, bool manual) { Track = track; IsManual = manual; }
    }

    /// <summary>
    /// Che cosa si suona e che cosa viene dopo. Ci sono due file: quello che l'utente ha aggiunto a mano, che passa prima,
    /// e il contesto (album, playlist, tutti i brani) da cui si era partiti, che riprende subito dopo.
    /// </summary>
    internal sealed class PlayQueue
    {
        private const int HistoryLimit = 500;
        private readonly Random _random = new Random();
        private readonly List<QueueItem> _manual = new List<QueueItem>();
        private readonly List<QueueItem> _history = new List<QueueItem>();
        private readonly List<QueueItem> _forward = new List<QueueItem>(); // tornando indietro: ciò che si risentirà andando avanti
        private List<QueueItem> _source = new List<QueueItem>();  // il contesto nell'ordine originale
        private List<QueueItem> _order = new List<QueueItem>();   // nell'ordine di ascolto
        private List<QueueItem>? _nextRound;                      // il giro dopo, se si ripete tutto
        private int _at = -1;                                     // ultimo posto del contesto suonato
        private bool _shuffle;
        private RepeatMode _repeat;

        public QueueItem? Current { get; private set; }
        /// <summary>Da dove arriva il contesto: il nome dell'album, della playlist, "Tutti i brani".</summary>
        public string ContextName { get; private set; } = "";
        public event Action? Changed;

        public RepeatMode Repeat
        {
            get => _repeat;
            set { if (_repeat == value) return; _repeat = value; _nextRound = null; Changed?.Invoke(); }
        }

        public bool Shuffle
        {
            get => _shuffle;
            set
            {
                if (_shuffle == value) return;
                _shuffle = value;
                _nextRound = null;
                var last = Current != null && _source.Contains(Current) ? Current : _at >= 0 && _at < _order.Count ? _order[_at] : null;
                _forward.RemoveAll(i => !i.IsManual);
                if (value) _order = Mix(_source, last);
                else _order = _source.ToList();
                _at = last == null ? -1 : _order.IndexOf(last);
                Changed?.Invoke();
            }
        }

        public void Start(IReadOnlyList<Track> tracks, int index, string contextName)
        {
            Remember();
            _source = tracks.Select(t => new QueueItem(t, false)).ToList();
            _forward.Clear();
            _nextRound = null;
            ContextName = contextName;
            var first = index >= 0 && index < _source.Count ? _source[index] : null;
            _order = _shuffle ? Mix(_source, first) : _source.ToList();
            _at = _order.Count == 0 ? -1 : first == null ? 0 : _order.IndexOf(first);
            Current = _at < 0 ? null : _order[_at];
            Changed?.Invoke();
        }

        /// <summary>Ciò che passa davanti al resto: i brani aggiunti a mano.</summary>
        public IReadOnlyList<QueueItem> UpNext => _forward.Concat(_manual).ToList();
        /// <summary>Ciò che resta dell'album o della playlist in corso.</summary>
        public IReadOnlyList<QueueItem> Rest => _order.Skip(_at + 1).ToList();
        /// <summary>Tutto ciò che verrà, nell'ordine in cui si sentirà.</summary>
        public IReadOnlyList<QueueItem> Upcoming => _forward.Concat(_manual).Concat(_order.Skip(_at + 1)).ToList();

        /// <summary>Il prossimo che partirà da solo, senza spostarsi.</summary>
        public QueueItem? Peek() => _repeat == RepeatMode.One && Current != null ? Current : PeekNext();

        private QueueItem? PeekNext()
        {
            if (_forward.Count > 0) return _forward[0];
            if (_manual.Count > 0) return _manual[0];
            if (_at + 1 < _order.Count) return _order[_at + 1];
            if (_repeat == RepeatMode.None || _source.Count == 0) return null;
            _nextRound ??= _shuffle ? Mix(_source, null, avoidFirst: Current) : _source.ToList();
            return _nextRound[0];
        }

        /// <param name="byUser">Il tasto "avanti" esce anche da "ripeti uno".</param>
        public QueueItem? Advance(bool byUser)
        {
            if (!byUser && _repeat == RepeatMode.One && Current != null) return Current;
            var next = PeekNext();
            Remember();
            if (next != null) Take(next);
            else Current = null;
            Changed?.Invoke();
            return Current;
        }

        /// <summary>Il brano ascoltato prima; se non se ne ricorda nessuno, quello che precede nell'album. Null se non c'è.</summary>
        public QueueItem? Back()
        {
            while (_history.Count > 0)
            {
                var previous = _history[_history.Count - 1];
                _history.RemoveAt(_history.Count - 1);
                if (previous == Current) continue;
                // Un passo indietro nello stesso album: basta arretrare, e la coda resta quella dell'album.
                if (_forward.Count == 0 && _at > 0 && _at < _order.Count && _order[_at] == Current && _order[_at - 1] == previous) _at--;
                else if (Current != null) _forward.Insert(0, Current);
                Current = previous;
                Changed?.Invoke();
                return Current;
            }
            if (_at < 1 || _at >= _order.Count || _order[_at] != Current) return null;
            Current = _order[--_at];
            Changed?.Invoke();
            return Current;
        }

        /// <summary>Suona subito questo elemento della coda. Quelli del contesto che stavano prima si saltano.</summary>
        public void JumpTo(QueueItem item)
        {
            if (!Upcoming.Contains(item)) return;
            Remember();
            Take(item);
            Changed?.Invoke();
        }

        /// <summary>Toglie dalla coda un brano che non si riesce a suonare, prima che arrivi il suo turno.</summary>
        public void Drop(QueueItem item) => Remove(new[] { item });

        public void PlayNext(IEnumerable<Track> tracks)
        {
            (_forward.Count > 0 ? _forward : _manual).InsertRange(0, tracks.Select(t => new QueueItem(t, true)));
            Changed?.Invoke();
        }

        public void Enqueue(IEnumerable<Track> tracks)
        {
            _manual.AddRange(tracks.Select(t => new QueueItem(t, true)));
            Changed?.Invoke();
        }

        public void Remove(IEnumerable<QueueItem> items)
        {
            var set = new HashSet<QueueItem>(items);
            set.Remove(Current!);
            _forward.RemoveAll(set.Contains);
            _manual.RemoveAll(set.Contains);
            for (int i = _order.Count - 1; i > _at; i--) if (set.Contains(_order[i])) _order.RemoveAt(i);
            _source.RemoveAll(set.Contains);
            _nextRound = null;
            Changed?.Invoke();
        }

        /// <summary>Sposta alcuni elementi in attesa davanti a un altro; in fondo se è nullo.</summary>
        public void Move(IReadOnlyList<QueueItem> items, QueueItem? before)
        {
            _manual.InsertRange(0, _forward);
            _forward.Clear();
            var set = new HashSet<QueueItem>(items);
            while (before != null && set.Contains(before))
            {
                var upcoming = Upcoming;
                int next = upcoming.ToList().IndexOf(before) + 1;
                before = next < upcoming.Count ? upcoming[next] : null;
            }
            _manual.RemoveAll(set.Contains);
            for (int i = _order.Count - 1; i > _at; i--) if (set.Contains(_order[i])) _order.RemoveAt(i);
            int at = before == null ? -1 : _manual.IndexOf(before);
            bool manual = at >= 0 || before == null && _at + 1 >= _order.Count && _manual.Count > 0;
            foreach (var item in items) item.IsManual = manual;
            if (at >= 0) _manual.InsertRange(at, items);
            else if (manual) _manual.AddRange(items);
            else _order.InsertRange(before == null ? _order.Count : _order.IndexOf(before), items);

            // Il contesto è cambiato: lo devono sapere anche il giro dopo e chi toglierà il casuale.
            _nextRound = null;
            if (!_shuffle) _source = _order.ToList();
            else if (manual) _source.RemoveAll(set.Contains);
            else _source.AddRange(items.Except(_source).ToList());
            Changed?.Invoke();
        }

        /// <summary>Svuota tutto ciò che è in attesa.</summary>
        public void Clear()
        {
            _forward.Clear();
            _manual.Clear();
            if (_at + 1 < _order.Count) _order.RemoveRange(_at + 1, _order.Count - _at - 1);
            _source = _order.ToList();
            _nextRound = null;
            Changed?.Invoke();
        }

        private void Take(QueueItem item)
        {
            int forward = _forward.IndexOf(item), manual = _manual.IndexOf(item);
            if (forward >= 0) _forward.RemoveRange(0, forward + 1);
            else if (manual >= 0) _manual.RemoveAt(manual);
            else
            {
                int at = _order.IndexOf(item, _at + 1);
                if (at < 0)
                {
                    _order = _nextRound ?? _order; // comincia un altro giro
                    _nextRound = null;
                    at = Math.Max(0, _order.IndexOf(item));
                }
                _at = at;
            }
            Current = item;
        }

        private void Remember()
        {
            if (Current == null) return;
            _history.Add(Current);
            if (_history.Count > HistoryLimit) _history.RemoveAt(0);
        }

        /// <summary>
        /// Mescola, poi allontana i brani dello stesso artista: un ordine davvero casuale ne mette spesso due vicini,
        /// e a chi ascolta sembra un errore.
        /// </summary>
        private List<QueueItem> Mix(List<QueueItem> items, QueueItem? first, QueueItem? avoidFirst = null)
        {
            var mixed = items.Where(i => i != first).ToList();
            for (int i = mixed.Count - 1; i > 0; i--)
            {
                int j = _random.Next(i + 1);
                (mixed[i], mixed[j]) = (mixed[j], mixed[i]);
            }
            if (first != null) mixed.Insert(0, first);
            if (avoidFirst != null && mixed.Count > 1 && mixed[0] == avoidFirst) (mixed[0], mixed[1]) = (mixed[1], mixed[0]);

            for (int i = 1; i < mixed.Count; i++)
            {
                string previous = mixed[i - 1].Track.ArtistKey;
                if (previous.Length == 0 || mixed[i].Track.ArtistKey != previous) continue;
                for (int j = i + 1; j < mixed.Count && j < i + 60; j++)
                    if (mixed[j].Track.ArtistKey != previous) { (mixed[i], mixed[j]) = (mixed[j], mixed[i]); break; }
            }
            return mixed;
        }

        /// <summary>Una fotografia della coda, per annullare o per la prossima apertura.</summary>
        public sealed class State
        {
            public string ContextName = "";
            public QueueItem? Current;
            public List<QueueItem> Manual = new List<QueueItem>(), Order = new List<QueueItem>(), Source = new List<QueueItem>();
            public int At = -1;
        }

        public State Save() => new State { ContextName = ContextName, Current = Current, Manual = UpNext.ToList(), Order = _order.ToList(), Source = _source.ToList(), At = _at };

        public void Restore(State state)
        {
            ContextName = state.ContextName;
            Current = state.Current;
            _forward.Clear();
            _manual.Clear();
            _manual.AddRange(state.Manual);
            _order = state.Order.ToList();
            _source = state.Source.ToList();
            foreach (var item in _manual) item.IsManual = true;
            foreach (var item in _order) item.IsManual = false;
            _at = state.At;
            _nextRound = null;
            Changed?.Invoke();
        }
    }
}
