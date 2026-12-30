using System;

namespace Moosek.Audio
{
    /// <summary>Dove finiscono i campioni. Separata dal motore per poterlo provare senza scheda audio.</summary>
    internal interface IAudioOutput : IDisposable
    {
        int SampleRate { get; }
        int BufferFrames { get; }
        /// <summary>Come la chiama Windows.</summary>
        string DeviceId { get; }
        /// <summary>Campioni consegnati ma non ancora ascoltati.</summary>
        int QueuedFrames { get; }
        void Write(float[] stereo, int frames);
        void Start();
        /// <summary>Ferma senza perdere ciò che è in attesa.</summary>
        void Stop();
        /// <summary>Butta ciò che è in attesa. Solo da fermo.</summary>
        void Clear();
        void SetGain(float gain);
    }

    /// <summary>Non c'è un'uscita audio, oppure è appena stata scollegata.</summary>
    internal sealed class AudioDeviceException : Exception
    {
        public AudioDeviceException(int hresult) : base("Nessuna uscita audio disponibile.") => HResult = hresult;
    }

    /// <summary>Un'uscita audio del computer: gli altoparlanti, un paio di cuffie, un DAC.</summary>
    internal sealed class AudioDevice
    {
        public string Id { get; }
        /// <summary>Il nome che si legge anche nelle impostazioni di Windows.</summary>
        public string Name { get; }
        public AudioDevice(string id, string name) { Id = id; Name = name; }
    }
}
