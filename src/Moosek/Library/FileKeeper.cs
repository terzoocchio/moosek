using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Moosek.Audio;
using Moosek.Playback;
using Moosek.Tags;

namespace Moosek.Library
{
    /// <summary>
    /// Sposta i file di musica per conto dell'utente: le copie di troppo nel Cestino, gli altri sotto il nome giusto.
    /// Niente si elimina e niente si sovrascrive; tutto si può annullare. Playlist, coda e ascolti seguono i brani.
    /// </summary>
    internal sealed class FileKeeper
    {
        private readonly LibraryService _library;
        private readonly PlaylistStore _playlists;
        private readonly TagService _tags;
        private readonly PlayQueue _queue;
        private readonly ListeningLog _log;
        private readonly IRecycleBin _bin;
        private readonly Func<IReadOnlyList<string>> _folders;
        private readonly Action<Action> _post;
        private readonly Action<string, Action, string?> _whileReleased;
        private readonly Action<IReadOnlyList<(string From, string To)>> _moved;

        /// <param name="library">I brani.</param>
        /// <param name="playlists">Le playlist.</param>
        /// <param name="tags">Chi scrive nei file: si lavora uno alla volta, nello stesso turno.</param>
        /// <param name="queue">La coda.</param>
        /// <param name="log">Gli ascolti.</param>
        /// <param name="bin">Il Cestino.</param>
        /// <param name="folders">Le cartelle della libreria.</param>
        /// <param name="post">Esegue nel thread dell'interfaccia.</param>
        /// <param name="whileReleased">Esegue un'azione mentre il riproduttore non tiene bloccato il file; l'ultimo valore è il nome che avrà.</param>
        /// <param name="moved">Avvisa subito, dal thread che lavora, chi tiene conto dei file per percorso.</param>
        public FileKeeper(LibraryService library, PlaylistStore playlists, TagService tags, PlayQueue queue, ListeningLog log, IRecycleBin bin,
            Func<IReadOnlyList<string>> folders, Action<Action> post, Action<string, Action, string?> whileReleased, Action<IReadOnlyList<(string From, string To)>> moved)
        {
            _library = library; _playlists = playlists; _tags = tags; _queue = queue; _log = log; _bin = bin;
            _folders = folders; _post = post; _whileReleased = whileReleased; _moved = moved;
        }

        // ---- Doppioni

        /// <summary>Manda nel Cestino le copie di troppo.</summary>
        /// <param name="pairs">La copia da togliere, quella che resta, e se devono essere identiche: allora si confrontano per intero, adesso.</param>
        /// <param name="progress">Quante se ne sono controllate.</param>
        /// <param name="cancel">Ferma il lavoro finché non si è toccato niente.</param>
        public Task<EditOutcome> Recycle(IReadOnlyList<(Track Drop, Track Keep, bool Exact)> pairs, Action<int>? progress = null, CancellationToken cancel = default) => _tags.InTurn(outcome =>
        {
            using var hold = _library.Hold(_tags.Stopping);
            var once = pairs.GroupBy(p => p.Drop).Select(g => g.First()).ToList();
            var keeper = once.ToDictionary(p => p.Drop, p => p.Keep);
            var good = new Dictionary<Track, Track>();
            int done = 0;
            foreach (var (drop, keep, exact) in once)
            {
                if (cancel.IsCancellationRequested || _tags.Stopping.IsCancellationRequested) return; // non si è ancora toccato niente
                var last = keep;
                for (int i = 0; i < once.Count && keeper.TryGetValue(last, out var other); i++) last = other; // anche quella può essere tra le copie da togliere
                string? problem = keeper.ContainsKey(last) ? "Non resterebbe nessuna copia." : Compare(drop, keep, exact) ?? (last == keep ? null : Compare(drop, last, false));
                if (problem == null) good[drop] = last; else outcome.Errors.Add((drop, problem));
                progress?.Invoke(++done);
            }

            // La coda passa all'altra copia prima che il file se ne vada.
            var seats = new List<(QueueItem Item, Track Before)>();
            string? next = null;
            OnUi(() =>
            {
                if (_queue.Current?.Track is Track playing && good.Remove(playing)) outcome.Errors.Add((playing, "È il brano in ascolto."));
                next = _queue.Peek()?.Track.Path;
                seats = _queue.Replace(good);
            });
            if (good.Count == 0) return;
            if (next != null && good.Keys.Any(t => IsSame(t.Path, next))) _whileReleased(next, () => { }, null); // il motore la teneva già pronta

            var lyrics = good.Select(g => (g.Key, From: LyricsBeside(g.Key), To: LyricsBeside(g.Value))).Where(l => PassLyrics(l.Key, good[l.Key])).ToList();
            var taken = _bin.Take(Together(good.Keys.ToList())).Where(r => r.Inside != null).ToList();
            var gone = new HashSet<Track>(good.Keys.Where(t => taken.Any(r => FileWalker.IsInside(t.Path, r.Path))));
            foreach (var (_, from, to) in lyrics.Where(l => !gone.Contains(l.Key))) Try(() => Disk.Move(to, from));
            var alone = gone.Where(HasOwnLyrics).Select(LyricsBeside).ToList(); // il testo di chi se n'è andato da solo
            if (alone.Count > 0) taken.AddRange(_bin.Take(alone).Where(r => r.Inside != null));
            foreach (var track in good.Keys.Where(t => !gone.Contains(t))) outcome.Errors.Add((track, Here.System + " non può metterlo nel Cestino."));
            foreach (string folder in taken.Select(r => Path.GetDirectoryName(r.Path)).Distinct(StringComparer.OrdinalIgnoreCase)) RemoveEmpty(folder, null);

            var copies = gone.Select(t => (From: t.Path, To: good[t].Path)).ToList();
            var counts = new List<(string, (int, DateTime))>();
            var texts = new List<(string From, string To)>();
            var leads = new List<(string Path, int Lead)>(); // con il testo di un altro arriva anche il suo anticipo
            Action playlists = () => { };
            OnUi(() =>
            {
                _queue.PutBack(seats.Where(s => !gone.Contains(s.Before)).ToList());
                _library.Forget(gone);
                playlists = _playlists.FilesReplaced(copies);
                counts = copies.SelectMany(c => new[] { (c.From, _log.Of(c.From)), (c.To, _log.Of(c.To)) }).GroupBy(c => c.Item1, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
                _log.Move(copies);
                texts = copies.Where(c => !_library.Overrides.Has(c.To) ? _library.Overrides.Has(c.From) : _library.Overrides.HasData(c.From) && !_library.Overrides.HasData(c.To)).GroupBy(c => c.To, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
                leads = texts.Select(t => (t.To, _library.Overrides.LyricsLead(t.To))).ToList();
                Try(() => _library.Overrides.Move(texts));
            });
            outcome.Saved = gone.Count;
            if (gone.Count == 0) return;

            outcome.Undo = () => _tags.InTurn(undone =>
            {
                using var again = _library.Hold(_tags.Stopping);
                var back = new List<Track>();
                foreach (var item in taken)
                {
                    var tracks = gone.Where(t => FileWalker.IsInside(t.Path, item.Path)).ToList();
                    try { _bin.Return(item); back.AddRange(tracks); }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { undone.Errors.AddRange(tracks.Select(t => (t, e.Message))); }
                }
                foreach (var (_, from, to) in lyrics.Where(l => back.Contains(l.Key))) Try(() => Disk.Move(to, from));
                OnUi(() =>
                {
                    _library.Welcome(back);
                    _queue.PutBack(seats.Where(s => back.Contains(s.Before)).ToList());
                    Try(playlists);
                    _log.Set(counts);
                    Try(() => _library.Overrides.Move(texts.Select(t => (t.To, t.From)).ToList()));
                    foreach (var (path, lead) in leads.Where(l => l.Lead != 0)) Try(() => _library.Overrides.SetLyricsLead(path, lead));
                });
                undone.Saved = back.Count;
            });
        });

        private static string? Compare(Track drop, Track keep, bool exact)
        {
            try
            {
                if (IsSame(drop.Path, keep.Path)) return "È lo stesso file.";
                if (!File.Exists(drop.Path)) return "Il file non c'è più.";
                if (!File.Exists(keep.Path) || new FileInfo(keep.Path).Length == 0) return "L'altra copia non c'è più.";
                if (Disk.IsSameFile(drop.Path, keep.Path)) return "È lo stesso file."; // visto da un'altra strada: via uno, via tutti e due
                return !exact || AudioShape.IsSameMusic(drop.Path, keep.Path, whole: true) ? null : "Le due copie non sono uguali.";
            }
            catch (Exception e) when (!(e is OutOfMemoryException)) { return "Non riesco a confrontarlo con l'altra copia."; }
        }

        private static string LyricsBeside(Track track) => Path.ChangeExtension(track.Path, ".lrc");

        /// <summary>Accanto c'è il suo testo, e non serve a un altro file con lo stesso nome: "Uno.mp3" e "Uno.flac" se lo dividono.</summary>
        private static bool HasOwnLyrics(Track track)
        {
            if (!Disk.Exists(LyricsBeside(track))) return false;
            try { return !Directory.EnumerateFiles(track.Folder, track.FileName + ".*").Any(f => AudioFormats.IsAudio(f) && !IsSame(f, track.Path) && IsSame(Path.GetFileNameWithoutExtension(f), track.FileName)); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { return false; }
        }

        /// <summary>Il testo accanto a una copia passa a quella che resta, se lei non ne ha uno.</summary>
        private static bool PassLyrics(Track drop, Track keep)
        {
            string from = LyricsBeside(drop), to = LyricsBeside(keep);
            if (IsSame(from, to) || Disk.Exists(to) || !HasOwnLyrics(drop) || TagReader.ReadLyrics(keep.Path) != default) return false;
            try { Disk.Move(from, to); return true; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; }
        }

        private static readonly HashSet<string> Companions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".ini", ".db", ".m3u", ".m3u8", ".pls", ".wpl", ".cue", ".log", ".nfo", ".txt", ".sfv", ".md5", ".url", ".lrc", ".accurip", ".ffp"
        };

        /// <summary>Se in una cartella non resterebbe che la copertina, si sposta la cartella intera: nel Cestino è una cosa sola, facile da ritrovare.</summary>
        private List<string> Together(List<Track> tracks)
        {
            var going = new HashSet<string>(tracks.Select(t => t.Path), StringComparer.OrdinalIgnoreCase);
            var roots = _folders().Select(r => r.TrimEnd(Here.Slash)).ToList();
            var whole = new List<string>();
            foreach (string folder in tracks.Select(t => t.Folder).Distinct(StringComparer.OrdinalIgnoreCase))
                foreach (string candidate in new[] { Catalog.AlbumFolder(folder), folder }.Distinct())
                {
                    if (!roots.Exists(r => FileWalker.IsInside(candidate, r)) || roots.Exists(r => FileWalker.IsInside(r, candidate)) || whole.Exists(w => FileWalker.IsInside(candidate, w))) continue;
                    var inside = tracks.Where(t => FileWalker.IsInside(t.Path, candidate)).ToList();
                    if (!HoldsOnly(candidate, going, inside, IsTheirs(candidate, inside))) continue;
                    whole.RemoveAll(w => FileWalker.IsInside(w, candidate));
                    whole.Add(candidate);
                    break;
                }
            return whole.Concat(going.Where(f => !whole.Exists(w => FileWalker.IsInside(f, w)))).ToList();
        }

        /// <param name="folder">La cartella.</param>
        /// <param name="going">I file che se ne vanno.</param>
        /// <param name="inside">I brani che se ne vanno da qui.</param>
        /// <param name="theirs">La cartella porta il nome dell'album: ciò che di solito accompagna un disco è suo. In una qualsiasi vale solo ciò che si riconosce.</param>
        private static bool HoldsOnly(string folder, HashSet<string> going, List<Track> inside, bool theirs)
        {
            try
            {
                var info = new DirectoryInfo(folder);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0) return false; // ciò che contiene sta altrove
                return info.EnumerateDirectories().All(d => (theirs || inside.Exists(t => FileWalker.IsInside(t.Path, folder + Here.SlashText + d.Name))) && HoldsOnly(folder + Here.SlashText + d.Name, going, inside, theirs))
                    && info.EnumerateFiles().All(f => going.Contains(folder + Here.SlashText + f.Name) || (theirs ? Companions.Contains(f.Extension) : Hidden.Contains(f.Name) || Belongs(f.Name, inside)));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { return false; }
        }

        /// <summary>Una cartella è di quei brani se porta il nome del loro album. In una qualsiasi, "Scaricati", può esserci di tutto.</summary>
        private static bool IsTheirs(string folder, IReadOnlyCollection<Track> tracks)
        {
            string album = Catalog.AlbumFolder(folder), name = album.Substring(album.LastIndexOf(Here.Slash) + 1);
            return tracks.Count(t => FolderAlbum.IsNamedAfter(name, t)) * 2 > tracks.Count;
        }

        /// <summary>Ciò che si riconosce anche in mezzo ad altro: la copertina, e i file con il nome dell'album o di un suo brano.</summary>
        private static bool Belongs(string name, IReadOnlyCollection<Track> tracks)
        {
            if (FileWalker.IsCover(name)) return true;
            string title = Path.GetFileNameWithoutExtension(name);
            return Companions.Contains(Path.GetExtension(name)) && tracks.Any(t => IsSame(t.FileName, title) || FolderAlbum.IsNamedAfter(title, t));
        }

        /// <summary>Li scrive Windows, o un Mac, e non si vedono.</summary>
        private static readonly HashSet<string> Hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "desktop.ini", "thumbs.db", "ehthumbs.db", ".ds_store" };

        // ---- Nomi

        private enum Did { MovedFile, MovedFolder, MadeFolder, RemovedFolder }

        private readonly struct Step
        {
            public readonly Did What;
            public readonly string From, To;
            public readonly Track? Track;
            public Step(Did what, string from, string to, Track? track = null) { What = what; From = from; To = to; Track = track; }
        }

        /// <summary>Dà a file e cartelle i nomi del progetto. Ciò che non si può spostare resta dov'è e si segnala.</summary>
        public Task<EditOutcome> Rename(IReadOnlyList<NamingGroup> groups, Action<int>? progress = null, CancellationToken cancel = default) => _tags.InTurn(outcome =>
        {
            using var hold = _library.Hold(_tags.Stopping);
            var journal = new List<Step>();
            int done = 0;
            foreach (var group in groups)
            {
                if (cancel.IsCancellationRequested || _tags.Stopping.IsCancellationRequested) break;
                int start = journal.Count;
                MoveFiles(group, journal, outcome, () => progress?.Invoke(++done));
                BringTheRest(group, journal, start);
                Announce(journal.Skip(start));
            }
            if (outcome.Saved > 0) outcome.Undo = () => Back(journal);
        });

        private void MoveFiles(NamingGroup group, List<Step> journal, EditOutcome outcome, Action one)
        {
            var waiting = group.Moves.Select(m => (m.Track, From: m.Track.Path, m.To)).ToList();
            while (waiting.Count > 0)
            {
                bool any = false;
                foreach (var move in waiting.ToList())
                {
                    if (!IsSame(move.From, move.To) && Disk.Exists(move.To))
                    {
                        if (waiting.Exists(o => o.Track != move.Track && IsSame(o.From, move.To))) continue; // quel posto si sta per liberare
                        outcome.Errors.Add((move.Track, "C'è già un file con il nome che prenderebbe."));
                    }
                    else
                        try
                        {
                            MakeFolder(Path.GetDirectoryName(move.To)!, journal);
                            Move(move.From, move.To);
                            journal.Add(new Step(Did.MovedFile, move.From, move.To, move.Track));
                            outcome.Saved++;
                            string words = Path.ChangeExtension(move.From, ".lrc"), there = Path.ChangeExtension(move.To, ".lrc");
                            if (!IsSame(words, there) && Disk.Exists(words) && !Disk.Exists(there)) Quietly(words, there, Did.MovedFile, journal);
                        }
                        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { outcome.Errors.Add((move.Track, e.Message)); }
                    waiting.Remove(move);
                    any = true;
                    one();
                }
                if (any) continue;
                // Si scambiano i nomi in tondo: uno si fa da parte, con un nome che resterebbe buono anche se mancasse la corrente.
                var first = waiting[0];
                string aside = Aside(first.From);
                try
                {
                    Move(first.From, aside);
                    journal.Add(new Step(Did.MovedFile, first.From, aside, first.Track));
                    waiting[0] = (first.Track, aside, first.To);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { outcome.Errors.Add((first.Track, e.Message)); waiting.RemoveAt(0); one(); }
            }
        }

        private static string Aside(string path)
        {
            string name = path.Substring(0, path.Length - Path.GetExtension(path).Length), extension = Path.GetExtension(path);
            for (int i = 2; ; i++) if (!Disk.Exists(name + " (" + i + ")" + extension)) return name + " (" + i + ")" + extension;
        }

        /// <summary>
        /// Ciò che accompagna i brani li segue, se sono andati tutti nella stessa cartella. Da quella che porta il nome dell'album viene
        /// via tutto; da una qualsiasi solo ciò che si riconosce, perché il resto può essere dell'utente. Chi resta vuota si toglie.
        /// </summary>
        private void BringTheRest(NamingGroup group, List<Step> journal, int start)
        {
            var moved = journal.Skip(start).Where(s => s.What == Did.MovedFile && s.Track != null).ToList();
            foreach (var leaving in moved.GroupBy(s => Path.GetDirectoryName(s.From), StringComparer.OrdinalIgnoreCase)) Follow(leaving.Key, leaving.Select(s => Path.GetDirectoryName(s.To)!), leaving);
            if (moved.Count > 0 && !IsSame(group.From, group.To)) Follow(group.From, new[] { group.To }, moved); // la cartella che conteneva "CD1" e "CD2"

            void Follow(string from, IEnumerable<string> destinations, IEnumerable<Step> steps)
            {
                var to = destinations.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (to.Count != 1 || IsSame(from, to[0]) || !Directory.Exists(from) || HasMusic(from, except: to[0])) return;
                var tracks = steps.Select(s => s.Track!).Distinct().ToList();
                var covers = new HashSet<string>(tracks.Select(t => t.CoverFile).Where(c => c.Length > 0), StringComparer.OrdinalIgnoreCase);
                bool all = !FileWalker.IsInside(to[0], from) && IsTheirs(from, tracks); // se l'album resta lì dentro, è la cartella di tutti i suoi dischi
                Bring(entry => all || File.Exists(entry) && (covers.Contains(entry) || Belongs(Path.GetFileName(entry), tracks)));
                if (Entries().All(entry => Hidden.Contains(Path.GetFileName(entry)))) Bring(entry => true);
                RemoveEmpty(from, journal);

                IEnumerable<string> Entries() { try { return Directory.GetFileSystemEntries(from); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return Array.Empty<string>(); } }
                void Bring(Func<string, bool> follows)
                {
                    foreach (string entry in Entries().Where(follows))
                    {
                        string target = to[0] + Here.SlashText + Path.GetFileName(entry);
                        if (!Disk.Exists(target)) Quietly(entry, target, Directory.Exists(entry) ? Did.MovedFolder : Did.MovedFile, journal);
                    }
                }
            }
        }

        private static bool HasMusic(string folder, string except)
        {
            try { return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any(f => AudioFormats.IsAudio(f) && !FileWalker.IsInside(f, except)); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return true; }
        }

        private Task<EditOutcome> Back(List<Step> journal) => _tags.InTurn(outcome =>
        {
            using var hold = _library.Hold(_tags.Stopping);
            var steps = new List<Step>();
            foreach (var step in Enumerable.Reverse(journal))
                try
                {
                    switch (step.What)
                    {
                        case Did.MovedFile: case Did.MovedFolder:
                            Directory.CreateDirectory(Path.GetDirectoryName(step.From)!);
                            Move(step.To, step.From);
                            steps.Add(new Step(step.What, step.To, step.From, step.Track));
                            if (step.Track != null) outcome.Saved++;
                            break;
                        case Did.MadeFolder: RemoveEmpty(step.From, null, upwards: false); break;
                        case Did.RemovedFolder: Directory.CreateDirectory(step.From); break;
                    }
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { if (step.Track != null) outcome.Errors.Add((step.Track, e.Message)); }
            Announce(steps);
        });

        /// <summary>Dice a tutti dove sono finiti i file.</summary>
        private void Announce(IEnumerable<Step> steps)
        {
            var moves = steps.Where(s => s.What == Did.MovedFile).Select(s => (s.From, s.To)).ToList();
            if (moves.Count > 0) OnUi(() => _library.Relocate(moves));
        }

        private void Move(string from, string to)
        {
            try { Disk.Move(from, to); }
            catch (IOException e) when ((e.HResult & 0xFFFF) == 32) { _whileReleased(from, () => Disk.Move(from, to), to); } // lo sta leggendo FFmpeg, per noi
            _moved(new[] { (from, to) });
        }

        private static void Quietly(string from, string to, Did what, List<Step> journal)
        {
            try { Disk.Move(from, to); journal.Add(new Step(what, from, to)); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } // resta dov'era: è una copertina, non la musica
        }

        /// <summary>Crea la cartella, e se c'è già ma con altre maiuscole la riscrive come va scritta.</summary>
        private void MakeFolder(string folder, List<Step> journal)
        {
            string root = _folders().Select(r => r.TrimEnd(Here.Slash)).FirstOrDefault(r => FileWalker.IsInside(folder, r)) ?? Path.GetPathRoot(folder).TrimEnd(Here.Slash);
            string path = folder.Substring(0, root.Length);
            foreach (string name in folder.Substring(root.Length).Split(new[] { Here.Slash }, StringSplitOptions.RemoveEmptyEntries))
            {
                string parent = path;
                path = parent + Here.SlashText + name;
                if (!Directory.Exists(path))
                {
                    Directory.CreateDirectory(path);
                    journal.Add(new Step(Did.MadeFolder, path, ""));
                    continue;
                }
                string? now = Directory.GetDirectories(parent, name).Select(Path.GetFileName).FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
                if (now != null && now != name) Quietly(parent + Here.SlashText + now, path, Did.MovedFolder, journal);
            }
        }

        /// <summary>Toglie una cartella vuota, e quelle che la contenevano se restano vuote anche loro. Mai una cartella della libreria.</summary>
        private void RemoveEmpty(string? folder, List<Step>? journal, bool upwards = true)
        {
            var roots = _folders();
            while (folder != null && !roots.Any(r => FileWalker.IsInside(r.TrimEnd(Here.Slash), folder)) && roots.Any(r => FileWalker.IsInside(folder, r.TrimEnd(Here.Slash))))
            {
                try
                {
                    if (Directory.EnumerateFileSystemEntries(folder).Any()) return;
                    Directory.Delete(folder);
                }
                catch (DirectoryNotFoundException) { }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return; }
                journal?.Add(new Step(Did.RemovedFolder, folder, ""));
                if (!upwards) return;
                folder = Path.GetDirectoryName(folder);
            }
        }

        // ----

        private static bool IsSame(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        private static void Try(Action action)
        {
            try { action(); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }

        /// <summary>Dal thread che lavora: esegue in quello dell'interfaccia e aspetta.</summary>
        private void OnUi(Action action)
        {
            var done = new TaskCompletionSource<bool>();
            _post(() =>
            {
                try { action(); done.SetResult(true); }
                catch (Exception e) { done.SetException(e); }
            });
            while (!done.Task.IsCompleted && !_tags.Stopping.IsCancellationRequested) Task.WaitAny(new Task[] { done.Task }, 200);
            if (done.Task.IsCompleted) done.Task.GetAwaiter().GetResult();
        }
    }

    /// <summary>Spostamenti che non sovrascrivono mai, anche con percorsi lunghi.</summary>
    internal static class Disk
    {
#if MAC
        public static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

        /// <exception cref="IOException"/>
        public static void Move(string from, string to)
        {
            // Se cambiano solo le maiuscole, per il disco la destinazione esiste già: è lo stesso file.
            int error = Mac.Files.Rename(from, to, exclusive: true);
            if (error == Mac.Files.AlreadyThere && string.Equals(from, to, StringComparison.OrdinalIgnoreCase)) error = Mac.Files.Rename(from, to, exclusive: false);
            if (error == Mac.Files.OtherDisk && File.Exists(from))
            {
                if (Exists(to)) error = Mac.Files.AlreadyThere;
                else { File.Move(from, to); return; }
            }
            if (error == 0) return;
            throw new IOException(error == Mac.Files.AlreadyThere ? "C'è già un file con il nome che prenderebbe." : error == Mac.Files.NotFound ? "Il file non c'è più." :
                error == Mac.Files.Denied || error == Mac.Files.NotPermitted ? "macOS non permette di spostare questo file." : new Win32Exception(error).Message);
        }

        /// <summary>Due percorsi possono portare allo stesso file.</summary>
        public static bool IsSameFile(string a, string b) => Mac.Files.Look(a) is { } one && Mac.Files.Look(b) is { } two && one.Disk == two.Disk && one.Number == two.Number;
#else
        public static bool Exists(string path) => GetFileAttributes(Long(path)) != -1;

        /// <exception cref="IOException"/>
        public static void Move(string from, string to)
        {
            for (int attempt = 0; ; attempt++)
            {
                if (MoveFileEx(Long(from), Long(to), 0)) return;
                int error = Marshal.GetLastWin32Error();
                if ((error == 5 || error == 32 || error == 33) && attempt < 5 && Exists(from)) { Thread.Sleep(120); continue; } // antivirus e indicizzazione durano un attimo
                string message = error == 32 || error == 33 ? "Lo sta usando un altro programma." : error == 5 ? "Windows non permette di spostare questo file." : error == 2 || error == 3 ? "Il file non c'è più." : error == 80 || error == 183 ? "C'è già un file con il nome che prenderebbe." : new Win32Exception(error).Message;
                throw new IOException(message, unchecked((int)0x80070000) | error);
            }
        }

        private static string Long(string path) => path.Length < 240 || path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path : path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path.Substring(2) : @"\\?\" + path;

        /// <summary>Due percorsi possono portare allo stesso file: un disco con due lettere, una cartella che ne indica un'altra.</summary>
        public static bool IsSameFile(string a, string b) => Identity(a) is string one && one == Identity(b);

        private static string? Identity(string path)
        {
            using var file = CreateFile(Long(path), 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero); // senza aprirne il contenuto
            if (file.IsInvalid || !GetFileInformationByHandle(file, out var i)) return null;
            return string.Join("|", i.Volume, i.IndexHigh, i.IndexLow, i.SizeHigh, i.SizeLow, i.CreateHigh, i.CreateLow, i.WriteHigh, i.WriteLow);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FileIdentity { public uint Attributes, CreateLow, CreateHigh, AccessLow, AccessHigh, WriteLow, WriteHigh, Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow; }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string path, uint access, int share, IntPtr security, int mode, int flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle file, out FileIdentity identity);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool MoveFileEx(string existing, string replacement, int flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int GetFileAttributes(string path);
#endif

        /// <summary>Da dove a dove, contando una volta sola chi si è spostato più volte.</summary>
        public static List<(string From, string To)> Net(IReadOnlyList<(string From, string To)> moves)
        {
            var last = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // dal posto di partenza
            var origin = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // dal posto di adesso
            foreach (var (from, to) in moves)
            {
                if (origin.TryGetValue(from, out string start)) origin.Remove(from); else start = from;
                last[start] = to;
                origin[to] = start;
            }
            return last.Where(m => m.Key != m.Value).Select(m => (m.Key, m.Value)).ToList();
        }
    }
}
