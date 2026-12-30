using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
#if MAC
using SystemOutput = Moosek.Audio.QueueOutput;
#else
using SystemOutput = Moosek.Audio.WasapiOutput;
#endif

namespace Moosek.Audio
{
    /// <summary>Un file da suonare, con l'oggetto che lo identifica per chi ascolta gli eventi.</summary>
    internal sealed class AudioSource
    {
        public string Path { get; }
        public object Token { get; }
        /// <summary>Per quanto moltiplicare i campioni. Si chiede all'ultimo momento, dal thread del motore.</summary>
        public Func<float>? Level { get; }
        /// <summary>Per quanto sovrapporsi alla fine del brano prima, che intanto si spegne. Zero: gli si attacca e basta.</summary>
        public TimeSpan Overlap { get; }
        /// <summary>La durata misurata leggendo tutto il file, se si sa. Si chiede dal thread del motore.</summary>
        public Func<TimeSpan?>? Length { get; }
        public AudioSource(string path, object token, Func<float>? level = null, TimeSpan overlap = default, Func<TimeSpan?>? length = null) { Path = path; Token = token; Level = level; Overlap = overlap; Length = length; }
    }

    internal enum AudioEventKind
    {
        /// <summary>Si sente un nuovo brano: scelto, oppure arrivato di seguito al precedente.</summary>
        TrackStarted,
        /// <summary>Il brano indicato è finito e non ce n'era un altro da attaccare.</summary>
        Finished,
        /// <summary>Il brano indicato non si può suonare.</summary>
        Failed,
        /// <summary>Riproduzione avviata o messa in pausa.</summary>
        StateChanged,
        /// <summary>L'uscita audio è sparita (cuffie scollegate): la musica è in pausa.</summary>
        DeviceLost
    }

    internal readonly struct AudioEvent
    {
        public readonly AudioEventKind Kind;
        /// <summary>L'apertura da cui deriva: chi intanto ne ha chiesta un'altra sa che questo avviso è vecchio.</summary>
        public readonly int Opening;
        public readonly object? Token;
        public readonly Exception? Error;
        public AudioEvent(AudioEventKind kind, int opening, object? token, Exception? error) { Kind = kind; Opening = opening; Token = token; Error = error; }
    }

    /// <summary>
    /// Suona un brano e ci attacca il successivo senza pause. Tutto avviene su un thread proprio: i metodi pubblici
    /// accodano un ordine e tornano subito, quindi l'interfaccia non aspetta mai il disco né la scheda audio.
    /// </summary>
    internal sealed class AudioEngine : IDisposable
    {
        private const int ChunkFrames = 8192;
        private const float RelevelSeconds = 1.5f;
        private static readonly TimeSpan PreloadBefore = TimeSpan.FromSeconds(20);

        private sealed class Segment
        {
            public readonly AudioSource Source;
            public readonly AudioDecoder Decoder;
            public long StartFrame;      // posizione nel flusso in uscita
            public TimeSpan StartTime;   // posizione nel brano
            public float Level, Goal;    // il livello adesso, e quello a cui sta andando
            public float Step;           // di quanto cambia a ogni istante, intanto

            public Segment(AudioSource source, AudioDecoder decoder) { Source = source; Decoder = decoder; Path = source.Path; Level = Goal = source.Level?.Invoke() ?? 1; }
            public object Token => Source.Token;
            public string Path;
            public TimeSpan? Measured;   // per i file che dichiarano solo una stima
        }

        private readonly Func<int, string, IAudioOutput> _createOutput;
        private readonly ConcurrentQueue<Action> _orders = new ConcurrentQueue<Action>();
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private readonly Thread _thread;
        private readonly float[] _chunk = new float[ChunkFrames * AudioDecoder.Channels];
        private float[] _tail = new float[0]; // la fine del brano che si spegne; serve solo a chi vuole la dissolvenza

        // Da qui in giù: usati solo dal thread del motore.
        private readonly List<Segment> _segments = new List<Segment>();
        private IAudioOutput? _output;
        private AudioDeviceWatcher? _watcher;
        private long _written;
        private bool _playing;
        private bool _sourceEnded;
        private int _rampFrames;
        private float _fade = 1, _dim = 1;
        private AudioSource? _next;
        private Task<AudioDecoder>? _nextOpening;
        private int _opening;
        private double[] _curve = new double[0]; // i decibel di ogni banda; vuoto: equalizzatore spento
        private Equalizer? _equalizer;
        private Segment? _leaving; // il brano che si sta spegnendo sotto quello nuovo. Può non essere più tra i segmenti: per chi ascolta è già passato
        private long _blendFrames, _blended;
        private Limiter? _blendLimiter;

        private volatile bool _disposed;
        private volatile float _volume = 1;
        private volatile string _device = "";
        private int _openRequests, _seekRequests, _curveRequests;
        private int _asked, _answered; // ordini che avviano o fermano la musica: dati ed eseguiti

        private readonly object _clockGate = new object();
        private object? _clockToken;
        private int _clockOpening;
        private TimeSpan _clockPosition, _clockDuration;
        private TimeSpan? _clockSeek; // un salto chiesto e non ancora eseguito
        private long _clockStamp;
        private bool _clockRunning;

        /// <summary>Generato dal thread del motore.</summary>
        public event Action<AudioEvent>? Raised;

        public AudioEngine() : this((rate, device) => new SystemOutput(rate, device)) { }
        internal AudioEngine(Func<int, IAudioOutput> createOutput) : this((rate, device) => createOutput(rate)) { }

        /// <param name="createOutput">Dalla frequenza e dall'uscita scelta, l'uscita da usare.</param>
        internal AudioEngine(Func<int, string, IAudioOutput> createOutput)
        {
            _createOutput = createOutput;
            _thread = new Thread(Run) { IsBackground = true, Name = "Moosek audio", Priority = ThreadPriority.AboveNormal };
#if !MAC
            _thread.SetApartmentState(ApartmentState.MTA);
#endif
            _thread.Start();
        }

        /// <summary>Brano, posizione e durata in questo istante. Si può leggere da qualunque thread, anche a ogni fotogramma.</summary>
        public (object? Token, TimeSpan Position, TimeSpan Duration, bool Playing, int Opening) Now
        {
            get
            {
                lock (_clockGate)
                {
                    var position = _clockPosition;
                    if (_clockSeek is TimeSpan ahead) position = Within(ahead, _clockDuration);
                    else if (_clockRunning) position += TimeSpan.FromSeconds((Stopwatch.GetTimestamp() - _clockStamp) / (double)Stopwatch.Frequency);
                    if (_clockDuration > TimeSpan.Zero && position > _clockDuration) position = _clockDuration;
                    return (_clockToken, position, _clockDuration, _clockRunning, _clockOpening);
                }
            }
        }

        /// <summary>Tutti gli ordini di avvio e di arresto sono stati eseguiti. Se no, ciò che dice <see cref="Now"/> sta per cambiare.</summary>
        public bool IsSettled => Volatile.Read(ref _answered) == Volatile.Read(ref _asked);

        /// <summary>Da 0 a 1, percepito: metà corsa suona circa la metà.</summary>
        public float Volume
        {
            get => _volume;
            set { _volume = Math.Max(0, Math.Min(1, value)); Order(ApplyGain); }
        }

        /// <summary>Un'altra riduzione, oltre al volume, che chi ascolta non ha chiesto: da 1 a 0, quando la musica si spegne da sola.</summary>
        public void Dim(float part) => Order(() => { _dim = part; ApplyGain(); }); // nell'ordine degli altri comandi: deve tornare a 1 solo a musica ferma

        /// <summary>L'uscita da usare; vuoto per quella predefinita di Windows. Se la musica suona, prosegue di là dallo stesso punto.</summary>
        public string Device
        {
            get => _device;
            set
            {
                if (_device == value) return;
                _device = value;
                Order(MoveOutput);
            }
        }

        /// <summary>
        /// I decibel di ogni banda; nullo o tutti a zero spegne l'equalizzatore. Ciò che è già in uscita si rifà dal punto che si
        /// sente adesso, così la differenza arriva subito. Di più modifiche ravvicinate vale l'ultima.
        /// </summary>
        public void Equalize(IReadOnlyList<double>? gains)
        {
            var curve = gains == null || Equalizer.IsFlat(gains) ? new double[0] : gains.ToArray();
            int request = Interlocked.Increment(ref _curveRequests);
            Order(() =>
            {
                if (request != Volatile.Read(ref _curveRequests) || curve.SequenceEqual(_curve)) return;
                _curve = curve;
                if (_segments.Count == 0) return;
                var (_, position, duration, _) = Measure();
                if (_output != null && duration - position > TimeSpan.FromMilliseconds(300)) SeekNow(position);
                else TuneEqualizer(); // il brano sta finendo: vale da ciò che si deve ancora leggere
                Publish();
            });
        }

        private void TuneEqualizer() => _equalizer = _curve.Length == 0 || _segments.Count == 0 ? null : new Equalizer(_curve, _segments[0].Decoder.SampleRate);

        /// <summary>I livelli possono essere cambiati: si richiedono, e ciò che suona ci arriva con dolcezza.</summary>
        public void Relevel() => Order(() =>
        {
            foreach (var segment in Open())
            {
                float goal = segment.Source.Level?.Invoke() ?? 1;
                if (Math.Abs(goal - segment.Goal) < 0.001f) continue;
                segment.Goal = goal;
                segment.Step = (goal - segment.Level) / (segment.Decoder.SampleRate * RelevelSeconds);
            }
        });

        /// <returns>Il numero di questa apertura, che accompagna tutti gli avvisi che ne derivano.</returns>
        public int Open(AudioSource source, TimeSpan start, bool play)
        {
            int request = Interlocked.Increment(ref _openRequests);
            Command(() =>
            {
                if (request != Volatile.Read(ref _openRequests)) return; // superato da una scelta più recente
                _opening = request;
                OpenNow(source, start, play);
            });
            return request;
        }

        /// <summary>Il brano da attaccare in coda a quello in ascolto; nullo se non c'è.</summary>
        public void SetNext(AudioSource? source) => Order(() =>
        {
            var attached = _segments.Count > 1 ? _segments[_segments.Count - 1] : null;
            if (attached == null && IsSame(source, _next?.Path, _next?.Token) && source?.Overlap == _next?.Overlap) return;
            if (attached != null && IsSame(source, attached.Path, attached.Token) && source!.Overlap == attached.Source.Overlap) { DropNext(); return; }
            // Quello di prima è già in uscita: lo si toglie riprendendo da ciò che si sente adesso. Se manca un soffio non
            // vale la pena: chi ascolta gli avvisi vedrà partire un brano che non aspettava, e rimedierà.
            var (_, position, duration, _) = Measure();
            bool replace = attached != null && duration - position > TimeSpan.FromMilliseconds(300);
            if (replace) Detach();
            DropNext();
            _next = source; // prima di riprendere: l'uscita si riempie subito, e deve trovare già questo
            if (!replace) return;
            SeekNow(position);
            Publish();
        });

        private static bool IsSame(AudioSource? source, string? path, object? token) => source?.Path == path && ReferenceEquals(source?.Token, token);

        public void Play() => Command(PlayNow);
        public void Pause() => Command(PauseNow);

        /// <summary>L'orologio segna subito il punto nuovo, il motore ci arriva qualche istante dopo. Di più salti ravvicinati esegue l'ultimo.</summary>
        public void Seek(TimeSpan position)
        {
            int request = Interlocked.Increment(ref _seekRequests);
            lock (_clockGate) _clockSeek = position;
            Order(() =>
            {
                if (request != Volatile.Read(ref _seekRequests)) return;
                try { SeekNow(position); }
                finally
                {
                    Publish();
                    lock (_clockGate) if (request == Volatile.Read(ref _seekRequests)) _clockSeek = null;
                }
            });
        }

        public void Stop() => Command(StopNow);

        /// <summary>
        /// Esegue l'azione (di norma: sostituire il file) mentre nessun decodificatore lo tiene bloccato. La musica in
        /// memoria copre l'attesa. L'azione avviene una volta sola, anche se intanto il motore si chiude. Da non chiamare
        /// dal thread dell'interfaccia: aspetta che sia finita.
        /// </summary>
        /// <param name="path">Il file.</param>
        /// <param name="action">Che cosa farne.</param>
        /// <param name="becomes">Il suo nome dopo l'azione, se cambia.</param>
        public void WhileReleased(string path, Action action, string? becomes = null)
        {
            int taken = 0;
            bool Take() => Interlocked.Exchange(ref taken, 1) == 0;
            var done = new TaskCompletionSource<bool>();
            Order(() =>
            {
                if (!Take()) return;
                try
                {
                    foreach (var segment in Open())
                        if (string.Equals(segment.Path, path, StringComparison.OrdinalIgnoreCase)) segment.Decoder.Release();
                    if (_nextOpening != null && string.Equals(_next?.Path, path, StringComparison.OrdinalIgnoreCase))
                    {
                        var next = _next;
                        try { _nextOpening.Wait(); } catch (AggregateException) { }
                        DropNext();
                        _next = next; // si riaprirà al momento giusto
                    }
                    action();
                    if (becomes != null) Follow(path, becomes);
                    done.SetResult(true);
                }
                catch (Exception e) { done.SetException(e); }
            });
            while (!_disposed && !done.Task.IsCompleted) Task.WaitAny(new Task[] { done.Task }, 500);
            if (_disposed && Take()) // il motore si è chiuso prima di arrivarci: il file è già libero
            {
                _thread.Join(2000);
                action();
                return;
            }
            done.Task.GetAwaiter().GetResult();
        }

        /// <summary>Alcuni file hanno cambiato nome. Quello in ascolto continua, e i prossimi salti lo cercano dove è adesso.</summary>
        public void Moved(IReadOnlyList<(string From, string To)> moves) => Order(() => { foreach (var (from, to) in moves) Follow(from, to); });

        private void Follow(string path, string becomes)
        {
            foreach (var segment in Open())
                if (string.Equals(segment.Path, path, StringComparison.OrdinalIgnoreCase)) { segment.Path = becomes; segment.Decoder.Moved(becomes); }
            if (_next != null && string.Equals(_next.Path, path, StringComparison.OrdinalIgnoreCase)) _next = new AudioSource(becomes, _next.Token, _next.Level, _next.Overlap);
        }

        /// <summary>I brani con il file in mano.</summary>
        private IEnumerable<Segment> Open() => _leaving == null || _segments.Contains(_leaving) ? _segments : _segments.Concat(new[] { _leaving });

        /// <summary>Un ordine che può avviare o fermare la musica. Quando è eseguito lo dice, anche se non è cambiato niente.</summary>
        private void Command(Action action)
        {
            Interlocked.Increment(ref _asked);
            Order(() =>
            {
                try { action(); }
                finally { Publish(); Interlocked.Increment(ref _answered); } // chi trova tutto eseguito deve trovare anche l'orologio aggiornato
                Raise(AudioEventKind.StateChanged);
            });
        }

        private void Order(Action action)
        {
            if (_disposed) return;
            _orders.Enqueue(action);
            _wake.Set();
        }

        private void Run()
        {
            while (!_disposed)
            {
                _wake.WaitOne(_playing ? NextWait() : Timeout.Infinite);
                while (!_disposed && _orders.TryDequeue(out var order)) Guard(order);
                if (_playing && !_disposed) Guard(Pump);
                Publish();
            }
            CloseSegments();
            DropNext();
            _watcher?.Dispose();
            CloseOutput();
        }

        private void Guard(Action action)
        {
            try { action(); }
            catch (AudioDeviceException) { LoseDevice(); }
        }

        private int NextWait()
        {
            // Di norma pochi risvegli al secondo; vicino a un confine tra brani si è puntuali.
            if (_output == null) return 200;
            long played = _written - SafeQueued();
            long boundary = _segments.Count > 1 ? _segments[1].StartFrame : _sourceEnded ? _written : long.MaxValue;
            if (boundary == long.MaxValue) return 200;
            return (int)Math.Max(1, Math.Min(200, (boundary - played) * 1000 / _output.SampleRate));
        }

        private int SafeQueued()
        {
            try { return _output?.QueuedFrames ?? 0; }
            catch (AudioDeviceException) { return 0; }
        }

        private void OpenNow(AudioSource source, TimeSpan start, bool play)
        {
            FadeTo(0, 30);
            _output?.Stop();
            CloseSegments();
            DropNext();
            _playing = false;

            AudioDecoder decoder;
            try
            {
                decoder = AudioDecoder.Open(source.Path);
                if (start > TimeSpan.Zero && start < decoder.Duration) decoder.Seek(start);
                else start = TimeSpan.Zero;
            }
            catch (Exception e) when (IsFileProblem(e))
            {
                Raise(AudioEventKind.Failed, source.Token, e);
                return;
            }
            Begin(new Segment(source, decoder), start);
            Publish();
            Raise(AudioEventKind.TrackStarted, source.Token);
            if (play) PlayNow();
        }

        /// <summary>Riparte da zero con questo brano, già portato al punto giusto: svuota l'uscita e la prepara.</summary>
        private void Begin(Segment segment, TimeSpan position)
        {
            segment.StartFrame = 0;
            segment.StartTime = position;
            segment.Level = segment.Goal;
            _segments.Clear();
            _segments.Add(segment);
            TuneEqualizer();
            _written = 0;
            _sourceEnded = false;
            _rampFrames = segment.Decoder.SampleRate / 200; // 5 ms: abbastanza per non sentire uno schiocco
            if (_output != null && _output.SampleRate != segment.Decoder.SampleRate) CloseOutput();
            _output?.Clear();
        }

        private void PlayNow()
        {
            if (_segments.Count == 0 || _playing) return;
            _playing = true; // prima di cercare un'uscita: se non c'è, chi ha premuto play deve saperlo
            EnsureOutput();
            Pump();
            _fade = 0;
            ApplyGain();
            _output!.Start();
            Publish();
            FadeTo(1, 60);
        }

        private void PauseNow()
        {
            if (!_playing) return;
            Publish(running: false);
            FadeTo(0, 80);
            _output?.Stop();
            _playing = false;
        }

        private void SeekNow(TimeSpan position)
        {
            if (_segments.Count == 0) return;
            var current = _segments[0];
            position = Within(position, current.Decoder.Duration);

            bool resume = _playing;
            if (resume) { FadeTo(0, 30); _output!.Stop(); }
            Detach();
            try { current.Decoder.Seek(position); }
            catch (Exception e) when (IsFileProblem(e)) { Fail(current.Token, e); return; }
            Begin(current, position);
            if (!resume) return;
            EnsureOutput();
            Pump();
            _output!.Start();
            FadeTo(1, 20);
        }

        /// <summary>Un salto non finisce mai oltre la fine: resta sempre qualcosa da sentire.</summary>
        private static TimeSpan Within(TimeSpan position, TimeSpan duration)
        {
            var last = duration - TimeSpan.FromMilliseconds(200);
            if (last > TimeSpan.Zero && position > last) position = last;
            return position < TimeSpan.Zero ? TimeSpan.Zero : position;
        }

        private void StopNow()
        {
            if (_playing) { FadeTo(0, 60); _output?.Stop(); }
            _playing = false;
            CloseSegments();
            DropNext();
            Publish();
        }

        /// <summary>Riempie il buffer e segnala i passaggi di brano nel momento in cui si sentono.</summary>
        private void Pump()
        {
            if (_output == null || _segments.Count == 0) return;
            int free = _output.BufferFrames - _output.QueuedFrames;
            while (free > 0 && !_sourceEnded)
            {
                var segment = _segments[_segments.Count - 1];
                int frames = Math.Min(free, ChunkFrames);
                if (_leaving != null) frames = (int)Math.Min(frames, _blendFrames - _blended);
                else if (UntilBlend(segment) is long left)
                {
                    if (left <= 0) { if (StartBlend(segment)) continue; }
                    else frames = (int)Math.Min(frames, left);
                }
                try { frames = segment.Decoder.Read(_chunk, 0, frames * AudioDecoder.Channels) / AudioDecoder.Channels; }
                catch (Exception e) when (IsFileProblem(e))
                {
                    Raise(AudioEventKind.Failed, segment.Token, e);
                    frames = 0;
                }
                if (frames == 0)
                {
                    EndBlend();
                    if (!AttachNext()) _sourceEnded = true;
                    continue;
                }
                if (_rampFrames > 0) Ramp(frames);
                if (segment.Level != 1 || segment.Goal != 1) SetLevel(segment, frames, _chunk);
                if (_leaving != null) Blend(frames);
                _equalizer?.Run(_chunk, frames);
                if (_blendLimiter != null)
                {
                    if (_equalizer == null) _blendLimiter.Run(_chunk, frames); // l'equalizzatore ne ha già uno
                    if (_leaving == null && _blendLimiter.IsIdle) _blendLimiter = null;
                }
                _output.Write(_chunk, frames);
                _written += frames;
                free -= frames;
            }

            long played = _written - _output.QueuedFrames;
            while (_segments.Count > 1 && played >= _segments[1].StartFrame)
            {
                if (_segments[0] != _leaving) _segments[0].Decoder.Dispose();
                _segments.RemoveAt(0);
                Publish();
                Raise(AudioEventKind.TrackStarted, _segments[0].Token);
            }

            if (_sourceEnded && _output.QueuedFrames == 0) FinishSource();
            else Preload();
        }

        /// <summary>Quanti istanti mancano a quando deve entrare il brano dopo. Nullo se non c'è niente da sovrapporre.</summary>
        private long? UntilBlend(Segment segment)
        {
            if (_next == null || _next.Overlap <= TimeSpan.Zero || segment.Decoder.Duration <= TimeSpan.Zero) return null;
            if (!segment.Decoder.KnowsLength && (segment.Measured ??= segment.Source.Length?.Invoke()) == null) return null; // sfumando su una stima si taglierebbe la fine
            int rate = segment.Decoder.SampleRate;
            long remaining = FramesLeft(segment);
            if (remaining < rate / 2) return null; // manca un soffio: ci si attacca e basta
            long overlap = (long)(Math.Min(_next.Overlap.TotalSeconds, LengthOf(segment).TotalSeconds / 2) * rate); // un brano breve non si passa tutto a spegnersi
            return remaining - overlap;
        }

        private static TimeSpan LengthOf(Segment segment) => segment.Measured ?? segment.Decoder.Duration;

        private long FramesLeft(Segment segment) => (long)((LengthOf(segment) - segment.StartTime).TotalSeconds * segment.Decoder.SampleRate) - (_written - segment.StartFrame);

        /// <summary>Il brano dopo entra adesso, sopra la fine di questo. Se non è ancora pronto non lo si aspetta: ci si riprova al giro dopo.</summary>
        private bool StartBlend(Segment segment)
        {
            string path = _next!.Path;
            _nextOpening ??= Task.Run(() => AudioDecoder.Open(path));
            if (!_nextOpening.IsCompleted) return false;
            if (_nextOpening.Status == TaskStatus.RanToCompletion && (_nextOpening.Result.SampleRate != _output!.SampleRate || _nextOpening.Result.Duration < TimeSpan.FromSeconds(1))) return false; // un'altra frequenza vuole un'altra uscita
            if (!AttachNext()) return true; // illeggibile: non è più il prossimo
            _leaving = segment;
            _blended = 0;
            _blendFrames = Math.Max(1, Math.Min(FramesLeft(segment), (long)(_segments[_segments.Count - 1].Decoder.Duration.TotalSeconds / 2 * segment.Decoder.SampleRate)));
            _blendLimiter ??= new Limiter(segment.Decoder.SampleRate); // due brani insieme possono superare il massimo
            return true;
        }

        /// <summary>Uno sale e l'altro scende, tenendo ferma la potenza: a metà strada non si sente un buco.</summary>
        private void Blend(int frames)
        {
            var leaving = _leaving!;
            if (_tail.Length == 0) _tail = new float[_chunk.Length];
            int got = 0;
            try
            {
                for (int read = 1; got < frames && read > 0; got += read) read = leaving.Decoder.Read(_tail, got * AudioDecoder.Channels, (frames - got) * AudioDecoder.Channels) / AudioDecoder.Channels;
            }
            catch (Exception e) when (IsFileProblem(e)) { } // stava già finendo
            Array.Clear(_tail, got * 2, (frames - got) * 2);
            SetLevel(leaving, frames, _tail);
            for (int i = 0; i < frames; i++)
            {
                double angle = Math.PI / 2 * (_blended + i) / _blendFrames;
                float up = (float)Math.Sin(angle), down = (float)Math.Cos(angle);
                _chunk[i * 2] = _chunk[i * 2] * up + _tail[i * 2] * down;
                _chunk[i * 2 + 1] = _chunk[i * 2 + 1] * up + _tail[i * 2 + 1] * down;
            }
            _blended += frames;
            if (_blended >= _blendFrames) EndBlend();
        }

        private void EndBlend()
        {
            if (_leaving != null && !_segments.Contains(_leaving)) _leaving.Decoder.Dispose();
            _leaving = null;
        }

        private void Preload()
        {
            if (_next == null || _nextOpening != null || _segments.Count != 1) return;
            var (_, position, duration, _) = Measure();
            if (duration > TimeSpan.Zero && duration - position > PreloadBefore) return;
            string path = _next.Path;
            _nextOpening = Task.Run(() => AudioDecoder.Open(path));
        }

        /// <summary>Attacca il prossimo brano al flusso, se ha la stessa frequenza. Altrimenti si passa da FinishSource.</summary>
        private bool AttachNext()
        {
            var decoder = TakeNext(out var source);
            if (decoder == null) return false;
            if (decoder.SampleRate != _output!.SampleRate)
            {
                // Dischi diversi: serve un'altra uscita. Si tiene pronto e si parte appena il buffer si svuota.
                _next = source;
                _nextOpening = Task.FromResult(decoder);
                return false;
            }
            _segments.Add(new Segment(source!, decoder) { StartFrame = _written });
            return true;
        }

        private AudioDecoder? TakeNext(out AudioSource? source)
        {
            source = _next;
            if (_next == null) return null;
            string path = _next.Path;
            var opening = _nextOpening ?? Task.Run(() => AudioDecoder.Open(path));
            _next = null;
            _nextOpening = null;
            try { return opening.GetAwaiter().GetResult(); }
            catch (Exception e) when (IsFileProblem(e))
            {
                Raise(AudioEventKind.Failed, source!.Token, e);
                return null;
            }
        }

        private void FinishSource()
        {
            _output!.Stop();
            _playing = false;
            object last = _segments[0].Token;
            var decoder = TakeNext(out var source);
            CloseSegments();
            if (decoder == null)
            {
                Publish();
                Raise(AudioEventKind.Finished, last);
                return;
            }
            Begin(new Segment(source!, decoder), TimeSpan.Zero);
            Publish();
            Raise(AudioEventKind.TrackStarted, source!.Token);
            PlayNow();
            Raise(AudioEventKind.StateChanged);
        }

        private void Fail(object token, Exception error)
        {
            _playing = false;
            CloseSegments();
            Publish();
            Raise(AudioEventKind.Failed, token, error);
        }

        private void EnsureOutput()
        {
            if (_output != null) return;
            int rate = _segments[0].Decoder.SampleRate;
            try { _output = _createOutput(rate, _device); }
            catch (AudioDeviceException) when (_device.Length > 0) { _output = _createOutput(rate, ""); } // è collegata ma non si apre: di solito un altro programma la tiene per sé
            _fade = 1;
            ApplyGain();
            if (_output is SystemOutput && _watcher == null)
                _watcher = new AudioDeviceWatcher(id => Order(() => DefaultChanged(id)), (id, active) => Order(() => DeviceChanged(id, active)));
        }

        /// <summary>L'uscita predefinita di Windows è un'altra. Conta solo se non se ne sta usando una scelta apposta.</summary>
        private void DefaultChanged(string id)
        {
            if (_output != null && _output.DeviceId != id && _output.DeviceId != _device) MoveOutput();
        }

        private void DeviceChanged(string id, bool active)
        {
            if (_output == null) return;
            if (!active && _output.DeviceId == id) LoseDevice(); // era quella in uso: meglio il silenzio che la musica improvvisa dagli altoparlanti
            else if (active && id == _device && _output.DeviceId != id) MoveOutput(); // quella scelta è tornata
        }

        /// <summary>La musica passa all'uscita giusta per adesso, dallo stesso punto.</summary>
        private void MoveOutput()
        {
            if (_output == null) return;
            bool resume = _playing;
            if (resume) FadeTo(0, 30); // se quella di prima non c'è già più ci si ferma qui, come quando si scollegano le cuffie
            Rewind();
            if (resume) PlayNow();
            Publish();
        }

        private void LoseDevice()
        {
            bool wasPlaying = _playing;
            Rewind();
            Publish();
            if (wasPlaying) Raise(AudioEventKind.DeviceLost);
            Raise(AudioEventKind.StateChanged);
        }

        /// <summary>Chiude l'uscita e riporta il decodificatore al punto ascoltato, pronto a ripartire altrove.</summary>
        private void Rewind()
        {
            var now = Now;
            _playing = false;
            CloseOutput();
            if (_segments.Count == 0) return;
            var current = _segments[0];
            Detach();
            try { current.Decoder.Seek(now.Position); }
            catch (Exception e) when (IsFileProblem(e)) { Fail(current.Token, e); return; }
            Begin(current, now.Position);
        }

        /// <summary>L'uscita si sta per svuotare. Se il prossimo brano ci era già entrato, torna tra quelli da attaccare.</summary>
        private void Detach()
        {
            EndBlend();
            _blendLimiter = null;
            if (_segments.Count < 2) return;
            var after = _segments[1];
            for (int i = 1; i < _segments.Count; i++) _segments[i].Decoder.Dispose();
            _segments.RemoveRange(1, _segments.Count - 1);
            DropNext();
            _next = after.Source;
        }

        private void Ramp(int frames)
        {
            int total = _segments[0].Decoder.SampleRate / 200;
            for (int i = 0; i < frames && _rampFrames > 0; i++, _rampFrames--)
            {
                float gain = 1f - _rampFrames / (float)total;
                _chunk[i * 2] *= gain;
                _chunk[i * 2 + 1] *= gain;
            }
        }

        /// <summary>Porta i campioni al livello del brano. Qui non c'è il volume: quello agisce sull'uscita, e vale per tutti.</summary>
        private static void SetLevel(Segment segment, int frames, float[] stereo)
        {
            int at = 0;
            for (; at < frames && segment.Level != segment.Goal; at++)
            {
                segment.Level += segment.Step;
                if (segment.Step == 0 || segment.Step > 0 == segment.Level >= segment.Goal) segment.Level = segment.Goal;
                stereo[at * 2] *= segment.Level;
                stereo[at * 2 + 1] *= segment.Level;
            }
            float level = segment.Level;
            if (level != 1) for (int i = at * 2; i < frames * 2; i++) stereo[i] *= level;
        }

        private void FadeTo(float target, int milliseconds)
        {
            if (_output == null || !_playing) { _fade = target; ApplyGain(); return; }
            float from = _fade;
            var watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < milliseconds)
            {
                _fade = from + (target - from) * watch.ElapsedMilliseconds / milliseconds;
                ApplyGain();
                Thread.Sleep(5);
            }
            _fade = target;
            ApplyGain();
        }

        private void ApplyGain() => _output?.SetGain(_volume * _volume * _fade * _dim);

        private (object? Token, TimeSpan Position, TimeSpan Duration, long Played) Measure()
        {
            if (_segments.Count == 0) return default;
            var current = _segments[0];
            long played = Math.Max(0, _written - SafeQueued() - current.StartFrame);
            var position = current.StartTime + TimeSpan.FromTicks(played * TimeSpan.TicksPerSecond / current.Decoder.SampleRate);
            return (current.Token, position, current.Decoder.Duration, played);
        }

        private void Publish() => Publish(_playing);

        private void Publish(bool running)
        {
            var (token, position, duration, _) = Measure();
            lock (_clockGate)
            {
                _clockToken = token;
                _clockPosition = position;
                _clockDuration = duration;
                _clockOpening = _opening;
                _clockStamp = Stopwatch.GetTimestamp();
                _clockRunning = running && token != null;
            }
        }

        private void CloseSegments()
        {
            EndBlend();
            _blendLimiter = null;
            foreach (var segment in _segments) segment.Decoder.Dispose();
            _segments.Clear();
            _written = 0;
        }

        private void DropNext()
        {
            _next = null;
            _nextOpening?.ContinueWith(t => { if (t.Status == TaskStatus.RanToCompletion) t.Result.Dispose(); else _ = t.Exception; });
            _nextOpening = null;
        }

        private void CloseOutput()
        {
            try { _output?.Dispose(); }
            catch (AudioDeviceException) { }
            _output = null;
        }

        /// <summary>Qualunque cosa vada storta decodificando riguarda quel file: si salta il brano, non si chiude Moosek.</summary>
        private static bool IsFileProblem(Exception e) => !(e is AudioDeviceException);

        private void Raise(AudioEventKind kind, object? token = null, Exception? error = null) =>
            Raised?.Invoke(new AudioEvent(kind, _opening, token, error));

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _wake.Set();
            _thread.Join(2000);
        }
    }
}
