using System;
using System.IO;
using System.Linq;
using System.Text;
using Moosek.Tags;

namespace Moosek.Tests
{
    /// <summary>
    /// Dodici dischi che non esistono, per le immagini del README: non mostrano musica né copertine di altri.
    /// Le copertine le disegna strumenti/copertine.py.
    /// </summary>
    internal static class Showcase
    {
        // album|artista|anno|genere|titoli
        private static readonly string[] Shelf =
        {
            "Quasi estate|Marta Verri|2021|Canzone d'autore|Le sedie in giardino;Quasi estate;Biglietto di ritorno;Pane e finestre;La corriera delle sei;Un cane di nome Agosto;Dopo la pioggia;Ciao, allora",
            "Binari|I Pendolari Stanchi|2018|Rock|Prima corsa;Binario tronco;Coincidenze;Posto finestrino;Galleria;Ultima carrozza;Capolinea",
            "Sale|Teo Marangon|2023|Elettronica|Bassa marea;Controluce;Sale;Reti;Boa 14;Maestrale;Alta marea",
            "Notte di San Rocco|Corale Meccanica|2016|Folk|La banda arriva tardi;Lampadine;Notte di San Rocco;Ballo in piazza;Bengala;Il giorno dopo",
            "Cartoline|Lidia Orsenigo|2020|Pop|Saluti da qui;Francobolli;Tutto bene;Trieste, un martedì;Mi manchi un po';Fermo posta",
            "Terzo piano|Ascensore Fermo|2019|Indie|Il citofono;Terzo piano;Vicini;Luce delle scale;Riunione di condominio;Terrazza",
            "Officina|Dario Lenti Trio|2015|Jazz|Chiave inglese;Limatura;Turno di notte;Olio;Pausa caffè;Cacciavite blues",
            "Il giardino dei venti|Aura Selvatica|2022|Ambient|Semi;Foglia per foglia;Serra;Il giardino dei venti;Rugiada",
            "Domenica sera|Quartetto Brughiera|2014|Classica|Preludio;Lento, quasi niente;Danza;Domenica sera",
            "Luce bassa|Nebbia Fitta|2017|Post rock|Argine;Luce bassa;Pioppi;Statale 16;Sveglia alle quattro",
            "Mille passi|Oreste Nardelli|2012|Canzone d'autore|Scarpe nuove;Salita;Mille passi;La panchina;Discesa",
            "Moto ondoso|Sirio Nove|2024|Elettronica|Oscillo;Moto ondoso;Interferenza;Quadrato;Deriva;Risacca"
        };

        private const string Words = "[00:12.00]Le sedie in giardino le ha spostate il vento\n[00:18.50]Tua madre al telefono dice che è tempo\n[00:25.00]di tirare fuori le magliette chiare\n[00:31.50]e noi due fermi a guardarci tremare\n[00:52.00]È quasi estate, non dirlo a nessuno\n[00:58.50]Teniamoci addosso l'ultimo profumo\n[01:05.00]È quasi estate e non cambia niente\n[01:11.50]ma il cielo stasera è più paziente\n[01:26.00]Ho perso le chiavi, le ho ritrovate\n[01:32.50]in tasca all'inverno con due patate\n[01:39.00]Il gatto ha capito, si è messo al sole\n[01:45.50]Noi siamo più lenti, cerchiamo parole\n[01:58.00]È quasi estate, non dirlo a nessuno\n";

        // Scrivere le etichette di settanta file richiede qualche secondo: si fa una volta sola, poi si copia.
        private static readonly Lazy<(string Folder, int Songs)> Ready = new Lazy<(string, int)>(() => { string folder = new TempFolder().Path; return (folder, Make(folder)); });

        /// <summary>Riempie una cartella vuota.</summary>
        /// <returns>Quanti brani ci ha messo.</returns>
        public static int Fill(string music)
        {
            Copy(Ready.Value.Folder, music);
            return Ready.Value.Songs;
        }

        private static void Copy(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (string file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
            foreach (string folder in Directory.GetDirectories(from)) Copy(folder, Path.Combine(to, Path.GetFileName(folder)));
        }

        private static int Make(string music)
        {
            string song = Path.Combine(music, "lunga.wav");
            WriteSong(song);
            int songs = 0;
            foreach (var disc in Shelf.Select(line => line.Split('|')))
            {
                string folder = Directory.CreateDirectory(Path.Combine(music, disc[1], disc[0])).FullName;
                File.Copy(Signal.Sample(Path.Combine("copertine", disc[0] + ".jpg")), Path.Combine(folder, "cover.jpg"));
                int number = 0;
                foreach (string title in disc[4].Split(';'))
                {
                    number++;
                    bool isLong = title == "Quasi estate" || title == "Notte di San Rocco"; // si vedono in ascolto: devono avere una forma d'onda
                    string file = Path.Combine(folder, $"{number:00} - {title}" + (isLong ? ".wav" : ".mp3"));
                    File.Copy(isLong ? song : Signal.Sample("tono.mp3"), file);
                    TagWriter.Write(file, new TagEdit { Title = title, Artist = disc[1], Album = disc[0], Year = int.Parse(disc[2]), Genre = disc[3], Number = number });
                    if (title == "Quasi estate") File.WriteAllText(Path.ChangeExtension(file, ".lrc"), Words);
                    songs++;
                }
            }
            File.Delete(song);
            return songs;
        }

        /// <summary>Ci mette il disordine che si trova nelle librerie vere: dati scritti male, un disco doppio, copertine mancanti o di un altro disco.</summary>
        /// <returns>Quanti brani ha aggiunto.</returns>
        public static int Mess(string music)
        {
            void Edit(string artist, string album, int number, TagEdit edit) => TagWriter.Write(Directory.GetFiles(Path.Combine(music, artist, album), number.ToString("00") + " *.mp3").Single(), edit);
            foreach (int number in new[] { 4, 5 }) Edit("Teo Marangon", "Sale", number, new TagEdit { Artist = "teo marangon" });
            Edit("I Pendolari Stanchi", "Binari", 2, new TagEdit { Artist = "I pendolari stanchi" });
            Edit("Lidia Orsenigo", "Cartoline", 3, new TagEdit { Title = "03 - Tutto bene" });
            Edit("Ascensore Fermo", "Terzo piano", 4, new TagEdit { Title = "Luce delle scale (2023 Remaster)" });
            Edit("Dario Lenti Trio", "Officina", 5, new TagEdit { Title = "Dario Lenti Trio - Pausa caffè" });
            for (int number = 1; number <= 5; number++) Edit("Nebbia Fitta", "Luce bassa", number, new TagEdit { Genre = "Post Rock, Unknown" });
            Edit("Oreste Nardelli", "Mille passi", 4, new TagEdit { Album = "Il meglio di Oreste Nardelli", Number = 11, Year = 2019 });
            for (int number = 1; number <= 6; number++) Edit("Sirio Nove", "Moto ondoso", number, new TagEdit { Album = "Moto ondoso (CD1)" });
            foreach (string cover in new[] { Path.Combine("Aura Selvatica", "Il giardino dei venti"), Path.Combine("Quartetto Brughiera", "Domenica sera") }) File.Delete(Path.Combine(music, cover, "cover.jpg"));

            string Art(string album) => Signal.Sample(Path.Combine("copertine", album + ".jpg"));
            for (int number = 1; number <= 6; number++) Edit("Lidia Orsenigo", "Cartoline", number, new TagEdit { Cover = File.ReadAllBytes(Art(number == 5 ? "Sale" : "Cartoline")) });

            string album = Path.Combine(music, "Marta Verri", "Quasi estate");
            Copy(album, Path.Combine(music, "Da ordinare", "Marta Verri - Quasi estate"));
            return Directory.GetFiles(album).Count(f => f.EndsWith(".mp3") || f.EndsWith(".wav"));
        }

        /// <summary>Quasi quattro minuti di accordo con le sue strofe e i suoi ritornelli: è la forma d'onda che conta, nessuno lo ascolta.</summary>
        public static void WriteSong(string path)
        {
            const int Rate = 8000, Seconds = 226;
            using var file = new BinaryWriter(File.Create(path), Encoding.ASCII);
            file.Write(Encoding.ASCII.GetBytes("RIFF")); file.Write(36 + Rate * Seconds * 2); file.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); file.Write(16);
            file.Write((short)1); file.Write((short)1); file.Write(Rate); file.Write(Rate * 2); file.Write((short)2); file.Write((short)16); // PCM, un canale, 16 bit
            file.Write(Encoding.ASCII.GetBytes("data")); file.Write(Rate * Seconds * 2);
            for (int i = 0; i < Rate * Seconds; i++)
            {
                double t = (double)i / Rate, turn = 2 * Math.PI * t;
                double part = t >= 52 && t <= 84 || t >= 118 && t < 152 || t >= 176 && t <= 212 ? 1 : t >= 152 && t <= 164 ? 0.32 : 0.58;
                double level = (0.12 + 0.88 * Math.Min(1, t / 9)) * Math.Min(1, Math.Max(0.03, (Seconds - t) / 14)) * part * (0.72 + 0.28 * Math.Sin(turn / 3.4));
                file.Write((short)(32767 * level * (0.30 * Math.Sin(220 * turn) + 0.22 * Math.Sin(277.18 * turn) + 0.18 * Math.Sin(329.63 * turn) + 0.12 * Math.Sin(110 * turn))));
            }
        }
    }
}
