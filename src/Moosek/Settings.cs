using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Moosek
{
    /// <summary>
    /// Le preferenze e la forma della finestra. Ogni proprietà finisce nel file con il proprio nome;
    /// quelle assenti tengono il valore iniziale, quindi aggiungerne una non richiede altro.
    /// </summary>
    internal sealed class Settings
    {
        private string _path = "";

        public List<string> Folders { get; set; } = new List<string>();
        public List<string> HiddenPlaylists { get; set; } = new List<string>();
        /// <summary>Il nome della playlist che raccoglie i preferiti: è una come le altre, nasce con il primo.</summary>
        public string Favorites { get; set; } = "Preferiti";
        /// <summary>Ciò che "Da sistemare" segnalava e che all'utente va bene così.</summary>
        public List<string> LeftAlone { get; set; } = new List<string>();
        /// <summary>auto, chiaro o scuro.</summary>
        public string Theme { get; set; } = "auto";
        /// <summary>Cerca i testi su internet quando mancano.</summary>
        public bool OnlineLyrics { get; set; } = true;

        /// <summary>Tutti i brani allo stesso livello.</summary>
        public bool EvenVolume { get; set; } = true;
        public bool Equalizer { get; set; }
        /// <summary>Per quanti secondi un brano sfuma nel successivo. Zero: si attaccano senza pause.</summary>
        public int Crossfade { get; set; }
        /// <summary>I decibel delle dieci bande. Restano anche a equalizzatore spento.</summary>
        public string Bands { get; set; } = "";
        /// <summary>Finita la coda, si prosegue con brani simili.</summary>
        public bool KeepPlaying { get; set; } = true;
        /// <summary>L'uscita audio scelta e il suo nome, da mostrare anche quando è scollegata. Vuoti: quella di Windows.</summary>
        public string Output { get; set; } = "";
        public string OutputName { get; set; } = "";

        public double Volume { get; set; } = 0.8;
        public bool Shuffle { get; set; }
        /// <summary>no, tutto o uno.</summary>
        public string Repeat { get; set; } = "no";

        // Posto e misura della finestra in pixel dello schermo. Finché il posto non si conosce, la misura è quella con cui cominciare.
        public double WindowLeft { get; set; } = double.NaN;
        public double WindowTop { get; set; } = double.NaN;
        public double WindowWidth { get; set; } = 1180;
        public double WindowHeight { get; set; } = 760;
        public bool Maximized { get; set; }
        public double SleeveWidth { get; set; } = 340;
        public double MiniLeft { get; set; } = double.NaN;
        public double MiniTop { get; set; } = double.NaN;

        public string Section { get; set; } = "brani";
        /// <summary>Che cosa mostra la Copertina sotto i comandi: testo o coda.</summary>
        public string Panel { get; set; } = "testo";
        public string TrackSort { get; set; } = "titolo";
        public bool TrackSortDescending { get; set; }
        public string AlbumSort { get; set; } = "titolo";
        /// <summary>I colori dell'ultimo disco, con cui si riapre la finestra. Vuoto: nessun disco.</summary>
        public string SleeveColors { get; set; } = "";

        public static Settings Load(string path)
        {
            var settings = new Settings { _path = path };
            bool known = false;
            try
            {
                var file = Json.Parse(File.ReadAllText(path));
                foreach (var property in Properties)
                {
                    var value = file[Name(property)];
                    if (value.IsMissing) continue;
                    if (property.PropertyType == typeof(string)) property.SetValue(settings, value.Text);
                    else if (property.PropertyType == typeof(bool)) property.SetValue(settings, value.True);
                    else if (property.PropertyType == typeof(double)) property.SetValue(settings, value.Number);
                    else if (property.PropertyType == typeof(int)) property.SetValue(settings, value.Number is double n && Math.Abs(n) < int.MaxValue ? (int)n : 0);
                    else property.SetValue(settings, value.Items.Select(i => i.Text).ToList());
                }
                known = true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is FormatException) { settings = new Settings { _path = path }; }
            if (!known) settings.Folders.Add(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic)); // chi ha tolto tutte le cartelle l'ha voluto; qui invece si comincia
            return settings;
        }

        public void Save()
        {
            if (_path.Length == 0) return;
            var fields = Properties.Where(p => !(p.GetValue(this) is double d && double.IsNaN(d))).ToDictionary(Name, p => (object?)p.GetValue(this));
            try { AtomicFile.Write(_path, Json.Write(fields)); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }

        private static IEnumerable<PropertyInfo> Properties => typeof(Settings).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite);
        private static string Name(PropertyInfo property) => char.ToLowerInvariant(property.Name[0]) + property.Name.Substring(1);
    }
}
