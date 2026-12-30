using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Moosek.Audio;

namespace Moosek.Playback
{
    /// <summary>
    /// Legge i brani prima di chi li ascolta, per disegnarne la forma e sapere quanto suonano forte. Uno alla volta, con
    /// poca precedenza tranne quello che si sta ascoltando, e soltanto quelli che servono adesso: la libreria intera non si passa mai.
    /// </summary>
    internal sealed class TrackAnalysis : IDisposable
    {
        private const int MemoryLimit = 3000;
        private readonly AnalysisCache _cache;
        private readonly Action<Action> _post;
        private readonly int _patience;
        private readonly ConcurrentDictionary<string, Analysis> _known = new ConcurrentDictionary<string, Analysis>(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, bool> _hopeless = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        private readonly object _gate = new object(); // protegge ciò che segue
        private List<string> _wanted = new List<string>();
        private bool _start, _working, _disposed;
        private int _version;
        private string? _running;
        private CancellationTokenSource _cancel = new CancellationTokenSource();

        /// <param name="cache">Ciò che si è imparato le altre volte.</param>
        /// <param name="post">Esegue un'azione nel thread dell'interfaccia.</param>
        /// <param name="patience">Quanti millisecondi si aspetta prima di ogni brano: chi ne salta tanti di fila non deve far lavorare il disco per niente.</param>
        public TrackAnalysis(AnalysisCache cache, Action<Action> post, int patience = 500)
        {
            _cache = cache;
            _post = post;
            _patience = patience;
        }

        /// <summary>La forma del brano mentre si sta leggendo.</summary>
        public event Action<string, byte[]>? Growing;
        public event Action<string, Analysis>? Ready;

        /// <summary>Ciò che si sa di un brano, dalla memoria o dal disco. Si può chiedere da qualunque thread.</summary>
        public Analysis? Find(string path)
        {
            if (_known.TryGetValue(path, out var found)) return found;
            found = _cache.TryGet(path);
            if (found != null) Remember(path, found);
            return found;
        }

        /// <summary>Alcuni file hanno cambiato posto, nell'ordine dato: ciò che se ne sa vale ancora. Da qualunque thread.</summary>
        public void Moved(IReadOnlyList<(string From, string To)> moves)
        {
            foreach (var (from, to) in moves)
            {
                if (_known.TryRemove(from, out var found)) _known[to] = found;
                _cache.Move(from, to);
            }
        }

        /// <summary>Si è provato a leggerlo e non si può.</summary>
        public bool HasGivenUp(string path) => _hopeless.ContainsKey(path);

        /// <summary>I brani che servono, dal più urgente. Quelli chiesti prima e non più in elenco si lasciano perdere.</summary>
        /// <param name="paths">I file.</param>
        /// <param name="start">Falso se la musica è ferma: si finisce ciò che è cominciato, ma non si comincia altro.</param>
        public void Want(IEnumerable<string> paths, bool start)
        {
            var wanted = paths.ToList();
            lock (_gate)
            {
                if (start == _start && wanted.SequenceEqual(_wanted)) return;
                _wanted = wanted;
                _start = start;
                _version++;
                if (_running != null && !wanted.Contains(_running, StringComparer.OrdinalIgnoreCase)) _cancel.Cancel();
                if (_working || _disposed || !start || wanted.Count == 0) return;
                _working = true;
            }
            Task.Run(Work);
        }

        private async Task Work()
        {
            while (true)
            {
                List<string> wanted;
                int version;
                lock (_gate) (wanted, version) = (_wanted, _version);
                string? path = wanted.FirstOrDefault(p => !HasGivenUp(p) && Find(p)?.IsMeasured != true);
                if (path != null) await Task.Delay(_patience).ConfigureAwait(false);
                CancellationToken cancel;
                lock (_gate)
                {
                    if (version != _version) continue; // intanto si vuole altro
                    if (path == null || !_start || _disposed) { _working = false; return; }
                    _running = path;
                    _cancel = new CancellationTokenSource();
                    cancel = _cancel.Token;
                }
                Listen(path, cancel, urgent: path == wanted[0]);
                lock (_gate) _running = null;
            }
        }

        private void Listen(string path, CancellationToken cancel, bool urgent)
        {
            var thread = Thread.CurrentThread;
            var priority = thread.Priority;
            thread.Priority = urgent ? ThreadPriority.Normal : ThreadPriority.BelowNormal; // la forma di ciò che si ascolta deve arrivare anche a computer pieno
            try
            {
                bool drawn = Find(path) != null; // salvata dalla prima versione: si vede già, non deve ricrescere
                var found = Analysis.Of(path, cancel, drawn ? (Action<byte[]>?)null : shape => _post(() => { if (!cancel.IsCancellationRequested) Growing?.Invoke(path, shape); }));
                Remember(path, found);
                _cache.Store(path, found);
                _post(() => Ready?.Invoke(path, found));
            }
            catch (OperationCanceledException) { }
            catch (Exception) { _hopeless[path] = true; } // qualunque cosa sia riguarda quel file; si riproverà alla prossima apertura
            finally { thread.Priority = priority; }
        }

        private void Remember(string path, Analysis found)
        {
            if (_known.Count > MemoryLimit) _known.Clear();
            _known[path] = found;
        }

        public void Dispose()
        {
            lock (_gate)
            {
                _disposed = true;
                _cancel.Cancel();
            }
        }
    }
}
