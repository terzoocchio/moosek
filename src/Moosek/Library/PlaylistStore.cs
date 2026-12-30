using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Moosek.Library
{
    internal sealed class Playlist : INotifyPropertyChanged
    {
        public string Name { get; set; } = "";
        public string File { get; set; } = "";
        /// <summary>Creata in Moosek. Le altre sono file trovati nelle cartelle dell'utente: si leggono e basta.</summary>
        public bool IsOwn { get; set; }
        /// <summary>La compila Moosek: si ascolta, ma non si modifica.</summary>
        public bool IsAutomatic { get; set; }
        /// <summary>Le regole con cui si compila da sola, se ne ha: allora i brani non si scelgono a mano.</summary>
        public PlaylistRules? Rules { get; set; }
        /// <summary>I brani non si aggiungono, non si tolgono e non si spostano.</summary>
        public bool IsFixed => IsAutomatic || Rules != null;
        /// <summary>È l'ultima del suo gruppo: nell'elenco sotto c'è una riga.</summary>
        public bool EndsGroup { get; set; }
        /// <summary>Il file trovato di cui questa è la copia modificata.</summary>
        public string Origin { get; set; } = "";
        public List<string> Paths { get; set; } = new List<string>();
        public string CountText => Text.Count(Paths.Count, "brano", "brani");

        public event PropertyChangedEventHandler? PropertyChanged;
        public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        public override string ToString() => Name;
    }

    /// <summary>
    /// Le playlist: quelle di Moosek, in M3U8 leggibili da altri lettori, e quelle già presenti nelle cartelle di musica.
    /// Queste ultime non vengono mai riscritte: la prima modifica ne crea una copia che ne prende il posto.
    /// </summary>
    internal sealed class PlaylistStore
    {
        private readonly string _folder;
        private readonly Func<string, Track?> _find;
        private readonly List<Playlist> _items = new List<Playlist>();
        private int _edits, _loads;

        public PlaylistStore(string folder, Func<string, Track?> find)
        {
            _folder = folder;
            _find = find;
        }

        /// <summary>In ordine alfabetico.</summary>
        public IReadOnlyList<Playlist> Items => _items;
        public event Action? Changed;

        /// <param name="found">I file di playlist trovati nelle cartelle di musica.</param>
        /// <param name="hidden">Quelli che l'utente non vuole vedere.</param>
        /// <param name="library">I percorsi di tutti i brani. Se ci sono, i file trovati che non dicono nulla di nuovo si saltano.</param>
        public void Load(IEnumerable<string> found, IEnumerable<string>? hidden = null, IReadOnlyList<string>? library = null) => Install(Read(_folder, found, hidden, library));

        /// <summary>Come <see cref="Load"/>, ma i file si leggono in sottofondo. Dal thread dell'interfaccia.</summary>
        public async Task LoadAsync(IReadOnlyList<string> found, IReadOnlyList<string> hidden, IReadOnlyList<string> library)
        {
            int turn = ++_loads;
            while (true)
            {
                int edits = _edits;
                var read = await Task.Run(() => Read(_folder, found, hidden, library));
                if (turn != _loads) return;      // ne è partito un altro più recente
                if (edits != _edits) continue;   // intanto l'utente ha cambiato qualcosa: ciò che si è letto è già vecchio
                Install(read);
                return;
            }
        }

        private static List<Playlist> Read(string folder, IEnumerable<string> found, IEnumerable<string>? hidden, IReadOnlyList<string>? library)
        {
            var list = new List<Playlist>();
            var known = library == null ? null : new HashSet<string>(library, StringComparer.OrdinalIgnoreCase);
            var skip = new HashSet<string>(hidden ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            foreach (string file in Own()) Add(file, true);
            foreach (var copy in list) skip.Add(copy.Origin); // la copia di Moosek prende il posto dell'originale
            foreach (string file in found) if (!skip.Contains(file)) Add(file, false);
            return list;

            string[] Own()
            {
                try { return Directory.Exists(folder) ? Directory.GetFiles(folder, "*.m3u8") : new string[0]; }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return new string[0]; }
            }

            void Add(string file, bool isOwn)
            {
                try
                {
                    var paths = PlaylistFile.Read(file, out string name, out string origin, out string rules);
                    if (isOwn || paths.Count > 0 && (known == null || IsWorthShowing(file, paths, known)))
                        list.Add(new Playlist { File = file, IsOwn = isOwn, Paths = paths, Name = name.Length > 0 ? name : Path.GetFileNameWithoutExtension(file), Origin = origin, Rules = isOwn ? PlaylistRules.Parse(rules) : null });
                }
                catch (Exception e) when (!(e is OutOfMemoryException)) { } // qualunque cosa ci sia scritta in un file, le altre playlist si vedono lo stesso
            }
        }

        /// <summary>
        /// Accanto agli album si trovano spesso file che ne ripetono l'elenco, e vecchi file che puntano a brani spostati
        /// da anni. Come playlist non servono a nessuno: l'album c'è già, e un elenco di brani assenti non si può ascoltare.
        /// </summary>
        internal static bool IsWorthShowing(string file, List<string> paths, HashSet<string> library)
        {
            var present = paths.Where(p => library.Contains(p) || System.IO.File.Exists(p)).ToList();
            if (present.Count == 0) return false;
            string folder = Path.GetDirectoryName(file) ?? "";
            if (present.Any(p => !FileWalker.IsInside(p, folder))) return true;
            var listed = new HashSet<string>(present, StringComparer.OrdinalIgnoreCase);
            return library.Any(p => FileWalker.IsInside(p, folder) && !listed.Contains(p)); // ne sceglie solo alcuni: è una scelta di qualcuno
        }

        private void Install(List<Playlist> read)
        {
            var previous = _items.ToDictionary(p => p.File, StringComparer.OrdinalIgnoreCase);
            _items.Clear();
            foreach (var fresh in read)
            {
                if (!previous.TryGetValue(fresh.File, out var item)) { _items.Add(fresh); continue; }
                item.Name = fresh.Name; item.Paths = fresh.Paths; item.Origin = fresh.Origin; item.Rules = fresh.Rules; // stesso oggetto: chi la sta guardando non perde il segno
                item.Refresh();
                _items.Add(item);
            }
            Sort();
            Changed?.Invoke();
        }

        public Playlist Create(string name, IEnumerable<string> paths, PlaylistRules? rules = null)
        {
            name = Unique(name.Trim().Length == 0 ? "Playlist" : name.Trim(), null);
            var playlist = new Playlist { Name = name, File = FreeFile(name), IsOwn = true, Paths = paths.ToList(), Rules = rules };
            Save(playlist);
            _items.Add(playlist);
            Sort();
            Edited();
            return playlist;
        }

        /// <summary>Cambia il contenuto. Restituisce la playlist modificata, che per un file trovato è la sua nuova copia.</summary>
        public Playlist Update(Playlist playlist, List<string> paths)
        {
            var target = playlist;
            if (!playlist.IsOwn)
            {
                target = new Playlist { Name = playlist.Name, File = FreeFile(playlist.Name), IsOwn = true, Origin = playlist.File };
                int at = _items.IndexOf(playlist);
                if (at >= 0) _items[at] = target; else _items.Add(target);
            }
            target.Paths = paths;
            Save(target);
            target.Refresh();
            Edited();
            return target;
        }

        public void SetRules(Playlist playlist, PlaylistRules rules, List<string> paths)
        {
            playlist.Rules = rules;
            Update(playlist, paths);
        }

        private void Edited()
        {
            _edits++;
            Changed?.Invoke();
        }

        /// <returns>La playlist rinominata, che per un file trovato è la sua nuova copia.</returns>
        public Playlist Rename(Playlist playlist, string name)
        {
            name = name.Trim();
            if (name.Length == 0 || name == playlist.Name) return playlist;
            name = Unique(name, playlist);
            if (!playlist.IsOwn) playlist = Update(playlist, playlist.Paths);
            string old = playlist.File;
            playlist.Name = name;
            playlist.File = FreeFile(name);
            Save(playlist);
            File.Delete(old);
            Sort();
            playlist.Refresh();
            Edited();
            return playlist;
        }

        /// <summary>Elimina una playlist di Moosek. I brani non si toccano.</summary>
        public void Delete(Playlist playlist)
        {
            if (playlist.IsOwn) File.Delete(playlist.File);
            _items.Remove(playlist);
            Edited();
        }

        public void Restore(Playlist playlist)
        {
            if (_items.Contains(playlist)) return;
            if (playlist.IsOwn) Save(playlist);
            _items.Add(playlist);
            Sort();
            Edited();
        }

        /// <summary>
        /// Alcuni file hanno cambiato posto. Tutti insieme, perché basta rinominare una cartella per spostarne centinaia.
        /// Un file di playlist trovato, che resterebbe a indicare i nomi vecchi, si copia.
        /// </summary>
        public void FilesMoved(IReadOnlyList<(string From, string To)> moves)
        {
            var destination = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (from, to) in moves) destination[from] = to;
            bool any = false;
            foreach (var playlist in _items.ToList())
            {
                if (destination.TryGetValue(playlist.Origin, out string origin)) playlist.Origin = origin;
                if (!playlist.IsOwn && destination.TryGetValue(playlist.File, out string file)) playlist.File = file;
                bool touched = playlist.Paths.Any(destination.ContainsKey);
                if (!touched) continue;
                any = true;
                playlist.Paths = playlist.Paths.Select(p => destination.TryGetValue(p, out string to) ? to : p).ToList();
                try
                {
                    if (playlist.IsOwn) Save(playlist);
                    else if (File.Exists(playlist.File)) Update(playlist, playlist.Paths);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } // qui è già giusta: si riscriverà alla prossima modifica
            }
            if (any) Edited();
        }

        /// <summary>Al posto di alcune copie ce n'è un'altra. Se c'era già, resta una volta sola.</summary>
        /// <returns>Rimette le playlist com'erano.</returns>
        public Action FilesReplaced(IReadOnlyList<(string From, string To)> copies)
        {
            var other = copies.ToDictionary(c => c.From, c => c.To, StringComparer.OrdinalIgnoreCase);
            var undo = new List<Action>();
            foreach (var playlist in _items.ToList())
            {
                if (playlist.Rules != null || !playlist.Paths.Any(other.ContainsKey)) continue; // quelle con regole si ricompilano
                var before = playlist.Paths;
                var present = new HashSet<string>(before.Where(p => !other.ContainsKey(p)), StringComparer.OrdinalIgnoreCase);
                var after = new List<string>();
                foreach (string path in before)
                    if (!other.TryGetValue(path, out string to)) after.Add(path);
                    else if (present.Add(to)) after.Add(to);
                try
                {
                    var changed = Update(playlist, after);
                    undo.Add(changed == playlist ? () => Update(playlist, before) : (Action)(() => { Delete(changed); Restore(playlist); }));
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            }
            return () => { foreach (var step in undo) step(); };
        }

        private void Save(Playlist playlist) =>
            PlaylistFile.Write(playlist.File, playlist.Paths.Select(p => (p, _find(p))), playlist.Name, playlist.Origin, playlist.Rules?.ToString() ?? "");

        private void Sort() => _items.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));

        private string Unique(string name, Playlist? except)
        {
            string candidate = name;
            for (int i = 2; _items.Exists(p => p != except && string.Equals(p.Name, candidate, StringComparison.CurrentCultureIgnoreCase)); i++) candidate = name + " " + i;
            return candidate;
        }

        private string FreeFile(string name)
        {
            string safe = PlaylistFile.SafeName(name), file = Path.Combine(_folder, safe + ".m3u8");
            for (int i = 2; File.Exists(file); i++) file = Path.Combine(_folder, safe + " " + i + ".m3u8");
            return file;
        }
    }
}
