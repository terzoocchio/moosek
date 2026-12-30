# Moosek

Un lettore per la musica che hai sul PC. È un file solo da un megabyte e mezzo, si apre in circa un secondo anche con migliaia di brani e, quando lo chiudi, non lascia niente in funzione.

**[Scaricalo per Windows o per Mac](https://github.com/terzoocchio/moosek/releases/latest).** È gratuito e a codice aperto. Queste pagine descrivono la versione per Windows; che cosa cambia [su Mac](#su-mac) è più sotto.

![La finestra di Moosek: a sinistra il brano in ascolto con il testo, a destra gli album](docs/immagini/moosek.png)

## Che cosa fa

- **Legge le tue cartelle.** Parte dalla cartella Musica di Windows. Le altre si aggiungono trascinandole nella finestra. Se copi, sposti o cambi un file, se ne accorge.
- **Suona**, senza pause tra un brano e l'altro, con coda, playlist, ordine casuale e ripetizione. Quando lo riapri riprendi da dov'eri.
- **Equalizza il suono** in dieci bande, con nove regolazioni pronte, senza distorcere.
- **Tiene lo stesso volume** tra un brano e l'altro, e finita la coda continua con brani simili della tua libreria.
- **Prende il colore dal disco.** La metà sinistra è la copertina dell'album in ascolto, tinta del suo colore. `F11` la porta a tutta finestra, `Ctrl+M` la riduce a un mini-player che resta in primo piano.
- **Mostra il testo** della canzone. Se esiste quello sincronizzato scorre con la musica, e un clic su una riga porta a quel punto.
- **Modifica i dati** di un brano o di molti insieme: titolo, artista, album, anno, genere, copertina, testo.
- **Mette in ordine la libreria.** «Da sistemare» trova dati mancanti, dati scritti male, doppioni e file con il nome sbagliato, e propone come correggerli.

Non ci sono finestre di conferma. Quello che fai si annulla con `Ctrl+Z`.

![Copertina e testo a tutta finestra](docs/immagini/moosek-testo.png)

Ha un tema chiaro e uno scuro. Se non scegli, segue quello di Windows.

![Moosek con il tema scuro](docs/immagini/moosek-scuro.png)

## Mentre ascolti

Il pulsante con i due cursori, accanto al volume, apre le opzioni di ascolto:

- **Ferma la musica** tra 15, 30, 45 o 60 minuti, a fine brano o a fine album. Allo scadere del tempo la musica sfuma. Sul pulsante compaiono i minuti che mancano.
- **Uscita audio:** quella di Windows, oppure sempre le stesse cuffie, casse o DAC. Se scolleghi quella scelta, Moosek usa quella di Windows finché non torna.
- **Equalizzatore** (`Ctrl+T`). Scegli una regolazione pronta o muovi le dieci bande. Alzando una banda tutto il resto scende quanto basta a non distorcere: se la musica ti sembra piano, alza il volume.
- **Dissolvenza.** Ogni brano sfuma nel successivo in 3, 6 o 10 secondi. Di norma è spenta, e non tocca mai un album ascoltato in ordine.
- **Volume uniforme.** Le canzoni registrate forte si abbassano, quelle piano si alzano fin dove non distorcono. Nell'insieme la musica suona un po' più piano: alza il volume una volta sola. Un album ascoltato in ordine conserva i suoi piani e i suoi forti.
- **Continua con brani simili.** Li vedi in fondo alla coda già durante l'ultimo brano, e lì trovi anche «Ferma qui».

![L'equalizzatore, con il tema scuro](docs/immagini/moosek-equalizzatore.png)

Il **cuore** accanto al titolo mette il brano tra i preferiti. È una playlist come le altre: puoi riordinarla e rinominarla.

Se il testo arriva presto o tardi rispetto alla voce, `Ctrl+Maiusc+Sinistra` lo anticipa e `Ctrl+Maiusc+Destra` lo ritarda. Moosek se lo ricorda per quel brano.

## Ritrovare la musica

- **Filtra**, nella pagina Album, mostra solo un genere o un decennio.
- **Playlist con regole:** scegli genere, anni, ascoltati o no, aggiunti da poco, e la playlist si tiene aggiornata da sola. Per esempio il rock degli anni 90 che non hai mai ascoltato.

Nella pagina Playlist altri tre elenchi si compilano da soli: «Aggiunti di recente», «Più ascoltati» e «Mai ascoltati». Un brano conta come ascoltato dopo la metà, o dopo quattro minuti. Il conteggio resta sul tuo PC.

## Mettere in ordine la libreria

«Da sistemare» ha cinque parti. In tutte vedi com'è adesso e come diventerebbe, scegli con le spunte e puoi annullare.

![La pagina «Da sistemare»: a sinistra i dati scritti male, a destra la correzione proposta](docs/immagini/moosek-in-ordine.png)

| Parte | Che cosa trova | Che cosa fa |
|---|---|---|
| **Dati mancanti** | brani senza titolo, artista, album, copertina, genere o anno | cerca online e riempie solo i campi vuoti |
| **Scritti male** | numeri nel titolo, «(2011 Remaster)», un artista scritto in due modi, brani con l'etichetta di un altro disco | corregge, confrontando i tuoi brani tra loro |
| **Doppioni** | lo stesso album in due cartelle | sposta nel Cestino la copia che scegli |
| **Copertine** | brani con la copertina di un altro disco | mette quella del resto dell'album |
| **Nomi dei file** | file e cartelle con un nome diverso dai dati | li rinomina come `Artista\Album (anno)\01 - Titolo` |

- Sono già spuntate solo le proposte sicure. Tra i doppioni, solo le copie con l'audio identico; tra i nomi, nessuna.
- Se qualcosa va bene com'è, `Canc` o il tasto destro, «Lascia così»: non viene più proposto.
- Playlist, coda e conteggio degli ascolti seguono i file anche quando cambiano nome.
- Conviene andare da sinistra a destra: i nomi dei file vengono dai dati, quindi prima si sistemano quelli.

## Installarlo

Scarica `Moosek-Setup.exe` dalla [pagina delle versioni](https://github.com/terzoocchio/moosek/releases/latest) e aprilo. Non servono i permessi di amministratore. Moosek va nel menu Start e in «Apri con» dei file musicali, e si apre.

Per aprire la musica sempre con Moosek, sceglilo in Impostazioni di Windows, App, App predefinite.

Se preferisci non installare niente, `Moosek.exe` si apre e funziona così com'è. È lo stesso file con un altro nome.

- **Serve** Windows 10 dalla versione 1903, oppure Windows 11.
- **Al primo avvio Windows può avvisarti** che il programma non è riconosciuto, perché non ha una firma digitale a pagamento. Scegli «Ulteriori informazioni», poi «Esegui comunque».
- **Per toglierlo** vai in App e funzionalità. La musica resta dov'è; sulle playlist e sulle impostazioni decidi tu.
- **Per aggiornarlo** apri il nuovo `Moosek-Setup.exe`, anche con Moosek in funzione. Non serve disinstallare: playlist, impostazioni e ascolti restano.

## Su Mac

Serve macOS 14 o successivo. Dalla [pagina delle versioni](https://github.com/terzoocchio/moosek/releases/latest) scarica il DMG «Apple-Silicon» se il tuo Mac ha un processore M1 o successivo, «Intel» se è più vecchio. Aprilo e trascina Moosek in Applicazioni.

**Al primo avvio macOS lo blocca**, perché non ha la firma a pagamento di Apple. Chiudi l'avviso, vai in Impostazioni di Sistema, Privacy e sicurezza, scorri in fondo e scegli «Apri comunque». Si fa una volta sola.

- **Mancano ancora** «Da sistemare», la creazione di playlist con regole, il mini-player e la copertina a tutta finestra. L'elenco completo è in [macos.md](docs/macos.md).
- **Formati:** MP3, M4A, FLAC, WAV e AIFF si aprono da soli. Per gli altri, WMA e OGG compresi, serve FFmpeg: con [Homebrew](https://brew.sh) si installa scrivendo `brew install ffmpeg` nel Terminale.
- **Scorciatoie:** quasi sempre `⌘` al posto di `Ctrl`. L'elenco è nelle impostazioni.
- **I dati** stanno in `~/Library/Application Support/Moosek`, ciò che si ricostruisce in `~/Library/Caches/Moosek`.

## Formati

Moosek apre da solo MP3, M4A e M4B (AAC e ALAC), FLAC, WAV e WMA.

Per tutti gli altri usa [FFmpeg](https://ffmpeg.org), un programma gratuito a parte: OGG, Opus, Speex, APE, WavPack, Musepack, TTA, TAK, Shorten, AIFF, AU, CAF, DSD (DSF e DFF), AC3, DTS, TrueHD, AMR, RealAudio, ATRAC, i moduli tracker (MOD, XM, IT, S3M), la musica delle vecchie console e altri ancora. Se è già sul PC, Moosek lo trova da sé. Se manca, al primo file che lo richiede compare il pulsante per installarlo.

FFmpeg è grande: la versione completa occupa più di 500 MB. Bastano però due dei suoi file, `ffmpeg.exe` e `ffprobe.exe`, copiati accanto a `Moosek.exe` o in `%LOCALAPPDATA%\Moosek\ffmpeg`.

Restano fuori:

- i **MIDI**, che sono spartiti e non registrazioni
- i file **protetti da DRM**, come i vecchi acquisti M4P e certi WMA

Se un formato non prevede etichette scrivibili, le modifiche le ricorda Moosek e il file non cambia.

## Scorciatoie

| Tasti | Che cosa fanno |
|---|---|
| `Spazio` | riproduci o metti in pausa |
| `Ctrl+Destra`, `Ctrl+Sinistra` | brano successivo, precedente |
| `Maiusc+Destra`, `Maiusc+Sinistra` | avanti, indietro di 5 secondi |
| `Ctrl+Su`, `Ctrl+Giù` | volume (anche con la rotella sulla copertina) |
| una lettera qualsiasi, o `Ctrl+F` | cerca |
| `Invio` | riproduci il brano scelto |
| `Ctrl+Invio` | riproduci dopo quello in ascolto |
| `Ctrl+E` | modifica i dettagli |
| `Ctrl+Z` | annulla |
| `Canc` | togli dalla playlist o dalla coda |
| `Ctrl+1` `2` `3` `4` `5` | brani, album, artisti, playlist, da sistemare |
| `Ctrl+L` | vai al brano in ascolto |
| `Ctrl+D` | metti o togli il brano in ascolto dai preferiti |
| `Ctrl+T` | equalizzatore |
| `Ctrl+Maiusc+Sinistra`, `Ctrl+Maiusc+Destra` | testo in anticipo, in ritardo |
| `Ctrl+M` | mini-player |
| `F11` | copertina e testo a tutta finestra |
| `Esc` | indietro |
| `F1` | questo elenco |

Funzionano anche i tasti multimediali della tastiera e delle cuffie.

## I tuoi file

Per scrivere le etichette Moosek lavora su una copia, la rilegge, controlla che l'audio sia lo stesso e solo allora la mette al posto dell'originale. Se va via la corrente a metà, l'originale è ancora lì.

Moosek non elimina mai la tua musica. I doppioni che scegli di togliere finiscono nel Cestino, dopo un ultimo confronto con la copia che resta, e se il Cestino non si può usare restano dove sono. Rinominando non sovrascrive niente.

Quando sposta un album porta con sé copertina, libretto e note, se la cartella ha il nome dell'album. Da una cartella qualsiasi, come Download, prende solo i brani e la loro copertina: il resto è tuo e resta dov'è.

Nelle cartelle scrive solo quando glielo chiedi: le etichette nei brani, i nomi nuovi, e una copertina trovata online come `cover.jpg` quando la cartella contiene un solo album.

| Dove | Che cosa |
|---|---|
| `%APPDATA%\Moosek` | impostazioni, playlist (`.m3u8`, leggibili da altri lettori), conteggio degli ascolti, punto in cui eri |
| `%LOCALAPPDATA%\Moosek` | indice, copertine, testi, forme d'onda e volumi misurati. Si può cancellare: si ricostruisce |

`Moosek.exe --profilo D:\Moosek` tiene invece tutto in quella cartella, per esempio su una chiavetta.

## Internet

Moosek va online in due casi: quando cerchi dati e copertine (Deezer e iTunes) e quando a un brano manca il testo (LRCLIB). Ai servizi arrivano titolo, artista, album e durata del brano, nient'altro. Non ci sono account, e quello che ascolti non lo sa nessuno. La ricerca dei testi si spegne nelle impostazioni, e senza connessione il resto funziona.

## Se qualcosa non torna

- **Una vecchia playlist non si vede.** Moosek mostra quelle che trova nelle cartelle solo se almeno un brano esiste ancora, e se non ripetono semplicemente la cartella in cui stanno.
- **Un brano appare senza dati.** Se è su OneDrive e non è ancora scaricato, Moosek ne mostra solo il nome per non scaricarlo di nascosto. Si completa quando il file è sul PC.
- **C'è stato un errore.** Il dettaglio è in `%LOCALAPPDATA%\Moosek\errori.txt`.

## Per chi vuole metterci le mani

Moosek è scritto in C# con WPF, su .NET Framework 4.8. Per compilarlo serve un .NET SDK. È stato provato con il 3.1; quelli più recenti dovrebbero andare bene allo stesso modo:

```
powershell -ExecutionPolicy Bypass -File compila.ps1
```

Il risultato finisce in `dist`. Con `-Prove` esegue prima le prove automatiche, che richiedono anche FFmpeg. Si possono eseguire anche da sole, o un gruppo alla volta, con `prove.ps1`: le istruzioni sono all'inizio del file.

| Cartella | Contenuto |
|---|---|
| `src/Moosek` | il programma per Windows, e il nucleo in comune con quello per Mac |
| `src/Moosek.Mac` | la versione per Mac: finestra, suono e codec. Si compila solo su un Mac, con .NET 10 |
| `tests` | le prove, su file sintetici, per i due sistemi |
| `strumenti` | gli script che hanno prodotto icone, marchio, carattere e le copertine inventate delle immagini qui sopra, e uno che occupa i processori per provare Moosek a computer pieno |
| `docs` | [il progetto](docs/superpowers/specs/2026-12-27-moosek-design.md), con le scelte e le ragioni, e i piani di lavoro della [prima versione](docs/superpowers/plans/2026-12-27-moosek.md) e della [1.1](docs/superpowers/plans/2026-12-28-moosek-otto-funzioni.md) |

[CLAUDE.md](CLAUDE.md) spiega com'è fatto dentro e dove ci si aggancia per aggiungere qualcosa. In [prossimi passi](docs/prossimi-passi.md) ci sono le cose da provare dal vero e le migliorie possibili.

## Licenze

Moosek ha licenza [MIT](LICENSE): puoi usarlo, cambiarlo e ridistribuirlo.

Dentro `Moosek.exe` ci sono [TagLibSharp](https://github.com/mono/taglib-sharp) (LGPL 2.1), il carattere [National Park](https://github.com/benhoepner/National-Park) (OFL 1.1) e le icone [Phosphor](https://phosphoricons.com) (MIT). I testi completi si leggono dalle impostazioni, in fondo. La versione per Mac contiene anche [Avalonia](https://avaloniaui.net), [SkiaSharp](https://github.com/mono/SkiaSharp), HarfBuzz e [.NET](https://dotnet.microsoft.com): i loro testi sono in `src/Moosek.Mac/Licenze`. FFmpeg non è incluso.
