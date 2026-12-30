using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Moosek.Library;
using Moosek.Tags;

namespace Moosek.Online
{
    /// <summary>Quello che si sa di un brano prima di cercarlo.</summary>
    internal sealed class Wanted
    {
        public string Title = "", Artist = "", Album = "";
        public TimeSpan Duration;
        /// <summary>Le cartelle che lo contengono, dalla più vicina: spesso sono album e artista.</summary>
        public string[] FolderHints = new string[0];

        public static Wanted From(Track track)
        {
            var guess = track.Guess;
            bool titled = !Placeholder.IsTitle(track.Title);
            return new Wanted
            {
                Title = titled ? track.Title : guess.Title ?? "",
                Artist = !Placeholder.IsArtist(track.Artist) ? track.Artist : !Placeholder.IsArtist(track.AlbumArtist) ? track.AlbumArtist : titled ? "" : guess.Artist ?? "",
                Album = !Placeholder.IsAlbum(track.Album) ? track.Album : guess.Album ?? "",
                Duration = track.Duration,
                FolderHints = Catalog.AlbumFolder(track.Folder).Split(Here.Slash).Reverse().Take(2).Where(f => !f.EndsWith(":", StringComparison.Ordinal)).ToArray()
            };
        }
    }

    /// <summary>Una risposta dei servizi online.</summary>
    internal sealed class Candidate
    {
        public string Title { get; set; } = "";
        public string Artist { get; set; } = "";
        public string Album { get; set; } = "";
        public string AlbumArtist { get; set; } = "";
        public string Genre { get; set; } = "";
        public int Year { get; set; }
        public int Number { get; set; }
        public int Disc { get; set; }
        public TimeSpan Duration { get; set; }
        public string CoverUrl { get; set; } = "";
        public string ThumbUrl { get; set; } = "";
        public string Source { get; set; } = "";
        public long TrackId, AlbumId;
        /// <summary>Il servizio la vende come ristampa: la sua data non è quella del disco.</summary>
        public bool IsReissue;
        /// <summary>Ha già numero, genere e anno dell'album.</summary>
        public bool IsComplete;
        public double Score { get; set; }
        /// <summary>Si può applicare senza chiedere: titolo, artista e durata combaciano.</summary>
        public bool IsSafe { get; set; }

        public string DurationText => Duration > TimeSpan.Zero ? Text.Duration(Duration) : "";

        /// <summary>La modifica che riempie solo i campi vuoti del brano.</summary>
        public TagEdit Fill(Track track)
        {
            bool sameAlbum = Placeholder.IsAlbum(track.Album) || TrackMatcher.Likeness(track.Album, Album) > 0.8;
            return new TagEdit
            {
                Title = Placeholder.IsTitle(track.Title) ? NotEmpty(Title) : null,
                Artist = Placeholder.IsArtist(track.Artist) ? NotEmpty(Artist) : null,
                Album = Placeholder.IsAlbum(track.Album) ? NotEmpty(Album) : null,
                AlbumArtist = Placeholder.IsArtist(track.AlbumArtist) && sameAlbum ? NotEmpty(AlbumArtist) : null,
                Genre = track.Genre.Length == 0 || Genres.IsMeaningless(track.Genre) ? NotEmpty(Genre) : null,
                Year = track.Year == 0 && Year > 0 && sameAlbum ? Year : (int?)null,
                Number = track.Number == 0 && Number > 0 && sameAlbum ? Number : (int?)null, // la traccia di un altro disco sarebbe un errore
                Disc = track.Disc == 0 && Disc > 0 && sameAlbum && Number > 0 ? Disc : (int?)null
            };
        }

        /// <summary>La modifica che prende tutto ciò che il servizio sa.</summary>
        public TagEdit Everything() => new TagEdit
        {
            Title = NotEmpty(Title), Artist = NotEmpty(Artist), Album = NotEmpty(Album), AlbumArtist = NotEmpty(AlbumArtist), Genre = NotEmpty(Genre),
            Year = Year > 0 ? Year : (int?)null, Number = Number > 0 ? Number : (int?)null, Disc = Disc > 0 ? Disc : (int?)null
        };

        private static string? NotEmpty(string text) => text.Length == 0 ? null : text;
    }
}
