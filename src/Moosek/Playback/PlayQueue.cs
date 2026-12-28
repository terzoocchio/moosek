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
        public Track Track { get; private set; }
        /// <summary>Aggiunto a mano: passa davanti all'album o alla playlist in corso.</summary>
        public bool IsManual { get; set; }
        /// <summary>L'ha scelto Moosek, perché somiglia agli altri. Se chi ascolta lo porta tra i suoi, diventa uno dei suoi.</summary>
        public bool IsSuggested { get; set; }
        public QueueItem(Track track, bool manual) { Track = track; IsManual = manual; }
        /// <summary>Lo stesso posto, con un'altra copia della stessa canzone.</summary>
        public void Become(Track track) => Track = track;
    }

    /// <summary>
    /// Che cosa si suona e che cosa viene dopo. Ci sono tre file: quello che l'utente ha aggiunto a mano, che passa prima;
    /// il contesto (album, playlist, tutti i brani) da cui si era partiti, che riprende subito dopo; e infine i brani simili
    /// scelti da Moosek, che quando arriva il loro turno entrano nel contesto.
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
        private readonly List<QueueItem> _similar = new List<QueueItem>(); // per quando il resto sarà finito
        private List<QueueItem>? _nextRound;                      // il giro dopo, se si ripete tutto
        private int _at = -1;                                     // ultimo posto del contesto suonato
        private bool _shuffle;
        private bool _ends;
        private RepeatMode _repeat;

        public QueueItem? Current { get; private set; }
        /// <summary>Da dove arriva il contesto: il nome dell'album, della playlist, "Tutti i brani".</summary>
        public string ContextName { get; private set; } = "";
        public event Action? Changed;

        public RepeatMode Repeat
        {
            get => _repeat;
            set
            {
                if (_repeat == value) return;
                _repeat = value;
                _nextRound = null;
                if (value != RepeatMode.None) DropSuggestions();
                Changed?.Invoke();
            }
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
            DropSuggestions(restGoes: true);
            _source = tracks.Select(t => new QueueItem(t, false)).ToList();
            _forward.Clear();
            _ends = false;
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
        public IReadOnlyList<QueueItem> Upcoming => _forward.Concat(_manual).Concat(_order.Skip(_at + 1)).Concat(_similar).ToList();
        /// <summary>Come <see cref="Upcoming"/>. Se si ripete tutto e il giro sta per finire, c'è anche quello dopo.</summary>
        public IReadOnlyList<QueueItem> Ahead
        {
            get
            {
                PeekNext();
                return _nextRound == null ? Upcoming : Upcoming.Concat(_nextRound).ToList();
            }
        }
        /// <summary>I brani scelti da Moosek, in fondo a tutto. In mezzo può essercene qualcuno messo lì da chi ascolta.</summary>
        public IReadOnlyList<QueueItem> Similar => _similar;
        /// <summary>L'album o la playlist per intero, ascoltati e no.</summary>
        public IReadOnlyList<QueueItem> Context => _source;
        /// <summary>Ciò che si è già sentito, dal più lontano.</summary>
        public IReadOnlyList<QueueItem> Past => _history;

        /// <summary>Dopo questo brano non c'è altro, e nessuno ha detto che va bene così.</summary>
        public bool WantsSimilar => Current != null && !_ends && _repeat == RepeatMode.None && _forward.Count == 0 && _manual.Count == 0 && _at + 1 >= _order.Count;

        /// <summary>Dopo questa coda si vuole il silenzio, qualunque cosa dica l'impostazione. La prossima ricomincia da capo.</summary>
        public bool Ends
        {
            get => _ends;
            set
            {
                if (_ends == value) return;
                _ends = value;
                Changed?.Invoke();
            }
        }

        public void AddSimilar(IEnumerable<Track> tracks)
        {
            _similar.AddRange(tracks.Select(t => new QueueItem(t, false) { IsSuggested = true }));
            Changed?.Invoke();
        }

        public void DropSimilar()
        {
            if (_similar.Count == 0) return;
            DropSuggestions();
            Changed?.Invoke();
        }

        /// <summary>Via i brani scelti da Moosek. Quelli che chi ascolta aveva messo tra loro restano, dopo tutti gli altri suoi.</summary>
        /// <param name="restGoes">Se ne sta per andare anche il resto dell'album.</param>
        private void DropSuggestions(bool restGoes = false)
        {
            var own = _similar.Where(i => !i.IsSuggested).ToList();
            _similar.Clear();
            bool manual = restGoes || _at + 1 >= _order.Count;
            foreach (var item in own) item.IsManual = manual;
            if (manual) { _manual.AddRange(own); return; }
            _order.AddRange(own);
            _source.AddRange(own);
        }

        /// <summary>Il prossimo che partirà da solo, senza spostarsi.</summary>
        public QueueItem? Peek() => _repeat == RepeatMode.One && Current != null ? Current : PeekNext();

        private QueueItem? PeekNext()
        {
            if (_forward.Count > 0) return _forward[0];
            if (_manual.Count > 0) return _manual[0];
            if (_at + 1 < _order.Count) return _order[_at + 1];
            if (_repeat == RepeatMode.None || _source.Count == 0) return _similar.FirstOrDefault();
            _nextRound ??= _shuffle ? Mix(_source, null, avoidFirst: Current) : _source.ToList();
            return _nextRound[0];
        }

        /// <summary>Chi si sente subito prima e subito dopo un brano della coda, se tutto va come previsto.</summary>
        public (QueueItem? Before, QueueItem? After) Around(QueueItem item)
        {
            var ahead = Ahead;
            int at = 0;
            if (item == Current) return (_history.Count > 0 ? _history[_history.Count - 1] : null, ahead.FirstOrDefault());
            while (at < ahead.Count && ahead[at] != item) at++;
            if (at == ahead.Count) return (null, null);
            return (at == 0 ? Current : ahead[at - 1], at + 1 < ahead.Count ? ahead[at + 1] : null);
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
        public void Drop(QueueItem item)
        {
            bool ends = _ends;
            Remove(new[] { item });
            _ends = ends;
        }

        /// <summary>Mette una copia al posto di un'altra, dovunque si trovi. Il brano in ascolto non cambia.</summary>
        /// <returns>I posti toccati, e chi c'era prima.</returns>
        public List<(QueueItem Item, Track Before)> Replace(IReadOnlyDictionary<Track, Track> with)
        {
            var touched = new List<(QueueItem, Track)>();
            foreach (var item in _manual.Concat(_history).Concat(_forward).Concat(_source).Concat(_order).Concat(_similar).Concat(_nextRound ?? new List<QueueItem>()).Distinct().ToList())
            {
                if (item == Current || !with.TryGetValue(item.Track, out var other)) continue;
                touched.Add((item, item.Track));
                item.Become(other);
            }
            if (touched.Count > 0) Changed?.Invoke();
            return touched;
        }

        /// <summary>Rimette nei loro posti i brani di prima.</summary>
        public void PutBack(IReadOnlyList<(QueueItem Item, Track Before)> touched)
        {
            foreach (var (item, before) in touched) item.Become(before);
            if (touched.Count > 0) Changed?.Invoke();
        }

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
            bool suggested = _similar.Exists(i => i.IsSuggested);
            _similar.RemoveAll(set.Contains);
            if (suggested && !_similar.Exists(i => i.IsSuggested)) { _ends = true; DropSuggestions(); } // li ha tolti tutti: non ne vuole altri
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
            bool hasSimilar = _similar.Count > 0;
            _manual.RemoveAll(set.Contains);
            _similar.RemoveAll(set.Contains);
            for (int i = _order.Count - 1; i > _at; i--) if (set.Contains(_order[i])) _order.RemoveAt(i);
            int similar = before != null ? _similar.IndexOf(before) : hasSimilar ? _similar.Count : -1;
            if (similar == 0 && before != null && items.Any(i => !i.IsSuggested)) { similar = -1; before = null; } // appena sopra ai simili: in fondo ai propri, non tra i loro
            int at = before == null ? -1 : _manual.IndexOf(before);
            bool manual = similar < 0 && (at >= 0 || before == null && _at + 1 >= _order.Count && (_manual.Count > 0 || items.All(i => i.IsManual)));
            foreach (var item in items) { item.IsManual = manual; item.IsSuggested &= similar >= 0; }
            if (similar >= 0) _similar.InsertRange(similar, items);
            else if (at >= 0) _manual.InsertRange(at, items);
            else if (manual) _manual.AddRange(items);
            else _order.InsertRange(before == null ? _order.Count : _order.IndexOf(before), items);

            // Il contesto è cambiato: lo devono sapere anche il giro dopo e chi toglierà il casuale.
            _nextRound = null;
            if (!_shuffle) _source = _order.ToList();
            else if (manual || similar >= 0) _source.RemoveAll(set.Contains);
            else _source.AddRange(items.Except(_source).ToList());
            Changed?.Invoke();
        }

        /// <summary>Svuota tutto ciò che è in attesa. Dopo questo brano, silenzio.</summary>
        public void Clear()
        {
            _forward.Clear();
            _manual.Clear();
            _similar.Clear();
            _ends = true;
            if (_at + 1 < _order.Count) _order.RemoveRange(_at + 1, _order.Count - _at - 1);
            _source = _order.ToList();
            _nextRound = null;
            Changed?.Invoke();
        }

        private void Take(QueueItem item)
        {
            int forward = _forward.IndexOf(item), manual = _manual.IndexOf(item), similar = _similar.IndexOf(item);
            if (forward >= 0) _forward.RemoveRange(0, forward + 1);
            else if (manual >= 0) _manual.RemoveAt(manual);
            else if (similar >= 0)
            {
                var own = _similar.Take(similar).Where(i => !i.IsSuggested).ToList();
                foreach (var skipped in own) skipped.IsManual = true;
                _manual.AddRange(own);
                _similar.RemoveRange(0, similar + 1);
                _order.Add(item); // da adesso è un brano della coda come gli altri: ci si può tornare
                _source.Add(item);
                _at = _order.Count - 1;
            }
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
            public List<QueueItem> Manual = new List<QueueItem>(), Order = new List<QueueItem>(), Source = new List<QueueItem>(), Similar = new List<QueueItem>();
            public int At = -1;
            public bool Ends;
        }

        public State Save() => new State { ContextName = ContextName, Current = Current, Manual = UpNext.ToList(), Order = _order.ToList(), Source = _source.ToList(), Similar = _similar.ToList(), At = _at, Ends = _ends };

        public void Restore(State state)
        {
            ContextName = state.ContextName;
            Current = state.Current;
            _forward.Clear();
            _manual.Clear();
            _manual.AddRange(state.Manual);
            _order = state.Order.ToList();
            _source = state.Source.ToList();
            _similar.Clear();
            if (_repeat == RepeatMode.None) _similar.AddRange(state.Similar);
            _ends = state.Ends;
            foreach (var item in _manual) item.IsManual = true;
            foreach (var item in _order) item.IsManual = false;
            _at = state.At;
            _nextRound = null;
            Changed?.Invoke();
        }

        /// <summary>Annulla un cambiamento. Se intanto è partito un altro brano non si torna indietro, e ciò che si è già sentito non si ripete.</summary>
        /// <param name="state">Com'era la coda prima del cambiamento.</param>
        public void Undo(State state)
        {
            if (Current != null && Current != state.Current)
            {
                var heard = new HashSet<QueueItem>(Enumerable.Reverse(_history).TakeWhile(i => i != state.Current)) { Current };
                state.Manual.RemoveAll(heard.Contains);
                int similar = state.Similar.FindLastIndex(heard.Contains);
                if (similar >= 0) // arrivato il loro turno, i simili entrano nel contesto
                {
                    var played = state.Similar.Take(similar + 1).Where(heard.Contains).ToList();
                    state.Similar.RemoveRange(0, similar + 1);
                    state.Order.AddRange(played);
                    state.Source.AddRange(played);
                }
                int place = state.Order.IndexOf(Current);
                state.At = place >= 0 ? place : Math.Max(state.At, state.Order.FindLastIndex(heard.Contains));
                state.Current = Current;
            }
            Restore(state);
        }
    }
}
