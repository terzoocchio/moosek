# Moosek, progetto

27 dicembre 2026

## Che cos'è

Un lettore musicale per Windows che apre la musica che hai già sul disco. Fa poche cose:

1. legge le cartelle di musica e le tiene aggiornate, in **qualsiasi formato audio** (requisito aggiunto il 27 dicembre)
2. suona, con una coda e delle playlist
3. mostra la copertina
4. modifica i metadati, di un brano o di molti insieme
5. trova online i metadati e le copertine che mancano
6. trova online i testi, sincronizzati quando esistono

**Fuori dal progetto, di proposito:** streaming, equalizzatore, visualizzatori, voti, statistiche, podcast, conversione, sincronizzazione con il telefono, cancellazione di file dal disco.

## Vincoli misurabili

| Vincolo | Obiettivo |
|---|---|
| Distribuzione | un solo exe di 1,3 MB, nessun runtime da installare. Per i formati meno comuni si appoggia a FFmpeg |
| Avvio a caldo con 8.000 brani | entro 1 secondo su questo PC (i7-4700MQ del 2013), a PC scarico |
| Prima lettura di 8.000 brani | entro 15 secondi su questo PC, con la finestra già usabile. Misurati 8-10 |
| CPU da fermo | circa 0% |
| CPU in riproduzione | entro il 3% |
| Ricerca su 10.000 brani | entro 16 ms per tasto premuto |
| File dell'utente | mai corrotti, nemmeno se manca la corrente durante un salvataggio |

## Tecnologia

**Scelta: WPF su .NET Framework 4.8, C# 8.** È dentro ogni Windows 10 (1903+) e 11, quindi l'exe non si porta dietro niente. Si compila con l'SDK 3.1 già presente su questo PC. Misurato con un prototipo: 0,57 s di avvio a caldo, un solo processo.

Alternative scartate:

- **Electron, o WebView2.** La grafica sarebbe più comoda da scrivere, ma ogni finestra avvia Chromium: 6-7 processi e 150-250 MB. È il contrario di "molto leggero".
- **.NET 10 o Tauri.** Validi, ma il primo chiede un runtime da 55 MB (o un pacchetto da 70-150 MB) e il secondo l'installazione di Rust e dei compilatori C++.

Componenti esterni:

- **TagLibSharp** (LGPL 2.1), lettura e scrittura dei tag. È incorporato nell'exe.
- **FFmpeg**, programma separato. È ciò che permette di leggere qualsiasi formato: 222 decodificatori audio nella versione provata.

L'audio passa da due strade:

1. **I codec di Windows** per MP3, M4A/AAC/ALAC, FLAC, WAV e WMA. Partono in pochi millisecondi e non servono componenti in più.
2. **FFmpeg** per tutto il resto, e come seconda possibilità quando Windows non riesce a leggere un file comune. Gira in un processo a parte, quindi un file rotto non può far cadere Moosek.

FFmpeg si cerca accanto all'exe, in `%LOCALAPPDATA%\Moosek\ffmpeg`, nel `PATH` e tra i programmi di winget. Se manca, i formati di Windows funzionano lo stesso. Quando serve, un pulsante apre una finestra visibile che lo installa con `winget`.

*Perché non dentro l'exe:* nelle versioni pronte ognuno dei due programmi che servono pesa da 80 a 190 MB, almeno sessanta volte Moosek. Una versione ridotta ai soli decodificatori audio andrebbe compilata da sorgente con un compilatore da scaricare, passo che su questo PC non è stato autorizzato.

L'uscita audio usa direttamente WASAPI, che fa parte di Windows.

## Direzione visiva

Il soggetto è l'alce: il cartello stradale giallo di "attenzione alci", con i palchi fatti di barre di equalizzatore. Da qui vengono il marchio, il colore a riposo e la forma d'onda.

**Principi**

1. **Il disco decide il colore.** La finestra è divisa in due. A sinistra la *Copertina*, un campo di colore piatto preso dall'album in ascolto. A destra lo *Scaffale*, neutro. Tutta l'audacia sta nella metà sinistra.
2. **Inchiostro piatto.** Niente ombre, vetro, sfocature o gradienti. È una scelta estetica, e non costa nulla alla GPU.
3. **Copertine quadrate, comandi tondi.** Le buste dei dischi hanno gli spigoli. Barre, pulsanti e cursori sono arrotondati come le punte dei palchi.
4. **La navigazione è il titolo.** Brani, Album, Artisti e Playlist sono scritti in grande in cima allo Scaffale. Non c'è una barra laterale.
5. **Un oggetto, tre misure.** La stessa Copertina è mini-player, pannello o schermo intero.

**Colori**

| Nome | Valore | Uso |
|---|---|---|
| Segnale | `#FFC70F` | Copertina quando non suona nulla, icona |
| Zoccolo | `#1A1814` | inchiostro sul giallo |
| Neve | `#FFFFFF` | Scaffale, tema chiaro |
| Notte | `#181818` | Scaffale, tema scuro |
| Divieto | `#C4161C` | solo errori |
| (dal disco) | calcolato | fondo e inchiostro della Copertina, accento nello Scaffale |

Il fondo e l'inchiostro presi dalla copertina passano per OKLCH. La luminosità viene spostata finché il testo principale non ha contrasto di almeno 7:1 e quello secondario di almeno 4,5:1. Nessuna copertina può rendere illeggibile l'interfaccia.

Un disco senza copertina prende uno di cinque colori da segnale stradale, sempre lo stesso per lo stesso album. Con il contrasto elevato di Windows valgono solo i colori di sistema: ciò che è scelto si riconosce da un contorno, perché le sfumature lì si perdono.

**Carattere.** National Park (licenza OFL), ricavato dalle insegne fresate dei parchi nazionali. Ha i terminali tondi, come le barre. Copre tutti gli accenti europei e ha le cifre tabellari; per gli altri alfabeti interviene Segoe UI.

## Struttura della finestra

```
┌───────────────────────┬────────────────────────────────────────────────────┐
│                       │  Cerca, o inizia a scrivere                 ⚙ ─ ▢ ✕ │
│                       │                                                    │
│   copertina a filo    │  Brani  Album  Artisti  Playlist   Da sistemare 214 │
│   (340 × 340)         │                                                    │
│                       │  Titolo               Album                 Durata │
│                       │  ▣ Titolo             Album                   3:42 │
├───────────────────────┤    Artista                                         │
│ Titolo del brano      │  ▣ Titolo             Album                   4:05 │
│ Artista               │    Artista                                         │
│ ▂▃▅▇▆▅▃▂▃▅▆▇▇▆▅▃▂▁▂▃  │  ▣ ...                                             │
│ 1:23             4:05 │                                                    │
│  ⤨   ⏮   (▶)   ⏭   ↻  │                                                    │
│ Testo  Coda        🔊 │                                                    │
│ riga cantata          │                                                    │
│ riga successiva       │                                                    │
└───────────────────────┴────────────────────────────────────────────────────┘
```

- **Sotto i 720 px di larghezza** resta solo la Copertina: è il mini-player. `Ctrl+M` lo attiva e lo tiene in primo piano. I pulsanti della finestra compaiono al passaggio del mouse. Ingrandirlo vuol dire rivolere la finestra intera, grande.
- **`F11` o clic sulla copertina:** la Copertina riempie la finestra, con il testo in grande.
- Il divisore tra le due metà si trascina.

**Le viste dello Scaffale**

- **Brani:** elenco ordinabile per colonna.
- **Album:** griglia di copertine, poi pagina dell'album.
- **Artisti** e **Playlist:** elenco a sinistra, contenuto a destra.
- **Da sistemare:** i brani a cui manca qualcosa (vedi sotto).
- **Ricerca:** artisti, album e brani insieme, aggiornati a ogni tasto.
- **Modifica:** foglio che entra da destra, senza coprire la musica in ascolto.

Posizione e misura della finestra si ricordano in pixel veri, così valgono anche con schermi di densità diversa. Una finestra rimasta fuori dagli schermi collegati torna in vista.

## Principi d'uso

1. **Nessuna finestra di dialogo.** Unica eccezione, i selettori di file e cartelle di Windows.
2. **Si scrive e si cerca.** Qualunque lettera premuta fuori da un campo di testo avvia la ricerca.
3. **Si annulla, non si conferma.** Ogni modifica (tag, playlist, coda) mostra "Annulla" e risponde a `Ctrl+Z`. Il pulsante di un avviso annulla proprio quell'azione, anche se intanto se ne sono fatte altre. Unica domanda in tutto Moosek: disinstallandolo, se tenere playlist e impostazioni.
4. **L'automazione propone.** I dati trovati online si vedono prima di scriverli. In blocco si applicano solo le corrispondenze sicure, e si riempiono solo i campi vuoti.
5. **Mouse e tastiera alla pari.** Tutto è raggiungibile da entrambi, con il fuoco sempre visibile.
6. **Prima apertura senza configurazione.** Legge subito la cartella Musica di Windows. I palchi dell'alce crescono con l'avanzamento.
7. **Riprende da dove eri:** brano, posizione, coda, finestra.
8. **Rispetta il sistema:** tema chiaro o scuro, animazioni ridotte, contrasto elevato, DPI, tasti multimediali, tocco.
9. **Quello che scrivi non si perde.** Un foglio chiuso a metà si riapre con "Riapri". Se un salvataggio non riesce, il foglio torna com'era.

## Componenti

Un solo progetto con confini per spazio dei nomi. Tutto tranne `UI` funziona e si prova senza finestra. `Core` li mette insieme, `Installation` pensa a installare e togliere.

| Parte | Compito |
|---|---|
| `Library` | `Track`, indice binario, scansione incrementale, sorveglianza cartelle, ricerca, album e artisti, playlist M3U8 |
| `Tags` | lettura e scrittura sicura dei tag, copertine, annullamento |
| `Audio` | decodifica con Windows e con FFmpeg, uscita WASAPI, passaggio senza pause tra brani, forma d'onda |
| `Playback` | coda, casuale, ripetizione, ripresa della sessione |
| `Online` | Deezer e iTunes per i metadati, LRCLIB per i testi, punteggio di corrispondenza, limiti di frequenza |
| `UI` | finestra, viste, tema e colori, comandi multimediali di Windows |

### Libreria

L'indice sta in memoria ed è salvato in un file binario unico, scritto in modo atomico. All'avvio si mostra l'indice salvato, poi una scansione in sottofondo confronta dimensione e data di ogni file e rilegge solo ciò che è cambiato. I file di OneDrive non ancora scaricati si elencano per nome e non vengono scaricati. Di ogni file si leggono solo le etichette: se un MP3 ha una copertina lo dice il nome del blocco, e l'immagine si carica solo quando va mostrata.

Gli album si raggruppano per nome dell'album più artista dell'album. Se quest'ultimo manca si usa la cartella, così le compilation restano intere. Le sottocartelle `CD1`, `CD2` contano come una sola.

Un'immagine nella cartella fa da copertina solo se lì dentro c'è un album solo. In una cartella con di tutto darebbe la stessa copertina a canzoni qualsiasi.

Un file spostato o rinominato si riconosce da dimensione e data: conserva il suo posto nelle playlist e ciò che Moosek ricorda di lui. Le cartelle si ricontrollano quando smettono di cambiare da un secondo e mezzo, e comunque ogni venti secondi durante una copia lunga.

**Avvio.** La finestra compare già piena: l'indice si legge mentre la si costruisce, e i colori dell'ultimo disco si conoscono dalle impostazioni. La rete, i tasti multimediali e tutto ciò che non serve a mostrare i brani si preparano al primo uso.

### Coda e playlist

La coda ha due parti. Prima i brani messi in coda a mano, poi il resto di ciò che si stava ascoltando (l'album, la playlist, l'elenco). "Riproduci" va in ordine, "A caso" mescola. Tornando indietro oltre l'inizio dell'ascolto si va al brano precedente dello stesso album.

Le playlist di Moosek sono file `.m3u8`. Quelle trovate nelle cartelle di musica non si riscrivono: alla prima modifica ne nasce una copia. Non si mostrano se nessuno dei loro brani esiste più, o se elencano soltanto la cartella in cui stanno.

La sessione salva il brano, il punto, la coda messa a mano e fino a mille brani intorno a quello in ascolto, compresi i file aperti da fuori della libreria.

### Scrittura dei tag

1. copia del file nella stessa cartella, con il nome `~moosek-<nome del file>.tmp`
2. scrittura dei tag sulla copia
3. rilettura della copia: durata, formato e quantità di audio devono coincidere con l'originale
4. scrittura su disco e scambio in una sola operazione (`MoveFileEx`)

L'originale resta intatto fino all'ultimo passo. Una copia rimasta da un'interruzione si toglie dopo un giorno, solo se il brano è al suo posto. Si può modificare anche il brano in ascolto: il decodificatore di Windows apre i file permettendone la sostituzione, quello di FFmpeg lascia il file per il tempo dello scambio e riprende dallo stesso campione.

**Copertine.** Quella trovata online per un album diventa `cover.jpg` nella cartella, se la cartella contiene solo quell'album. È istantaneo, non riscrive i brani e la vedono anche gli altri lettori. Altrimenti entra nei file.

**Chiudendo mentre si scrive** la finestra sparisce subito, la musica si ferma e Moosek esce a lavoro finito. Se qualcosa non si può salvare la finestra torna per dirlo. Se intanto si riapre Moosek, è sempre lui. Un aggiornamento, una disinstallazione o la fine della sessione di Windows non aspettano: si completa il file in corso, gli altri restano com'erano.

### Audio

Un solo thread possiede decodificatore e uscita. Riempie un buffer da circa 1 secondo e si sveglia poche volte al secondo. Pausa, volume e salti agiscono sul volume del flusso, quindi sono immediati e senza schiocchi. Se cambia il dispositivo (cuffie collegate) riapre l'uscita e riprende dallo stesso punto. Se le cuffie si staccano la musica va in pausa, invece di uscire dagli altoparlanti.

L'interfaccia mostra subito ciò che si è chiesto e il motore segue. Ogni avviso del motore porta il numero dell'apertura da cui deriva: uno arrivato in ritardo non può cambiare il brano scelto dopo. Il prossimo brano entra nel buffer prima che finisca quello in corso; se la coda cambia proprio allora, lo si toglie e si riprende da ciò che si sente.

I programmi di FFmpeg hanno un tempo massimo (30 secondi per esaminare un file, 180 per misurarne la durata), così un file rovinato non blocca la lettura della libreria.

Ogni brano esce alla sua frequenza originale: la conversione la fa Windows sul flusso continuo, quindi due brani dello stesso album si attaccano senza interruzioni. Il silenzio aggiunto dagli encoder viene tolto al campione.

**Formati: tutti quelli che FFmpeg sa decodificare.** Tra gli altri MP3, AAC, ALAC, FLAC, WAV, WMA (anche Pro e Lossless), OGG Vorbis, Opus, Speex, Monkey's Audio, WavPack, Musepack, TTA, TAK, Shorten, AIFF, AU, CAF, DSD (DSF e DFF), AC3, E-AC3, DTS, TrueHD, AMR, RealAudio, ATRAC. Restano fuori solo i file che non contengono audio (MIDI: è uno spartito) e quelli protetti da DRM.

Per i formati che TagLibSharp non conosce, i metadati si leggono con FFmpeg. Se il formato non prevede etichette scrivibili, le modifiche restano nella libreria di Moosek e il file non viene toccato.

### Metadati mancanti

Un brano è *da sistemare* se manca titolo, artista, album o copertina. Per cercarlo si usano i tag presenti oppure il nome del file, ripulito da numeri di traccia, "(Official Video)" e simili. Il punteggio pesa titolo, artista, durata e album.

- **sicura:** titolo e artista combaciano e la durata differisce di pochi secondi
- **da controllare:** qualcosa non torna, decide l'utente
- **nessun risultato:** si può cercare a mano

Tra dischi che contengono lo stesso brano si preferisce quello già scritto nelle etichette, poi l'originale, poi le raccolte e infine i dal vivo. Si scrive solo nei campi vuoti in quel momento: ciò che l'utente ha scritto dopo la ricerca non si tocca. Dopo quattro copertine di fila che non arrivano ci si ferma.

### Testi

Ordine: ciò che l'utente ha scritto in Moosek, file `.lrc` accanto al brano, testo sincronizzato nei tag, cache, LRCLIB, testo semplice nei tag. Se un altro programma cambia in seguito il testo nel file, vale di nuovo il file.

### Rete e riservatezza

Ai servizi arrivano solo titolo, artista, album e durata del brano. Nessun account, nessuna statistica. Senza connessione tutto il resto funziona.

## Errori

- **File illeggibile o sparito:** la riga lo segnala, la riproduzione passa al brano successivo. Dopo tre errori di fila si ferma, per non scorrere tutta la coda.
- **File in sola lettura o bloccato:** il messaggio dice quale file e perché; gli altri del gruppo vengono salvati.
- **Rete assente o servizio fermo:** messaggio nel punto in cui serve, con "Riprova".
- **Nessuna uscita audio:** la musica va in pausa e un avviso dice che cosa fare.
- **Imprevisti:** il dettaglio va in `errori.txt`, la musica prosegue. Se lo stesso errore si ripete senza fine, Moosek si chiude invece di nasconderlo.
- **Indice danneggiato:** si ricostruisce da capo. Playlist e impostazioni stanno in file separati.

## Dove finiscono i dati

- `%APPDATA%\Moosek`: impostazioni, playlist (`.m3u8`, leggibili da altri lettori), sessione
- `%LOCALAPPDATA%\Moosek`: indice e cache di copertine, testi e forme d'onda. Si può cancellare.
- `--profilo <cartella>`: tutto in quella cartella, comprese le voci del registro separate. Serve alle prove e a chi vuole Moosek su una chiavetta.

## Prove

- **Unità:** coda, ricerca, raggruppamento, lettura dei nomi file, LRC, M3U, punteggio, colori, indice.
- **Integrazione:** tag e decodifica su file sintetici generati con ffmpeg, in tutti i formati. Mai sui file dell'utente.
- **Servizi veri:** poche richieste con brani molto noti, in un gruppo separato.
- **Interfaccia:** la finestra vera, pilotata su un desktop invisibile per non disturbare chi usa il PC, e fotografata in chiaro, scuro, mini, schermo intero e contrasto elevato.
- **Vincoli:** misurati sull'exe finale.

## Consegna

`compila.ps1` produce la cartella `dist`:

- `Moosek.exe`, che si apre così com'è
- `Moosek-Setup.exe`, lo stesso file con un altro nome

Moosek si installa da solo. Un exe che si chiama "setup" copia sé stesso in `%LOCALAPPDATA%\Programs\Moosek`, crea la voce nel menu Start, si presenta a Windows ("Apri con", app predefinite, App e funzionalità) e apre la copia installata. Non serve un programma di installazione a parte, né essere amministratori. Se l'installazione non riesce Moosek si apre lo stesso e dice perché. La disinstallazione toglie tutto ciò che l'installazione ha messo.

Le licenze dei componenti viaggiano dentro l'exe e si leggono dalle impostazioni.

## Che cosa resta fuori, o non verificato

- **MIDI e file protetti da DRM.**
- **Firma digitale.** L'exe non è firmato: al primo avvio Windows può avvisare.
- **Schermi di densità diversa, barra delle applicazioni a scomparsa, dito vero.** Il codice c'è per i primi e per il tocco, ma su questo PC gli schermi hanno la stessa densità e il tocco è stato provato solo simulandolo. La barra a scomparsa con la finestra ingrandita non è gestita in modo particolare.
- **Pannello di aggancio di Windows 11** al passaggio sul pulsante "ingrandisci": non c'è. `Win+frecce` e il trascinamento ai bordi li fa Windows: dipendono dallo stile della finestra, che è quello standard (controllato sull'exe finale).
- **Compilazione con un SDK più recente del 3.1.** Provata solo con il 3.1.426.
