using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace Moosek.Audio
{
    /// <summary>
    /// L'uscita audio del Mac. Un secondo di musica sta già in mano a macOS, quindi il motore si sveglia poche volte al
    /// secondo; volume e pausa agiscono a valle e sono immediati.
    /// </summary>
    internal sealed unsafe class QueueOutput : IAudioOutput
    {
        private const int PieceMilliseconds = 20;
        private readonly object _gate = new object();
        private readonly Stack<IntPtr> _free = new Stack<IntPtr>();
        private readonly int _piece; // istanti in ogni pezzo
        private IntPtr _queue;
        private GCHandle _self;
        private int _queued;

        public int SampleRate { get; }
        public int BufferFrames { get; }
        public string DeviceId { get; }

        /// <param name="sampleRate">La frequenza dei campioni che arriveranno.</param>
        /// <param name="chosen">L'uscita scelta. Se è vuota o non è collegata, quella predefinita.</param>
        public QueueOutput(int sampleRate, string chosen)
        {
            SampleRate = sampleRate;
            BufferFrames = sampleRate;
            _piece = sampleRate * PieceMilliseconds / 1000;
            bool own = chosen.Length > 0 && AudioDevices.List().Exists(d => d.Id == chosen);
            DeviceId = own ? chosen : AudioDevices.Default();
            if (DeviceId.Length == 0) throw new AudioDeviceException(0);
            var format = new StreamFormat { SampleRate = sampleRate, Format = 0x6C70636D, Flags = 1 | 8, BytesPerPacket = 8, FramesPerPacket = 1, BytesPerFrame = 8, Channels = 2, Bits = 32 };
            _self = GCHandle.Alloc(this);
            try
            {
                Check(AudioQueueNewOutput(ref format, &Returned, GCHandle.ToIntPtr(_self), IntPtr.Zero, IntPtr.Zero, 0, out _queue));
                if (!own) return; // senza indicarne una, la coda segue da sé quella predefinita
                IntPtr id = Mac.ObjC.Text(chosen);
                int status = AudioQueueSetProperty(_queue, 0x61716364, ref id, IntPtr.Size); // 'aqcd'
                Mac.ObjC.CFRelease(id);
                Check(status);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public int QueuedFrames => Volatile.Read(ref _queued);

        public void Write(float[] stereo, int frames)
        {
            for (int done = 0; done < frames;)
            {
                int n = Math.Min(_piece, frames - done);
                IntPtr buffer;
                lock (_gate) buffer = _free.Count > 0 ? _free.Pop() : IntPtr.Zero;
                if (buffer == IntPtr.Zero) Check(AudioQueueAllocateBuffer(_queue, _piece * 8, out buffer));
                var piece = (Buffer*)buffer;
                Marshal.Copy(stereo, done * 2, (IntPtr)piece->Data, n * 2);
                piece->Bytes = n * 8;
                Interlocked.Add(ref _queued, n);
                int status = AudioQueueEnqueueBuffer(_queue, buffer, 0, IntPtr.Zero);
                if (status != 0)
                {
                    Interlocked.Add(ref _queued, -n);
                    lock (_gate) _free.Push(buffer);
                    Check(status);
                }
                done += n;
            }
        }

        /// <summary>macOS ha finito con un pezzo. Arriva da un suo thread.</summary>
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        private static void Returned(IntPtr owner, IntPtr queue, IntPtr buffer)
        {
            if (!(GCHandle.FromIntPtr(owner).Target is QueueOutput output)) return;
            Interlocked.Add(ref output._queued, -(((Buffer*)buffer)->Bytes / 8));
            lock (output._gate) output._free.Push(buffer);
        }

        public void Start() => Check(AudioQueueStart(_queue, IntPtr.Zero));
        public void Stop() => Check(AudioQueuePause(_queue));
        public void Clear() => Check(AudioQueueStop(_queue, 1)); // restituisce tutti i pezzi prima di tornare
        public void SetGain(float gain) => Check(AudioQueueSetParameter(_queue, 1, gain));

        public void Dispose()
        {
            if (_queue != IntPtr.Zero)
            {
                AudioQueueStop(_queue, 1);
                AudioQueueDispose(_queue, 1);
                _queue = IntPtr.Zero;
            }
            if (_self.IsAllocated) _self.Free();
        }

        private static void Check(int status) { if (status != 0) throw new AudioDeviceException(status); }

        [StructLayout(LayoutKind.Sequential)]
        private struct Buffer { public int Capacity; public void* Data; public int Bytes; }

        private const string Toolbox = "/System/Library/Frameworks/AudioToolbox.framework/AudioToolbox";
        [DllImport(Toolbox)] private static extern int AudioQueueNewOutput(ref StreamFormat format, delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, void> returned, IntPtr owner, IntPtr loop, IntPtr mode, uint flags, out IntPtr queue);
        [DllImport(Toolbox)] private static extern int AudioQueueAllocateBuffer(IntPtr queue, int bytes, out IntPtr buffer);
        [DllImport(Toolbox)] private static extern int AudioQueueEnqueueBuffer(IntPtr queue, IntPtr buffer, int packets, IntPtr descriptions);
        [DllImport(Toolbox)] private static extern int AudioQueueStart(IntPtr queue, IntPtr time);
        [DllImport(Toolbox)] private static extern int AudioQueuePause(IntPtr queue);
        [DllImport(Toolbox)] private static extern int AudioQueueStop(IntPtr queue, byte now);
        [DllImport(Toolbox)] private static extern int AudioQueueDispose(IntPtr queue, byte now);
        [DllImport(Toolbox)] private static extern int AudioQueueSetParameter(IntPtr queue, uint parameter, float value);
        [DllImport(Toolbox)] private static extern int AudioQueueSetProperty(IntPtr queue, uint property, ref IntPtr value, int size);
    }

    internal static unsafe class AudioDevices
    {
        internal const uint Everything = 1, Global = 0x676C6F62, Output = 0x6F757470, All = 0x64657623, DefaultOutput = 0x644F7574; // 'glob', 'outp', 'dev#', 'dOut'

        [StructLayout(LayoutKind.Sequential)]
        internal struct Address { public uint Selector, Scope, Element; public Address(uint selector, uint scope = Global) { Selector = selector; Scope = scope; Element = 0; } }

        /// <summary>Le uscite collegate in questo momento, in ordine di nome.</summary>
        public static List<AudioDevice> List()
        {
            var found = new List<AudioDevice>();
            var all = new Address(All);
            if (AudioObjectGetPropertyDataSize(Everything, ref all, 0, IntPtr.Zero, out int size) != 0 || size < 4) return found;
            var ids = new uint[size / 4];
            fixed (uint* data = ids) if (AudioObjectGetPropertyData(Everything, ref all, 0, IntPtr.Zero, ref size, data) != 0) return found;
            foreach (uint id in ids.Take(size / 4))
            {
                var streams = new Address(0x73746D23, Output); // 'stm#': un microfono non ne ha
                if (AudioObjectGetPropertyDataSize(id, ref streams, 0, IntPtr.Zero, out int outputs) != 0 || outputs == 0) continue;
                string key = Text(id, 0x75696420), name = Text(id, 0x6C6E616D); // 'uid ', 'lnam'
                if (key.Length > 0) found.Add(new AudioDevice(key, name.Length > 0 ? name : "Uscita audio"));
            }
            return found.OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>L'uscita predefinita; vuoto se non ce n'è nessuna.</summary>
        public static string Default()
        {
            var address = new Address(DefaultOutput);
            uint id = 0;
            int size = 4;
            return AudioObjectGetPropertyData(Everything, ref address, 0, IntPtr.Zero, ref size, &id) == 0 && id != 0 ? Text(id, 0x75696420) : "";
        }

        private static string Text(uint id, uint what)
        {
            var address = new Address(what);
            IntPtr text = IntPtr.Zero;
            int size = IntPtr.Size;
            if (AudioObjectGetPropertyData(id, ref address, 0, IntPtr.Zero, ref size, &text) != 0 || text == IntPtr.Zero) return "";
            string found = Mac.ObjC.Text(text);
            Mac.ObjC.CFRelease(text);
            return found;
        }

        private const string CoreAudio = "/System/Library/Frameworks/CoreAudio.framework/CoreAudio";
        [DllImport(CoreAudio)] private static extern int AudioObjectGetPropertyDataSize(uint id, ref Address address, int qualifier, IntPtr data, out int size);
        [DllImport(CoreAudio)] private static extern int AudioObjectGetPropertyData(uint id, ref Address address, int qualifier, IntPtr data, ref int size, void* value);
        [DllImport(CoreAudio)] internal static extern int AudioObjectAddPropertyListener(uint id, ref Address address, delegate* unmanaged[Cdecl]<uint, uint, IntPtr, IntPtr, int> changed, IntPtr owner);
        [DllImport(CoreAudio)] internal static extern int AudioObjectRemovePropertyListener(uint id, ref Address address, delegate* unmanaged[Cdecl]<uint, uint, IntPtr, IntPtr, int> changed, IntPtr owner);
    }

    /// <summary>Avvisa quando cambia l'uscita predefinita o quando un dispositivo si collega o sparisce.</summary>
    internal sealed unsafe class AudioDeviceWatcher : IDisposable
    {
        private readonly object _gate = new object();
        private readonly Action<string> _defaultChanged;
        private readonly Action<string, bool> _changed;
        private readonly IntPtr _owner;
        private List<string> _known;
        private string _default;
        private volatile bool _stopped;

        /// <param name="defaultChanged">La nuova uscita predefinita.</param>
        /// <param name="changed">Un'uscita, e se adesso si può usare.</param>
        public AudioDeviceWatcher(Action<string> defaultChanged, Action<string, bool> changed)
        {
            _defaultChanged = defaultChanged;
            _changed = changed;
            _known = AudioDevices.List().Select(d => d.Id).ToList();
            _default = AudioDevices.Default();
            _owner = GCHandle.ToIntPtr(GCHandle.Alloc(this, GCHandleType.Weak)); // resta: un avviso può essere già in viaggio quando si chiude
            foreach (uint what in new[] { AudioDevices.All, AudioDevices.DefaultOutput })
            {
                var address = new AudioDevices.Address(what);
                AudioDevices.AudioObjectAddPropertyListener(AudioDevices.Everything, ref address, &Heard, _owner);
            }
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        private static int Heard(uint id, uint count, IntPtr addresses, IntPtr owner)
        {
            if (GCHandle.FromIntPtr(owner).Target is AudioDeviceWatcher watcher && !watcher._stopped) ThreadPool.QueueUserWorkItem(_ => watcher.Look());
            return 0;
        }

        /// <summary>Prima chi se n'è andato: se erano le cuffie in uso la musica si ferma, e non passa agli altoparlanti.</summary>
        private void Look()
        {
            lock (_gate)
            {
                if (_stopped) return;
                var now = AudioDevices.List().Select(d => d.Id).ToList();
                var before = _known;
                _known = now;
                foreach (string gone in before.Except(now)) _changed(gone, false);
                foreach (string back in now.Except(before)) _changed(back, true);
                string chosen = AudioDevices.Default();
                if (chosen == _default) return;
                _default = chosen;
                if (chosen.Length > 0) _defaultChanged(chosen);
            }
        }

        public void Dispose()
        {
            _stopped = true;
            foreach (uint what in new[] { AudioDevices.All, AudioDevices.DefaultOutput })
            {
                var address = new AudioDevices.Address(what);
                AudioDevices.AudioObjectRemovePropertyListener(AudioDevices.Everything, ref address, &Heard, _owner);
            }
        }
    }
}
