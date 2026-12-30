using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Moosek.Library
{
    /// <summary>
    /// La libreria su disco: un file binario con una tabella dei testi (artisti e album si ripetono molto) e un controllo
    /// d'integrità. Se è rovinato si ignora e si ricostruisce.
    /// </summary>
    internal static class LibraryIndex
    {
        private const string Signature = "MOOSEK03";
        /// <summary>La prima versione segnava come aggiunti il giorno in cui aveva letto la libreria. Quella data si scarta: la ritrova la scansione.</summary>
        private const string First = "MOOSEK02";

        public static void Save(string path, IReadOnlyList<Track> tracks)
        {
            var ids = new Dictionary<string, int>(StringComparer.Ordinal);
            var strings = new List<string>();
            int Id(string text)
            {
                if (!ids.TryGetValue(text, out int id)) { ids[text] = id = strings.Count; strings.Add(text); }
                return id;
            }

            var records = new MemoryStream(tracks.Count * 96);
            var record = new BinaryWriter(records);
            foreach (var t in tracks)
            {
                int slash = t.Path.LastIndexOf(Here.Slash) + 1;
                record.Write(Id(t.Path.Substring(0, slash)));
                record.Write(Id(t.Path.Substring(slash)));
                record.Write(Id(t.Title)); record.Write(Id(t.Artist)); record.Write(Id(t.Album)); record.Write(Id(t.AlbumArtist)); record.Write(Id(t.Genre)); record.Write(Id(t.CoverFile));
                record.Write(t.Size); record.Write(t.Modified); record.Write(t.Added);
                record.Write(t.Year); record.Write(t.Number); record.Write(t.Disc); record.Write(t.DurationMs);
                record.Write((byte)((int)t.Cover | (t.TagsRead ? 16 : 0) | (t.Unreadable ? 32 : 0) | (t.NotMusic ? 64 : 0)));
            }

            var file = new MemoryStream();
            var writer = new BinaryWriter(file, Encoding.UTF8);
            writer.Write(Encoding.ASCII.GetBytes(Signature));
            writer.Write(strings.Count);
            foreach (string text in strings) writer.Write(text);
            writer.Write(tracks.Count);
            records.WriteTo(file);
            writer.Write(Checksum(file.GetBuffer(), (int)file.Length));
            AtomicFile.Write(path, file.ToArray());
        }

        /// <returns>Null se non c'è o non è leggibile.</returns>
        public static List<Track>? Load(string path)
        {
            try
            {
                var bytes = File.ReadAllBytes(path);
                if (bytes.Length < Signature.Length + 16) return null;
                string signature = Encoding.ASCII.GetString(bytes, 0, Signature.Length);
                if (signature != Signature && signature != First) return null;
                if (Checksum(bytes, bytes.Length - 8) != BitConverter.ToUInt64(bytes, bytes.Length - 8)) return null;

                var reader = new BinaryReader(new MemoryStream(bytes, Signature.Length, bytes.Length - Signature.Length - 8), Encoding.UTF8);
                var strings = new string[reader.ReadInt32()];
                for (int i = 0; i < strings.Length; i++) strings[i] = reader.ReadString();
                int count = reader.ReadInt32();
                var tracks = new List<Track>(count);
                for (int i = 0; i < count; i++)
                {
                    string folder = strings[reader.ReadInt32()];
                    var t = new Track(folder + strings[reader.ReadInt32()])
                    {
                        Title = strings[reader.ReadInt32()], Artist = strings[reader.ReadInt32()], Album = strings[reader.ReadInt32()],
                        AlbumArtist = strings[reader.ReadInt32()], Genre = strings[reader.ReadInt32()], CoverFile = strings[reader.ReadInt32()],
                        Size = reader.ReadInt64(), Modified = reader.ReadInt64(), Added = reader.ReadInt64(),
                        Year = reader.ReadInt32(), Number = reader.ReadInt32(), Disc = reader.ReadInt32(), DurationMs = reader.ReadInt32()
                    };
                    int flags = reader.ReadByte();
                    t.Cover = (CoverSource)(flags & 15);
                    t.TagsRead = (flags & 16) != 0;
                    t.Unreadable = (flags & 32) != 0;
                    t.NotMusic = (flags & 64) != 0;
                    if (signature == First) t.Added = 0;
                    tracks.Add(t);
                }
                return tracks;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is IndexOutOfRangeException || e is ArgumentException || e is OverflowException || e is FormatException)
            {
                return null;
            }
        }

        private static ulong Checksum(byte[] bytes, int length)
        {
            ulong hash = 14695981039346656037;
            for (int i = 0; i < length; i++) hash = (hash ^ bytes[i]) * 1099511628211;
            return hash;
        }
    }
}
