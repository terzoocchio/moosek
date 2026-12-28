# Prossimi passi

Qui si tiene il filo tra una sessione di lavoro e l'altra: gli appunti di chi usa Moosek, che cosa resta da provare, che cosa si può aggiungere. Punto di partenza: versione 1.1.0, 28 dicembre 2026.

**Per riprendere** apri la cartella del progetto in Claude Code e scrivi che cosa vuoi, anche solo «correggi quello che ho segnato in prossimi-passi» oppure «fai le migliorie 1 e 3». Tutto il resto è già scritto nel progetto.

## I tuoi appunti

Una riga per ogni cosa che non torna: che cosa facevi, che cosa è successo, che cosa ti aspettavi. Se Moosek ha mostrato un errore, il dettaglio è in `%LOCALAPPDATA%\Moosek\errori.txt`.

-

## Da provare dal vero

Le prove automatiche passano tutte, ma queste cose hanno bisogno di orecchie, mani o dispositivi veri.

- [ ] **Volume uniforme.** Ascolta di fila una canzone registrata forte e una piano, da album diversi. Non deve venire voglia di toccare il volume.
- [ ] **Cuffie staccate** mentre suona: la musica va in pausa, non esce dalle casse.
- [ ] **Uscita scelta** dal pulsante con i due cursori: stacca quel dispositivo, premi play (suona da quella di Windows), riattaccalo: la musica ci torna.
- [ ] **Trascinamento** da Esplora file: una cartella si aggiunge alla libreria, un file suona, una playlist si aggiunge.
- [ ] **Mini-player** (`Ctrl+M`): resta davanti alle altre finestre e si sposta. Lo stesso tasto riporta la finestra grande.
- [ ] **Barra delle applicazioni:** passando sull'icona di Moosek mentre suona compaiono indietro, pausa e avanti.
- [ ] **Tasti multimediali** della tastiera e delle cuffie, con un'altra finestra davanti.
- [ ] **Installazione** con `Moosek-Setup.exe`: voce nel menu Start, «Apri con» sui file musicali. Disinstallando chiede se cancellare playlist e impostazioni.
- [ ] **Due schermi con ingrandimento diverso:** spostando la finestra dall'uno all'altro resta nitida e della misura giusta.
- [ ] **Schermo a tocco:** gli elenchi scorrono con il dito.

I limiti già noti sono in fondo al [progetto](superpowers/specs/2026-12-27-moosek-design.md#che-cosa-resta-fuori-o-non-verificato).

## Migliorie possibili

In ordine di quanto rendono rispetto a quanto costano. Nessuna rallenta l'avvio.

| | Che cosa | Perché | Impegno | Peso |
|---|---|---|---|---|
| 1 | **Forma d'onda subito, anche con il computer occupato** | oggi l'analisi ha poca precedenza: con il processore al 100% la forma d'onda e il volume giusto possono farsi aspettare decine di secondi. Basta darla normale al solo brano in ascolto | piccolo | circa due secondi di un processore per ogni brano nuovo, come adesso |
| 2 | **Genere e anno tra i dati mancanti** | 174 brani non hanno il genere e 108 non hanno l'anno. Servono anche a «continua con brani simili» | piccolo | nessuno |
| 3 | **Filtrare gli album per genere o decennio** | con 668 album si trova prima che cosa ascoltare | piccolo | nessuno |
| 4 | **Testo in anticipo o in ritardo** | due tasti per spostarlo rispetto alla musica, e Moosek se lo ricorda per quel brano | piccolo | nessuno |
| 5 | **Preferiti** | un tasto sul brano in ascolto, e una playlist che li raccoglie | piccolo | nessuno |
| 6 | **Playlist con le tue regole** | per esempio «rock degli anni Novanta mai ascoltato», sempre aggiornata | medio | nessuno: si calcola aprendola |
| 7 | **Copertine fuori posto** | un brano rimesso nel suo album può portarsi dietro la copertina dell'altro disco. «Da sistemare» può accorgersene | medio | legge le copertine aprendo la pagina: da misurare |
| 8 | **Dissolvenza tra i brani** | per una festa. Spenta di norma, e mai tra i brani di un album in ordine | medio | due brani letti insieme per pochi secondi |

**Solo se un giorno lo dai ad altri**

- **Firma digitale:** toglie l'avviso di Windows al primo avvio. Il certificato si paga ogni anno.
- **Tutti i formati senza FFmpeg a parte:** una versione ridotta dentro l'exe. Serve il tuo permesso per scaricare un compilatore e costruirla, e l'exe cresce di alcuni megabyte, da misurare. Alla tua libreria non serve: sono tutti formati che Windows legge da solo.
- **Interfaccia in inglese.**

Streaming, equalizzatore, visualizzatori, voti, statistiche, podcast, conversione e sincronizzazione con il telefono restano fuori per scelta, per tenere Moosek leggero.

## Tornare a una versione di prima

Ogni versione consegnata è salvata per intero, con i sorgenti e gli exe. Da un terminale aperto nella cartella del progetto, questo mette i due programmi della 1.0 in un file zip:

```
git archive --format=zip --output=Moosek-1.0.zip v1.0.0 dist
```

La 1.0 si apre sui dati della 1.1 e viceversa (provato). Passando dalla 1.0 si perdono solo le scelte nate con la 1.1: uscita audio, opzioni di ascolto e proposte «lasciate così».
