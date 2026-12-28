using System;
using System.IO;
using System.Linq;
using System.Text;
using Moosek.Audio;
using Moosek.Library;

namespace Moosek.Tags
{
    /// <summary>Legge etichette, copertine e testi da un file. Un file rotto non genera mai errori: risulta illeggibile.</summary>
    internal static class TagReader
    {
        /// <summary>Riempie tutti i campi del brano a partire dal file.</summary>
        public static void Fill(Track track)
        {
            bool known = TagFormat.CanRead(track.Path);
            bool done = known && FromTagLib(track);
            if (!done && !Ffmpeg.IsAvailable && !known) return; // si riproverà quando ci sarà FFmpeg
            if (!done) done = FromProbe(track);
            track.TagsRead = true;
            track.Unreadable = !done;
        }

        private static bool FromTagLib(Track track)
        {
            try
            {
                using var file = TagFormat.Open(track.Path, lazyPictures: true);
                var tag = file.Tag;
                string separator = JoinWith(file);
                track.Title = Clean(tag.Title);
                track.Artist = Clean(Join(tag.Performers, separator));
                track.Album = Clean(tag.Album);
                track.AlbumArtist = Clean(Join(tag.AlbumArtists, separator));
                track.Genre = Clean(Join(tag.Genres, ", "));
                track.Year = InRange(tag.Year, 9999);
                track.Number = InRange(tag.Track, 9999);
                track.Disc = InRange(tag.Disc, 999);
                track.Cover = HasPicture(tag.Pictures) ? CoverSource.Embedded : CoverSource.None;
                track.DurationMs = (int)Math.Min(int.MaxValue, file.Properties?.Duration.TotalMilliseconds ?? 0);
                if (track.Path.EndsWith(".wv", StringComparison.OrdinalIgnoreCase)) track.DurationMs = Math.Max(0, track.DurationMs - 500); // TagLib aggiunge mezzo secondo
                if (!IsPlausible(track)) return Ffmpeg.IsAvailable && FromProbe(track, durationOnly: true) || file.Properties != null;
                return true;
            }
            catch (Exception e) when (!(e is OutOfMemoryException)) { return false; } // sui file rovinati TagLib solleva di tutto
        }

        /// <summary>Con alcuni formati TagLib stima male la durata; se i conti non tornano si chiede a FFmpeg.</summary>
        private static bool IsPlausible(Track track)
        {
            if (track.DurationMs <= 0) return false;
            string extension = track.Extension;
            if (extension == "MPC" || extension == "MPP" || extension == "MP+") return false;
            if (extension == "WAV") return AudioFormats.PlayedByWindows(track.Path);
            double kbps = track.Size * 8.0 / track.DurationMs;
            return track.Size == 0 || kbps > 5 && kbps < (extension == "DSF" || extension.StartsWith("AI", StringComparison.Ordinal) ? 50000 : 10000);
        }

        private static bool FromProbe(Track track, bool durationOnly = false)
        {
            try
            {
                var probe = Ffmpeg.Probe(track.Path);
                track.DurationMs = (int)Math.Min(int.MaxValue, probe.Duration.TotalMilliseconds);
                if (durationOnly) return true;
                string Tag(params string[] names) => Clean(names.Select(n => probe.Tags.TryGetValue(n, out string v) ? v : "").FirstOrDefault(v => v.Length > 0));
                track.Title = Tag("title");
                track.Artist = Tag("artist", "author");
                track.Album = Tag("album");
                track.AlbumArtist = Tag("album_artist", "albumartist");
                track.Genre = Tag("genre");
                track.Year = Leading(Tag("date", "year"));
                track.Number = Leading(Tag("track", "tracknumber"));
                track.Disc = Leading(Tag("disc", "discnumber"));
                track.Cover = probe.HasCover ? CoverSource.Embedded : CoverSource.None;
                return true;
            }
            catch (Exception e) when (e is AudioFormatException || e is IOException) { return false; }
        }

        /// <summary>L'immagine originale dentro il file, o null.</summary>
        public static byte[]? ReadCover(string path)
        {
            try
            {
                if (!TagFormat.CanRead(path)) return Ffmpeg.IsAvailable ? Ffmpeg.ReadCover(path) : null;
                using var file = TagFormat.Open(path);
                return MainPicture(file.Tag.Pictures)?.Data?.Data;
            }
            catch (Exception e) when (!(e is OutOfMemoryException)) { return null; }
        }

        /// <summary>Artisti e generi uno per uno: Moosek li mostra uniti, ma nel file possono essere valori distinti.</summary>
        public static (string[]? Artists, string[]? AlbumArtists, string[]? Genres) ReadLists(string path)
        {
            try
            {
                using var file = TagFormat.Open(path, lazyPictures: true);
                return (file.Tag.Performers, file.Tag.AlbumArtists, file.Tag.Genres);
            }
            catch (Exception e) when (!(e is OutOfMemoryException)) { return default; }
        }

        /// <summary>Il testo sincronizzato (in formato LRC) e quello semplice, se ci sono.</summary>
        public static (string? Synced, string? Plain) ReadLyrics(string path)
        {
            if (!TagFormat.CanRead(path)) return default;
            try
            {
                using var file = TagFormat.Open(path, lazyPictures: true);
                string? synced = null, plain = file.Tag.Lyrics;
                if (file.GetTag(TagLib.TagTypes.Id3v2) is TagLib.Id3v2.Tag id3)
                {
                    var frame = id3.GetFrames<TagLib.Id3v2.SynchronisedLyricsFrame>().FirstOrDefault(f => f.Format == TagLib.Id3v2.TimestampFormat.AbsoluteMilliseconds && f.Text.Length > 1);
                    if (frame != null) synced = ToLrc(frame.Text);
                }
                if (file.GetTag(TagLib.TagTypes.Xiph) is TagLib.Ogg.XiphComment xiph)
                {
                    synced = xiph.GetFirstField("SYNCEDLYRICS");
                    plain ??= xiph.GetFirstField("UNSYNCEDLYRICS");
                }
                return (NotEmpty(synced), NotEmpty(plain));
            }
            catch (Exception e) when (!(e is OutOfMemoryException)) { return default; }
        }

        private static string ToLrc(TagLib.Id3v2.SynchedText[] lines)
        {
            var text = new StringBuilder();
            foreach (var line in lines)
                text.Append($"[{line.Time / 60000:00}:{line.Time / 1000 % 60:00}.{line.Time / 10 % 100:00}]").Append(line.Text.Trim('\n', '\r')).Append('\n');
            return text.ToString();
        }

        /// <summary>
        /// Negli MP3 lo dice il nome del blocco: chiedere il tipo caricherebbe tutta l'immagine, e leggendo una libreria intera
        /// sarebbero gigabyte.
        /// </summary>
        private static bool HasPicture(TagLib.IPicture[]? pictures) =>
            pictures != null && pictures.Any(p => p is TagLib.Id3v2.AttachmentFrame frame ? frame.FrameId == "APIC" : p.Type != TagLib.PictureType.NotAPicture);

        internal static TagLib.IPicture? MainPicture(TagLib.IPicture[]? pictures) =>
            pictures?.FirstOrDefault(p => p.Type == TagLib.PictureType.FrontCover) ?? pictures?.FirstOrDefault(p => p.Type != TagLib.PictureType.NotAPicture);

        /// <summary>In ID3v2.3 la barra separa più artisti, quindi TagLib spezza "AC/DC": rimetterla ridà il testo originale.</summary>
        private static string JoinWith(TagLib.File file) =>
            file.GetTag(TagLib.TagTypes.Id3v2) is TagLib.Id3v2.Tag id3 && id3.Version < 4 ? "/" : ", ";

        private static string Join(string[]? values, string separator) => values == null ? "" : string.Join(separator, values.Where(v => !string.IsNullOrWhiteSpace(v)));
        private static string? NotEmpty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;
        private static int InRange(uint value, int max) => value <= max ? (int)value : 0;

        private static int Leading(string text)
        {
            int n = 0, i = 0;
            for (; i < text.Length && i < 5 && text[i] >= '0' && text[i] <= '9'; i++) n = n * 10 + (text[i] - '0');
            return n;
        }

        private static string Clean(string? text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            if (text!.IndexOfAny(Controls) < 0) return text.Trim();
            var clean = new StringBuilder(text.Length);
            foreach (char c in text) if (c != '\0') clean.Append(c < ' ' ? ' ' : c);
            return clean.ToString().Trim();
        }

        private static readonly char[] Controls = Enumerable.Range(0, 32).Select(i => (char)i).ToArray();
    }
}
