using System;
using System.ComponentModel;

namespace Moosek.Library
{
    internal enum CoverSource : byte
    {
        None,
        /// <summary>Dentro il file.</summary>
        Embedded,
        /// <summary>Un'immagine nella cartella dell'album.</summary>
        Folder,
        /// <summary>Scelta dall'utente per un file che non può contenerla; la conserva Moosek.</summary>
        Own
    }

    /// <summary>Un file di musica. Si modifica solo dal thread dell'interfaccia, dopo che è entrato in libreria.</summary>
    internal sealed class Track : INotifyPropertyChanged
    {
        private Tuple<NameGuess>? _guess; // un riferimento solo: lo calcola il primo thread che ne ha bisogno
        private string? _searchText, _titleKey, _artistKey, _albumKey;
        private bool _isCurrent;

        public Track(string path) => Path = path;

        public string Path { get; set; }
        public long Size { get; set; }
        /// <summary>Data di modifica del file, in tick UTC.</summary>
        public long Modified { get; set; }
        /// <summary>Quando è entrato in libreria, in tick UTC. Zero se non si sa ancora.</summary>
        public long Added { get; set; }

        public string Title { get; set; } = "";
        public string Artist { get; set; } = "";
        public string Album { get; set; } = "";
        public string AlbumArtist { get; set; } = "";
        public string Genre { get; set; } = "";
        public int Year { get; set; }
        public int Number { get; set; }
        public int Disc { get; set; }
        public int DurationMs { get; set; }

        public CoverSource Cover { get; set; }
        public string CoverFile { get; set; } = "";
        /// <summary>Falso per i file che stanno solo nel cloud: leggerli li scaricherebbe.</summary>
        public bool TagsRead { get; set; }
        /// <summary>Il file non si è potuto leggere.</summary>
        public bool Unreadable { get; set; }

        /// <summary>Ha un'estensione ambigua e dentro non c'è solo audio: si ricorda per non riaprirlo ogni volta.</summary>
        public bool NotMusic { get; set; }

        /// <summary>L'album di cui fa parte; lo assegna <see cref="Catalog"/>.</summary>
        public Album? AlbumGroup { get; set; }

        public string FileName => System.IO.Path.GetFileNameWithoutExtension(Path);
        public string Folder
        {
            get
            {
                int slash = Path.LastIndexOf(Here.Slash);
                return slash > 2 ? Path.Substring(0, slash) : System.IO.Path.GetDirectoryName(Path) ?? ""; // GetDirectoryName da solo, su migliaia di brani, si sente
            }
        }
        public string Extension => System.IO.Path.GetExtension(Path).TrimStart('.').ToUpperInvariant();
        public TimeSpan Duration => TimeSpan.FromMilliseconds(DurationMs);
        public string DurationText => DurationMs > 0 ? Text.Duration(Duration) : "";

        public NameGuess Guess => (_guess ??= Tuple.Create(FileNameParser.Parse(FileName))).Item1;

        /// <summary>Quello che si mostra: l'etichetta se c'è, altrimenti ciò che dice il nome del file.</summary>
        public string DisplayTitle => Title.Length > 0 ? Title : Guess.Title ?? FileName;
        public string KnownArtist => Artist.Length > 0 ? Artist : Title.Length > 0 ? AlbumArtist : Guess.Artist ?? AlbumArtist;
        public string DisplayArtist => KnownArtist.Length > 0 ? KnownArtist : "Artista sconosciuto";
        public string DisplayAlbum => Album;
        /// <summary>"Artista - Titolo", per playlist e tasti multimediali.</summary>
        public string Label => KnownArtist.Length > 0 ? KnownArtist + " - " + DisplayTitle : DisplayTitle;

        public string TitleKey => _titleKey ??= Text.SortKey(DisplayTitle);
        public string ArtistKey => _artistKey ??= Text.SortKey(Text.MainArtist(KnownArtist));
        public string AlbumKey => _albumKey ??= Text.SortKey(Album);

        /// <summary>Titolo, artista, album in un solo testo senza accenti, un campo per riga.</summary>
        public string SearchText => _searchText ??=
            "\n" + Text.Fold(DisplayTitle) + "\n" + Text.Fold(KnownArtist) + "\n" + Text.Fold(Album) +
            (AlbumArtist.Length > 0 && AlbumArtist != Artist ? "\n" + Text.Fold(AlbumArtist) : "");

        /// <summary>È il brano in ascolto.</summary>
        public bool IsCurrent
        {
            get => _isCurrent;
            set
            {
                if (_isCurrent == value) return;
                _isCurrent = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsCurrent)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>Da chiamare dopo aver cambiato le etichette: aggiorna le righe a schermo.</summary>
        public void Refresh()
        {
            _guess = null;
            _searchText = _titleKey = _artistKey = _albumKey = null;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        }

        /// <summary>Prende tutto ciò che descrive il file, conservando l'identità: coda e playlist puntano a questo oggetto.</summary>
        public void CopyFrom(Track other)
        {
            Path = other.Path; Size = other.Size; Modified = other.Modified;
            Title = other.Title; Artist = other.Artist; Album = other.Album; AlbumArtist = other.AlbumArtist; Genre = other.Genre;
            Year = other.Year; Number = other.Number; Disc = other.Disc; DurationMs = other.DurationMs;
            Cover = other.Cover; CoverFile = other.CoverFile; TagsRead = other.TagsRead; Unreadable = other.Unreadable;
            Refresh();
        }

        public override string ToString() => Label;
    }
}
