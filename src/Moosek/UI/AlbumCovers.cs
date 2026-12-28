using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Moosek.Library;
using Moosek.Tags;

namespace Moosek.UI
{
    /// <summary>Dove mettere una copertina trovata online.</summary>
    internal static class AlbumCovers
    {
        /// <summary>
        /// Accanto ai brani, se la cartella contiene solo questo album: è istantaneo e non riscrive i file. Altrimenti
        /// dentro ciascun file, perché un'immagine nella cartella varrebbe anche per gli altri brani.
        /// </summary>
        public static async Task<EditOutcome> Write(Shell shell, IReadOnlyList<Track> tracks, byte[] image) =>
            OwnsFolder(shell.Library, tracks)
                ? await shell.Core.Tags.SaveFolderCover(tracks, image)
                : await shell.Core.Tags.Apply(tracks.Select(t => (t, new TagEdit { Cover = image })).ToList());

        public static Task Save(Shell shell, IReadOnlyList<Track> tracks, byte[] image, string what) => shell.Write(async () => shell.Report(await Write(shell, tracks, image), what));

        internal static bool OwnsFolder(LibraryService library, IReadOnlyList<Track> tracks)
        {
            string folder = tracks[0].Folder;
            var mine = new HashSet<Track>(tracks);
            return tracks.All(t => string.Equals(t.Folder, folder, System.StringComparison.OrdinalIgnoreCase)) &&
                   library.Tracks.All(t => mine.Contains(t) || !string.Equals(t.Folder, folder, System.StringComparison.OrdinalIgnoreCase));
        }
    }
}
