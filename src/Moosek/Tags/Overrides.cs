using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Moosek.Library;

namespace Moosek.Tags
{
    /// <summary>
    /// Le modifiche ai file che non hanno etichette scrivibili, e i testi scritti dall'utente per qualunque file. Stanno tra i
    /// dati dell'utente, non nella cache: ricostruire la libreria non le perde.
    /// </summary>
    internal sealed class Overrides
    {
        private readonly string _path;
        private readonly object _gate = new object();
        private readonly Dictionary<string, Dictionary<string, object?>> _items = new Dictionary<string, Dictionary<string, object?>>(StringComparer.OrdinalIgnoreCase);

        public Overrides(string path)
        {
            _path = path;
            try
            {
                foreach (var item in Json.Parse(File.ReadAllText(path)).Fields)
                    _items[item.Key] = item.Value.Fields.ToDictionary(f => f.Key, f => f.Value.Text.Length > 0 || f.Value.Number == 0 ? (object?)f.Value.Text : (int)f.Value.Number);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is FormatException) { }
        }

        public void Set(string path, TagEdit edit)
        {
            lock (_gate)
            {
                var fields = FieldsOf(path);
                void Text(string name, string? value) { if (value != null) fields[name] = value; }
                void Number(string name, int? value) { if (value != null) fields[name] = value.Value; }
                Text("titolo", edit.Title); Text("artista", edit.Artist); Text("album", edit.Album); Text("artistaAlbum", edit.AlbumArtist); Text("genere", edit.Genre); Text("testo", edit.Lyrics);
                Number("anno", edit.Year); Number("traccia", edit.Number); Number("disco", edit.Disc);
                if (edit.Cover != null)
                {
                    string file = Path.Combine(Path.GetDirectoryName(_path)!, "copertine", StableHash.Of(path + edit.Cover.Length) + ".jpg");
                    AtomicFile.Write(file, edit.Cover);
                    fields["copertina"] = file;
                }
                else if (edit.RemoveCover) fields["copertina"] = "";
                Save();
            }
        }

        private Dictionary<string, object?> FieldsOf(string path)
        {
            if (!_items.TryGetValue(path, out var fields)) _items[path] = fields = new Dictionary<string, object?>();
            return fields;
        }

        /// <summary>Il testo scritto in Moosek per questo file: vuoto se l'utente l'ha tolto, nullo se non l'ha mai toccato.</summary>
        public string? Lyrics(string path)
        {
            lock (_gate) return _items.TryGetValue(path, out var fields) && fields.TryGetValue("testo", out var text) ? text as string ?? "" : null;
        }

        /// <summary>Di quanti millisecondi il testo di questo file va mostrato prima. Negativo: dopo.</summary>
        public int LyricsLead(string path)
        {
            lock (_gate) return _items.TryGetValue(path, out var fields) && fields.TryGetValue("anticipoTesto", out var lead) ? lead as int? ?? 0 : 0;
        }

        public void SetLyricsLead(string path, int milliseconds)
        {
            lock (_gate)
            {
                if (milliseconds != 0) FieldsOf(path)["anticipoTesto"] = milliseconds;
                else
                {
                    if (!_items.TryGetValue(path, out var fields) || !fields.Remove("anticipoTesto")) return;
                    if (fields.Count == 0) _items.Remove(path);
                }
                Save();
            }
        }

        /// <summary>Per i file con etichette: il testo sta lì, qui si annota che l'ha scritto l'utente. Con null lo si dimentica.</summary>
        public void KeepLyrics(string path, string? text)
        {
            lock (_gate)
            {
                if (text != null) FieldsOf(path)["testo"] = text;
                else
                {
                    if (!_items.TryGetValue(path, out var fields) || !fields.Remove("testo")) return;
                    if (fields.Count == 0) _items.Remove(path);
                }
                Save();
            }
        }

        public void Apply(Track track)
        {
            lock (_gate)
            {
                if (!_items.TryGetValue(track.Path, out var fields)) return;
                string? Text(string name) => fields.TryGetValue(name, out var v) ? v as string ?? "" : null;
                int? Number(string name) => fields.TryGetValue(name, out var v) ? v as int? ?? 0 : (int?)null;
                new TagEdit
                {
                    Title = Text("titolo"), Artist = Text("artista"), Album = Text("album"), AlbumArtist = Text("artistaAlbum"), Genre = Text("genere"),
                    Year = Number("anno"), Number = Number("traccia"), Disc = Number("disco")
                }.ApplyTo(track);
                if (Text("copertina") is string cover)
                {
                    track.CoverFile = cover;
                    track.Cover = cover.Length > 0 ? CoverSource.Own : CoverSource.None;
                }
            }
        }

        /// <summary>C'è un dato o un testo dell'utente, non solo l'istante in cui mostrarlo.</summary>
        public bool HasData(string path) { lock (_gate) return _items.TryGetValue(path, out var fields) && fields.Keys.Any(k => k != "anticipoTesto"); }

        /// <summary>C'è scritto qualcosa su questo file.</summary>
        public bool Has(string path) { lock (_gate) return _items.ContainsKey(path); }

        public void Move(IReadOnlyList<(string From, string To)> moves)
        {
            lock (_gate)
            {
                var moving = new List<(string To, Dictionary<string, object?> Fields)>();
                foreach (var (from, to) in moves)
                    if (_items.TryGetValue(from, out var fields)) { _items.Remove(from); moving.Add((to, fields)); }
                if (moving.Count == 0) return;
                foreach (var (to, fields) in moving) _items[to] = fields;
                Save();
            }
        }

        private void Save() => AtomicFile.Write(_path, Json.Write(_items.ToDictionary(i => i.Key, i => (object?)i.Value)));
    }
}
