using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Moosek.Audio;
using Moosek.Library;

namespace Moosek.Playback
{
    /// <summary>Dove la musica si deve fermare da sola.</summary>
    internal enum StopPoint { Never, TrackEnd, AlbumEnd }

    /// <summary>
    /// Tiene insieme coda e motore audio, e parla all'interfaccia nel suo thread. Ogni comando aggiorna subito ciò che si
    /// vede; il motore segue appena può.
    /// </summary>
    internal sealed class Player : INotifyPropertyChanged, IDisposable
    {
        private const int MaxErrorsInARow = 3;
        private readonly AudioEngine _engine;
        private readonly Action<Action> _post;
        private bool _opened;             // il motore ha in mano il brano corrente
        private int _opening;             // l'ultima apertura chiesta: gli avvisi di quelle prima riguardano brani già lasciati
        private TimeSpan _start;          // da dove partirà quando lo si aprirà
        private QueueItem? _announced;    // il prossimo già consegnato al motore
        private int _errors;
        private TimeSpan? _realDuration;
        private bool _advancing;
        private StopPoint _stopAt;
        private TimeSpan _crossfade;

        public Player(AudioEngine engine, Action<Action> post)
        {
            _engine = engine;
            _post = post;
            _engine.Raised += e => _post(() => OnEngine(e));
            Queue.Changed += OnQueueChanged;
        }

        public PlayQueue Queue { get; } = new PlayQueue();
        public AudioEngine Engine => _engine;
        /// <summary>Da un posto in coda, la funzione che ne dice il livello. La mette <see cref="Leveler"/>.</summary>
        public Func<QueueItem, Func<float>>? LevelOf { get; set; }
        /// <summary>Quanto dura davvero il file, se lo si è già letto tutto. Si può chiamare da qualunque thread.</summary>
        public Func<string, TimeSpan?>? LengthOf { get; set; }
        /// <summary>Allunga una coda che sta per finire. La mette <see cref="Continuation"/>.</summary>
        public Action? Prolong { get; set; }
        public Track? Current { get; private set; }
        /// <summary>Cambia appena lo si chiede; se il motore non ci riesce, si corregge.</summary>
        public bool IsPlaying { get; private set; }

        /// <summary>È cambiato il brano in primo piano.</summary>
        public event Action? TrackChanged;
        /// <summary>Riproduzione, pausa, volume, casuale o ripetizione.</summary>
        public event Action? StateChanged;
        /// <summary>L'utente ha saltato a un altro punto.</summary>
        public event Action? Sought;
        public event Action<Track?, Exception>? Failed;
        public event Action? DeviceLost;
        /// <summary>La musica si è fermata da sola: era finita la coda, oppure si è arrivati al punto voluto.</summary>
        public event Action? Stopped;
        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>Raggiunto il punto, torna a "mai".</summary>
        public StopPoint StopAt
        {
            get => _stopAt;
            set
            {
                if (_stopAt == value) return;
                _stopAt = value;
                Announce();
            }
        }

        /// <summary>Per quanto un brano si spegne mentre entra il successivo. Zero: si attaccano senza pause.</summary>
        public TimeSpan Crossfade
        {
            get => _crossfade;
            set
            {
                if (_crossfade == value) return;
                _crossfade = value;
                Announce();
            }
        }

        /// <summary>I brani di un album ascoltato in ordine non si mescolano: come passare dall'uno all'altro l'ha deciso chi l'ha fatto.</summary>
        private TimeSpan OverlapWith(Track next) => !Queue.Shuffle && next.AlbumGroup != null && next.AlbumGroup == Current?.AlbumGroup ? TimeSpan.Zero : _crossfade;

        /// <summary>Prima di questo brano la musica deve fermarsi.</summary>
        private bool StopsBefore(QueueItem next)
        {
            if (_stopAt != StopPoint.AlbumEnd) return _stopAt == StopPoint.TrackEnd;
            return next.Track.AlbumGroup == null || next.Track.AlbumGroup != Current?.AlbumGroup || Queue.Upcoming.Count == 0; // l'ultima: se si ripete, l'album ricomincia
        }

        public TimeSpan Position
        {
            get
            {
                var now = _engine.Now;
                if (!_opened || now.Opening != _opening) return _start;
                return ReferenceEquals(now.Token, Queue.Current) ? now.Position : TimeSpan.Zero;
            }
        }

        public TimeSpan Duration
        {
            get
            {
                if (_realDuration is TimeSpan real) return real;
                var now = _engine.Now;
                return _opened && ReferenceEquals(now.Token, Queue.Current) && now.Duration > TimeSpan.Zero ? now.Duration : Current?.Duration ?? TimeSpan.Zero;
            }
        }

        /// <summary>La durata misurata decodificando tutto il file: vale più di quella dichiarata.</summary>
        public void SetRealDuration(Track track, TimeSpan duration)
        {
            if (track == Current && duration > TimeSpan.Zero) _realDuration = duration;
        }

        public double Volume
        {
            get => _engine.Volume;
            set { _engine.Volume = (float)value; OnState(); }
        }

        public void Play(IReadOnlyList<Track> tracks, int index, string contextName)
        {
            if (tracks.Count == 0) return;
            _errors = 0;
            Queue.Start(tracks, index, contextName);
            Open(TimeSpan.Zero, true);
        }

        public void JumpTo(QueueItem item)
        {
            _errors = 0;
            Queue.JumpTo(item);
            Open(TimeSpan.Zero, true);
        }

        public void PlayNext(IReadOnlyList<Track> tracks) => Add(tracks, Queue.PlayNext);
        public void Enqueue(IReadOnlyList<Track> tracks) => Add(tracks, Queue.Enqueue);

        private void Add(IReadOnlyList<Track> tracks, Action<IEnumerable<Track>> add)
        {
            if (tracks.Count == 0) return;
            add(tracks);
            if (Queue.Current != null) return;
            Queue.Advance(true); // non c'era nulla: si parte da qui
            Open(TimeSpan.Zero, true);
        }

        public void Toggle()
        {
            if (IsPlaying) Pause();
            else Play();
        }

        public void Play()
        {
            if (Queue.Current == null && Queue.Advance(true) == null) return;
            _errors = 0;
            if (!_opened) { Open(_start, true); return; }
            _engine.Play();
            Say(true);
        }

        public void Pause()
        {
            _engine.Pause();
            Say(false);
        }

        private void Say(bool playing)
        {
            if (playing == IsPlaying) return;
            IsPlaying = playing;
            OnState();
        }

        public void Next()
        {
            _errors = 0;
            bool play = IsPlaying || !_opened;
            if (Queue.WantsSimilar) Prolong?.Invoke(); // da fermi non lo si è ancora fatto
            if (Queue.Peek() == null && Queue.Upcoming.Count == 0) return;
            _advancing = true;
            Queue.Advance(byUser: true);
            _advancing = false;
            Open(TimeSpan.Zero, play);
        }

        /// <summary>Come su ogni lettore: dopo qualche secondo torna all'inizio, subito dopo l'avvio va al brano precedente.</summary>
        public void Previous()
        {
            _errors = 0;
            if (Position.TotalSeconds > 3) { Seek(TimeSpan.Zero); return; }
            bool play = IsPlaying;
            if (Queue.Back() == null) Seek(TimeSpan.Zero);
            else Open(TimeSpan.Zero, play);
        }

        public void Seek(TimeSpan position)
        {
            if (Current == null) return;
            if (position < TimeSpan.Zero) position = TimeSpan.Zero;
            _start = position; // vale finché il file non è aperto
            if (_opened) _engine.Seek(position);
            Sought?.Invoke();
        }

        /// <summary>Riprende la sessione scorsa: mostra il brano al suo posto, ma apre il file solo quando si preme play.</summary>
        public void Resume(TimeSpan position)
        {
            _opened = false;
            _start = position;
            Show();
        }

        private void Open(TimeSpan start, bool play)
        {
            var item = Queue.Current;
            if (item == null) return;
            _start = start;
            _opened = true;
            _announced = null;
            IsPlaying = play;
            _opening = _engine.Open(Source(item), start, play);
            Show(); // prima: ciò che si annuncia dipende dal brano corrente
            Announce();
        }

        private void Show()
        {
            var track = Queue.Current?.Track;
            if (Current != track)
            {
                if (Current != null) Current.IsCurrent = false;
                if (track != null) track.IsCurrent = true;
            }
            Current = track;
            _realDuration = null;
            TrackChanged?.Invoke();
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Current)));
            OnState();
        }

        private void OnQueueChanged()
        {
            if (!_advancing) Announce();
            OnState();
        }

        /// <summary>Dice al motore quale brano attaccare in coda, perché tra i due non ci sia silenzio.</summary>
        private void Announce()
        {
            if (!_opened) return;
            var next = Queue.Peek();
            if (next != null && StopsBefore(next)) next = null;
            _announced = next;
            _engine.SetNext(next == null ? null : Source(next, OverlapWith(next.Track)));
        }

        private AudioSource Source(QueueItem item, TimeSpan overlap = default) => new AudioSource(item.Track.Path, item, LevelOf?.Invoke(item), overlap, () => LengthOf?.Invoke(item.Track.Path));

        private void OnEngine(AudioEvent e)
        {
            bool late = e.Opening != _opening;
            switch (e.Kind)
            {
                case AudioEventKind.TrackStarted:
                    if (!late) OnStarted(e.Token);
                    return; // se suona o no lo dirà l'avviso di stato: qui il motore potrebbe essere a metà strada
                case AudioEventKind.Finished:
                    if (!late) OnFinished();
                    break;
                case AudioEventKind.Failed:
                    if (!late) OnFailed(e.Token as QueueItem, e.Error ?? new AudioFormatException("Il brano non si può suonare."));
                    break;
                case AudioEventKind.DeviceLost:
                    DeviceLost?.Invoke();
                    break;
            }
            if (_engine.IsSettled) Say(_opened && _engine.Now.Playing); // con altri ordini in viaggio vale ciò che si è appena chiesto
        }

        private void OnStarted(object? token)
        {
            _errors = 0;
            if (ReferenceEquals(token, Queue.Current)) { Announce(); return; } // ripeti uno: il prossimo serve di nuovo
            bool expected = ReferenceEquals(token, _announced);
            if (!expected && Queue.Peek() == null) { _engine.Stop(); End(); return; }
            _advancing = true;
            Queue.Advance(byUser: false);
            _advancing = false;
            if (!expected) { Open(TimeSpan.Zero, IsPlaying); return; } // la coda è cambiata quando quello era già in uscita
            Show(); // prima: ciò che si annuncia dipende dal brano corrente
            Announce();
        }

        private void OnFinished()
        {
            var next = Queue.Peek();
            if (next == null) { End(); return; }
            // Qui si voleva arrivare; oppure il prossimo annunciato era illeggibile, e il sostituto è arrivato a musica finita.
            bool stop = StopsBefore(next);
            _advancing = true;
            Queue.Advance(byUser: false);
            _advancing = false;
            if (stop) _stopAt = StopPoint.Never;
            Open(TimeSpan.Zero, play: !stop);
            if (stop) Stopped?.Invoke();
        }

        /// <summary>La musica è finita: l'ultimo brano resta in vista, pronto a ricominciare.</summary>
        private void End()
        {
            _opened = false;
            _start = TimeSpan.Zero;
            IsPlaying = false;
            OnState();
            Stopped?.Invoke();
        }

        private void OnFailed(QueueItem? item, Exception error)
        {
            if (item == null) return;
            bool current = ReferenceEquals(item, Queue.Current);
            if (!current && !ReferenceEquals(item, _announced)) return; // un brano già lasciato indietro
            _errors++;
            Failed?.Invoke(item.Track, error);
            if (_errors >= MaxErrorsInARow) { _engine.Stop(); End(); return; }
            if (!current)
            {
                Queue.Drop(item); // non è ancora il suo turno: si prova con quello dopo
                return;
            }
            _advancing = true;
            var next = Queue.Repeat == RepeatMode.One ? null : Queue.Advance(byUser: true);
            _advancing = false;
            if (next != null) Open(TimeSpan.Zero, IsPlaying);
            else { End(); Show(); }
        }

        private void OnState()
        {
            StateChanged?.Invoke();
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        }

        public void Dispose() => _engine.Dispose();
    }
}
