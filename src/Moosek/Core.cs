using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Moosek.Audio;
using Moosek.Library;
using Moosek.Online;
using Moosek.Playback;
using Moosek.Tags;

namespace Moosek
{
    /// <summary>Tutto ciò che sta dietro la finestra, messo insieme una volta sola. Si usa dal thread dell'interfaccia.</summary>
    internal sealed class Core : IDisposable
    {
        private readonly Lazy<IWeb> _web;
        private readonly ListeningCounter _counter;
        private MetadataFinder? _finder;
        private LyricsFinder? _lyrics;
        private readonly object _sessionGate = new object();
        private bool _resuming, _restored, _disposed;
        private int _scansSeen, _sessionVersion;

        /// <param name="post">Esegue un'azione nel thread dell'interfaccia.</param>
        /// <param name="engine">Il motore audio; nelle prove uno senza scheda sonora.</param>
        /// <param name="web">La porta verso internet; nelle prove una finta.</param>
        /// <param name="bin">Il Cestino; nelle prove una cartella qualsiasi.</param>
        public Core(Action<Action> post, AudioEngine? engine = null, IWeb? web = null, IRecycleBin? bin = null)
        {
            _web = new Lazy<IWeb>(() => web ?? new Web());
            Settings = Settings.Load(AppPaths.Settings);
            var overrides = new Overrides(AppPaths.Overrides);
            Library = new LibraryService(post, () => Settings.Folders, AppPaths.Index, overrides);
            Playlists = new PlaylistStore(AppPaths.Playlists, Library.Find);
            Covers = new CoverStore(AppPaths.Covers);
            Player = new Player(engine ?? new AudioEngine(), post);
            Analysis = new TrackAnalysis(new AnalysisCache(AppPaths.Waveforms), post);
            Player.LengthOf = path => Analysis.Find(path) is Analysis found && found.IsMeasured ? found.Duration : (TimeSpan?)null;
            Leveler = new Leveler(Player, Analysis) { IsOn = Settings.EvenVolume };
            Sleep = new SleepTimer(Player, post);
            Listening = new ListeningLog(AppPaths.Listening);
            _counter = new ListeningCounter(Player, (track, times) => Listening.Add(track.Path, times, DateTime.UtcNow));
            Automatic = new SmartPlaylists(Listening);
            Continuation = new Continuation(Player, () => Library.Tracks, track => Listening.Of(track.Path).Times);
            Tags = new TagService(post, overrides, (path, action) => Player.Engine.WhileReleased(path, action), Library.TagsChanged);
            Keeper = new FileKeeper(Library, Playlists, Tags, Player.Queue, Listening, bin ?? new RecycleBin(), () => Settings.Folders, post, Player.Engine.WhileReleased, Follow);
        }

        public Settings Settings { get; }
        public LibraryService Library { get; }
        public PlaylistStore Playlists { get; }
        public CoverStore Covers { get; }
        public Player Player { get; }
        /// <summary>Forma, durata vera e livello dei brani.</summary>
        public TrackAnalysis Analysis { get; }
        public Leveler Leveler { get; }
        public SleepTimer Sleep { get; }
        /// <summary>Quante volte si è ascoltato ogni brano.</summary>
        public ListeningLog Listening { get; }
        /// <summary>Le playlist che si compilano da sole.</summary>
        public SmartPlaylists Automatic { get; }
        /// <summary>Finita la coda, prosegue con brani simili.</summary>
        public Continuation Continuation { get; }
        public TagService Tags { get; }
        /// <summary>Chi sposta i file: doppioni e nomi.</summary>
        public FileKeeper Keeper { get; }

        // Nascono al primo uso: chi non cerca nulla online non paga nemmeno la preparazione della rete.
        public MetadataFinder Finder => _finder ??= new MetadataFinder(_web.Value);
        public LyricsFinder Lyrics => _lyrics ??= new LyricsFinder(() => _web.Value, AppPaths.Lyrics, Library.Overrides.Lyrics);

        public void Start()
        {
            Player.Queue.Shuffle = Settings.Shuffle;
            Player.Queue.Repeat = Settings.Repeat == "uno" ? RepeatMode.One : Settings.Repeat == "tutto" ? RepeatMode.All : RepeatMode.None;
            Player.Volume = Settings.Volume;
            Player.Engine.Device = Settings.Output;
            TuneEqualizer();
            Crossfade();
            Continuation.IsOn = Settings.KeepPlaying;
            Player.TrackChanged += () => { if (_restored) SaveSession(wait: false); };
            Library.Moved += Playlists.FilesMoved;
            Library.Moved += Listening.Move;
            Library.MovedByOthers += moves => Task.Run(() => Follow(moves));
            Library.Changed += () => { if (!_resuming) Resume(); };
            Library.ScanProgress += () =>
            {
                if (_scansSeen == Library.ScansCompleted) return;
                _scansSeen = Library.ScansCompleted;
                LoadPlaylists();
            };
            LoadPlaylists();
            Library.Start();
        }

        /// <summary>Chi scrive a mano il file delle impostazioni non ottiene brani che si sovrappongono per minuti.</summary>
        public void Crossfade() => Player.Crossfade = TimeSpan.FromSeconds(Math.Max(0, Math.Min(12, Settings.Crossfade)));

        public void TuneEqualizer() => Player.Engine.Equalize(Settings.Equalizer ? EqualizerPresets.Parse(Settings.Bands) : null);

        /// <summary>Chi suona e chi misura conosce i file per percorso, e può averne bisogno in ogni momento.</summary>
        private void Follow(IReadOnlyList<(string From, string To)> moves)
        {
            Player.Engine.Moved(moves);
            Analysis.Moved(moves);
        }

        /// <summary>Riprende da dove si era rimasti. Di norma subito; se c'erano file aperti da fuori della libreria, appena sono letti.</summary>
        private async void Resume()
        {
            _resuming = true;
            var session = Player.Current == null ? Session.Read(AppPaths.Session) : null;
            if (session != null)
            {
                var outside = session.Paths.Where(p => Library.Find(p) == null).Take(40).ToDictionary(p => p, Library.Load, StringComparer.OrdinalIgnoreCase);
                if (outside.Count > 0) await Task.WhenAny(Task.WhenAll(outside.Values), Task.Delay(4000)); // un disco di rete spento non deve fermare il resto
                Track? Find(string path) => Library.Find(path) ?? (outside.TryGetValue(path, out var reading) && reading.Status == TaskStatus.RanToCompletion ? reading.Result : null);
                if (Player.Current == null && session.Restore(Player.Queue, Find) is TimeSpan position) Player.Resume(position);
            }
            _restored = true; // da qui in poi ogni cambio di brano si annota
        }

        public void LoadPlaylists() => _ = Playlists.LoadAsync(Library.PlaylistFiles, Settings.HiddenPlaylists.ToList(), Library.Tracks.Select(t => t.Path).ToList());

        /// <summary>I brani che seguono queste regole, adesso.</summary>
        public List<Track> Matching(PlaylistRules rules) => rules.Apply(Library.Tracks, t => Listening.Of(t.Path), DateTime.UtcNow);

        /// <summary>Ricompila le playlist con regole. Come quelle automatiche: quando le si guarda, non di continuo.</summary>
        public void FillByRules()
        {
            if (Library.Tracks.Count == 0) return;
            foreach (var playlist in Playlists.Items)
            {
                if (playlist.Rules == null) continue;
                playlist.Paths = Matching(playlist.Rules).Select(t => t.Path).ToList();
                playlist.Refresh();
            }
        }

        /// <summary>Le cartelle si sostituiscono in blocco: la scansione può star leggendo l'elenco di prima.</summary>
        public void SetFolders(IEnumerable<string> folders)
        {
            Settings.Folders = folders.ToList();
            Settings.Save();
            Library.Rescan();
            Library.Watch();
        }

        public void SaveSession(bool wait)
        {
            string session = Session.Describe(Player.Queue, Player.Position);
            int version = ++_sessionVersion;
            void Write() { lock (_sessionGate) if (version == _sessionVersion) Session.Write(AppPaths.Session, session); } // vince sempre l'ultima
            if (wait) Write();
            else Task.Run(Write);
        }

        /// <summary>Scrive preferenze e punto di ascolto, senza chiudere nulla.</summary>
        public void Save()
        {
            Settings.Volume = Math.Round(Player.Volume, 2);
            Settings.Shuffle = Player.Queue.Shuffle;
            Settings.Repeat = Player.Queue.Repeat == RepeatMode.One ? "uno" : Player.Queue.Repeat == RepeatMode.All ? "tutto" : "no";
            Settings.Save();
            if (_restored) SaveSession(wait: true);
            _counter.Close();
            Listening.Flush();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Save();
            Tags.Stop(TimeSpan.FromSeconds(10)); // finisce il file che sta scrivendo, e per farlo gli serve ancora il motore
            Sleep.Dispose();
            Analysis.Dispose();
            Player.Dispose();
            Library.Dispose();
        }
    }
}
