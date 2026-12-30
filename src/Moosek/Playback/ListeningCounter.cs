using System;
using System.Runtime.InteropServices;
using Moosek.Library;

namespace Moosek.Playback
{
    /// <summary>
    /// Decide quando un brano si può dire ascoltato: ne deve essere suonata almeno metà, o quattro minuti se è lungo. Conta il
    /// tempo passato ad ascoltare, non il punto raggiunto: saltare alla fine non vale.
    /// </summary>
    internal sealed class ListeningCounter
    {
        private const double Enough = 240, Least = 10;
        private readonly Player _player;
        private readonly Action<Track, int> _heard;
        private readonly Func<double> _now;
        private Track? _track;
        private double _seconds;
        private double? _since;

        /// <param name="player">Chi suona.</param>
        /// <param name="heard">Riceve il brano e quante volte lo si è sentito di fila.</param>
        /// <param name="now">Un orologio in secondi; nelle prove uno finto.</param>
        public ListeningCounter(Player player, Action<Track, int> heard, Func<double>? now = null)
        {
            _player = player;
            _heard = heard;
            _now = now ?? TimeAwake;
            player.StateChanged += Update; // arriva anche quando cambia il brano
        }

        /// <summary>I secondi da quando il computer è acceso, senza quelli in cui ha dormito: chi lo chiude mentre suona non ascolta tutta la notte.</summary>
#if MAC
        internal static double TimeAwake() => clock_gettime_nsec_np(8) / 1e9; // CLOCK_UPTIME_RAW

        [DllImport("libSystem.dylib")]
        private static extern ulong clock_gettime_nsec_np(int clock);
#else
        internal static double TimeAwake() => QueryUnbiasedInterruptTime(out ulong time) ? time / 1e7 : 0;

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool QueryUnbiasedInterruptTime(out ulong time);
#endif

        private void Update()
        {
            if (_player.Current != _track)
            {
                Close();
                _track = _player.Current;
            }
            if (_player.IsPlaying == _since.HasValue) return;
            if (_since is double since) _seconds += _now() - since;
            _since = _player.IsPlaying ? _now() : (double?)null;
        }

        /// <summary>Tira le somme su ciò che si è sentito fin qui.</summary>
        public void Close()
        {
            double seconds = _seconds + (_since is double since ? _now() - since : 0);
            _seconds = 0;
            if (_since != null) _since = _now();
            if (_track == null) return;
            double length = _track.Duration.TotalSeconds;
            if (seconds < Math.Max(Least, length > 0 ? Math.Min(Enough, length / 2) : Enough)) return;
            _heard(_track, length > 0 ? Math.Max(1, (int)Math.Round(seconds / length)) : 1);
        }
    }
}
