using System;
using System.IO;
using System.Runtime.InteropServices;
using StreamStat = System.Runtime.InteropServices.ComTypes.STATSTG;
using Microsoft.Win32.SafeHandles;

namespace Moosek.Audio
{
    /// <summary>
    /// File in sola lettura offerto a Media Foundation come IStream. È aperto permettendo ad altri di scriverlo,
    /// spostarlo o sostituirlo: così si possono modificare i tag del brano in ascolto senza fermarlo.
    /// </summary>
    internal sealed class ManagedStream : INativeStream, IDisposable
    {
        private const int Ok = 0;
        private const int NotImplemented = unchecked((int)0x80004001);
        private const int AccessDenied = unchecked((int)0x80030005);
        private const int ReadFault = unchecked((int)0x8003001E);

        private readonly object _gate = new object();
        private readonly SafeFileHandle _handle;
        private readonly byte[] _prefix;
        private readonly long _start;
        private readonly long _length;
        private long _position;

        /// <param name="start">Primo byte del file da mostrare.</param>
        /// <param name="prefix">Byte da mostrare prima di quelli del file.</param>
        public ManagedStream(string path, long start = 0, byte[]? prefix = null)
        {
            _start = start;
            _prefix = prefix ?? Array.Empty<byte>();
            const FileShare share = FileShare.ReadWrite | FileShare.Delete;
            _handle = CreateFile(path, 0x80000000, share, IntPtr.Zero, FileMode.Open, 0x08000000 /* lettura sequenziale */, IntPtr.Zero);
            if (_handle.IsInvalid)
                throw new IOException("Il file non si apre.", Marshal.GetHRForLastWin32Error());
            if (!GetFileSizeEx(_handle, out long size))
                throw new IOException("Il file non si legge.", Marshal.GetHRForLastWin32Error());
            _length = _prefix.Length + Math.Max(0, size - start);
        }

        public int Read(IntPtr buffer, int count, IntPtr read)
        {
            lock (_gate)
            {
                if (_handle.IsClosed) return ReadFault;
                int total = 0;
                if (_position < _prefix.Length && count > 0)
                {
                    total = (int)Math.Min(count, _prefix.Length - _position);
                    Marshal.Copy(_prefix, (int)_position, buffer, total);
                    _position += total;
                }
                if (total < count)
                {
                    bool done = SetFilePointerEx(_handle, _start + _position - _prefix.Length, out _, 0)
                        & ReadFile(_handle, buffer + total, count - total, out int got, IntPtr.Zero);
                    if (!done && total == 0) return ReadFault;
                    total += got;
                    _position += got;
                }
                if (read != IntPtr.Zero) Marshal.WriteInt32(read, total);
                return Ok;
            }
        }

        public int Seek(long move, int origin, IntPtr newPosition)
        {
            lock (_gate)
            {
                long target = move + (origin == 1 ? _position : origin == 2 ? _length : 0);
                if (target < 0) return ReadFault;
                _position = target;
                if (newPosition != IntPtr.Zero) Marshal.WriteInt64(newPosition, target);
                return Ok;
            }
        }

        public int Stat(out StreamStat stat, int flags)
        {
            stat = new StreamStat { type = 2, cbSize = _length, grfMode = 0 };
            return Ok;
        }

        public int Write(IntPtr buffer, int count, IntPtr written) => AccessDenied;
        public int SetSize(long size) => AccessDenied;
        public int CopyTo(IntPtr target, long count, IntPtr read, IntPtr written) => NotImplemented;
        public int Commit(int flags) => Ok;
        public int Revert() => NotImplemented;
        public int LockRegion(long offset, long count, int type) => NotImplemented;
        public int UnlockRegion(long offset, long count, int type) => NotImplemented;
        public int Clone(out IntPtr clone) { clone = IntPtr.Zero; return NotImplemented; }

        public void Dispose()
        {
            lock (_gate) _handle.Dispose();
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateFileW")]
        private static extern SafeFileHandle CreateFile(string name, uint access, FileShare share, IntPtr security,
            FileMode mode, int flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ReadFile(SafeFileHandle handle, IntPtr buffer, int count, out int read, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetFilePointerEx(SafeFileHandle handle, long move, out long position, int origin);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileSizeEx(SafeFileHandle handle, out long size);
    }
}
