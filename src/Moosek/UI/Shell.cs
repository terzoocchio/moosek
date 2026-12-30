using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
#if !MAC
using System.Windows;
#endif
using Moosek.Audio;
using Moosek.Library;
using Moosek.Playback;
using Moosek.Tags;

namespace Moosek.UI
{
    /// <summary>Ciò che solo la finestra sa fare: mostrare pagine, fogli e avvisi.</summary>
    internal interface IStage
    {
        void Notify(Notice notice);
        void OpenAlbum(Album album, Track? select = null);
        void OpenArtist(Artist artist);
        void OpenPlaylist(Playlist playlist, bool rename = false);
        void OpenEditor(IReadOnlyList<Track> tracks, bool search);
        void RevealCurrent();
        void GoBack();
        void OpenSheet(ISheet sheet);
        void CloseSheet();
        /// <summary>Lo Scaffale si vede e non ha fogli aperti: aprirne uno adesso non disturba.</summary>
        bool CanOpenSheet { get; }
        /// <summary>Il testo del brano è stato modificato.</summary>
        void LyricsChanged();
        void SetTheme(string mode);
#if MAC
        Task<string?> PickFolder();
#else
        string? PickFolder();
#endif
    }

    /// <summary>Un avviso che passa da solo. Non chiede mai niente: al massimo offre un'azione.</summary>
    internal sealed class Notice
    {
        public string Text = "";
        public string? Action;
        public Action? Run;
        public bool IsError;
        /// <summary>Resta finché non lo sostituisce un altro avviso: per i lavori in corso.</summary>
        public bool Stays;
    }

    /// <summary>
    /// Tutto ciò che si può fare in Moosek, qualunque sia il punto da cui lo si chiede: pulsanti, menu, tastiera,
    /// trascinamento. Ogni modifica si può annullare.
    /// </summary>
    internal sealed class Shell
    {
        private const int UndoLimit = 50;
        private readonly LinkedList<(string What, Func<Task> Undo)> _undo = new LinkedList<(string, Func<Task>)>();
        private int _writing;

        public Shell(Core core, IStage stage)
        {
            Core = core;
            Stage = stage;
            Player.Failed += OnFailed;
            Player.DeviceLost += () => Stage.Notify(new Notice { Text = "Nessuna uscita audio. Collega cuffie o altoparlanti e premi play.", IsError = true });
        }

        public Core Core { get; }
        public IStage Stage { get; }
        public Player Player => Core.Player;
        public LibraryService Library => Core.Library;
        public Settings Settings => Core.Settings;

        // ---- Ascolto

        /// <summary>Parte da un brano dell'elenco e prosegue con gli altri.</summary>
        public void Play(IReadOnlyList<Track> tracks, int index, string context) => Player.Play(tracks, index, context);

        /// <summary>"Riproduci" su un album o una playlist: dall'inizio, in ordine.</summary>
        public void PlayInOrder(IReadOnlyList<Track> tracks, string context)
        {
            if (tracks.Count == 0) return;
            SetShuffle(false);
            Player.Play(tracks, 0, context);
        }

        public void PlayShuffled(IReadOnlyList<Track> tracks, string context)
        {
            if (tracks.Count == 0) return;
            SetShuffle(true);
            Player.Play(tracks, -1, context);
        }

        public void SetShuffle(bool on)
        {
            Player.Queue.Shuffle = on;
            Settings.Shuffle = on;
        }

        public void CycleRepeat()
        {
            var queue = Player.Queue;
            queue.Repeat = queue.Repeat == RepeatMode.None ? RepeatMode.All : queue.Repeat == RepeatMode.All ? RepeatMode.One : RepeatMode.None;
        }

        /// <summary>È cambiata una delle opzioni qui sotto: chi le mostra si aggiorna.</summary>
        public event Action? OptionsChanged;

        /// <summary>Tutti i brani allo stesso volume.</summary>
        public void SetEvenVolume(bool on)
        {
            Settings.EvenVolume = Core.Leveler.IsOn = on;
            Settings.Save();
            OptionsChanged?.Invoke();
        }

        public void SetEqualizer(bool on)
        {
            Settings.Equalizer = on;
            Core.TuneEqualizer();
            Settings.Save();
            OptionsChanged?.Invoke();
        }

        /// <summary>I decibel delle dieci bande. Chi le tocca vuole sentirle: l'equalizzatore si accende.</summary>
        public void SetBands(IReadOnlyList<double> gains)
        {
            Settings.Bands = EqualizerPresets.Write(gains);
            SetEqualizer(true);
        }

        /// <summary>Per quanti secondi un brano sfuma nel successivo; zero per attaccarli e basta.</summary>
        public void SetCrossfade(int seconds)
        {
            Settings.Crossfade = seconds;
            Core.Crossfade();
            Settings.Save();
            OptionsChanged?.Invoke();
        }

        /// <summary>Finita la coda, si continua con brani simili.</summary>
        public void SetKeepPlaying(bool on)
        {
            Settings.KeepPlaying = Core.Continuation.IsOn = on;
            if (on) Player.Queue.Ends = false; // chi aveva svuotato la coda ha cambiato idea
            Settings.Save();
            OptionsChanged?.Invoke();
        }

        /// <summary>Dalla coda: niente brani simili, né adesso né la prossima volta.</summary>
        public void StopAfterQueue()
        {
            SetKeepPlaying(false);
            Done("Finita la coda, la musica si ferma", () => { SetKeepPlaying(true); return Task.CompletedTask; });
        }

        /// <param name="output">Dove si sente la musica; nullo per seguire Windows.</param>
        public void SetOutput(AudioDevice? output)
        {
            Settings.Output = Player.Engine.Device = output?.Id ?? "";
            Settings.OutputName = output?.Name ?? "";
            Settings.Save();
            OptionsChanged?.Invoke();
        }

        public void PlayNext(IReadOnlyList<Track> tracks) => AddToQueue(tracks, Player.PlayNext, "Subito dopo: ");
        public void Enqueue(IReadOnlyList<Track> tracks) => AddToQueue(tracks, Player.Enqueue, "In coda: ");

        private void AddToQueue(IReadOnlyList<Track> tracks, Action<IReadOnlyList<Track>> add, string prefix)
        {
            if (tracks.Count == 0) return;
            var before = new HashSet<QueueItem>(Player.Queue.UpNext);
            bool idle = Player.Queue.Current == null;
            add(tracks);
            if (idle && tracks.Count == 1) return; // è partito subito: lo si sente
            var added = Player.Queue.UpNext.Where(i => !before.Contains(i)).ToList();
            Done(prefix + Name(tracks), () => { Player.Queue.Remove(added); return Task.CompletedTask; });
        }

        public void RemoveFromQueue(IReadOnlyList<QueueItem> items) => ChangeQueue(() => Player.Queue.Remove(items), "Fuori dalla coda: " + Name(items.Select(i => i.Track).ToList()));
        public void ClearQueue() => ChangeQueue(Player.Queue.Clear, "Coda svuotata");
        public void MoveInQueue(IReadOnlyList<QueueItem> items, QueueItem? before) => ChangeQueue(() => Player.Queue.Move(items, before), "Coda riordinata");

        private void ChangeQueue(Action change, string what)
        {
            var state = Player.Queue.Save();
            change();
            Done(what, () => { Player.Queue.Undo(state); return Task.CompletedTask; });
        }

        /// <summary>Di quanto il testo di un brano precede la musica.</summary>
        /// <param name="track">Il brano.</param>
        /// <param name="lead">In millisecondi; negativo se la segue.</param>
        /// <param name="changed">Avvisa chi mostra il testo, anche dopo un ripensamento.</param>
        public void SetLyricsLead(Track track, int lead, Action<int> changed)
        {
            int before = Library.Overrides.LyricsLead(track.Path);
            bool Set(int value)
            {
                if (!Try(() => Library.Overrides.SetLyricsLead(track.Path, value))) return false;
                changed(value);
                return true;
            }
            if (!Set(lead)) return;
            string by = (Math.Abs(lead) / 1000.0).ToString("0.#", Text.Italian) + " s";
            Done(lead == 0 ? "Il testo segue i suoi tempi" : (lead > 0 ? "Testo in anticipo di " : "Testo in ritardo di ") + by, () => { Set(before); return Task.CompletedTask; });
        }

        // ---- Playlist

        public void AddToPlaylist(Playlist playlist, IReadOnlyList<Track> tracks, bool evenIfPresent = false)
        {
            var present = new HashSet<string>(playlist.Paths, StringComparer.OrdinalIgnoreCase);
            var fresh = evenIfPresent ? tracks : tracks.Where(t => !present.Contains(t.Path)).ToList();
            if (fresh.Count == 0)
            {
                Stage.Notify(new Notice { Text = (tracks.Count == 1 ? "È già in «" : "Sono già in «") + playlist.Name + "»", Action = "Aggiungi lo stesso", Run = () => AddToPlaylist(playlist, tracks, true) });
                return;
            }
            ChangePlaylist(playlist, playlist.Paths.Concat(fresh.Select(t => t.Path)).ToList(), Text.Count(fresh.Count, "brano aggiunto", "brani aggiunti") + " a «" + playlist.Name + "»");
        }

        /// <summary>Cambia il contenuto di una playlist. Un file trovato nelle cartelle non si riscrive: ne nasce una copia.</summary>
        public Playlist ChangePlaylist(Playlist playlist, List<string> paths, string what)
        {
            var before = playlist.Paths;
            var changed = playlist;
            if (!Try(() => changed = Core.Playlists.Update(playlist, paths))) return playlist;
            bool copied = changed != playlist;
            Done(copied ? what + ". Moosek usa una copia, il file originale resta com'è" : what, () =>
            {
                if (copied) { Core.Playlists.Delete(changed); Core.Playlists.Restore(playlist); }
                else Core.Playlists.Update(changed, before);
                return Task.CompletedTask;
            });
            return changed;
        }

        public void NewPlaylist(IReadOnlyList<Track> tracks)
        {
            Playlist? created = null;
            if (!Try(() => created = Core.Playlists.Create("Nuova playlist", tracks.Select(t => t.Path)))) return;
            Stage.OpenPlaylist(created!, rename: true);
            Remember("Playlist creata", () => { Core.Playlists.Delete(created!); return Task.CompletedTask; });
        }

        /// <summary>Una playlist che si compila da sola. Il nome lo suggeriscono le regole.</summary>
        public void NewPlaylist(PlaylistRules rules)
        {
            Playlist? created = null;
            if (!Try(() => created = Core.Playlists.Create(rules.Describe(), Core.Matching(rules).Select(t => t.Path), rules))) return;
            Stage.OpenPlaylist(created!, rename: true);
            Remember("Playlist creata", () => { Core.Playlists.Delete(created!); return Task.CompletedTask; });
        }

        public void ChangeRules(Playlist playlist, PlaylistRules rules)
        {
            var before = playlist.Rules;
            bool Set(PlaylistRules to) => Try(() => Core.Playlists.SetRules(playlist, to, Core.Matching(to).Select(t => t.Path).ToList()));
            if (before != null && Set(rules)) Done("Regole cambiate: " + playlist.Name, () => { Set(before); return Task.CompletedTask; });
        }

        private Playlist? Favorites => Core.Playlists.Items.FirstOrDefault(p => p.IsOwn && p.Rules == null && string.Equals(p.Name, Settings.Favorites, StringComparison.CurrentCultureIgnoreCase));

        public bool IsFavorite(Track track) => Favorites?.Paths.Contains(track.Path, StringComparer.OrdinalIgnoreCase) == true;

        /// <summary>Li mette tra i preferiti; se ci sono già tutti, li toglie. La playlist nasce con il primo.</summary>
        public void ToggleFavorite(IReadOnlyList<Track> tracks)
        {
            if (tracks.Count == 0) return;
            var list = Favorites;
            if (list == null)
            {
                Playlist? created = null;
                if (!Try(() => created = Core.Playlists.Create(Settings.Favorites, tracks.Select(t => t.Path)))) return;
                if (created!.Name != Settings.Favorites) { Settings.Favorites = created.Name; Settings.Save(); OptionsChanged?.Invoke(); } // il nome ce l'aveva già un'altra
                Done("Nei preferiti: " + Name(tracks), () => { Core.Playlists.Delete(created); return Task.CompletedTask; });
                return;
            }
            var present = new HashSet<string>(list.Paths, StringComparer.OrdinalIgnoreCase);
            var fresh = tracks.Where(t => !present.Contains(t.Path)).Select(t => t.Path).ToList();
            if (fresh.Count > 0) { ChangePlaylist(list, list.Paths.Concat(fresh).ToList(), "Nei preferiti: " + Name(tracks)); return; }
            var gone = new HashSet<string>(tracks.Select(t => t.Path), StringComparer.OrdinalIgnoreCase);
            ChangePlaylist(list, list.Paths.Where(p => !gone.Contains(p)).ToList(), "Tolto dai preferiti: " + Name(tracks));
        }

        /// <summary>Un file di playlist aperto da fuori: Moosek ne fa una copia sua e la mostra.</summary>
        public void ImportPlaylist(string file)
        {
            Playlist? created = null;
            if (!Try(() => { var paths = PlaylistFile.Read(file, out string name, out _, out _); created = Core.Playlists.Create(name.Length > 0 ? name : Path.GetFileNameWithoutExtension(file), paths); })) return;
            Stage.OpenPlaylist(created!);
            Done("Playlist aggiunta: " + created!.Name, () => { Core.Playlists.Delete(created!); return Task.CompletedTask; });
        }

        public Playlist RenamePlaylist(Playlist playlist, string name)
        {
            string before = playlist.Name;
            var renamed = playlist;
            bool favorites = playlist == Favorites;
            void Follow(string now) { if (favorites) { Settings.Favorites = now; Settings.Save(); OptionsChanged?.Invoke(); } } // restano i preferiti, con il nome che piace di più
            if (!Try(() => renamed = Core.Playlists.Rename(playlist, name)) || renamed.Name == before) return playlist;
            Follow(renamed.Name);
            Remember("Playlist rinominata", () => { Core.Playlists.Rename(renamed, before); Follow(renamed.Name); return Task.CompletedTask; });
            return renamed;
        }

        /// <summary>Una playlist di Moosek si elimina; un file trovato nelle cartelle si nasconde soltanto.</summary>
        public void RemovePlaylist(Playlist playlist)
        {
            if (!Try(() => Core.Playlists.Delete(playlist))) return;
            string file = playlist.IsOwn ? playlist.Origin : playlist.File; // eliminando una copia non deve ricomparire l'originale
            if (file.Length > 0) { Settings.HiddenPlaylists.Add(file); Settings.Save(); }
            Done((playlist.IsOwn ? "Playlist eliminata: " : "Playlist nascosta: ") + playlist.Name, () =>
            {
                if (file.Length > 0) { Settings.HiddenPlaylists.Remove(file); Settings.Save(); }
                Core.Playlists.Restore(playlist);
                return Task.CompletedTask;
            });
        }

        // ---- Dati dei brani

        /// <summary>Si sta ancora scrivendo nei file: chiudere adesso lascerebbe il lavoro a metà.</summary>
        public bool IsWriting => _writing > 0;
        /// <summary>Non resta più nulla da scrivere.</summary>
        public event Action? Written;

        /// <summary>Un lavoro da portare a termine anche se intanto si chiude la finestra.</summary>
        public async Task Write(Func<Task> work)
        {
            _writing++;
            try { await work(); }
            finally { if (--_writing == 0) Written?.Invoke(); }
        }

        /// <summary>Scrive le modifiche in sottofondo. Con molti file si vede a che punto è.</summary>
        /// <param name="edits">Che cosa cambia, brano per brano.</param>
        /// <param name="reopen">Ridà all'utente ciò che aveva scritto, se non se n'è potuto salvare nulla.</param>
        public Task Save(IReadOnlyList<(Track Track, TagEdit Edit)> edits, Action? reopen = null) => Write(async () =>
        {
            var clock = Stopwatch.StartNew();
#if MAC
            void Later(Action action) => Avalonia.Threading.Dispatcher.UIThread.Post(action);
#else
            var dispatcher = Application.Current.Dispatcher;
            void Later(Action action) => dispatcher.BeginInvoke(action);
#endif
            void Progress(int done)
            {
                if (clock.ElapsedMilliseconds < 400) return;
                clock.Restart();
                Later(() => { if (done < edits.Count) Stage.Notify(new Notice { Text = $"Salvo {done} di {edits.Count}", Stays = true }); });
            }
            var outcome = await Core.Tags.Apply(edits, Progress);
            if (edits.Any(e => e.Edit.Lyrics != null))
            {
                Stage.LyricsChanged();
                if (outcome.Undo is Func<Task<EditOutcome>> undo) outcome.Undo = async () => { var undone = await undo(); Stage.LyricsChanged(); return undone; };
            }
            if (reopen != null && outcome.Saved == 0 && outcome.Errors.Count > 0)
            {
                bool now = Stage.CanOpenSheet;
                if (now) reopen();
                ShowErrors(outcome, NotSaved, reopen: now ? null : reopen); // intanto si è passati ad altro: si riapre se lo si chiede
            }
            else Report(outcome, outcome.Saved == 1 && edits.Count == 1 ? "Modificato: " + edits[0].Track.DisplayTitle : Text.Count(outcome.Saved, "brano modificato", "brani modificati"));
        });

        private static readonly (string One, string Many) NotSaved = ("non è stato salvato", "non sono stati salvati"), Stayed = ("è rimasto dov'era", "sono rimasti dov'erano");

        /// <summary>Le copie di troppo vanno nel Cestino.</summary>
        public Task Recycle(IReadOnlyList<(Track Drop, Track Keep, bool Exact)> pairs, Action<int> progress, CancellationToken cancel) => Write(async () =>
        {
            var outcome = await Core.Keeper.Recycle(pairs, progress, cancel);
            Report(outcome, Text.Count(outcome.Saved, "brano spostato", "brani spostati") + " nel Cestino", Stayed);
        });

        /// <summary>File e cartelle prendono i nomi proposti.</summary>
        public Task Rename(IReadOnlyList<NamingGroup> groups, Action<int> progress, CancellationToken cancel) => Write(async () =>
        {
            var outcome = await Core.Keeper.Rename(groups, progress, cancel);
            Report(outcome, Text.Count(outcome.Saved, "file rinominato", "file rinominati"), Stayed);
        });

        /// <summary>Ciò che va bene così non si segnala più, finché l'utente non ci ripensa.</summary>
        /// <param name="memo">Come lo si riconosce la prossima volta.</param>
        /// <param name="leave">Falso: torna a segnalarlo.</param>
        /// <param name="what">Il nome da mostrare.</param>
        /// <param name="changed">Avvisa chi mostra l'elenco, anche dopo un ripensamento.</param>
        public void LeaveAlone(string memo, bool leave, string what, Action changed)
        {
            void Set(bool on)
            {
                Settings.LeftAlone.RemoveAll(m => m == memo);
                if (on) Settings.LeftAlone.Add(memo);
                Settings.Save();
                changed();
            }
            Set(leave);
            Done((leave ? "Resta così: " : "Di nuovo da sistemare: ") + what, () => { Set(!leave); return Task.CompletedTask; });
        }

        /// <summary>Dice com'è andata una scrittura e la rende annullabile.</summary>
        public void Report(EditOutcome outcome, string what) => Report(outcome, what, NotSaved);

        private void Report(EditOutcome outcome, string what, (string One, string Many) failed)
        {
            Func<Task>? undo = outcome.Undo == null ? null : (Func<Task>)(async () => { var undone = await outcome.Undo(); if (undone.Errors.Count > 0) ShowErrors(undone, failed); });
            if (outcome.Errors.Count == 0) { if (undo != null) Done(what, undo); return; }
            if (undo != null) Remember(what, undo);
            ShowErrors(outcome, failed, undo == null ? "" : what + ". ");
        }

        private void ShowErrors(EditOutcome outcome, (string One, string Many) failed, string done = "", Action? reopen = null)
        {
            var (track, message) = outcome.Errors[0];
            string text = outcome.Errors.Count == 1 ? $"«{track.DisplayTitle}» {failed.One}. {message}" : $"{outcome.Errors.Count.ToString("N0", Text.Italian)} brani {failed.Many}. Il primo è «{track.DisplayTitle}»: {message}";
            Stage.Notify(new Notice { Text = done + text, IsError = true, Action = reopen == null ? "Mostra il file" : "Riapri", Run = reopen ?? (() => ShowInFolder(track)) });
        }

        public void Edit(IReadOnlyList<Track> tracks, bool search = false)
        {
            if (tracks.Count > 0) Stage.OpenEditor(tracks, search);
        }

        // ---- Navigazione

        public void OpenAlbumOf(Track track)
        {
            if (track.AlbumGroup != null) Stage.OpenAlbum(track.AlbumGroup, track);
        }

        public void OpenArtistOf(Track track)
        {
            if (track.KnownArtist.Length > 0) OpenArtist(track.KnownArtist);
        }

        public void OpenArtist(string name)
        {
            string key = Text.SortKey(Text.MainArtist(name));
            var artist = Library.Catalog.Artists.Find(a => a.Key == key);
            if (artist != null) Stage.OpenArtist(artist);
        }

        public void ShowInFolder(Track track)
        {
#if MAC
            if (File.Exists(track.Path)) { var show = new ProcessStartInfo("/usr/bin/open"); show.ArgumentList.Add("-R"); show.ArgumentList.Add(track.Path); Start(show); }
#else
            if (File.Exists(track.Path)) Open("explorer.exe", "/select,\"" + track.Path + "\"");
#endif
            else Stage.Notify(new Notice { Text = "Il file non c'è più: " + track.Path, IsError = true });
        }

        /// <summary>Apre qualcosa fuori da Moosek.</summary>
        public void Open(string what, string arguments = "") => Start(new ProcessStartInfo(what, arguments) { UseShellExecute = true });

        private void Start(ProcessStartInfo what)
        {
            try { Process.Start(what)?.Dispose(); }
            catch (Exception e) when (e is Win32Exception || e is IOException) { Stage.Notify(new Notice { Text = e.Message, IsError = true }); }
        }

#if MAC
        public async void AddFolder()
        {
            string? folder = await Stage.PickFolder();
#else
        public void AddFolder()
        {
            string? folder = Stage.PickFolder();
#endif
            if (folder != null) AddFolders(new[] { folder });
        }

        public void AddFolders(IReadOnlyList<string> folders)
        {
            var before = Settings.Folders;
            var fresh = folders.Where(f => !before.Exists(b => FileWalker.IsInside(f, b) || string.Equals(f, b, StringComparison.OrdinalIgnoreCase))).ToList();
            if (fresh.Count == 0) { Stage.Notify(new Notice { Text = "Questa cartella è già in libreria" }); return; }
            Core.SetFolders(before.Concat(fresh));
            Done("Aggiunta alla libreria: " + string.Join(", ", fresh.Select(f => Path.GetFileName(f.TrimEnd(Here.Slash)) is string name && name.Length > 0 ? name : f)), () => { Core.SetFolders(before); return Task.CompletedTask; });
        }

        public void RemoveFolder(string folder)
        {
            var before = Settings.Folders;
            Core.SetFolders(before.Where(f => f != folder));
            Done("Fuori dalla libreria: " + folder, () => { Core.SetFolders(before); return Task.CompletedTask; });
        }

#if MAC
        /// <summary>Non c'è un comando che valga su tutti i Mac: si apre la pagina che spiega come averlo.</summary>
        public void InstallFfmpeg() => Open("https://ffmpeg.org/download.html#build-mac");
#else
        /// <summary>L'installazione avviene in una finestra visibile: l'utente vede che cosa succede e può fermarla.</summary>
        public void InstallFfmpeg() => Open("cmd.exe", "/k title Moosek installa FFmpeg & winget install --id Gyan.FFmpeg --source winget");

        /// <summary>Dalle impostazioni: questa copia si aggiunge ai programmi dell'utente. La musica non si ferma.</summary>
        /// <param name="changed">Avvisa chi mostra se Moosek è installato, anche dopo un ripensamento.</param>
        public void InstallMoosek(Action changed) => _ = Write(async () =>
        {
            var installation = Installation.ForUser;
            try
            {
                await Task.Run(() => installation.Install(Installation.ThisExe));
                Done("Moosek è nel menu Start e in «Apri con»", () => { installation.Uninstall(); changed(); return Task.CompletedTask; });
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException)
            {
                Stage.Notify(new Notice { Text = "Non riesco a installare Moosek. " + e.Message, IsError = true });
            }
            changed();
        });

        /// <summary>Le app predefinite le può scegliere solo l'utente. Windows 11 sa aprire direttamente la pagina di un programma.</summary>
        public void ChooseDefaultPlayer() => Open("ms-settings:defaultapps" + (Environment.OSVersion.Version.Build >= 22000 ? "?registeredAppUser=Moosek" : ""));
#endif

        /// <summary>Le licenze di ciò che Moosek contiene viaggiano dentro il programma, che è un file solo.</summary>
        public void ShowLicenses()
        {
            var moosek = typeof(Shell).Assembly;
            string Read(string name) { using var reader = new StreamReader(moosek.GetManifestResourceStream(name)!); return reader.ReadToEnd().Replace("\r\n", "\n").Replace("\n", "\r\n"); }
            string all = string.Join("\r\n\r\n", moosek.GetManifestResourceNames().Where(n => n.StartsWith("Moosek.Licenze.", StringComparison.Ordinal)).OrderBy(n => n, StringComparer.Ordinal).Select(Read));
            if (Try(() => AtomicFile.Write(AppPaths.Licenses, all))) Open(AppPaths.Licenses);
        }

        // ---- Avvisi e annullamento

        /// <summary>Fatto, ma si può tornare indietro.</summary>
        private void Done(string what, Func<Task> undo)
        {
            var step = Remember(what, undo);
            Stage.Notify(new Notice { Text = what, Action = "Annulla", Run = () => _ = Undo(step) });
        }

        private LinkedListNode<(string, Func<Task>)> Remember(string what, Func<Task> undo)
        {
            if (_undo.Count >= UndoLimit) _undo.RemoveFirst();
            return _undo.AddLast((what, undo));
        }

        /// <summary>Annulla l'ultima cosa fatta.</summary>
        public Task Undo() => Undo(_undo.Last);

        private async Task Undo(LinkedListNode<(string What, Func<Task> Undo)>? step)
        {
            if (step?.List == null) { Stage.Notify(new Notice { Text = "Non c'è nulla da annullare" }); return; }
            var (what, undo) = step.Value;
            _undo.Remove(step);
            Stage.Notify(new Notice { Text = "Annullato. " + what });
            await Write(async () =>
            {
                try { await undo(); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Stage.Notify(new Notice { Text = "Non si può annullare: " + e.Message, IsError = true }); }
            });
        }

        private bool Try(Action action)
        {
            try { action(); return true; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Stage.Notify(new Notice { Text = "Non riesco a salvare: " + e.Message, IsError = true }); return false; }
        }

        private void OnFailed(Track? track, Exception error)
        {
            string name = track == null ? "" : "«" + track.DisplayTitle + "»";
            if (error is FfmpegMissingException)
                Stage.Notify(new Notice { Text = $"Per ascoltare {name} serve FFmpeg, un componente gratuito", Action = "Installa", Run = InstallFfmpeg, IsError = true });
            else if (error is FileNotFoundException || error is DirectoryNotFoundException)
                Stage.Notify(new Notice { Text = $"Il file di {name} non c'è più", IsError = true });
            else Stage.Notify(new Notice { Text = $"Non riesco a suonare {name}. {error.Message}", IsError = true });
        }

        private static string Name(IReadOnlyList<Track> tracks) => tracks.Count == 1 ? tracks[0].DisplayTitle : Text.Count(tracks.Count, "brano", "brani");
    }
}
