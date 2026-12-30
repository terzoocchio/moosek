using System;
using System.Collections.Generic;
using System.IO;
using Moosek.Library;
using Moosek.Mac;

namespace Moosek
{
    /// <summary>Il Cestino del Mac. Dice dove ha messo ogni cosa, così la si può riportare al suo posto.</summary>
    internal sealed class RecycleBin : IRecycleBin
    {
        public IReadOnlyList<Recycled> Take(IReadOnlyList<string> paths)
        {
            var results = new List<Recycled>();
            foreach (string path in paths)
            {
                string? inside = null;
                try { inside = ObjC.Pool(() => Trash(path)); }
                catch (Exception e) when (!(e is OutOfMemoryException)) { Program.Log(e); }
                results.Add(new Recycled(path, inside));
            }
            return results;
        }

        private static string? Trash(string path)
        {
            IntPtr name = ObjC.Text(path);
            try
            {
                IntPtr url = ObjC.Send(ObjC.Class("NSURL"), "fileURLWithPath:", name), manager = ObjC.Send(ObjC.Class("NSFileManager"), "defaultManager");
                return ObjC.Trash(manager, url, out IntPtr result) && result != IntPtr.Zero ? ObjC.Text(ObjC.Send(result, "path")) : null;
            }
            finally { ObjC.CFRelease(name); }
        }

        public void Return(Recycled item)
        {
            string inside = item.Inside ?? throw new IOException("Non è nel Cestino.");
            if (!Disk.Exists(inside)) throw new IOException("Nel Cestino non c'è più.");
            Directory.CreateDirectory(Path.GetDirectoryName(item.Path)!);
            Disk.Move(inside, item.Path);
        }
    }
}
