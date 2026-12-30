using System;

namespace Moosek.Audio
{
    /// <summary>Trattiene i picchi che distorcerebbero. Il blocco si conosce tutto, quindi si comincia a scendere un po' prima senza ritardare la musica.</summary>
    internal sealed class Limiter
    {
        private const float Ceiling = 0.985f;       // un soffio sotto il massimo
        private readonly float _release;
        private float[] _gains = new float[0];
        private float _held = 1;                    // quanto sta trattenendo

        public Limiter(int sampleRate) => _release = (float)(1 - Math.Exp(-1 / (0.15 * sampleRate))); // torna su in un decimo e mezzo di secondo

        /// <summary>Non sta trattenendo niente: si può smettere di usarlo senza che si senta.</summary>
        public bool IsIdle => _held > 0.9999f;

        public void Run(float[] stereo, int frames)
        {
            float top = 0;
            for (int i = 0; i < frames * 2; i++) top = Math.Max(top, Math.Abs(stereo[i]));
            if (top <= Ceiling && IsIdle) { _held = 1; return; }

            if (_gains.Length < frames) _gains = new float[frames];
            float held = _held;
            for (int i = 0; i < frames; i++)
            {
                float peak = Math.Max(Math.Abs(stereo[i * 2]), Math.Abs(stereo[i * 2 + 1])), needed = peak > Ceiling ? Ceiling / peak : 1;
                held = Math.Min(needed, held + (1 - held) * _release);
                _gains[i] = held;
            }
            _held = held;
            const float attack = 1 / 128f; // tre millesimi di secondo, all'indietro
            float ahead = 1;
            for (int i = frames - 1; i >= 0; i--)
            {
                ahead = Math.Min(_gains[i], ahead + attack);
                stereo[i * 2] *= ahead;
                stereo[i * 2 + 1] *= ahead;
            }
        }
    }
}
