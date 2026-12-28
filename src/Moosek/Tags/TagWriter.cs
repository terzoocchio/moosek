using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using TagLib;
using File = System.IO.File;

namespace Moosek.Tags
{
    /// <summary>Il messaggio è già adatto a chi usa il programma.</summary>
    internal sealed class TagWriteException : Exception
    {
        public TagWriteException(string message, Exception? inner = null) : base(message, inner) { }
    }

    /// <summary>
    /// Scrive le etichette senza mai mettere a rischio il file: lavora su una copia, la ricontrolla e solo alla fine
    /// la scambia con l'originale in un'unica operazione.
    /// </summary>
    internal static class TagWriter
    {
        private const string Unchanged = " Il file è rimasto com'era.";

        public static bool CanWrite(string path) => TagFormat.CanWrite(path);

        /// <param name="whileReleased">Esegue lo scambio mentre il riproduttore non tiene bloccato il file.</param>
        /// <exception cref="TagWriteException"/>
        public static void Write(string path, TagEdit edit, Action<string, Action>? whileReleased = null)
        {
            if (edit.IsEmpty) return;
            if (!CanWrite(path)) throw new TagWriteException("Questo formato non ha etichette modificabili.");
            string temp = TagFormat.TempFor(path);
            bool keep = false;
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists) throw new TagWriteException("Il file non c'è più.");
                if (info.IsReadOnly) throw new TagWriteException("Il file è in sola lettura.");
                using (var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var target = new FileStream(temp, FileMode.Create))
                    source.CopyTo(target, 1 << 20);

                var before = Shape.Of(path, path);
                Apply(temp, path, edit);
                if (!before.SameAudioAs(Shape.Of(temp, path)))
                    throw new TagWriteException("La copia modificata non corrisponde all'originale." + Unchanged);
                Flush(temp);
                Swap(temp, path, whileReleased, ref keep);
            }
            catch (TagWriteException) { throw; }
            catch (UnauthorizedAccessException e) { throw new TagWriteException("Windows non permette di modificare questo file.", e); }
            catch (IOException e) { throw new TagWriteException(Explain(e) + Unchanged, e); }
            catch (Exception e) when (!(e is OutOfMemoryException)) { throw new TagWriteException("Il file è danneggiato o non è del tipo che dichiara." + Unchanged, e); }
            finally
            {
                if (!keep) Delete(temp);
            }
        }

        /// <summary>
        /// Toglie una copia di lavoro rimasta da un'interruzione (la corrente, un disco staccato). Solo se il brano è al suo
        /// posto e la copia è lì da più di un giorno: potrebbe essere l'unica rimasta, o quella di un salvataggio in corso.
        /// </summary>
        public static void CleanUp(string temp)
        {
            try
            {
                var copy = new FileInfo(temp);
                var limit = DateTime.UtcNow.AddDays(-1);
                if (!copy.Exists || copy.CreationTimeUtc > limit || copy.LastWriteTimeUtc > limit || !(TagFormat.OwnerOf(temp) is string owner)) return;
                var original = new FileInfo(owner);
                if (original.Exists && original.Length > 0) copy.Delete();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException) { }
        }

        private static void Delete(string temp)
        {
            try { if (File.Exists(temp)) File.Delete(temp); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static void Apply(string temp, string original, TagEdit edit)
        {
            using var file = TagFormat.Open(temp, original);
            if (!file.Writeable || file.PossiblyCorrupt) throw new TagWriteException("Il file è danneggiato: meglio non riscriverlo." + Unchanged);
            var tag = file.Tag;
            if (edit.Title != null) tag.Title = OrNull(edit.Title);
            if (edit.Artist != null) tag.Performers = edit.Artists ?? One(edit.Artist);
            if (edit.Album != null) tag.Album = OrNull(edit.Album);
            if (edit.AlbumArtist != null) tag.AlbumArtists = edit.AlbumArtists ?? One(edit.AlbumArtist);
            if (edit.Genre != null) tag.Genres = edit.Genres ?? One(edit.Genre);
            if (edit.Year != null) tag.Year = (uint)edit.Year.Value;
            if (edit.Number != null) tag.Track = (uint)edit.Number.Value;
            if (edit.Disc != null) tag.Disc = (uint)edit.Disc.Value;
            if (edit.Lyrics != null) tag.Lyrics = OrNull(edit.Lyrics);
            if (edit.ChangesCover)
            {
                var all = tag.Pictures; // una volta sola: in certi formati a ogni lettura nascono oggetti nuovi, e non si riconoscerebbero
                var main = TagReader.MainPicture(all);
                var others = all.Where(p => p != main && p.Type != PictureType.FrontCover);
                tag.Pictures = edit.Cover == null ? others.ToArray() : new[] { Picture(edit.Cover) }.Concat(others).ToArray();
            }
            file.Save();
        }

        private static IPicture Picture(byte[] bytes) => new Picture(new ByteVector(bytes))
        {
            Type = PictureType.FrontCover, Description = "",
            MimeType = bytes.Length > 3 && bytes[0] == 0x89 && bytes[1] == 'P' ? "image/png" : bytes.Length > 3 && bytes[0] == 'G' && bytes[1] == 'I' ? "image/gif" : "image/jpeg"
        };

        private static string? OrNull(string text) => text.Length == 0 ? null : text;
        private static string[] One(string text) => text.Length == 0 ? new string[0] : new[] { text };

        /// <summary>Ciò che una modifica alle etichette non deve cambiare.</summary>
        private struct Shape
        {
            private double _seconds;
            private int _rate, _channels;
            private string _path;
            private long _start, _end;

            public static Shape Of(string path, string original)
            {
                using var file = TagFormat.Open(path, original, lazyPictures: true);
                // La posizione dell'audio è affidabile solo dove le etichette stanno prima o dopo, non in mezzo.
                bool contiguous = file is TagLib.NonContainer.File || file is TagLib.Mpeg4.File;
                var shape = new Shape
                {
                    _path = path, _seconds = file.Properties?.Duration.TotalSeconds ?? 0, _rate = file.Properties?.AudioSampleRate ?? 0, _channels = file.Properties?.AudioChannels ?? 0,
                    _start = contiguous ? file.InvariantStartPosition : 0, _end = contiguous ? file.InvariantEndPosition : 0
                };
                if (file is TagLib.Flac.File) shape._start = AfterFlacMetadata(path, shape._start);
                return shape;
            }

            /// <summary>Nei FLAC le etichette sono blocchi in testa al flusso: l'audio comincia dopo l'ultimo.</summary>
            private static long AfterFlacMetadata(string path, long start)
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                file.Position = start + 4; // "fLaC"
                var head = new byte[4];
                do
                {
                    if (!Fill(file, head, 4)) return start;
                    file.Position += head[1] << 16 | head[2] << 8 | head[3];
                } while ((head[0] & 0x80) == 0);
                return file.Position;
            }

            public bool SameAudioAs(Shape other)
            {
                if (Math.Abs(_seconds - other._seconds) > 0.05 || _rate != other._rate || _channels != other._channels) return false;
                long length = _end - _start;
                if (length <= 0) return true;
                if (length != other._end - other._start) return false;
                using var a = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var b = new FileStream(other._path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                a.Position = _start;
                b.Position = other._start;
                byte[] x = new byte[1 << 18], y = new byte[1 << 18];
                while (length > 0)
                {
                    int want = (int)Math.Min(length, x.Length);
                    if (!Fill(a, x, want) || !Fill(b, y, want)) return false;
                    if (memcmp(x, y, (UIntPtr)want) != 0) return false;
                    length -= want;
                }
                return true;
            }

            private static bool Fill(Stream stream, byte[] buffer, int count)
            {
                for (int done = 0; done < count;)
                {
                    int n = stream.Read(buffer, done, count - done);
                    if (n == 0) return false;
                    done += n;
                }
                return true;
            }
        }

        private static void Flush(string path)
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite);
            file.Flush(true);
        }

        /// <summary>Mette la copia al posto dell'originale. Comunque vada, sul disco resta sempre un file intero.</summary>
        private static void Swap(string temp, string path, Action<string, Action>? whileReleased, ref bool keep)
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    if (whileReleased == null) Replace(temp, path);
                    else whileReleased(path, () => Replace(temp, path));
                    return;
                }
                catch (Exception e) when ((e is IOException || e is UnauthorizedAccessException) && !File.Exists(path) && File.Exists(temp))
                {
                    keep = !Finish(temp, path);
                    if (keep) throw new TagWriteException("Il disco si è fermato a metà del salvataggio. Il brano è intero, ma adesso si chiama «" + Path.GetFileName(temp) + "»: rinominalo per riaverlo.");
                    return;
                }
                catch (IOException e) when (IsBusy(e) && attempt < 6) { Thread.Sleep(120); } // antivirus e indicizzazione durano un attimo
            }
        }

        /// <summary>L'originale è già sparito e la copia non ha ancora il suo nome: è l'unica rimasta, e deve arrivarci.</summary>
        private static bool Finish(string temp, string path)
        {
            for (int attempt = 0; attempt < 12; attempt++)
            {
                if (attempt > 0) Thread.Sleep(150);
                try { File.Move(temp, path); return true; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return false;
        }

        private static void Replace(string temp, string path)
        {
            if (!File.Exists(path)) throw new TagWriteException("Il file non c'è più."); // spostato mentre si salvava: rimetterlo qui farebbe un doppione
            try { File.Replace(temp, path, null, true); } // conserva data di creazione, permessi e attributi
            catch (IOException e) when (!IsBusy(e) && File.Exists(temp) && File.Exists(path)) { AtomicFile.Swap(temp, path); } // chiavette e dischi di rete
            catch (PlatformNotSupportedException) { AtomicFile.Swap(temp, path); }
        }

        private static bool IsBusy(IOException e) => (e.HResult & 0xFFFF) == 32 || (e.HResult & 0xFFFF) == 33 || (e.HResult & 0xFFFF) == 1175;

        private static string Explain(IOException e)
        {
            switch (e.HResult & 0xFFFF)
            {
                case 32: case 33: case 1175: return "Lo sta usando un altro programma.";
                case 39: case 112: return "Sul disco non c'è più spazio.";
                case 19: return "Il disco è protetto da scrittura.";
                case 2: case 3: case 21: case 53: case 67: return "Il file o il suo disco non sono raggiungibili.";
                default: return e.Message;
            }
        }

        [DllImport("msvcrt.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int memcmp(byte[] a, byte[] b, UIntPtr count);
    }
}
