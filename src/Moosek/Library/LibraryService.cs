using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Moosek.Audio;
using Moosek.Tags;

namespace Moosek.Library
{
    /// <summary>
    /// La libreria viva: mostra subito l'indice salvato, poi confronta le cartelle in sottofondo e rilegge solo ciò che è
    /// cambiato. Proprietà ed eventi appartengono al thread dell'interfaccia; il lavoro pesante sta altrove.
    /// </summary>
    internal sealed class LibraryService : IDisposable
    {
        private readonly Action<Action> _post;
        private readonly Func<IReadOnlyList<string>> _folders;
        private readonly string _indexPath;
        private readonly Overrides _overrides;
        private readonly CancellationTokenSource _stop = new CancellationTokenSource();
        private readonly ManualResetEventSlim _saved = new ManualResetEventSlim();
        private readonly Timer _debounce, _saver;
        private readonly Stopwatch _restless = new Stopwatch(); // da quanto le cartelle non stanno ferme
        private readonly object _gate = new object();

        // Thread dell'interfaccia.
        private readonly List<Track> _tracks = new List<Track>();
        private Dictionary<string, Track> _byPath = new Dictionary<string, Track>(StringComparer.OrdinalIgnoreCase);
        private int _catalogVersion;

        // Thread di scansione; i file scartati li legge anche chi salva l'indice.
        private readonly ConcurrentDictionary<string, Track> _notMusic = new ConcurrentDictionary<string, Track>(StringComparer.OrdinalIgnoreCase);
        private bool _running, _again;
        private int _started;

        private readonly ConcurrentDictionary<string, Task<Track?>> _loose = new ConcurrentDictionary<string, Task<Track?>>(StringComparer.OrdinalIgnoreCase);
        private List<FileSystemWatcher> _watchers = new List<FileSystemWatcher>();

        public LibraryService(Action<Action> post, Func<IReadOnlyList<string>> folders, string indexPath, Overrides overrides)
        {
            _post = post;
            _folders = folders;
            _indexPath = indexPath;
            _overrides = overrides;
            _debounce = new Timer(_ =>
            {
                lock (_restless) _restless.Reset();
                Rescan();
            });
            _saver = new Timer(_ => SaveNow());
        }

        public IReadOnlyList<Track> Tracks => _tracks;
        public Catalog Catalog { get; private set; } = new Catalog();
        public IReadOnlyList<string> PlaylistFiles { get; private set; } = new string[0];
        public Overrides Overrides => _overrides;

        /// <summary>L'indice salvato è stato letto: da qui in poi una libreria vuota è vuota davvero.</summary>
        public bool IsLoaded { get; private set; }
        public bool IsScanning { get; private set; }
        public int ScanDone { get; private set; }
        public int ScanTotal { get; private set; }
        public int ScansCompleted { get; private set; }

        /// <summary>Brani, album o artisti sono cambiati.</summary>
        public event Action? Changed;
        public event Action? ScanProgress;
        /// <summary>Alcuni file sono stati rinominati o spostati: dov'erano e dove sono.</summary>
        public event Action<IReadOnlyList<(string From, string To)>>? Moved;

        public Track? Find(string path) => _byPath.TryGetValue(path, out var track) ? track : null;

        /// <summary>Legge l'indice, poi controlla le cartelle. Da qualunque thread; chiamarlo di nuovo non ha effetto.</summary>
        public void Start()
        {
            if (Interlocked.Exchange(ref _started, 1) == 0) Task.Run(Open);
        }

        private void Open()
        {
            var saved = LibraryIndex.Load(_indexPath) ?? new List<Track>();
            foreach (var track in saved.Where(t => t.NotMusic)) _notMusic[track.Path] = track;
            var music = saved.Where(t => !t.NotMusic).ToList();
            var catalog = Catalog.Build(music);
            var byPath = new Dictionary<string, Track>(music.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var track in music) byPath[track.Path] = track;
            _post(() =>
            {
                if (_tracks.Count == 0) { _byPath = byPath; _tracks.AddRange(byPath.Values); }
                else foreach (var pair in byPath) if (!_byPath.ContainsKey(pair.Key)) { _byPath[pair.Key] = pair.Value; _tracks.Add(pair.Value); }
                Install(catalog);
                IsLoaded = true;
                Changed?.Invoke();
            });
            _saved.Set();
            Rescan();
            Watch();
        }

        /// <summary>Aspetta che l'indice salvato sia stato letto: vero se la consegna è già in coda per il thread dell'interfaccia.</summary>
        public bool WaitForSaved(TimeSpan most) => _saved.Wait(most);

        /// <summary>Un brano qualsiasi, anche fuori dalle cartelle della libreria. Null se il file non c'è o non è musica.</summary>
        public Task<Track?> Load(string path)
        {
            if (Find(path) is Track known) return Task.FromResult<Track?>(known);
            var loading = _loose.GetOrAdd(path, p => Task.Run<Track?>(() =>
            {
                try
                {
                    var info = new FileInfo(p);
                    if (!info.Exists) return null;
                    var track = Read(new FileEntry(p, info.Length, info.LastWriteTimeUtc.Ticks, FileWalker.IsCloudOnly((uint)info.Attributes)));
                    return track.NotMusic ? null : track;
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException) { return null; }
            }));
            if (loading.IsCompleted && loading.Result == null) _loose.TryRemove(path, out _);
            return loading;
        }

        /// <summary>Da chiamare dopo aver cambiato le etichette di qualche brano.</summary>
        public void TagsChanged()
        {
            if (_stop.IsCancellationRequested) return; // si sta chiudendo
            RebuildCatalog();
            _saver.Change(1500, Timeout.Infinite);
        }

        private void RebuildCatalog()
        {
            int version = ++_catalogVersion;
            var snapshot = _tracks.ToArray();
            Task.Run(() =>
            {
                var catalog = Catalog.Build(snapshot);
                _post(() =>
                {
                    if (version != _catalogVersion) return; // ne sta arrivando uno più nuovo
                    Install(catalog);
                    Changed?.Invoke();
                });
            });
        }

        private void Install(Catalog catalog)
        {
            catalog.Attach(_tracks);
            Catalog = catalog;
        }

        public void Rescan()
        {
            lock (_gate)
            {
                if (_stop.IsCancellationRequested) return;
                if (_running) { _again = true; return; }
                _running = true;
            }
            Task.Run(() =>
            {
                while (true)
                {
                    try { Scan(); }
                    catch (OperationCanceledException) { }
                    catch (Exception e) when (!(e is OutOfMemoryException)) // un imprevisto non deve impedire i controlli successivi
                    {
                        Program.Log(e);
                        _post(() => { IsScanning = false; ScansCompleted++; ScanProgress?.Invoke(); });
                    }
                    lock (_gate)
                    {
                        if (!_again || _stop.IsCancellationRequested) { _running = false; return; }
                        _again = false;
                    }
                }
            });
        }

        private void Scan()
        {
            var cancel = _stop.Token;
            var known = Ask(() => _tracks.ToDictionary(t => t.Path, StringComparer.OrdinalIgnoreCase));
            var roots = FileWalker.Outermost(_folders());
            var files = FileWalker.Walk(roots, cancel);
            foreach (string copy in files.WorkCopies) TagWriter.CleanUp(copy);

            var present = new HashSet<string>(files.Audio.Select(f => f.Path), StringComparer.OrdinalIgnoreCase);
            var gone = known.Values.Where(t => !present.Contains(t.Path) && !files.Unreachable.Exists(u => FileWalker.IsInside(t.Path, u))).ToList();
            var moved = new List<(Track Track, FileEntry File)>();
            var toRead = new List<(Track? Existing, FileEntry File)>();
            bool ffmpeg = Ffmpeg.IsAvailable;
            var lost = gone.Where(t => t.Size > 0).ToLookup(t => (t.Size, t.Modified));

            foreach (var file in files.Audio)
            {
                if (known.TryGetValue(file.Path, out var track))
                {
                    bool same = track.Size == file.Size && track.Modified == file.Modified;
                    if (same && (track.TagsRead || file.CloudOnly || !(ffmpeg || TagFormat.CanRead(file.Path)))) continue;
                    if (file.CloudOnly && track.TagsRead) continue; // le etichette già lette valgono più del segnaposto
                    toRead.Add((track, file));
                }
                else if (_notMusic.TryGetValue(file.Path, out var refused) && refused.Size == file.Size && refused.Modified == file.Modified) { }
                else
                {
                    var candidates = lost[(file.Size, file.Modified)].Where(t => !moved.Exists(m => m.Track == t)).ToList();
                    var match = candidates.FirstOrDefault(t => string.Equals(t.FileName, Path.GetFileNameWithoutExtension(file.Path), StringComparison.OrdinalIgnoreCase))
                                ?? (candidates.Count == 1 ? candidates[0] : null);
                    if (match != null) moved.Add((match, file));
                    else toRead.Add((null, file));
                }
            }
            foreach (var (track, _) in moved) gone.Remove(track);

            _post(() =>
            {
                PlaylistFiles = files.Playlists;
                IsScanning = toRead.Count > 0;
                ScanDone = 0;
                ScanTotal = toRead.Count;
                var moves = new List<(string From, string To)>();
                foreach (var (track, file) in moved)
                {
                    string old = track.Path;
                    _byPath.Remove(old);
                    track.Path = file.Path;
                    if (track.Cover == CoverSource.Folder) { track.Cover = CoverSource.None; track.CoverFile = ""; }
                    _byPath[file.Path] = track;
                    track.Refresh();
                    moves.Add((old, file.Path));
                }
                if (gone.Count > 0)
                {
                    var set = new HashSet<Track>(gone);
                    _tracks.RemoveAll(set.Contains);
                    foreach (var track in gone) _byPath.Remove(track.Path);
                }
                if (moves.Count > 0)
                {
                    try { _overrides.Move(moves); }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
                    Moved?.Invoke(moves);
                }
                if (moved.Count + gone.Count > 0) RebuildCatalog();
                ScanProgress?.Invoke();
            });

            ReadAll(toRead, cancel);
            bool covers = AssignFolderImages(files);
            _post(() =>
            {
                IsScanning = false;
                ScansCompleted++;
                if (covers) RebuildCatalog();
                ScanProgress?.Invoke();
            });
            if (toRead.Count + gone.Count + moved.Count > 0 || covers) SaveNow();
        }

        private void ReadAll(List<(Track? Existing, FileEntry File)> jobs, CancellationToken cancel)
        {
            if (jobs.Count == 0) return;
            var ready = new ConcurrentQueue<(Track? Existing, Track Fresh)>();
            var work = Task.Run(() => Parallel.ForEach(jobs,
                new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Math.Min(4, Environment.ProcessorCount - 1)), CancellationToken = cancel },
                job => ready.Enqueue((job.Existing, Read(job.File)))));
            bool finished = false;
            for (int pause = 150; !finished; pause = 500) // il primo gruppo arriva subito, così la finestra non resta vuota
            {
                try { finished = work.Wait(pause); }
                catch (AggregateException e) when (e.InnerException is OperationCanceledException) { throw new OperationCanceledException(); }
                var batch = new List<(Track? Existing, Track Fresh)>();
                while (ready.TryDequeue(out var item)) batch.Add(item);
                if (batch.Count == 0) continue;
                foreach (var (_, fresh) in batch) if (fresh.NotMusic) _notMusic[fresh.Path] = fresh;
                _post(() => Merge(batch));
            }
        }

        private void Merge(List<(Track? Existing, Track Fresh)> batch)
        {
            long now = DateTime.UtcNow.Ticks;
            foreach (var (existing, fresh) in batch)
            {
                if (fresh.NotMusic) continue;
                if (existing != null) existing.CopyFrom(fresh);
                else if (!_byPath.ContainsKey(fresh.Path))
                {
                    fresh.Added = now;
                    _byPath[fresh.Path] = fresh;
                    _tracks.Add(fresh);
                }
            }
            ScanDone += batch.Count;
            RebuildCatalog();
            ScanProgress?.Invoke();
        }

        private Track Read(FileEntry file)
        {
            var track = new Track(file.Path) { Size = file.Size, Modified = file.Modified };
            try
            {
                if (!file.CloudOnly)
                {
                    if (AudioFormats.NeedsInspection(file.Path) && !AudioFormats.ContainsOnlyAudio(file.Path)) { track.NotMusic = true; return track; }
                    TagReader.Fill(track);
                }
                _overrides.Apply(track);
            }
            catch (Exception e) when (!(e is OutOfMemoryException)) // un file solo, comunque sia fatto, non ferma la lettura degli altri
            {
                Program.Log(e);
                track.TagsRead = track.Unreadable = true;
            }
            return track;
        }

        /// <summary>
        /// Un'immagine nella cartella fa da copertina solo se lì dentro c'è un album solo. In una cartella con di tutto
        /// assegnerebbe la stessa copertina a canzoni qualsiasi.
        /// </summary>
        private bool AssignFolderImages(FileWalker files)
        {
            var changes = new List<(Track Track, string Image)>();
            foreach (var folder in Ask(() => _tracks.ToArray()).GroupBy(t => t.Folder, StringComparer.OrdinalIgnoreCase))
            {
                string? image = files.ImageFor(folder.Key);
                if (image != null && (folder.Where(t => t.Album.Length > 0).Select(t => t.AlbumKey).Distinct().Skip(1).Any() ||
                                      folder.Count() > 40 && folder.Any(t => t.Album.Length == 0))) image = null;
                foreach (var track in folder)
                {
                    if (track.Cover == CoverSource.Embedded || track.Cover == CoverSource.Own) continue;
                    if (files.Unreachable.Exists(u => FileWalker.IsInside(track.Path, u))) continue;
                    if (!string.Equals(track.CoverFile, image ?? "", StringComparison.OrdinalIgnoreCase)) changes.Add((track, image ?? ""));
                }
            }
            if (changes.Count == 0) return false;
            Ask(() =>
            {
                foreach (var (track, image) in changes)
                {
                    track.CoverFile = image;
                    track.Cover = image.Length > 0 ? CoverSource.Folder : CoverSource.None;
                    track.Refresh();
                }
                return 0;
            });
            return true;
        }

        /// <summary>Da un thread di lavoro: legge qualcosa che appartiene all'interfaccia.</summary>
        private T Ask<T>(Func<T> question)
        {
            T answer = default!;
            var done = new ManualResetEventSlim();
            _post(() => { answer = question(); done.Set(); });
            done.Wait(_stop.Token);
            return answer;
        }

        private void SaveNow()
        {
            try
            {
                var tracks = _stop.IsCancellationRequested ? _tracks.ToList() : Ask(() => _tracks.ToList());
                lock (_saver)
                {
                    tracks.AddRange(_notMusic.Values);
                    LibraryIndex.Save(_indexPath, tracks);
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is OperationCanceledException) { } // è solo una cache
        }

        private static bool IsOurs(string path) => Path.GetFileName(path).StartsWith(TagFormat.TempPrefix, StringComparison.Ordinal);

        /// <summary>Tra la musica si muovono anche altri file: ricontrollare tutto per un documento salvato sarebbe uno spreco.</summary>
        private static bool Matters(string path)
        {
            string name = Path.GetFileName(path);
            return !IsOurs(path) && (AudioFormats.IsAudio(name) || PlaylistFile.IsPlaylist(name) || FileWalker.IsImage(name));
        }

        /// <summary>Si ricontrolla quando le cartelle si fermano; se non si fermano mai, come durante una copia lunga, ogni venti secondi.</summary>
        private void Later()
        {
            lock (_restless)
            {
                _restless.Start();
                try { _debounce.Change(Math.Max(0, Math.Min(1500, 20000 - _restless.ElapsedMilliseconds)), Timeout.Infinite); }
                catch (ObjectDisposedException) { }
            }
        }

        /// <summary>Tiene d'occhio le cartelle: quando qualcosa si muove, e poi si ferma, ricontrolla.</summary>
        public void Watch()
        {
            var watchers = new List<FileSystemWatcher>();
            foreach (string root in FileWalker.Outermost(_folders()))
            {
                try
                {
                    var watcher = new FileSystemWatcher(root.EndsWith(":", StringComparison.Ordinal) ? root + "\\" : root)
                    {
                        IncludeSubdirectories = true, InternalBufferSize = 64 * 1024,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size
                    };
                    watcher.Created += (s, e) => { if (Matters(e.FullPath) || Directory.Exists(e.FullPath)) Later(); };
                    watcher.Changed += (s, e) => { if (Matters(e.FullPath)) Later(); };
                    watcher.Deleted += (s, e) => { if (!IsOurs(e.FullPath)) Later(); }; // di ciò che non c'è più non si sa se fosse una cartella
                    watcher.Renamed += (s, e) => { if (Matters(e.FullPath) || Matters(e.OldFullPath) || Directory.Exists(e.FullPath)) Later(); };
                    watcher.Error += (s, e) => Later(); // troppe modifiche insieme, o disco staccato
                    watcher.EnableRaisingEvents = true;
                    watchers.Add(watcher);
                }
                catch (Exception e) when (e is ArgumentException || e is IOException) { } // cartella assente: la vedrà la prossima scansione
            }
            var old = Interlocked.Exchange(ref _watchers, watchers);
            foreach (var watcher in old) watcher.Dispose();
        }

        public void Dispose()
        {
            if (_stop.IsCancellationRequested) return;
            _stop.Cancel();
            foreach (var watcher in _watchers) watcher.Dispose();
            _debounce.Dispose();
            _saver.Dispose();
            if (IsLoaded || ScansCompleted > 0) SaveNow();
        }
    }
}
