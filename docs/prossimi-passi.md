# Prossimi passi

Qui si tiene il filo tra una sessione di lavoro e l'altra: gli appunti di chi usa Moosek, che cosa resta da provare, che cosa si può aggiungere. Punto di partenza: versione 1.2.0, 30 dicembre 2026.

**Per riprendere** apri la cartella del progetto in Claude Code e scrivi che cosa vuoi, anche solo «correggi quello che ho segnato in prossimi-passi» oppure descrivi una funzione che vorresti. Tutto il resto è già scritto nel progetto.

## I tuoi appunti

Una riga per ogni cosa che non torna: che cosa facevi, che cosa è successo, che cosa ti aspettavi. Se Moosek ha mostrato un errore, il dettaglio è in `%LOCALAPPDATA%\Moosek\errori.txt`.

-

## Da provare dal vero

Le prove automatiche passano tutte, ma queste cose hanno bisogno di orecchie, mani o dispositivi veri.

- [ ] **Volume uniforme.** Ascolta di fila una canzone registrata forte e una piano, da album diversi. Non deve venire voglia di toccare il volume.
- [ ] **Equalizzatore** (`Ctrl+T`), con le tue cuffie e le tue casse: le regolazioni pronte ti convincono? Muovendo una banda la musica non deve fare schiocchi né distorcere.
- [ ] **Dissolvenza:** scegli 6 secondi e ascolta di fila due canzoni di dischi diversi.
- [x] **Aggiornamento** dalla 1.1 con il nuovo `Moosek-Setup.exe`: fatto il 30 dicembre sulla copia installata, che si è riaperta con le impostazioni di prima.
- [ ] **Cuffie staccate** mentre suona: la musica va in pausa, non esce dalle casse.
- [ ] **Uscita scelta** dal pulsante con i due cursori: stacca quel dispositivo, premi play (suona da quella di Windows), riattaccalo: la musica ci torna.
- [ ] **Trascinamento** da Esplora file: una cartella si aggiunge alla libreria, un file suona, una playlist si aggiunge.
- [ ] **Mini-player** (`Ctrl+M`): resta davanti alle altre finestre e si sposta. Lo stesso tasto riporta la finestra grande.
- [ ] **Barra delle applicazioni:** passando sull'icona di Moosek mentre suona compaiono indietro, pausa e avanti.
- [ ] **Tasti multimediali** della tastiera e delle cuffie, con un'altra finestra davanti.
- [ ] **«Apri con»** sui file musicali. Disinstallando, se un giorno lo farai, chiede se cancellare playlist e impostazioni.
- [ ] **Due schermi con ingrandimento diverso:** spostando la finestra dall'uno all'altro resta nitida e della misura giusta.
- [ ] **Schermo a tocco:** gli elenchi scorrono con il dito.

I limiti già noti sono in fondo al [progetto](superpowers/specs/2026-12-27-moosek-design.md#che-cosa-resta-fuori-o-non-verificato).

## Migliorie possibili

Le otto proposte con la 1.1 sono tutte nella 1.2, insieme all'equalizzatore. Che cosa manca alla versione per Mac è in [macos.md](macos.md). Scrivi le prossime nei tuoi appunti.

**Solo se un giorno lo dai ad altri**

- **Firma digitale:** toglie l'avviso di Windows al primo avvio. Il certificato si paga ogni anno.
- **Tutti i formati senza FFmpeg a parte:** una versione ridotta dentro l'exe. Serve il tuo permesso per scaricare un compilatore e costruirla, e l'exe cresce di alcuni megabyte, da misurare. Alla tua libreria non serve: sono tutti formati che Windows legge da solo.
- **Interfaccia in inglese.**

Streaming, visualizzatori, voti, statistiche, podcast, conversione e sincronizzazione con il telefono restano fuori per scelta, per tenere Moosek leggero.

## Tornare a una versione di prima

Ogni versione consegnata è salvata per intero, con i sorgenti e gli exe. Da un terminale aperto nella cartella del progetto, questo mette i due programmi della 1.0 in un file zip:

```
git archive --format=zip --output=Moosek-1.0.zip v1.0.0 dist
```

Per la 1.1 basta scrivere `v1.1.0`. La 1.0 si apre sui dati della 1.1 e viceversa (provato). Tornando indietro si perdono solo le scelte nate dopo. Le playlist restano: la 1.1 vede quelle con regole come playlist normali, ferme ai brani dell'ultima volta.
