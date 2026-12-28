# Moosek

Un lettore per la musica che hai sul PC. È un file solo da poco più di un megabyte, si apre in circa un secondo anche con migliaia di brani e, quando lo chiudi, non lascia niente in funzione.

![La finestra di Moosek: a sinistra il brano in ascolto con il testo, a destra gli album](docs/immagini/moosek.png)

## Che cosa fa

- **Legge le tue cartelle.** Parte dalla cartella Musica di Windows. Le altre si aggiungono trascinandole nella finestra. Se copi, sposti o cambi un file, se ne accorge.
- **Suona**, senza pause tra un brano e l'altro, con coda, playlist, ordine casuale e ripetizione. Quando lo riapri riprendi da dov'eri.
- **Prende il colore dal disco.** La metà sinistra è la copertina dell'album in ascolto, tinta del suo colore. `F11` la porta a tutta finestra, `Ctrl+M` la riduce a un mini-player che resta in primo piano.
- **Mostra il testo** della canzone. Se esiste quello sincronizzato scorre con la musica, e un clic su una riga porta a quel punto.
- **Modifica i dati** di un brano o di molti insieme: titolo, artista, album, anno, genere, copertina, testo.
- **Trova online quello che manca.** «Da sistemare» raccoglie i brani senza titolo, artista, album o copertina, cerca e propone. Scrive solo ciò che lasci spuntato, e solo nei campi vuoti.

Non ci sono finestre di conferma. Quello che fai si annulla con `Ctrl+Z`.

![Copertina e testo a tutta finestra](docs/immagini/moosek-testo.png)

Ha un tema chiaro e uno scuro. Se non scegli, segue quello di Windows.

![Moosek con il tema scuro](docs/immagini/moosek-scuro.png)

## Installarlo

Apri `dist\Moosek-Setup.exe`. Non servono i permessi di amministratore. Moosek va nel menu Start e in «Apri con» dei file musicali, e si apre.

Per aprire la musica sempre con Moosek, sceglilo in Impostazioni di Windows, App, App predefinite.

Se preferisci non installare niente, `dist\Moosek.exe` si apre e funziona così com'è. È lo stesso file con un altro nome.

- **Serve** Windows 10 dalla versione 1903, oppure Windows 11.
- **Al primo avvio Windows può avvisarti** che il programma non è riconosciuto, perché non ha una firma digitale a pagamento. Scegli «Ulteriori informazioni», poi «Esegui comunque».
- **Per toglierlo** vai in App e funzionalità. La musica resta dov'è; sulle playlist e sulle impostazioni decidi tu.
- **Per aggiornarlo** apri il nuovo `Moosek-Setup.exe`, anche con Moosek in funzione.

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
| `Ctrl+1` `2` `3` `4` | brani, album, artisti, playlist |
| `Ctrl+L` | vai al brano in ascolto |
| `Ctrl+M` | mini-player |
| `F11` | copertina e testo a tutta finestra |
| `Esc` | indietro |
| `F1` | questo elenco |

Funzionano anche i tasti multimediali della tastiera e delle cuffie.

## I tuoi file

Per scrivere le etichette Moosek lavora su una copia, la rilegge, controlla che l'audio sia lo stesso e solo allora la mette al posto dell'originale. Se va via la corrente a metà, l'originale è ancora lì.

Moosek non cancella mai la tua musica. Nelle cartelle scrive solo quando salvi qualcosa: le etichette nei brani, e una copertina trovata online come `cover.jpg` quando la cartella contiene un solo album.

| Dove | Che cosa |
|---|---|
| `%APPDATA%\Moosek` | impostazioni, playlist (`.m3u8`, leggibili da altri lettori), punto in cui eri |
| `%LOCALAPPDATA%\Moosek` | indice, copertine, testi e forme d'onda. Si può cancellare: si ricostruisce |

`Moosek.exe --profilo D:\Moosek` tiene invece tutto in quella cartella, per esempio su una chiavetta.

## Internet

Moosek va online in due casi: quando cerchi dati e copertine (Deezer e iTunes) e quando a un brano manca il testo (LRCLIB). Ai servizi arrivano titolo, artista, album e durata del brano, nient'altro. Non ci sono account né statistiche. La ricerca dei testi si spegne nelle impostazioni, e senza connessione il resto funziona.

## Se qualcosa non torna

- **Una vecchia playlist non si vede.** Moosek mostra quelle che trova nelle cartelle solo se almeno un brano esiste ancora, e se non ripetono semplicemente la cartella in cui stanno.
- **Un brano appare senza dati.** Se è su OneDrive e non è ancora scaricato, Moosek ne mostra solo il nome per non scaricarlo di nascosto. Si completa quando il file è sul PC.
- **C'è stato un errore.** Il dettaglio è in `%LOCALAPPDATA%\Moosek\errori.txt`.

## Per chi vuole metterci le mani

Moosek è scritto in C# con WPF, su .NET Framework 4.8. Per compilarlo serve un .NET SDK. È stato provato con il 3.1; quelli più recenti dovrebbero andare bene allo stesso modo:

```
powershell -ExecutionPolicy Bypass -File compila.ps1
```

Con `-Prove` esegue prima le prove automatiche, che richiedono anche FFmpeg. Il risultato finisce in `dist`.

| Cartella | Contenuto |
|---|---|
| `src/Moosek` | il programma |
| `tests/Moosek.Tests` | le prove, su file sintetici |
| `strumenti` | gli script che hanno prodotto icona, marchio e carattere |
| `docs` | [il progetto](docs/superpowers/specs/2026-12-27-moosek-design.md), con le scelte e le ragioni, e il [piano di lavoro](docs/superpowers/plans/2026-12-27-moosek.md) |

## Licenze

Dentro `Moosek.exe` ci sono [TagLibSharp](https://github.com/mono/taglib-sharp) (LGPL 2.1), il carattere [National Park](https://github.com/benhoepner/National-Park) (OFL 1.1) e le icone [Phosphor](https://phosphoricons.com) (MIT). I testi completi si leggono dalle impostazioni, in fondo. FFmpeg non è incluso.
