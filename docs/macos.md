# Moosek per macOS

Stesso nucleo della versione per Windows (libreria, etichette, coda, analisi, equalizzatore, ricerche online), finestra riscritta con Avalonia, suono e codec di macOS. Serve macOS 14 o successivo. Il codice è in `src/Moosek.Mac`; [CLAUDE.md](../CLAUDE.md) spiega com'è organizzato.

## Che cosa manca rispetto a Windows

- **«Da sistemare»** non c'è. Si possono modificare i dati a mano, anche di molti brani insieme.
- **Playlist con regole:** quelle che già esistono si leggono, ma non si creano né si cambiano.
- **Mini-player** e **copertina a tutta finestra**.
- **Riordinare trascinando** nelle playlist e nella coda: si fa con `⌥↑` e `⌥↓` o dal menu.
- **FFmpeg da installare con un pulsante:** il pulsante apre le istruzioni.
- **Aggiornamento:** si scarica il DMG nuovo e si sostituisce l'app. Impostazioni e playlist restano.

## Come si prova e si consegna

Da Windows non si compila. Il lavoro lo fa GitHub Actions (`.github/workflows/mac.yml`) a ogni push sul ramo `mac`, su macOS 15 e 26 con processore Apple e su macOS 15 con processore Intel. Compila, esegue le prove, fa il DMG con `strumenti/mac.sh`, lo monta, apre l'app da lì e la fotografa. Resoconti e immagini finiscono nei rami `risultati-arm64`, `risultati-arm64-26` e `risultati-x64`.

Spingendo un'etichetta `v…` succede lo stesso e, se tutto riesce, i DMG di quel giro vengono pubblicati nella pagina delle versioni insieme agli exe di `dist`. Le note vengono da `docs/novita.md`.

## Che cosa resta da provare su un Mac vero

I Mac di GitHub sono macchine virtuali, senza casse e senza nessuno davanti. Restano da provare:

- il suono a orecchio, con casse, cuffie e Bluetooth, e il cambio di uscita mentre suona
- tasti multimediali, Centro di Controllo e comandi delle cuffie
- trackpad, schermi Retina, più schermi, passaggio tra tema chiaro e scuro
- trascinamento dal Finder, «Apri con», permessi sulla cartella Musica
- una libreria grande: tempi, memoria e batteria

## La firma

L'app non è firmata da uno sviluppatore registrato presso Apple, che costa una quota annuale. Per questo macOS la blocca al primo avvio: come sbloccarla è nel [README](../README.md#su-mac). Con un account Apple Developer si possono aggiungere firma e approvazione in `strumenti/mac.sh`.
