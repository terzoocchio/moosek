using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Moosek.Library;

namespace Moosek.Tags
{
    internal sealed class EditOutcome
    {
        public int Saved;
        public readonly List<(Track Track, string Message)> Errors = new List<(Track, string)>();
        /// <summary>Riporta tutto com'era; null se non è cambiato nulla.</summary>
        public Func<Task<EditOutcome>>? Undo;
    }

    /// <summary>
    /// Applica modifiche a uno o molti brani in sottofondo, aggiorna la libreria e sa tornare indietro.
    /// Un file che non si può scrivere viene segnalato e non ferma gli altri.
    /// </summary>
    internal sealed class TagService
    {
        private readonly Action<Action> _post;
        private readonly Overrides _overrides;
        private readonly Action<string, Action>? _whileReleased;
        private readonly Action _changed;
        private readonly SemaphoreSlim _turn = new SemaphoreSlim(1);
        private readonly CancellationTokenSource _stop = new CancellationTokenSource();

        /// <param name="post">Esegue nel thread dell'interfaccia.</param>
        /// <param name="overrides">Dove vanno le modifiche dei formati senza etichette.</param>
        /// <param name="whileReleased">Esegue un'azione mentre il riproduttore non tiene bloccato il file.</param>
        /// <param name="changed">Avvisa che la libreria va riordinata.</param>
        public TagService(Action<Action> post, Overrides overrides, Action<string, Action>? whileReleased, Action changed)
        {
            _post = post;
            _overrides = overrides;
            _whileReleased = whileReleased;
            _changed = changed;
        }

        public Task<EditOutcome> Apply(IReadOnlyList<(Track Track, TagEdit Edit)> edits, Action<int>? progress = null, CancellationToken cancel = default) => InTurn(outcome =>
        {
            var inverse = new List<(Track, TagEdit)>();
            int done = 0;
            foreach (var (track, wanted) in edits)
            {
                if (cancel.IsCancellationRequested || _stop.IsCancellationRequested) break;
                var edit = wanted.Only(track);
                if (!edit.IsEmpty)
                {
                    try
                    {
                        bool writable = TagWriter.CanWrite(track.Path);
                        byte[]? coverBefore = !edit.ChangesCover ? null : track.Cover == CoverSource.Own ? ReadImage(track.CoverFile) : TagReader.ReadCover(track.Path);
                        string? lyricsBefore = edit.Lyrics == null ? null : writable ? TagReader.ReadLyrics(track.Path).Plain : _overrides.Lyrics(track.Path);
                        var undo = edit.Inverse(track, coverBefore, lyricsBefore);
                        if (writable)
                        {
                            if ((edit.Artist ?? edit.AlbumArtist ?? edit.Genre) != null) (undo.Artists, undo.AlbumArtists, undo.Genres) = TagReader.ReadLists(track.Path);
                            string? written = _overrides.Lyrics(track.Path);
                            if (edit.Lyrics != null)
                            {
                                undo.LyricsFromFile = written == null;
                                _overrides.KeepLyrics(track.Path, edit.LyricsFromFile ? null : edit.Lyrics);
                            }
                            try { TagWriter.Write(track.Path, edit, _whileReleased); }
                            catch when (edit.Lyrics != null) { _overrides.KeepLyrics(track.Path, written); throw; }
                        }
                        else _overrides.Set(track.Path, edit);
                        inverse.Add((track, undo));
                        outcome.Saved++;
                        Reflect(track, edit, writable);
                    }
                    catch (TagWriteException e) { outcome.Errors.Add((track, e.Message)); }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { outcome.Errors.Add((track, e.Message)); }
                }
                done++;
                progress?.Invoke(done);
            }
            if (inverse.Count > 0) outcome.Undo = () => Apply(inverse);
        });

        /// <summary>
        /// Mette la copertina accanto ai brani invece che dentro ognuno: è istantaneo, non riscrive i file e la vedono
        /// anche gli altri lettori. Un'immagine dell'utente con lo stesso nome non si tocca.
        /// </summary>
        public Task<EditOutcome> SaveFolderCover(IReadOnlyList<Track> tracks, byte[] image) => InTurn(outcome =>
        {
            string folder = Catalog.AlbumFolder(tracks[0].Folder), extension = image.Length > 1 && image[0] == 0x89 ? ".png" : ".jpg";
            string file = Path.Combine(folder, "cover" + extension);
            for (int i = 1; File.Exists(file); i++) file = Path.Combine(folder, "cover (Moosek" + (i > 1 ? " " + i : "") + ")" + extension);
            try { AtomicFile.Write(file, image); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                outcome.Errors.Add((tracks[0], Here.System + " non permette di scrivere in questa cartella."));
                return;
            }
            outcome.Saved = tracks.Count;
            _post(() => SetCover(tracks, CoverSource.Folder, file));
            outcome.Undo = () => InTurn(undone =>
            {
                try { File.Delete(file); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { undone.Errors.Add((tracks[0], e.Message)); return; }
                undone.Saved = tracks.Count;
                _post(() => SetCover(tracks, CoverSource.None, ""));
            });
        });

        private static void SetCover(IReadOnlyList<Track> tracks, CoverSource source, string file)
        {
            foreach (var track in tracks)
            {
                if (track.Cover == CoverSource.Embedded) continue;
                track.Cover = source;
                track.CoverFile = file;
                track.Refresh();
            }
        }

        private void Reflect(Track track, TagEdit edit, bool inFile)
        {
            var info = inFile ? new FileInfo(track.Path) : null;
            _post(() =>
            {
                edit.ApplyTo(track);
                if (info != null) { track.Size = info.Length; track.Modified = info.LastWriteTimeUtc.Ticks; }
                if (edit.ChangesCover)
                {
                    track.CoverFile = "";
                    track.Cover = edit.Cover == null ? CoverSource.None : CoverSource.Embedded;
                    if (!inFile) _overrides.Apply(track);
                }
                track.TagsRead = true;
                track.Refresh();
            });
        }

        /// <summary>Una modifica alla volta: annullare mentre se ne sta ancora scrivendo un'altra deve dare un risultato certo.</summary>
        public Task<EditOutcome> InTurn(Action<EditOutcome> work) => Task.Run(async () =>
        {
            await _turn.WaitAsync().ConfigureAwait(false);
            try
            {
                var outcome = new EditOutcome();
                if (!_stop.IsCancellationRequested) work(outcome);
                if (outcome.Saved > 0) _post(_changed);
                return outcome;
            }
            finally { _turn.Release(); }
        });

        /// <summary>Annullato quando si chiude.</summary>
        public CancellationToken Stopping => _stop.Token;

        /// <summary>Si chiude: il file che si sta scrivendo si finisce, quelli in attesa restano com'erano.</summary>
        /// <returns>Falso se nel tempo dato non ha finito.</returns>
        public bool Stop(TimeSpan most)
        {
            _stop.Cancel();
            if (!_turn.Wait(most)) return false;
            _turn.Release();
            return true;
        }

        private static byte[]? ReadImage(string path)
        {
            try { return path.Length > 0 ? File.ReadAllBytes(path) : null; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return null; }
        }
    }
}
