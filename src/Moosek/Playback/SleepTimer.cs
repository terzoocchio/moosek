using System;
using System.Threading;

namespace Moosek.Playback
{
    /// <summary>
    /// Ferma la musica per chi si addormenta: dopo un certo tempo, abbassandola poco alla volta, oppure alla fine del brano o
    /// dell'album. Si usa dal thread dell'interfaccia.
    /// </summary>
    internal sealed class SleepTimer : IDisposable
    {
        private readonly Player _player;
        private readonly Action<Action> _post;
        private readonly Func<DateTime> _now;
        private readonly TimeSpan _fade;
        private readonly Timer _timer;
        private DateTime? _end;
        private bool _fading, _disposed;

        /// <param name="player">Chi suona.</param>
        /// <param name="post">Esegue un'azione nel thread dell'interfaccia.</param>
        /// <param name="now">L'ora; nelle prove una finta.</param>
        /// <param name="fade">Quanto ci mette ad abbassarsi.</param>
        public SleepTimer(Player player, Action<Action> post, Func<DateTime>? now = null, TimeSpan? fade = null)
        {
            _player = player;
            _post = post;
            _now = now ?? (() => DateTime.UtcNow);
            _fade = fade ?? TimeSpan.FromSeconds(12);
            _timer = new Timer(_ => _post(Tick));
            player.Stopped += Cancel; // si è arrivati al punto voluto, oppure la musica è finita prima
        }

        public bool IsOn => _end != null || _player.StopAt != StopPoint.Never;
        /// <summary>I minuti che mancano, arrotondati per eccesso. Zero se non si aspetta un'ora.</summary>
        public int MinutesLeft => _end is DateTime end ? Math.Max(1, (int)Math.Ceiling((end - _now()).TotalMinutes)) : 0;

        /// <summary>È partito, si è fermato, o è passato un altro minuto.</summary>
        public event Action? Changed;

        public void Start(TimeSpan after)
        {
            Reset();
            _end = _now() + after;
            Wait();
            Changed?.Invoke();
        }

        public void StopAt(StopPoint point)
        {
            Reset();
            _player.StopAt = point;
            Changed?.Invoke();
        }

        public void Cancel()
        {
            Reset();
            Changed?.Invoke();
        }

        private void Reset()
        {
            _end = null;
            _timer.Change(Timeout.Infinite, Timeout.Infinite);
            if (_fading) _player.Engine.Dim(1);
            _fading = false;
            _player.StopAt = StopPoint.Never;
        }

        private void Wait()
        {
            var left = _end!.Value - _now();
            // Finché manca molto ci si sveglia una volta al minuto, per aggiornare il numero; poi venti volte al secondo, per abbassare il volume.
            double wait = left <= _fade ? 50 : Math.Min((left - _fade).TotalMilliseconds, left.TotalMilliseconds % 60000 + 5);
            _timer.Change((int)Math.Max(1, wait), Timeout.Infinite);
        }

        private void Tick()
        {
            if (_disposed || !(_end is DateTime end)) return;
            var left = end - _now();
            if (left > TimeSpan.Zero && _player.IsPlaying)
            {
                if (left <= _fade)
                {
                    _fading = true;
                    double part = left.TotalMilliseconds / _fade.TotalMilliseconds;
                    _player.Engine.Dim((float)(part * part)); // come se una mano portasse il volume a zero
                }
                else Changed?.Invoke();
                Wait();
                return;
            }
            if (left > _fade) { Changed?.Invoke(); Wait(); return; } // in pausa il tempo passa lo stesso
            _player.Pause();
            Cancel(); // dopo la pausa: così il volume torna quello di prima quando non si sente più nulla
        }

        public void Dispose()
        {
            _disposed = true;
            _timer.Dispose();
        }
    }
}
