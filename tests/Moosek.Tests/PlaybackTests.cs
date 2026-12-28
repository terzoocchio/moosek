using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Moosek.Audio;
using Moosek.Library;
using Moosek.Playback;
using Xunit;

namespace Moosek.Tests
{
    public class PlayQueueTests
    {
        private static List<Track> Tracks(int count, int artists = 1000) =>
            Enumerable.Range(0, count).Select(i => new Track($@"C:\M\{i}.mp3") { Title = i.ToString(), Artist = "A" + i % artists }).ToList();

        private static string Titles(IEnumerable<QueueItem> items) => string.Join(" ", items.Select(i => i.Track.Title));
        private static string Play(PlayQueue queue, int max = 50)
        {
            var heard = new List<string>();
            for (var item = queue.Current; item != null && heard.Count < max; item = queue.Advance(byUser: false)) heard.Add(item.Track.Title);
            return string.Join(" ", heard);
        }

        [Fact]
        public void Suona_dal_punto_scelto_fino_in_fondo()
        {
            var queue = new PlayQueue();
            queue.Start(Tracks(5), 2, "Album");
            Assert.Equal("2 3 4", Play(queue));
            Assert.Null(queue.Current);
        }

        [Fact]
        public void Chi_viene_aggiunto_passa_davanti_e_poi_si_riprende_da_dove_si_era()
        {
            var queue = new PlayQueue();
            var other = Tracks(20).Skip(10).ToList();
            queue.Start(Tracks(4), 0, "Album");
            queue.Enqueue(new[] { other[0], other[1] });
            queue.PlayNext(new[] { other[2] });
            Assert.Equal("12 10 11 1 2 3", Titles(queue.Upcoming));
            Assert.Equal("0 12 10 11 1 2 3", Play(queue));
        }

        [Fact]
        public void Cambiando_album_i_brani_aggiunti_a_mano_restano_in_attesa()
        {
            var queue = new PlayQueue();
            queue.Start(Tracks(3), 0, "Uno");
            queue.Enqueue(Tracks(9).Skip(8));
            queue.Start(Tracks(6).Skip(4).ToList(), 0, "Due");
            Assert.Equal("4 8 5", Play(queue));
        }

        [Fact]
        public void Indietro_ripercorre_quello_che_si_e_sentito()
        {
            var queue = new PlayQueue();
            queue.Start(Tracks(5), 0, "Album");
            queue.Advance(true);
            queue.PlayNext(Tracks(10).Skip(9));
            queue.Advance(true); // 9
            queue.Advance(true); // 2
            Assert.Equal("9", queue.Back()!.Track.Title);
            Assert.Equal("1", queue.Back()!.Track.Title);
            Assert.Equal("0", queue.Back()!.Track.Title);
            Assert.Null(queue.Back());
            Assert.Equal("0", queue.Current!.Track.Title);
            Assert.Equal("0 1 9 2 3 4", Play(queue)); // andando avanti si ritrova lo stesso percorso
        }

        [Fact]
        public void Tornando_indietro_in_un_album_la_coda_resta_quella_dell_album()
        {
            var queue = new PlayQueue();
            queue.Start(Tracks(4), 0, "Album");
            queue.Advance(true);
            queue.Advance(true); // 2
            queue.Back();
            queue.Back();
            Assert.Equal(("0", "", "1 2 3"), (queue.Current!.Track.Title, Titles(queue.UpNext), Titles(queue.Rest)));
            Assert.Equal("0 1 2 3", Play(queue));
        }

        [Fact]
        public void Ripeti_tutto_ricomincia_e_ripeti_uno_non_blocca_il_tasto_avanti()
        {
            var queue = new PlayQueue { Repeat = RepeatMode.All };
            queue.Start(Tracks(3), 1, "Album");
            Assert.Equal("1 2 0 1 2 0 1", Play(queue, 7));
            queue.Repeat = RepeatMode.One;
            queue.Start(Tracks(3), 1, "Album");
            Assert.Equal("1", queue.Advance(byUser: false)!.Track.Title);
            Assert.Equal("2", queue.Advance(byUser: true)!.Track.Title);
        }

        [Fact]
        public void Quello_annunciato_e_sempre_quello_che_arriva()
        {
            var queue = new PlayQueue { Repeat = RepeatMode.All, Shuffle = true };
            queue.Start(Tracks(7), 3, "Album");
            for (int i = 0; i < 40; i++)
            {
                var next = queue.Peek();
                Assert.Same(next, queue.Advance(byUser: false));
            }
        }

        [Fact]
        public void Il_casuale_parte_dal_brano_scelto_e_li_suona_tutti_una_volta()
        {
            var queue = new PlayQueue { Shuffle = true };
            queue.Start(Tracks(200), 57, "Tutto");
            var heard = Play(queue, 500).Split(' ');
            Assert.Equal("57", heard[0]);
            Assert.Equal(200, heard.Distinct().Count());
            Assert.Equal(200, heard.Length);
            Assert.NotEqual(Enumerable.Range(0, 200).Select(i => i.ToString()), heard.OrderBy(h => 0));
        }

        [Fact]
        public void Il_casuale_non_mette_vicini_due_brani_dello_stesso_artista_se_puo()
        {
            var queue = new PlayQueue { Shuffle = true };
            var tracks = Tracks(120, artists: 6);
            queue.Start(tracks, 0, "Tutto");
            var artists = new[] { queue.Current! }.Concat(queue.Upcoming).Select(i => i.Track.Artist).ToList();
            int close = Enumerable.Range(1, artists.Count - 1).Count(i => artists[i] == artists[i - 1]);
            Assert.InRange(close, 0, 3); // a caso sarebbero circa venti
        }

        [Fact]
        public void Togliendo_il_casuale_si_continua_in_ordine_dal_brano_in_ascolto()
        {
            var queue = new PlayQueue();
            queue.Start(Tracks(6), 2, "Album");
            queue.Shuffle = true;
            Assert.Equal("2", queue.Current!.Track.Title);
            Assert.Equal(5, queue.Upcoming.Count);
            queue.Shuffle = false;
            Assert.Equal("3 4 5", Titles(queue.Upcoming));
        }

        [Fact]
        public void La_coda_si_riordina_e_si_sfoltisce()
        {
            var queue = new PlayQueue();
            queue.Start(Tracks(5), 0, "Album");
            queue.Enqueue(Tracks(9).Skip(8));
            var items = queue.Upcoming; // 8 1 2 3 4
            queue.Move(new[] { items[3] }, items[1]);
            Assert.Equal("8 3 1 2 4", Titles(queue.Upcoming));
            queue.Move(new[] { items[4] }, items[0]);
            Assert.Equal("4 8 3 1 2", Titles(queue.Upcoming));
            queue.Move(new[] { items[0] }, null);
            Assert.Equal("4 3 1 2 8", Titles(queue.Upcoming));
            queue.Remove(new[] { items[1], items[2] });
            Assert.Equal("0 4 3 8", Play(queue));
        }

        [Fact]
        public void L_ordine_dato_a_mano_vale_anche_al_giro_dopo()
        {
            var queue = new PlayQueue { Repeat = RepeatMode.All };
            queue.Start(Tracks(4), 0, "Album");
            queue.Move(new[] { queue.Rest[2] }, queue.Rest[0]);
            Assert.Equal("0 3 1 2 0 3 1 2", Play(queue, 8));
        }

        [Fact]
        public void Passando_da_una_fila_all_altra_un_brano_non_si_raddoppia_e_non_si_perde()
        {
            var queue = new PlayQueue { Repeat = RepeatMode.All };
            queue.Start(Tracks(5), 0, "Album");
            queue.Enqueue(Tracks(9).Skip(7)); // 7 8 | 1 2 3 4
            queue.Move(new[] { queue.Rest[2] }, queue.UpNext[0]); // il 3 passa davanti
            queue.Move(new[] { queue.UpNext[1] }, queue.Rest[0]); // il 7 entra nell'album
            Assert.Equal(("3 8", "7 1 2 4"), (Titles(queue.UpNext), Titles(queue.Rest)));
            queue.Shuffle = true;
            queue.Move(new[] { queue.UpNext[1] }, queue.Rest[1]); // anche l'8, mentre si va a caso
            Assert.Equal("3", Titles(queue.UpNext));
            queue.Shuffle = false;
            Assert.Equal("0 3 7 1 2 4 8 0 7 1 2 4 8", Play(queue, 13));
        }

        [Fact]
        public void Si_puo_saltare_direttamente_a_un_brano_in_coda()
        {
            var queue = new PlayQueue();
            queue.Start(Tracks(6), 0, "Album");
            queue.Enqueue(Tracks(9).Skip(7)); // 7 8
            queue.JumpTo(queue.Upcoming[4]); // il 3
            Assert.Equal("3", queue.Current!.Track.Title);
            Assert.Equal("7 8 4 5", Titles(queue.Upcoming)); // quelli aggiunti a mano non si perdono
            queue.JumpTo(queue.Upcoming[1]);
            Assert.Equal("7 4 5", Titles(queue.Upcoming));
        }

        [Fact]
        public void Uno_stato_salvato_si_ripristina()
        {
            var queue = new PlayQueue();
            queue.Start(Tracks(5), 1, "Album");
            queue.Enqueue(Tracks(9).Skip(8));
            var state = queue.Save();
            queue.Start(Tracks(2), 0, "Altro");
            queue.Restore(state);
            Assert.Equal(("1", "8 2 3 4", "Album"), (queue.Current!.Track.Title, Titles(queue.Upcoming), queue.ContextName));
        }

        [Fact]
        public void Una_coda_vuota_non_fa_nulla()
        {
            var queue = new PlayQueue { Shuffle = true, Repeat = RepeatMode.All };
            Assert.Null(queue.Peek());
            Assert.Null(queue.Advance(true));
            Assert.Null(queue.Back());
            queue.Start(new List<Track>(), 0, "Niente");
            Assert.Null(queue.Current);
            Assert.Empty(queue.Upcoming);
        }
    }

    [Trait("Gruppo", "audio")]
    public class PlayerTests : IDisposable
    {
        private readonly FakeUi _ui = new FakeUi();
        private readonly List<float> _heard = new List<float>();
        private readonly Player _player;
        private readonly List<string> _started = new List<string>();
        private readonly List<string> _errors = new List<string>();

        public PlayerTests()
        {
            _player = new Player(new AudioEngine(rate => new FakeOutput(rate, _heard)), _ui.Post);
            _player.TrackChanged += () => _started.Add(_player.Current?.Title ?? "-");
            _player.Failed += (track, error) => _errors.Add(track?.Title ?? "-");
        }

        public void Dispose() => _player.Dispose();
        private static Track T(string sample, string title) => new Track(sample.Contains("\\") ? sample : Signal.Sample(sample)) { Title = title, DurationMs = 1000 };

        [Fact]
        public void Suona_tutta_la_coda_e_alla_fine_resta_pronto_a_ricominciare()
        {
            _player.Play(new[] { T("parte1.flac", "A"), T("parte2.flac", "B"), T("parte1.mp3", "C") }, 0, "Prova");
            _ui.Until(() => _player.IsPlaying, "avvio");
            _ui.Until(() => _started.Count == 3 && !_player.IsPlaying, "fine");
            Assert.Equal(new[] { "A", "B", "C" }, _started);
            Assert.Equal("C", _player.Current!.Title);
            _player.Toggle();
            _ui.Until(() => _player.IsPlaying, "riparte");
        }

        [Fact]
        public void Avanti_e_indietro()
        {
            _player.Play(new[] { T("variabile.flac", "A"), T("variabile.mp3", "B") }, 0, "Prova");
            _ui.Until(() => _player.IsPlaying, "avvio");
            _player.Next();
            Assert.Equal("B", _player.Current!.Title); // l'interfaccia cambia subito, senza aspettare il disco
            _ui.Until(() => _player.IsPlaying && _player.Position > TimeSpan.Zero, "B suona");
            _player.Seek(TimeSpan.FromSeconds(9));
            _ui.Until(() => _player.Position.TotalSeconds > 8.9, "salto");
            _player.Previous(); // oltre i 3 secondi: torna all'inizio
            Assert.Equal("B", _player.Current!.Title);
            _ui.Until(() => _player.Position.TotalSeconds < 5, "inizio");
            _player.Pause();
            _player.Seek(TimeSpan.Zero);
            _player.Previous();
            Assert.Equal("A", _player.Current!.Title);
        }

        [Fact]
        public void Avanti_e_subito_indietro_non_confonde_il_brano_che_suona()
        {
            _player.Play(new[] { T("variabile.flac", "A"), T("variabile.mp3", "B") }, 0, "Prova");
            _ui.Until(() => _player.Engine.Now.Playing, "avvio");
            for (int i = 0; i < 5; i++)
            {
                _player.Next();
                Thread.Sleep(i * 15); // il motore può essere a qualunque punto dell'apertura
                _player.Previous();
                Assert.Equal("A", _player.Current!.Title);
                Settle();
                Assert.Equal("A", _player.Current!.Title);
                Assert.Same(_player.Queue.Current, _player.Engine.Now.Token);
                Assert.True(_player.IsPlaying);
            }
        }

        [Fact]
        public void Play_e_pausa_si_vedono_subito()
        {
            _player.Play(new[] { T("variabile.flac", "A") }, 0, "Prova");
            Assert.True(_player.IsPlaying);
            Settle();
            _player.Toggle();
            Assert.False(_player.IsPlaying);
            _player.Toggle(); // due tocchi rapidi: si torna ad ascoltare
            Assert.True(_player.IsPlaying);
            Settle();
            Assert.Equal((true, true), (_player.IsPlaying, _player.Engine.Now.Playing));
            _player.Toggle();
            Settle();
            Assert.Equal((false, false), (_player.IsPlaying, _player.Engine.Now.Playing));
        }

        [Fact]
        public void In_pausa_un_file_mancante_si_salta_senza_far_partire_la_musica()
        {
            _player.Play(new[] { T("variabile.flac", "A"), T(@"C:\non\c'e.mp3", "X"), T("variabile.mp3", "B") }, 0, "Prova");
            Settle();
            _player.Pause();
            _player.Next();
            _ui.Until(() => _player.Current!.Title == "B", "si passa oltre");
            Settle();
            Assert.Equal((false, false), (_player.IsPlaying, _player.Engine.Now.Playing));
        }

        [Theory]
        [InlineData(100, false)] // il brano dopo non è ancora in uscita
        [InlineData(450, false)] // lo è già: si toglie
        [InlineData(800, true)]  // è tardi anche per toglierlo: si corregge appena parte
        public void Se_la_coda_cambia_all_ultimo_parte_il_brano_giusto(int milliseconds, bool late)
        {
            using var player = new Player(new AudioEngine(rate => new SilentOutput(rate)), _ui.Post); // in tempo reale: un secondo di musica già in uscita
            var started = new List<string>();
            var heard = new System.Collections.Concurrent.ConcurrentQueue<string>();
            player.TrackChanged += () => started.Add(player.Current?.Title ?? "-");
            player.Engine.Raised += e => { if (e.Kind == AudioEventKind.TrackStarted) heard.Enqueue(((QueueItem)e.Token!).Track.Title); };
            player.Play(new[] { T("parte1.flac", "A"), T("variabile.mp3", "B") }, 0, "Prova");
            _ui.Until(() => player.Engine.Now.Playing, "avvio");
            _ui.Until(() => player.Position.TotalMilliseconds > milliseconds, "attesa");
            player.PlayNext(new[] { T("variabile.flac", "C") });
            _ui.Until(() => player.Current!.Title != "A", "brano dopo", 8); // B dura quindici secondi
            Assert.Equal("C", player.Current!.Title);
            _ui.Until(() => ReferenceEquals(player.Engine.Now.Token, player.Queue.Current) && player.Position.TotalMilliseconds > 100, "si sente C");
            Assert.Equal(new[] { "A", "C" }, started);
            if (!late) Assert.Equal(new[] { "A", "C" }, heard);
            Assert.Equal("B", Assert.Single(player.Queue.Upcoming).Track.Title);
        }

        /// <summary>Aspetta che il motore abbia eseguito tutto e che l'interfaccia lo sappia.</summary>
        private void Settle()
        {
            _ui.Until(() => _player.Engine.IsSettled, "motore in pari");
            Thread.Sleep(30);
            _ui.Drain();
        }

        [Fact]
        public void Due_salti_rapidi_si_sommano_e_chi_ascolta_l_evento_vede_il_punto_nuovo()
        {
            _player.Play(new[] { T("variabile.flac", "A") }, 0, "Prova");
            _ui.Until(() => _player.IsPlaying, "avvio");
            _player.Pause();
            _ui.Until(() => !_player.IsPlaying, "pausa");
            double before = _player.Position.TotalSeconds, told = -1;
            _player.Sought += () => told = _player.Position.TotalSeconds;
            _player.Seek(_player.Position + TimeSpan.FromSeconds(3));
            _player.Seek(_player.Position + TimeSpan.FromSeconds(3));
            Assert.Equal(before + 6, _player.Position.TotalSeconds, 2);
            Assert.Equal(before + 6, told, 2);
        }

        [Fact]
        public void Un_file_mancante_si_salta_e_dopo_tre_di_fila_ci_si_ferma()
        {
            _player.Play(new[] { T(@"C:\non\c'e.mp3", "X"), T("parte1.flac", "A"), T(@"C:\non\c'e.mp3", "Y"), T("parte2.flac", "B") }, 0, "Prova");
            _ui.Until(() => _started.Contains("B") && !_player.IsPlaying, "arriva in fondo");
            Assert.Equal(new[] { "X", "Y" }, _errors);

            _errors.Clear();
            _player.Play(Enumerable.Range(0, 10).Select(i => T(@"C:\non\" + i + ".mp3", "N" + i)).ToList(), 0, "Prova");
            _ui.Until(() => _errors.Count >= 3, "tre errori");
            Thread.Sleep(150);
            _ui.Drain();
            Assert.Equal(3, _errors.Count);
            Assert.False(_player.IsPlaying);
        }

        [Fact]
        public void Ripeti_uno_ricomincia_lo_stesso_brano()
        {
            _player.Queue.Repeat = RepeatMode.One;
            _player.Play(new[] { T("parte1.flac", "A"), T("parte2.flac", "B") }, 0, "Prova");
            _ui.Until(() => { lock (_heard) return _heard.Count > 44100 * 3; }, "tre giri");
            Assert.Equal("A", _player.Current!.Title);
        }

        [Fact]
        public void Una_sessione_ripresa_aspetta_in_pausa_al_punto_giusto()
        {
            _player.Queue.Start(new[] { T("variabile.flac", "A") }, 0, "Prova");
            _player.Resume(TimeSpan.FromSeconds(6));
            Assert.Equal(6, _player.Position.TotalSeconds, 1);
            Assert.False(_player.IsPlaying);
            _player.Toggle();
            _ui.Until(() => _player.IsPlaying && _player.Position.TotalSeconds > 6.1, "riprende");
            Assert.InRange(_player.Position.TotalSeconds, 6, 9);
        }

        [Fact]
        public void Aggiungere_a_una_coda_ferma_la_fa_partire_da_li()
        {
            _player.PlayNext(new[] { T("parte1.flac", "A") });
            _ui.Until(() => _player.IsPlaying, "avvio");
            Assert.Equal("A", _player.Current!.Title);
        }
    }

    public class SessionTests
    {
        [Fact]
        public void La_sessione_conserva_brano_posizione_e_coda()
        {
            using var temp = new TempFolder();
            var queue = new PlayQueue();
            var tracks = Enumerable.Range(0, 5).Select(i => new Track($@"C:\M\{i}.mp3") { Title = i.ToString() }).ToList();
            queue.Start(tracks, 1, "Album");
            queue.Enqueue(new[] { tracks[0] });
            Session.Save(temp.File("s.json"), queue, TimeSpan.FromSeconds(42.5));

            var back = new PlayQueue();
            var session = Session.Read(temp.File("s.json"))!;
            Assert.Equal(new[] { "1", "0", "2", "3", "4" }, session.Paths.Select(Path.GetFileNameWithoutExtension));
            var position = session.Restore(back, path => tracks.Find(t => t.Path == path && t.Title != "3")); // il 3 non c'è più
            Assert.Equal(42.5, position!.Value.TotalSeconds);
            Assert.Equal(("1", "Album"), (back.Current!.Track.Title, back.ContextName));
            Assert.Equal(new[] { "0", "2", "4" }, back.Upcoming.Select(i => i.Track.Title));
            Assert.Null(session.Restore(new PlayQueue(), p => null));
            Assert.Null(Session.Read(temp.File("assente.json")));

            back.Repeat = RepeatMode.All;
            Assert.Equal("0", back.Back()!.Track.Title); // prima di questo, nell'album, c'era lo 0
            Assert.Equal(new[] { "0", "1", "2", "4", "0", "1" }, Enumerable.Range(0, 6).Select(_ => back.Advance(true)!.Track.Title).ToList()); // quello aggiunto a mano, poi l'album; e il giro dopo è tutto l'album
        }

        private static PlayQueue Reopen(PlayQueue queue, List<Track> tracks)
        {
            using var temp = new TempFolder();
            Session.Save(temp.File("s.json"), queue, TimeSpan.Zero);
            var back = new PlayQueue { Shuffle = queue.Shuffle, Repeat = queue.Repeat };
            Session.Read(temp.File("s.json"))!.Restore(back, path => tracks.Find(t => t.Path == path));
            return back;
        }

        [Fact]
        public void Anche_dopo_la_riapertura_togliendo_il_casuale_torna_l_ordine_dell_album()
        {
            var tracks = Enumerable.Range(0, 30).Select(i => new Track($@"C:\M\{i}.mp3") { Title = i.ToString() }).ToList();
            var queue = new PlayQueue { Shuffle = true };
            queue.Start(tracks, 12, "Album");
            queue.Advance(true);
            var back = Reopen(queue, tracks);
            Assert.Equal(queue.Upcoming.Select(i => i.Track), back.Upcoming.Select(i => i.Track));
            back.Shuffle = false;
            Assert.Equal(tracks.Skip(tracks.IndexOf(back.Current!.Track) + 1), back.Upcoming.Select(i => i.Track));
        }

        [Fact]
        public void Un_brano_aggiunto_a_mano_non_entra_nell_album_che_si_stava_ascoltando()
        {
            var tracks = Enumerable.Range(0, 5).Select(i => new Track($@"C:\M\{i}.mp3") { Title = i.ToString() }).ToList();
            var queue = new PlayQueue { Repeat = RepeatMode.All };
            queue.Start(tracks.Take(3).ToList(), 0, "Album");
            queue.Enqueue(new[] { tracks[4] });
            queue.Advance(true);
            var back = Reopen(queue, tracks);
            Assert.Equal("4", back.Current!.Track.Title);
            Assert.Equal(new[] { "1", "2", "0", "1", "2" }, Enumerable.Range(0, 5).Select(_ => back.Advance(true)!.Track.Title).ToList());
        }

        [Fact]
        public void Di_una_coda_enorme_si_conserva_la_parte_vicina()
        {
            var tracks = Enumerable.Range(0, 3000).Select(i => new Track($@"C:\M\{i}.mp3") { Title = i.ToString() }).ToList();
            var queue = new PlayQueue();
            queue.Start(tracks, 1500, "Tutti i brani");
            var back = Reopen(queue, tracks);
            Assert.Equal("1501", back.Upcoming[0].Track.Title);
            Assert.InRange(back.Upcoming.Count, 800, 1000);
            Assert.Equal("1499", back.Back()!.Track.Title);
        }
    }
}
