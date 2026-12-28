using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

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

    /// <summary>
    /// Uscita in condivisione con gli altri programmi. Il buffer lungo permette al motore di svegliarsi poche volte al
    /// secondo; volume e pausa agiscono a valle, quindi restano immediati.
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

        /// <param name="sampleRate">La frequenza dei campioni che arriveranno.</param>
        /// <param name="chosen">L'uscita scelta. Se è vuota o non è collegata, quella predefinita di Windows.</param>
        public WasapiOutput(int sampleRate, string chosen)
        {
            SampleRate = sampleRate;
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            IMMDevice? device = null;
            try
            {
                if (chosen.Length > 0 && enumerator.GetDevice(chosen, out device) >= 0 && (device.GetState(out int state) < 0 || state != AudioDevices.Active))
                {
                    MediaFoundation.Release(device);
                    device = null;
                }
                if (device == null) Check(enumerator.GetDefaultAudioEndpoint(0, 1, out device));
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

    /// <summary>Un'uscita audio del computer: gli altoparlanti, un paio di cuffie, un DAC.</summary>
    internal sealed class AudioDevice
    {
        public string Id { get; }
        /// <summary>Il nome che si legge anche nelle impostazioni di Windows.</summary>
        public string Name { get; }
        public AudioDevice(string id, string name) { Id = id; Name = name; }
    }

    internal static class AudioDevices
    {
        public const int Active = 1;
        private static readonly PropertyKey FriendlyName = new PropertyKey { Format = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 14 };

        /// <summary>Le uscite collegate in questo momento, in ordine di nome.</summary>
        public static List<AudioDevice> List()
        {
            var found = new List<AudioDevice>();
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            IMMDeviceCollection? devices = null;
            try
            {
                if (enumerator.EnumAudioEndpoints(0, Active, out devices) < 0 || devices.GetCount(out int count) < 0) return found;
                for (int i = 0; i < count; i++)
                {
                    if (devices.Item(i, out var device) < 0) continue;
                    if (device.GetId(out string id) >= 0) found.Add(new AudioDevice(id, NameOf(device)));
                    MediaFoundation.Release(device);
                }
            }
            finally
            {
                MediaFoundation.Release(devices);
                MediaFoundation.Release(enumerator);
            }
            return found.OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private static string NameOf(IMMDevice device)
        {
            if (device.OpenPropertyStore(0, out var properties) < 0) return "Uscita audio";
            var key = FriendlyName;
            string? name = null;
            if (properties.GetValue(ref key, out var value) >= 0)
            {
                if (value.Type == PropVariant.VtText) name = Marshal.PtrToStringUni(value.Pointer);
                PropVariantClear(ref value);
            }
            MediaFoundation.Release(properties);
            return string.IsNullOrWhiteSpace(name) ? "Uscita audio" : name!;
        }

        [DllImport("ole32.dll", ExactSpelling = true)] private static extern int PropVariantClear(ref PropVariant value);
    }

    /// <summary>Avvisa quando cambia l'uscita predefinita o quando un dispositivo si collega o sparisce. Le chiamate arrivano da thread di sistema.</summary>
    internal sealed class AudioDeviceWatcher : IMMNotificationClient, IDisposable
    {
        private readonly IMMDeviceEnumerator _enumerator;
        private readonly Action<string> _defaultChanged;
        private readonly Action<string, bool> _changed;

        /// <param name="defaultChanged">La nuova uscita predefinita.</param>
        /// <param name="changed">Un'uscita, e se adesso si può usare.</param>
        public AudioDeviceWatcher(Action<string> defaultChanged, Action<string, bool> changed)
        {
            _defaultChanged = defaultChanged;
            _changed = changed;
            _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            _enumerator.RegisterEndpointNotificationCallback(this);
        }

        void IMMNotificationClient.OnDeviceStateChanged(string id, int state) => _changed(id, state == AudioDevices.Active);
        void IMMNotificationClient.OnDeviceAdded(string id) { }
        void IMMNotificationClient.OnDeviceRemoved(string id) => _changed(id, false);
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
        [PreserveSig] int EnumAudioEndpoints(int flow, int states, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        [PreserveSig] int Activate([In] ref Guid id, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore properties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item(int index, out IMMDevice device);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPropertyStore
    {
        void GetCount(); void GetAt();
        [PreserveSig] int GetValue([In] ref PropertyKey key, out PropVariant value);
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
