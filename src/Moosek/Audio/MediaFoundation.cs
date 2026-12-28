using System;
using System.Runtime.InteropServices;

namespace Moosek.Audio
{
    /// <summary>
    /// Le poche funzioni di Media Foundation che servono per decodificare un file audio.
    /// Le interfacce COM elencano tutti i metodi fino all'ultimo usato: conta la posizione, non il nome.
    /// </summary>
    internal static class MediaFoundation
    {
        public const int FirstAudioStream = unchecked((int)0xFFFFFFFD);
        public const int AllStreams = unchecked((int)0xFFFFFFFE);
        public const int MediaSource = unchecked((int)0xFFFFFFFF);

        public const int FlagError = 0x1;
        public const int FlagEndOfStream = 0x2;
        public const int FlagTypeChanged = 0x20;

        public static readonly Guid AudioType = new Guid("73647561-0000-0010-8000-00AA00389B71");
        public static readonly Guid FloatFormat = new Guid("00000003-0000-0010-8000-00AA00389B71");
        public static readonly Guid MajorType = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
        public static readonly Guid Subtype = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        public static readonly Guid NumChannels = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a");
        public static readonly Guid SamplesPerSecond = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
        public static readonly Guid BlockAlignment = new Guid("322de230-9eeb-43bd-ab7a-ff412251541d");
        public static readonly Guid AvgBytesPerSecond = new Guid("1aab75c8-cfef-451c-ab95-ac034b8e1731");
        public static readonly Guid BitsPerSample = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
        public static readonly Guid PresentationDuration = new Guid("6c990d33-bb8e-477a-8598-0d5d96fcd88a");
        public static readonly Guid ContentType = new Guid("fc358289-3cb6-460c-a424-b6681260375a");

        private static readonly object Gate = new object();
        private static bool _started;

        /// <summary>Avvia Media Foundation una sola volta per processo. Si può chiamare da qualunque thread.</summary>
        public static void EnsureStarted()
        {
            lock (Gate)
            {
                if (_started) return;
                Marshal.ThrowExceptionForHR(MFStartup(0x00020070, 0));
                _started = true;
            }
        }

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFStartup(int version, int flags);

        [DllImport("mfplat.dll", ExactSpelling = true)]
        public static extern int MFCreateMediaType(out IMFMediaType type);

        [DllImport("mfplat.dll", ExactSpelling = true)]
        public static extern int MFCreateMFByteStreamOnStream([MarshalAs(UnmanagedType.Interface)] INativeStream stream,
            [MarshalAs(UnmanagedType.IUnknown)] out object byteStream);

        [DllImport("mfreadwrite.dll", ExactSpelling = true)]
        public static extern int MFCreateSourceReaderFromByteStream([MarshalAs(UnmanagedType.IUnknown)] object byteStream,
            IntPtr attributes, out IMFSourceReader reader);

        /// <summary>Rilascia subito un oggetto COM, senza aspettare il garbage collector.</summary>
        public static void Release(object? com)
        {
            if (com != null && Marshal.IsComObject(com)) Marshal.ReleaseComObject(com);
        }
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    internal struct PropVariant
    {
        [FieldOffset(0)] public short Type;
        [FieldOffset(8)] public long Long;
        [FieldOffset(8)] public IntPtr Pointer;

        public const short VtI8 = 20;
        public const short VtUI8 = 21;
        public const short VtText = 31;
    }

    [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMFAttributes
    {
        void GetItem(); void GetItemType(); void CompareItem(); void Compare();
        [PreserveSig] int GetUINT32([In] ref Guid key, out int value);
        void GetUINT64(); void GetDouble(); void GetGUID(); void GetStringLength(); void GetString();
        void GetAllocatedString(); void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown();
        void SetItem(); void DeleteItem(); void DeleteAllItems();
        [PreserveSig] int SetUINT32([In] ref Guid key, int value);
        void SetUINT64(); void SetDouble();
        [PreserveSig] int SetGUID([In] ref Guid key, [In] ref Guid value);
        [PreserveSig] int SetString([In] ref Guid key, [MarshalAs(UnmanagedType.LPWStr)] string value);
    }

    [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMFMediaType
    {
        void GetItem(); void GetItemType(); void CompareItem(); void Compare();
        [PreserveSig] int GetUINT32([In] ref Guid key, out int value);
        void GetUINT64(); void GetDouble(); void GetGUID(); void GetStringLength(); void GetString();
        void GetAllocatedString(); void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown();
        void SetItem(); void DeleteItem(); void DeleteAllItems();
        [PreserveSig] int SetUINT32([In] ref Guid key, int value);
        void SetUINT64(); void SetDouble();
        [PreserveSig] int SetGUID([In] ref Guid key, [In] ref Guid value);
    }

    [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMFSourceReader
    {
        void GetStreamSelection();
        [PreserveSig] int SetStreamSelection(int stream, [MarshalAs(UnmanagedType.Bool)] bool selected);
        [PreserveSig] int GetNativeMediaType(int stream, int index, out IMFMediaType type);
        [PreserveSig] int GetCurrentMediaType(int stream, out IMFMediaType type);
        [PreserveSig] int SetCurrentMediaType(int stream, IntPtr reserved, IMFMediaType type);
        [PreserveSig] int SetCurrentPosition([In] ref Guid timeFormat, [In] ref PropVariant position);
        [PreserveSig] int ReadSample(int stream, int controlFlags, out int actualStream, out int flags, out long timestamp,
            out IMFSample? sample);
        void Flush(); void GetServiceForStream();
        [PreserveSig] int GetPresentationAttribute(int stream, [In] ref Guid attribute, out PropVariant value);
    }

    [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMFSample
    {
        void GetItem(); void GetItemType(); void CompareItem(); void Compare(); void GetUINT32(); void GetUINT64();
        void GetDouble(); void GetGUID(); void GetStringLength(); void GetString(); void GetAllocatedString();
        void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown(); void SetItem(); void DeleteItem();
        void DeleteAllItems(); void SetUINT32(); void SetUINT64(); void SetDouble(); void SetGUID(); void SetString();
        void SetBlob(); void SetUnknown(); void LockStore(); void UnlockStore(); void GetCount(); void GetItemByIndex();
        void CopyAllItems();
        void GetSampleFlags(); void SetSampleFlags(); void GetSampleTime(); void SetSampleTime(); void GetSampleDuration();
        void SetSampleDuration(); void GetBufferCount(); void GetBufferByIndex();
        [PreserveSig] int ConvertToContiguousBuffer(out IMFMediaBuffer buffer);
    }

    [ComImport, Guid("045FA593-8799-42b8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMFMediaBuffer
    {
        [PreserveSig] int Lock(out IntPtr data, out int maxLength, out int currentLength);
        [PreserveSig] int Unlock();
    }

    /// <summary>IStream con puntatori nativi: i byte vanno dal disco a Media Foundation senza copie intermedie.</summary>
    [ComImport, Guid("0000000c-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface INativeStream
    {
        [PreserveSig] int Read(IntPtr buffer, int count, IntPtr read);
        [PreserveSig] int Write(IntPtr buffer, int count, IntPtr written);
        [PreserveSig] int Seek(long move, int origin, IntPtr newPosition);
        [PreserveSig] int SetSize(long size);
        [PreserveSig] int CopyTo(IntPtr target, long count, IntPtr read, IntPtr written);
        [PreserveSig] int Commit(int flags);
        [PreserveSig] int Revert();
        [PreserveSig] int LockRegion(long offset, long count, int type);
        [PreserveSig] int UnlockRegion(long offset, long count, int type);
        [PreserveSig] int Stat(out System.Runtime.InteropServices.ComTypes.STATSTG stat, int flags);
        [PreserveSig] int Clone(out IntPtr clone);
    }
}
