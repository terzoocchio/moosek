using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Moosek.Library
{
    /// <summary>
    /// Quante volte si è ascoltato ogni brano, e quando l'ultima. È un file di testo tra i dati dell'utente, una riga per
    /// ascolto: non esce da questo computer. Si usa dal thread dell'interfaccia; sul disco scrive in sottofondo.
    /// </summary>
    internal sealed class ListeningLog
    {
        private const int Slack = 300; // righe di troppo prima di riscrivere il file in ordine
        private readonly string _path;
        private readonly Lazy<Dictionary<string, (int Times, DateTime Last)>> _items;
        private readonly object _gate = new object();
        private readonly StringBuilder _lines = new StringBuilder(); // da aggiungere in fondo al file
        private string? _whole;                                      // oppure tutto il file, da riscrivere
        private Task _writing = Task.CompletedTask;

        public ListeningLog(string path)
        {
            _path = path;
            _items = new Lazy<Dictionary<string, (int, DateTime)>>(Load); // chi non apre le playlist non aspetta nemmeno questa lettura
        }

        public event Action? Changed;
        public bool IsEmpty => _items.Value.Count == 0;
        public IEnumerable<KeyValuePair<string, (int Times, DateTime Last)>> Items => _items.Value;

        public (int Times, DateTime Last) Of(string path) => _items.Value.TryGetValue(path, out var item) ? item : (0, DateTime.MinValue);

        public void Add(string path, int times, DateTime when)
        {
            Count(_items.Value, path, times, when);
            lock (_gate) _lines.Append(Line(path, times, when));
            Save();
            Changed?.Invoke();
        }

        /// <summary>I file hanno cambiato posto, tutti insieme. Se un posto era già occupato, gli ascolti si sommano.</summary>
        public void Move(IReadOnlyList<(string From, string To)> moves)
        {
            var items = _items.Value;
            var moving = new List<(string To, (int Times, DateTime Last) Item)>();
            foreach (var (from, to) in moves)
                if (items.TryGetValue(from, out var item)) { items.Remove(from); moving.Add((to, item)); }
            if (moving.Count == 0) return;
            foreach (var (to, item) in moving) Count(items, to, item.Times, item.Last);
            Rewrite(items);
            Changed?.Invoke();
        }

        /// <summary>Sostituisce un conteggio, per tornare indietro. Con zero volte lo dimentica.</summary>
        public void Set(IReadOnlyList<(string Path, (int Times, DateTime Last) Item)> values)
        {
            var items = _items.Value;
            foreach (var (path, item) in values)
                if (item.Times == 0) items.Remove(path); else items[path] = item;
            Rewrite(items);
            Changed?.Invoke();
        }

        /// <summary>Aspetta che tutto sia sul disco.</summary>
        public void Flush() => _writing.Wait(TimeSpan.FromSeconds(5));

        private Dictionary<string, (int Times, DateTime Last)> Load()
        {
            var items = new Dictionary<string, (int Times, DateTime Last)>(StringComparer.OrdinalIgnoreCase);
            string[] lines;
            try { lines = File.Exists(_path) ? File.ReadAllLines(_path) : new string[0]; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return items; }
            foreach (string line in lines)
            {
                var parts = line.Split(new[] { '\t' }, 3);
                if (parts.Length < 3 || parts[2].Length == 0 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int times) || times == 0) continue;
                DateTime.TryParse(parts[1], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var when);
                Count(items, parts[2], times, when);
            }
            if (lines.Length > items.Count + Slack) Rewrite(items);
            return items;
        }

        private static void Count(Dictionary<string, (int Times, DateTime Last)> items, string path, int times, DateTime when)
        {
            items.TryGetValue(path, out var item);
            items[path] = (item.Times + times, when > item.Last ? when : item.Last);
        }

        private static string Line(string path, int times, DateTime when) => times.ToString(CultureInfo.InvariantCulture) + "\t" + when.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture) + "\t" + path + "\r\n";

        private void Rewrite(Dictionary<string, (int Times, DateTime Last)> items)
        {
            string text = string.Concat(items.OrderBy(i => i.Value.Last).Select(i => Line(i.Key, i.Value.Times, i.Value.Last)));
            lock (_gate) { _whole = text; _lines.Clear(); }
            Save();
        }

        /// <summary>Una scrittura alla volta; quelle chieste mentre ce n'è una in corso si fanno insieme.</summary>
        private void Save() => _writing = _writing.ContinueWith(_ =>
        {
            string? whole;
            string lines;
            lock (_gate)
            {
                (whole, lines) = (_whole, _lines.ToString());
                _whole = null;
                _lines.Clear();
            }
            try
            {
                if (whole != null) AtomicFile.Write(_path, whole + lines);
                else if (lines.Length > 0) Append(lines);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) // si riproverà al prossimo ascolto
            {
                lock (_gate)
                {
                    if (_whole != null) return;
                    _whole = whole;
                    _lines.Insert(0, lines);
                }
            }
        }, TaskScheduler.Default);

        private void Append(string lines)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            using var file = new FileStream(_path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
            bool cut = file.Length > 0 && file.Seek(-1, SeekOrigin.End) >= 0 && file.ReadByte() != '\n'; // l'ultima volta si è spento tutto a metà di una riga
            file.Seek(0, SeekOrigin.End);
            var bytes = Encoding.UTF8.GetBytes((cut ? "\r\n" : "") + lines);
            file.Write(bytes, 0, bytes.Length);
        }
    }
}
