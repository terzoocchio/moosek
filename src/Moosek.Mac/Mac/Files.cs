using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Moosek.Mac
{
    /// <summary>Ciò che del disco .NET non dice: chi è davvero un file, e se sta solo su iCloud.</summary>
    internal static unsafe class Files
    {
        public const int NotPermitted = 1, NotFound = 2, Denied = 13, AlreadyThere = 17, OtherDisk = 18;
        private const int NotSupported = 45;

        /// <returns>Zero, o il codice dell'errore.</returns>
        /// <param name="from">Il nome di adesso.</param>
        /// <param name="to">Il nome nuovo.</param>
        /// <param name="exclusive">Se quel nome c'è già, non toccarlo.</param>
        public static int Rename(string from, string to, bool exclusive)
        {
            if (!exclusive) return rename(from, to) == 0 ? 0 : Marshal.GetLastWin32Error();
            if (renamex_np(from, to, 4) == 0) return 0;
            int error = Marshal.GetLastWin32Error();
            if (error != NotSupported) return error;
            return File.Exists(to) || Directory.Exists(to) ? AlreadyThere : Rename(from, to, exclusive: false); // chiavette e dischi di rete
        }

        /// <summary>Il disco, il numero del file su quel disco e i suoi contrassegni.</summary>
        public static (long Disk, long Number, uint Flags)? Look(string path)
        {
            byte* found = stackalloc byte[256];
            int result = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? StatArm(path, found) : StatIntel(path, found);
            return result == 0 ? (*(int*)found, *(long*)(found + 8), *(uint*)(found + 116)) : null;
        }

        /// <summary>Un segnaposto di iCloud: leggerlo lo scaricherebbe.</summary>
        public static bool IsCloudOnly(string path) => Look(path) is { } found && (found.Flags & 0x40000000) != 0;

        private const string System = "libSystem.dylib";
        [DllImport(System, SetLastError = true)] private static extern int rename([MarshalAs(UnmanagedType.LPUTF8Str)] string from, [MarshalAs(UnmanagedType.LPUTF8Str)] string to);
        [DllImport(System, SetLastError = true)] private static extern int renamex_np([MarshalAs(UnmanagedType.LPUTF8Str)] string from, [MarshalAs(UnmanagedType.LPUTF8Str)] string to, uint flags);
        [DllImport(System, EntryPoint = "stat")] private static extern int StatArm([MarshalAs(UnmanagedType.LPUTF8Str)] string path, byte* result);
        [DllImport(System, EntryPoint = "stat$INODE64")] private static extern int StatIntel([MarshalAs(UnmanagedType.LPUTF8Str)] string path, byte* result);
    }
}
