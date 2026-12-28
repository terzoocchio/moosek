using System;
using System.Runtime.InteropServices;

namespace Moosek.Audio
{
    /// <summary>Dove finiscono i campioni. Separata dal motore per poterlo provare senza scheda audio.</summary>
    internal interface IAudioOutput : IDisposable
    {
        int SampleRate { get; }
        int BufferFrames { get; }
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

    /// <summary>
    /// Uscita sul dispositivo predefinito, in condivisione con gli altri programmi. Il buffer lungo permette al motore
    /// di svegliarsi poche volte al secondo; volume e pausa agiscono a valle, quindi restano immediati.
    /// </summary>
    internal sealed class WasapiOutput : IAudioOutput
    {
        private const int BufferMilliseconds = 1000;
        private const int AutoConvert = unchecked((int)0x80000000);
        private const int GoodConversion = 0x08000000;

        private readonly IAudioClient _client;
        private readonly IAudioRenderClient _render;
        private readonly IAudioStreamVolume _volume;
        private readonly float[] _gains;

        public int SampleRate { get; }
        public int BufferFrames { get; }
        public string DeviceId { get; }

        public WasapiOutput(int sampleRate)
        {
            SampleRate = sampleRate;
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            IMMDevice? device = null;
            try
            {
                Check(enumerator.GetDefaultAudioEndpoint(0, 1, out device));
                Check(device.GetId(out string id));
                DeviceId = id;
                var clientId = typeof(IAudioClient).GUID;
                Check(device.Activate(ref clientId, 23, IntPtr.Zero, out object client));
                _client = (IAudioClient)client;
            }
            finally
            {
                MediaFoundation.Release(device);
                MediaFoundation.Release(enumerator);
            }

            var format = new WaveFormat
            {
                Tag = 3, Channels = 2, SampleRate = sampleRate, BytesPerSecond = sampleRate * 8, BlockAlign = 8, Bits = 32
            };
            Check(_client.Initialize(0, AutoConvert | GoodConversion, BufferMilliseconds * 10000L, 0, ref format, IntPtr.Zero));
            Check(_client.GetBufferSize(out int frames));
            BufferFrames = frames;
            var renderId = typeof(IAudioRenderClient).GUID;
            Check(_client.GetService(ref renderId, out object render));
            _render = (IAudioRenderClient)render;
            var volumeId = typeof(IAudioStreamVolume).GUID;
            Check(_client.GetService(ref volumeId, out object volume));
            _volume = (IAudioStreamVolume)volume;
            Check(_volume.GetChannelCount(out int channels));
            _gains = new float[channels];
        }

        public int QueuedFrames
        {
            get
            {
                Check(_client.GetCurrentPadding(out int padding));
                return padding;
            }
        }

        public void Write(float[] stereo, int frames)
        {
            if (frames == 0) return;
            Check(_render.GetBuffer(frames, out IntPtr data));
            Marshal.Copy(stereo, 0, data, frames * 2);
            Check(_render.ReleaseBuffer(frames, 0));
        }

        public void Start() => Check(_client.Start());
        public void Stop() => Check(_client.Stop());
        public void Clear() => Check(_client.Reset());

        public void SetGain(float gain)
        {
            for (int i = 0; i < _gains.Length; i++) _gains[i] = gain;
            Check(_volume.SetAllVolumes(_gains.Length, _gains));
        }

        public void Dispose()
        {
            _client.Stop();
            MediaFoundation.Release(_volume);
            MediaFoundation.Release(_render);
            MediaFoundation.Release(_client);
        }

        private static void Check(int hresult)
        {
            if (hresult < 0) throw new AudioDeviceException(hresult);
        }
    }

    /// <summary>Avvisa quando cambia l'uscita predefinita o quando un dispositivo sparisce. Le chiamate arrivano da thread di sistema.</summary>
    internal sealed class AudioDeviceWatcher : IMMNotificationClient, IDisposable
    {
        private readonly IMMDeviceEnumerator _enumerator;
        private readonly Action<string> _defaultChanged;
        private readonly Action<string> _removed;

        public AudioDeviceWatcher(Action<string> defaultChanged, Action<string> removed)
        {
            _defaultChanged = defaultChanged;
            _removed = removed;
            _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            _enumerator.RegisterEndpointNotificationCallback(this);
        }

        void IMMNotificationClient.OnDeviceStateChanged(string id, int state) { if (state != 1) _removed(id); }
        void IMMNotificationClient.OnDeviceAdded(string id) { }
        void IMMNotificationClient.OnDeviceRemoved(string id) => _removed(id);
        void IMMNotificationClient.OnDefaultDeviceChanged(int flow, int role, string? id) { if (flow == 0 && role == 1 && id != null) _defaultChanged(id); }
        void IMMNotificationClient.OnPropertyValueChanged(string id, PropertyKey key) { }

        public void Dispose()
        {
            _enumerator.UnregisterEndpointNotificationCallback(this);
            MediaFoundation.Release(_enumerator);
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    internal struct WaveFormat
    {
        public short Tag;
        public short Channels;
        public int SampleRate;
        public int BytesPerSecond;
        public short BlockAlign;
        public short Bits;
        public short ExtraSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PropertyKey
    {
        public Guid Format;
        public int Id;
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    internal class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints();
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        void GetDevice();
        [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        [PreserveSig] int Activate([In] ref Guid id, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        void OpenPropertyStore();
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMNotificationClient
    {
        void OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string id, int state);
        void OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string id);
        void OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string id);
        void OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string? id);
        void OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string id, PropertyKey key);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, int flags, long bufferDuration, long periodicity, [In] ref WaveFormat format, IntPtr session);
        [PreserveSig] int GetBufferSize(out int frames);
        void GetStreamLatency();
        [PreserveSig] int GetCurrentPadding(out int frames);
        void IsFormatSupported(); void GetMixFormat(); void GetDevicePeriod();
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        void SetEventHandle();
        [PreserveSig] int GetService([In] ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioRenderClient
    {
        [PreserveSig] int GetBuffer(int frames, out IntPtr data);
        [PreserveSig] int ReleaseBuffer(int frames, int flags);
    }

    [ComImport, Guid("93014887-242D-4068-8A15-CF5E93B90FE3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioStreamVolume
    {
        [PreserveSig] int GetChannelCount(out int count);
        void SetChannelVolume(); void GetChannelVolume();
        [PreserveSig] int SetAllVolumes(int count, [In, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] float[] volumes);
    }
}
