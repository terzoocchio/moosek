using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Moosek
{
    internal readonly struct Recycled
    {
        public readonly string Path;
        /// <summary>Dov'è adesso, dentro il Cestino. Null se non ci è andato: allora è rimasto al suo posto.</summary>
        public readonly string? Inside;
        public Recycled(string path, string? inside) { Path = path; Inside = inside; }
    }

    internal interface IRecycleBin
    {
        /// <summary>File o cartelle intere. Ciò che non può andare nel Cestino resta dov'è: qui non si elimina niente per sempre.</summary>
        IReadOnlyList<Recycled> Take(IReadOnlyList<string> paths);
        /// <summary>Riporta al suo posto una cosa presa da <see cref="Take"/>.</summary>
        /// <exception cref="IOException"/>
        void Return(Recycled item);
    }

#if !MAC
    /// <summary>Il Cestino di Windows, senza finestre né domande.</summary>
    internal sealed class RecycleBin : IRecycleBin
    {
        public IReadOnlyList<Recycled> Take(IReadOnlyList<string> paths)
        {
            var results = new List<Recycled>();
            Exception? failure = null;
            var thread = new Thread(() => // il Cestino vuole un thread di questo tipo, e quello dell'interfaccia non deve aspettare
            {
                try { TakeAll(paths, results); }
                catch (Exception e) { failure = e; }
            }) { IsBackground = false, Name = "Cestino" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            if (failure != null) Program.Log(failure);
            var known = new HashSet<string>(results.Select(r => r.Path), StringComparer.OrdinalIgnoreCase);
            results.AddRange(paths.Where(p => !known.Contains(p)).Select(p => new Recycled(p, null)));
            return results;
        }

        private static void TakeAll(IReadOnlyList<string> paths, List<Recycled> results)
        {
            var waiting = paths.ToList();
            while (waiting.Count > 0)
            {
                var operation = (IFileOperation)new FileOperation();
                var watch = new Watch();
                try
                {
                    operation.SetOperationFlags(Silent | NoConfirmation | NoErrors | NoConfirmFolder | AllowUndo | RecycleOnDelete);
                    foreach (string path in waiting.ToList())
                    {
                        var kind = typeof(IShellItem).GUID;
                        if (SHCreateItemFromParsingName(Plain(path), IntPtr.Zero, ref kind, out var item) < 0) { waiting.Remove(path); results.Add(new Recycled(path, null)); continue; }
                        operation.DeleteItem(item, watch);
                        Marshal.ReleaseComObject(item);
                    }
                    if (waiting.Count > 0) operation.PerformOperations(); // l'esito è in ciò che ha visto chi guarda
                }
                finally { Marshal.ReleaseComObject(operation); }

                var seen = watch.Results;
                foreach (var pair in seen)
                {
                    string? path = waiting.Find(p => string.Equals(Plain(p), pair.Key, StringComparison.OrdinalIgnoreCase));
                    if (path == null) continue;
                    waiting.Remove(path);
                    results.Add(new Recycled(path, pair.Value));
                }
                if (seen.Count == 0) break; // non va avanti: il resto rimane dov'è
            }
        }

        public void Return(Recycled item)
        {
            string inside = item.Inside ?? throw new IOException("Non è nel Cestino.");
            Directory.CreateDirectory(Path.GetDirectoryName(item.Path)!);
            if (!MoveFileEx(inside, item.Path, 0))
            {
                int error = Marshal.GetLastWin32Error();
                throw new IOException(error == 2 || error == 3 ? "Nel Cestino non c'è più." : new Win32Exception(error).Message, unchecked((int)0x80070000) | error);
            }
            // Accanto a ogni cosa cestinata, "$R...", Windows tiene un appunto, "$I...", che adesso non serve più.
            string name = Path.GetFileName(inside);
            if (!name.StartsWith("$R", StringComparison.OrdinalIgnoreCase)) return;
            try { File.Delete(Path.Combine(Path.GetDirectoryName(inside)!, "$I" + name.Substring(2))); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }

        private static string Plain(string path) => path.StartsWith(@"\\?\UNC\", StringComparison.Ordinal) ? @"\\" + path.Substring(8) : path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path.Substring(4) : path;

        private const uint Silent = 4, NoConfirmation = 0x10, AllowUndo = 0x40, NoConfirmFolder = 0x200, NoErrors = 0x400, RecycleOnDelete = 0x80000;
        private const uint WillRecycle = 0x80;
        private const int Ok = 0, Abort = unchecked((int)0x80004004);

        /// <summary>Guarda che cosa succede a ogni cosa cestinata, e ferma chi sta per eliminare davvero.</summary>
        private sealed class Watch : IFileOperationProgressSink
        {
            public readonly Dictionary<string, string?> Results = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

            private static string? PathOf(IShellItem? item)
            {
                if (item == null || item.GetDisplayName(0x80058000, out IntPtr text) < 0) return null;
                try { return Marshal.PtrToStringUni(text); }
                finally { Marshal.FreeCoTaskMem(text); }
            }

            public int PreDeleteItem(uint flags, IShellItem item)
            {
                if ((flags & WillRecycle) != 0) return Ok;
                if (PathOf(item) is string path) Results[path] = null; // un disco senza Cestino, o un file troppo grande
                return Abort;
            }

            public int PostDeleteItem(uint flags, IShellItem item, int result, IShellItem? created)
            {
                if (PathOf(item) is string path && !(Results.ContainsKey(path) && created == null)) Results[path] = result >= 0 ? PathOf(created) : null;
                return Ok;
            }

            public int StartOperations() => Ok;
            public int FinishOperations(int result) => Ok;
            public int PreRenameItem(uint flags, IShellItem item, string name) => Ok;
            public int PostRenameItem(uint flags, IShellItem item, string name, int result, IShellItem? created) => Ok;
            public int PreMoveItem(uint flags, IShellItem item, IShellItem folder, string name) => Ok;
            public int PostMoveItem(uint flags, IShellItem item, IShellItem folder, string name, int result, IShellItem? created) => Ok;
            public int PreCopyItem(uint flags, IShellItem item, IShellItem folder, string name) => Ok;
            public int PostCopyItem(uint flags, IShellItem item, IShellItem folder, string name, int result, IShellItem? created) => Ok;
            public int PreNewItem(uint flags, IShellItem folder, string name) => Ok;
            public int PostNewItem(uint flags, IShellItem folder, string name, string template, uint attributes, int result, IShellItem? created) => Ok;
            public int UpdateProgress(uint total, uint done) => Ok;
            public int ResetTimer() => Ok;
            public int PauseTimer() => Ok;
            public int ResumeTimer() => Ok;
        }

        [ComImport, Guid("3ad05575-8857-4850-9277-11b85bdb8e09")]
        private class FileOperation { }

        [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileOperation
        {
            uint Advise(IFileOperationProgressSink sink);
            void Unadvise(uint cookie);
            void SetOperationFlags(uint flags);
            void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string message);
            void SetProgressDialog(IntPtr dialog);
            void SetProperties(IntPtr properties);
            void SetOwnerWindow(IntPtr window);
            void ApplyPropertiesToItem(IShellItem item);
            void ApplyPropertiesToItems(IntPtr items);
            void RenameItem(IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string name, IFileOperationProgressSink? sink);
            void RenameItems(IntPtr items, [MarshalAs(UnmanagedType.LPWStr)] string name);
            void MoveItem(IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? name, IFileOperationProgressSink? sink);
            void MoveItems(IntPtr items, IShellItem folder);
            void CopyItem(IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? name, IFileOperationProgressSink? sink);
            void CopyItems(IntPtr items, IShellItem folder);
            void DeleteItem(IShellItem item, IFileOperationProgressSink? sink);
            void DeleteItems(IntPtr items);
            void NewItem(IShellItem folder, uint attributes, [MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.LPWStr)] string? template, IFileOperationProgressSink? sink);
            [PreserveSig] int PerformOperations();
            [PreserveSig] int GetAnyOperationsAborted(out int aborted);
        }

        [ComImport, Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileOperationProgressSink
        {
            [PreserveSig] int StartOperations();
            [PreserveSig] int FinishOperations(int result);
            [PreserveSig] int PreRenameItem(uint flags, IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string name);
            [PreserveSig] int PostRenameItem(uint flags, IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string name, int result, IShellItem? created);
            [PreserveSig] int PreMoveItem(uint flags, IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string name);
            [PreserveSig] int PostMoveItem(uint flags, IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string name, int result, IShellItem? created);
            [PreserveSig] int PreCopyItem(uint flags, IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string name);
            [PreserveSig] int PostCopyItem(uint flags, IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string name, int result, IShellItem? created);
            [PreserveSig] int PreDeleteItem(uint flags, IShellItem item);
            [PreserveSig] int PostDeleteItem(uint flags, IShellItem item, int result, IShellItem? created);
            [PreserveSig] int PreNewItem(uint flags, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string name);
            [PreserveSig] int PostNewItem(uint flags, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.LPWStr)] string template, uint attributes, int result, IShellItem? created);
            [PreserveSig] int UpdateProgress(uint total, uint done);
            [PreserveSig] int ResetTimer();
            [PreserveSig] int PauseTimer();
            [PreserveSig] int ResumeTimer();
        }

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            [PreserveSig] int BindToHandler(IntPtr context, ref Guid handler, ref Guid kind, out IntPtr result);
            [PreserveSig] int GetParent(out IShellItem parent);
            [PreserveSig] int GetDisplayName(uint form, out IntPtr name);
            [PreserveSig] int GetAttributes(uint mask, out uint attributes);
            [PreserveSig] int Compare(IShellItem other, uint hint, out int order);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid kind, out IShellItem item);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool MoveFileEx(string existing, string replacement, int flags);
    }
#endif
}
