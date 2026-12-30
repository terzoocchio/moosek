using System;
#if MAC
using SystemDecoder = Moosek.Audio.CoreAudioDecoder;
#else
using SystemDecoder = Moosek.Audio.WindowsDecoder;
#endif

namespace Moosek.Audio
{
    /// <summary>Il file non è audio, è danneggiato, oppure manca il codec.</summary>
    internal class AudioFormatException : Exception
    {
        public AudioFormatException(string message, int hresult = 0) : base(message) => HResult = hresult;
    }

    /// <summary>Per leggere questo formato serve FFmpeg, che su questo PC non c'è.</summary>
    internal sealed class FfmpegMissingException : AudioFormatException
    {
        public FfmpegMissingException() : base("Per questo formato serve FFmpeg.") { }
    }

    /// <summary>Trasforma un file audio in campioni stereo a virgola mobile.</summary>
    internal abstract class AudioDecoder : IDisposable
    {
        public const int Channels = 2;

        public abstract int SampleRate { get; }
        public abstract TimeSpan Duration { get; }
        /// <summary>Falso se la durata è una stima, fatta dal peso del file: il brano può essere più lungo.</summary>
        public abstract bool KnowsLength { get; }

        /// <summary>Riempie il buffer. Restituisce quanti valori ha scritto (due per ogni istante); zero a fine brano.</summary>
        public abstract int Read(float[] buffer, int offset, int count);
        public abstract void Seek(TimeSpan position);
        public abstract void Dispose();

        /// <summary>Lascia libero il file, che sta per essere sostituito. La lettura riprende da sola dallo stesso punto.</summary>
        public virtual void Release() { }

        /// <summary>Il file ha un altro nome: i prossimi salti lo cercheranno lì.</summary>
        public virtual void Moved(string path) { }

        /// <summary>
        /// Apre qualunque formato: i più comuni con i codec del sistema, tutto il resto con FFmpeg.
        /// FFmpeg è anche la seconda possibilità per un file comune che il sistema non riesce a leggere.
        /// </summary>
        public static AudioDecoder Open(string path)
        {
            if (!AudioFormats.PlayedBySystem(path)) return new FfmpegDecoder(path);
            try { return new SystemDecoder(path); }
            catch (AudioFormatException) when (Ffmpeg.IsAvailable)
            {
                return new FfmpegDecoder(path);
            }
        }
    }
}
