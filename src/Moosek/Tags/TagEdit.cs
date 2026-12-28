using Moosek.Library;

namespace Moosek.Tags
{
    /// <summary>Una modifica alle etichette. Un campo nullo non si tocca; vuoto (o zero) si cancella.</summary>
    internal sealed class TagEdit
    {
        public string? Title, Artist, Album, AlbumArtist, Genre, Lyrics;
        public int? Year, Number, Disc;
        public byte[]? Cover;
        public bool RemoveCover;

        // Li compila solo "Annulla", per rimettere le cose esattamente com'erano.
        /// <summary>I valori uno per uno, quando nel file sono più d'uno e nei campi si vedono uniti.</summary>
        public string[]? Artists, AlbumArtists, Genres;
        /// <summary>Il testo era già nel file: non l'ha scritto l'utente in Moosek, quindi non passa davanti a quello trovato online.</summary>
        public bool LyricsFromFile;

        public bool ChangesCover => Cover != null || RemoveCover;
        public bool IsEmpty => Title == null && Artist == null && Album == null && AlbumArtist == null && Genre == null && Lyrics == null &&
                               Year == null && Number == null && Disc == null && !ChangesCover;

        /// <summary>Questa modifica più un'altra: dove entrambe dicono qualcosa vale questa.</summary>
        public TagEdit With(TagEdit other) => new TagEdit
        {
            Title = Title ?? other.Title, Artist = Artist ?? other.Artist, Album = Album ?? other.Album, AlbumArtist = AlbumArtist ?? other.AlbumArtist, Genre = Genre ?? other.Genre, Lyrics = Lyrics ?? other.Lyrics,
            Year = Year ?? other.Year, Number = Number ?? other.Number, Disc = Disc ?? other.Disc, Cover = ChangesCover ? Cover : other.Cover, RemoveCover = ChangesCover ? RemoveCover : other.RemoveCover
        };

        /// <summary>Toglie i campi che valgono già così, per non riscrivere un file senza motivo.</summary>
        public TagEdit Only(Track track) => new TagEdit
        {
            Title = Title == track.Title ? null : Title, Artist = Artist == track.Artist ? null : Artist, Album = Album == track.Album ? null : Album,
            AlbumArtist = AlbumArtist == track.AlbumArtist ? null : AlbumArtist, Genre = Genre == track.Genre ? null : Genre, Lyrics = Lyrics,
            Year = Year == track.Year ? null : Year, Number = Number == track.Number ? null : Number, Disc = Disc == track.Disc ? null : Disc,
            Cover = Cover, RemoveCover = RemoveCover && (track.Cover == CoverSource.Embedded || track.Cover == CoverSource.Own),
            Artists = Artists, AlbumArtists = AlbumArtists, Genres = Genres, LyricsFromFile = LyricsFromFile
        };

        /// <summary>La modifica che riporta tutto com'è adesso. Serve ad "Annulla".</summary>
        public TagEdit Inverse(Track before, byte[]? coverBefore, string? lyricsBefore) => new TagEdit
        {
            Title = Title == null ? null : before.Title, Artist = Artist == null ? null : before.Artist, Album = Album == null ? null : before.Album,
            AlbumArtist = AlbumArtist == null ? null : before.AlbumArtist, Genre = Genre == null ? null : before.Genre, Lyrics = Lyrics == null ? null : lyricsBefore ?? "",
            Year = Year == null ? (int?)null : before.Year, Number = Number == null ? (int?)null : before.Number, Disc = Disc == null ? (int?)null : before.Disc,
            Cover = ChangesCover ? coverBefore : null, RemoveCover = ChangesCover && coverBefore == null
        };

        /// <summary>Aggiorna il brano in memoria. La copertina e le date del file le sistema chi ha scritto.</summary>
        public void ApplyTo(Track track)
        {
            if (Title != null) track.Title = Title;
            if (Artist != null) track.Artist = Artist;
            if (Album != null) track.Album = Album;
            if (AlbumArtist != null) track.AlbumArtist = AlbumArtist;
            if (Genre != null) track.Genre = Genre;
            if (Year != null) track.Year = Year.Value;
            if (Number != null) track.Number = Number.Value;
            if (Disc != null) track.Disc = Disc.Value;
        }
    }
}
