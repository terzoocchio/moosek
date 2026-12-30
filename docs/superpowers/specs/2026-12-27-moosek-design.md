# Moosek, progetto

27 dicembre 2026. Aggiornato il 28 dicembre con le otto funzioni della versione 1.1 e il 30 con quelle della 1.2.

## Che cos'è

Un lettore musicale per Windows che apre la musica che hai già sul disco. Fa poche cose:

1. legge le cartelle di musica e le tiene aggiornate, in **qualsiasi formato audio** (requisito aggiunto il 27 dicembre)
2. suona, con una coda e delle playlist
3. mostra la copertina
4. modifica i metadati, di un brano o di molti insieme
5. trova online i metadati e le copertine che mancano
6. trova online i testi, sincronizzati quando esistono

Con la versione 1.1, richieste il 28 dicembre:

7. porta tutti i brani allo stesso volume
8. finita la coda, continua con brani simili della libreria
9. si ferma da solo dopo un certo tempo, a fine brano o a fine album
10. suona dall'uscita audio che si sceglie
11. compila da solo tre playlist: aggiunti di recente, più ascoltati, mai ascoltati
12. trova i dati scritti male, i doppioni e i file con il nome sbagliato, e li sistema

Con la versione 1.2, richieste il 30 dicembre:

13. equalizza il suono in dieci bande
14. sfuma un brano nel successivo, se lo si vuole
15. raccoglie i preferiti e compila playlist con le regole di chi ascolta
16. restringe gli album per genere o decennio
17. anticipa o ritarda il testo sincronizzato
18. trova anche generi e anni mancanti, e copertine di un altro disco

**Fuori dal progetto, di proposito:** streaming, visualizzatori, voti, classifiche e statistiche di ascolto, podcast, conversione, sincronizzazione con il telefono, eliminazione definitiva dei file, analisi continua della libreria.

## Vincoli misurabili

| Vincolo | Obiettivo |
|---|---|
| Distribuzione | un solo exe di 1,6 MB, nessun runtime da installare. Per i formati meno comuni si appoggia a FFmpeg |
| Avvio a caldo con 8.000 brani | entro 1 secondo su questo PC (i7-4700MQ del 2013), a PC scarico |
| Prima lettura di 8.000 brani | entro 15 secondi su questo PC, con la finestra già usabile. Misurati 6-11; 32 la prima volta dopo un riordino di tutta la cartella, quando Windows non ha ancora in memoria nessun file |
| CPU da fermo | circa 0% |
| CPU in riproduzione | entro il 3% di un core. Misurato 1,3% |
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

*Perché non dentro l'exe:* nelle versioni pronte ognuno dei due programmi che servono pesa da 80 a 190 MB, almeno cinquanta volte Moosek. Una versione ridotta ai soli decodificatori audio andrebbe compilata da sorgente con un compilatore da scaricare, passo che su questo PC non è stato autorizzato.

L'uscita audio usa direttamente WASAPI, che fa parte di Windows.

## Direzione visiva

Il soggetto è l'alce: il cartello stradale giallo di "attenzione alci", con i palchi fatti di barre di equalizzatore. Da qui vengono il marchio, il colore a riposo e la forma d'onda.

**Principi**

1. **Il disco decide il colore.** La finestra è divisa in due. A sinistra la *Copertina*, un campo di colore piatto preso dall'album in ascolto. A destra lo *Scaffale*, neutro. Tutta l'audacia sta nella metà sinistra.
2. **Inchiostro piatto.** Niente ombre, vetro, sfocature o gradienti. È una scelta estetica, e non costa nulla alla GPU.
3. **Copertine quadrate, comandi tondi.** Le buste dei dischi hanno gli spigoli. Barre, pulsanti e cursori sono arrotondati come le punte dei palchi.
4. **La navigazione è il titolo.** Brani, Album, Artisti e Playlist sono scritti in grande in cima allo Scaffale, «Da sistemare» in piccolo accanto. Non c'è una barra laterale.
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
│ Testo  Coda   ≡  🔊── │                                                    │
│ riga cantata          │                                                    │
│ riga successiva       │                                                    │
└───────────────────────┴────────────────────────────────────────────────────┘
```

- **Sotto i 720 px di larghezza** resta solo la Copertina: è il mini-player. `Ctrl+M` lo attiva e lo tiene in primo piano. I pulsanti della finestra compaiono al passaggio del mouse. Ingrandirlo vuol dire rivolere la finestra intera, grande.
- **`F11` o clic sulla copertina:** la Copertina riempie la finestra, con il testo in grande.
- Il divisore tra le due metà si trascina.

**Le viste dello Scaffale**

- **Brani:** elenco ordinabile per colonna.
- **Album:** griglia di copertine, poi pagina dell'album. «Filtra» la restringe a un decennio o a un genere; un genere conta se l'ha almeno metà dei brani. Il filtro non si ricorda chiudendo: riaprendo Moosek con metà degli album si penserebbe di averli persi.
- **Artisti** e **Playlist:** elenco a sinistra, contenuto a destra. Le tre playlist che si compilano da sole stanno in cima, separate da una linea.
- **Da sistemare:** cinque elenchi con la stessa riga, *com'è* a sinistra e *come diventerebbe* a destra (vedi sotto). Il numero nel titolo conta solo i dati mancanti, che si conoscono sempre. Gli altri si calcolano aprendo la pagina; le copertine, che vanno lette dai file, solo aprendo la loro parte.
- **Ricerca:** artisti, album e brani insieme, aggiornati a ogni tasto.
- **Modifica:** foglio che entra da destra, senza coprire la musica in ascolto.

**Le opzioni di ascolto** stanno in un pulsante solo, tra «Coda» e il volume: quando fermarsi, da dove suonare, equalizzatore, dissolvenza, volume uniforme, continua con brani simili. Tranne la prima si trovano anche nelle impostazioni. Con il timer acceso il pulsante diventa una luna con i minuti che mancano.

Posizione e misura della finestra si ricordano in pixel veri, così valgono anche con schermi di densità diversa. Una finestra rimasta fuori dagli schermi collegati torna in vista.

## Principi d'uso

1. **Nessuna finestra di dialogo.** Unica eccezione, i selettori di file e cartelle di Windows.
2. **Si scrive e si cerca.** Qualunque lettera premuta fuori da un campo di testo avvia la ricerca.
3. **Si annulla, non si conferma.** Ogni modifica (tag, playlist, coda, doppioni, nomi) mostra "Annulla" e risponde a `Ctrl+Z`. Il pulsante di un avviso annulla proprio quell'azione, anche se intanto se ne sono fatte altre. Unica domanda in tutto Moosek: disinstallandolo, se tenere playlist e impostazioni.
4. **L'automazione propone.** Ogni proposta si vede prima di applicarla. Sono già spuntate solo quelle sicure: online le corrispondenze certe, che riempiono soltanto i campi vuoti; tra i dati scritti male tutte, perché nel dubbio lì non si propone; tra i doppioni le copie con l'audio identico. I nomi dei file non sono mai spuntati: sono una preferenza, non un errore.
5. **Mouse e tastiera alla pari.** Tutto è raggiungibile da entrambi, con il fuoco sempre visibile.
6. **Prima apertura senza configurazione.** Legge subito la cartella Musica di Windows. I palchi dell'alce crescono con l'avanzamento.
7. **Riprende da dove eri:** brano, posizione, coda, finestra.
8. **Rispetta il sistema:** tema chiaro o scuro, animazioni ridotte, contrasto elevato, DPI, tasti multimediali, tocco.
9. **Quello che scrivi non si perde.** Un foglio chiuso a metà si riapre con "Riapri". Se un salvataggio non riesce, il foglio torna com'era.

## Componenti

Un solo progetto con confini per spazio dei nomi. Tutto tranne `UI` funziona e si prova senza finestra. `Core` li mette insieme, `Installation` pensa a installare e togliere.

| Parte | Compito |
|---|---|
| `Library` | `Track`, indice binario, scansione incrementale, sorveglianza cartelle, ricerca, album e artisti, playlist M3U8 e automatiche, ascolti, dati scritti male, doppioni, nomi dei file e chi li sposta |
| `Tags` | lettura e scrittura sicura dei tag, copertine, confronto dell'audio, annullamento |
| `Audio` | decodifica con Windows e con FFmpeg, uscita WASAPI, passaggio senza pause tra brani, forma d'onda e volume percepito |
| `Playback` | coda, casuale, ripetizione, brani simili, volume uniforme, timer, conto degli ascolti, ripresa della sessione |
| `Online` | Deezer e iTunes per i metadati, LRCLIB per i testi, punteggio di corrispondenza, limiti di frequenza |
| `UI` | finestra, viste, tema e colori, comandi multimediali di Windows; «Da sistemare» sta in `UI/Fix` |

### Libreria

L'indice sta in memoria ed è salvato in un file binario unico, scritto in modo atomico. All'avvio si mostra l'indice salvato, poi una scansione in sottofondo confronta dimensione e data di ogni file e rilegge solo ciò che è cambiato. I file di OneDrive non ancora scaricati si elencano per nome e non vengono scaricati. Di ogni file si leggono solo le etichette: se un MP3 ha una copertina lo dice il nome del blocco, e l'immagine si carica solo quando va mostrata.

Gli album si raggruppano per nome dell'album più artista dell'album. Se quest'ultimo manca si usa la cartella, così le compilation restano intere. Le sottocartelle `CD1`, `CD2` contano come una sola.

Due dischi diversi possono avere lo stesso nome e lo stesso artista (Killing Joke, 1980 e 2003). Restano due se stanno in cartelle diverse, hanno anni diversi e agli stessi numeri corrispondono per lo più titoli diversi. Con gli stessi titoli è una ristampa, e resta un album solo.

Un'immagine nella cartella fa da copertina solo se lì dentro c'è un album solo. In una cartella con di tutto darebbe la stessa copertina a canzoni qualsiasi.

Un file spostato o rinominato si riconosce da dimensione e data: conserva il suo posto nelle playlist e ciò che Moosek ricorda di lui. Le cartelle si ricontrollano quando smettono di cambiare da un secondo e mezzo, e comunque ogni venti secondi durante una copia lunga.

**Avvio.** La finestra compare già piena: l'indice si legge mentre la si costruisce, e i colori dell'ultimo disco si conoscono dalle impostazioni. La rete, i tasti multimediali e tutto ciò che non serve a mostrare i brani si preparano al primo uso.

### Coda e playlist

La coda ha due parti. Prima i brani messi in coda a mano, poi il resto di ciò che si stava ascoltando (l'album, la playlist, l'elenco). "Riproduci" va in ordine, "A caso" mescola. Tornando indietro oltre l'inizio dell'ascolto si va al brano precedente dello stesso album.

**Continua da solo.** Quando in coda resta solo il brano in ascolto, dopo di lui compaiono quindici brani simili della libreria, in un gruppo a parte: si vede che cosa viene dopo e il passaggio resta senza pause. Contano il genere (le parole rare più di quelle comuni: "stoner" dice più di "rock"), l'epoca, l'artista e, un poco, quante volte li si è ascoltati. Quando si può, tre brani separano due dello stesso artista; restano fuori ciò che si è appena sentito, gli intermezzi sotto i 45 secondi e i concerti oltre i 20 minuti. Si somiglia sempre al brano scelto da chi ascolta, non all'ultimo suonato, per non allontanarsi un passo alla volta. «Svuota» vuol dire anche «qui fermati», anche dopo aver chiuso e riaperto Moosek, e con una ripetizione attiva non si aggiunge nulla.

Un brano messo a mano tra quelli simili resta di chi l'ha messo: quando i simili cambiano o se ne vanno, lui rimane in coda.

**Annullare nella coda** rimette i brani com'erano, non il tempo: ciò che nel frattempo si è ascoltato non ricomincia.

**Timer.** Dopo 15, 30, 45 o 60 minuti la musica sfuma in 12 secondi e va in pausa sul punto in cui era. Oppure si ferma da sola alla fine del brano o dell'album; «a fine album» compare solo se dopo c'è un altro brano dello stesso album.

Le playlist di Moosek sono file `.m3u8`. Quelle trovate nelle cartelle di musica non si riscrivono: alla prima modifica ne nasce una copia. Non si mostrano se nessuno dei loro brani esiste più, o se elencano soltanto la cartella in cui stanno.

Tre playlist si compilano da sole: «Aggiunti di recente» (gli ultimi 200 file per data di creazione), «Più ascoltati» (i primi 100) e «Mai ascoltati». Si ricalcolano quando si apre la pagina e non mentre la si guarda. Non si modificano; se ne può fare una copia. Un ascolto vale dopo metà brano, o quattro minuti se è lungo, di musica sentita davvero: saltare alla fine non conta, e nemmeno il tempo in cui il computer dorme. Il conteggio è un file di testo che resta sul PC.

**Preferiti.** Il cuore accanto al titolo, o `Ctrl+D`, mette il brano in una playlist come tutte le altre, che nasce con il primo preferito. Le impostazioni ne ricordano il nome, quindi si può rinominare. Così spostamenti, doppioni e altri lettori la trattano già nel modo giusto.

**Playlist con regole.** Genere, anni, ascolti, data di aggiunta, ordine e quantità. È un file `.m3u8` normale con una riga in più, `#MOOSEK-REGOLE:`, che per gli altri lettori e per la 1.1 è un commento: vedono i brani dell'ultima volta. Si ricompila aprendo la pagina. I brani non si aggiungono né si tolgono a mano. «A caso» cambia ordine ogni giorno e non a ogni sguardo.

La sessione salva il brano, il punto, la coda messa a mano e fino a mille brani intorno a quello in ascolto, compresi i file aperti da fuori della libreria.

### Scrittura dei tag

1. copia del file nella stessa cartella, con il nome `~moosek-<nome del file>.tmp`
2. scrittura dei tag sulla copia
3. rilettura della copia: durata, formato e quantità di audio devono coincidere con l'originale
4. scrittura su disco e scambio in una sola operazione (`MoveFileEx`)

L'originale resta intatto fino all'ultimo passo. Una copia rimasta da un'interruzione si toglie dopo un giorno, solo se il brano è al suo posto. Si può modificare anche il brano in ascolto: il decodificatore di Windows apre i file permettendone la sostituzione, quello di FFmpeg lascia il file per il tempo dello scambio e riprende dallo stesso campione.

**Copertine.** Quella trovata online per un album diventa `cover.jpg` nella cartella, se la cartella contiene solo quell'album. È istantaneo, non riscrive i brani e la vedono anche gli altri lettori. Altrimenti entra nei file.

**Chiudendo mentre si scrive**, o mentre si spostano file, la finestra sparisce subito, la musica si ferma e Moosek esce a lavoro finito. Se qualcosa non si può salvare la finestra torna per dirlo. Se intanto si riapre Moosek, è sempre lui. Un aggiornamento, una disinstallazione o la fine della sessione di Windows non aspettano: si completa il file in corso, gli altri restano com'erano.

### Audio

Un solo thread possiede decodificatore e uscita. Riempie un buffer da circa 1 secondo e si sveglia poche volte al secondo. Pausa, volume e salti agiscono sul volume del flusso, quindi sono immediati e senza schiocchi. Se cambia il dispositivo (cuffie collegate) riapre l'uscita e riprende dallo stesso punto. Se le cuffie si staccano la musica va in pausa, invece di uscire dagli altoparlanti.

**Uscita scelta.** Di norma si segue quella di Windows. Se se ne sceglie una, la musica resta lì anche quando Windows cambia la sua. Finché quella scelta è scollegata, o un altro programma la tiene tutta per sé, si usa quella di Windows; quando torna, la musica ci torna. Il passaggio sfuma in 30 millisecondi, senza schiocchi.

**Volume uniforme.** Ogni brano si porta a −16 LUFS, misurati secondo ITU-R BS.1770 nella stessa lettura che disegna la forma d'onda. È il livello di Apple Music. Un brano piano si alza al massimo di 12 dB e solo finché il suo picco resta 1 dB sotto il limite, così non distorce mai: su 75 brani veri solo il 5% resta per questo più di 1 dB sotto gli altri. Un album ascoltato in ordine conta come un brano solo, così i suoi piani e i suoi forti restano quelli voluti. Si misurano soltanto il brano in ascolto, i due successivi e il resto dell'album, uno alla volta e con poca precedenza: la libreria intera non si passa mai. Costa circa mezzo secondo di processore per minuto di musica, una volta sola per brano; quasi tutto serve a decodificarlo, e per la forma d'onda lo si faceva già. Finché un brano non è misurato si applica la correzione tipica, −6 dB; quella vera arriva sfumando in un secondo e mezzo. L'effetto complessivo è una musica un po' più piano di prima a parità di cursore: si alza il volume una volta e non ci si pensa più.

**Equalizzatore.** Dieci bande, una per ottava, da 31 Hz a 16 kHz, fino a 12 dB. Alzare una banda farebbe distorcere la musica già al massimo: perciò tutto scende di quanto sale il punto più alto della curva, e un limitatore trattiene i picchi che restano. Agisce sui campioni, tra il volume del brano e quello generale. Con tutte le bande a zero, o spento, i campioni non si toccano. Cambiandolo si rifà ciò che era già pronto in uscita, quindi la differenza si sente subito e il punto del brano non si sposta.

*Perché non l'uso esclusivo della scheda audio:* Moosek manda già a Windows i campioni in virgola mobile alla frequenza del brano. L'uso esclusivo eviterebbe solo la conversione finale di Windows, ma toglierebbe l'audio a tutti gli altri programmi.

**Dissolvenza.** Spenta di norma. Se la si sceglie (3, 6 o 10 secondi) il brano nuovo entra mentre il vecchio si spegne, a potenza costante; un limitatore trattiene la somma. Non c'è mai tra i brani di un album ascoltato in ordine, né tra file di frequenza diversa, che vogliono un'altra uscita: lì i brani si attaccano e basta. Per metà di un brano breve al massimo. Titolo e orologio passano al brano nuovo quando comincia a sentirsi.

L'interfaccia mostra subito ciò che si è chiesto e il motore segue. Ogni avviso del motore porta il numero dell'apertura da cui deriva: uno arrivato in ritardo non può cambiare il brano scelto dopo. Il prossimo brano entra nel buffer prima che finisca quello in corso; se la coda cambia proprio allora, lo si toglie e si riprende da ciò che si sente.

I programmi di FFmpeg hanno un tempo massimo (30 secondi per esaminare un file, 180 per misurarne la durata), così un file rovinato non blocca la lettura della libreria.

Ogni brano esce alla sua frequenza originale: la conversione la fa Windows sul flusso continuo, quindi due brani dello stesso album si attaccano senza interruzioni. Il silenzio aggiunto dagli encoder viene tolto al campione.

**Formati: tutti quelli che FFmpeg sa decodificare.** Tra gli altri MP3, AAC, ALAC, FLAC, WAV, WMA (anche Pro e Lossless), OGG Vorbis, Opus, Speex, Monkey's Audio, WavPack, Musepack, TTA, TAK, Shorten, AIFF, AU, CAF, DSD (DSF e DFF), AC3, E-AC3, DTS, TrueHD, AMR, RealAudio, ATRAC. Restano fuori solo i file che non contengono audio (MIDI: è uno spartito) e quelli protetti da DRM.

Per i formati che TagLibSharp non conosce, i metadati si leggono con FFmpeg. Se il formato non prevede etichette scrivibili, le modifiche restano nella libreria di Moosek e il file non viene toccato.

### Da sistemare: dati mancanti

Un brano ha *dati mancanti* se non c'è titolo, artista, album, copertina, genere o anno. Chi non ha solo genere o anno viene per ultimo. «Artista sconosciuto», «Traccia 3», «-» e simili valgono come campi vuoti. Per cercarlo si usano i tag presenti oppure il nome del file, ripulito da numeri di traccia, "(Official Video)" e simili. Il punteggio pesa titolo, artista, durata e album.

- **sicura:** titolo e artista combaciano e la durata differisce di pochi secondi
- **da controllare:** qualcosa non torna, decide l'utente
- **nessun risultato:** si può cercare a mano

Tra dischi che contengono lo stesso brano si preferisce quello già scritto nelle etichette, poi l'originale, poi le raccolte e infine i dal vivo. Si scrive solo nei campi vuoti in quel momento: ciò che l'utente ha scritto dopo la ricerca non si tocca. Dopo quattro copertine di fila che non arrivano ci si ferma.

**Ristampe.** I servizi vendono spesso la ristampa e ne scrivono il nome nel titolo. «(2011 Remaster)», «- Remastered 2009», «(Album Version)» si tolgono dalle proposte, a meno che quelle parole ci siano già nel titolo o nel nome del file. «Live», «Remix» e simili restano: sono un'altra registrazione. L'anno proposto è quello in cui l'album uscì la prima volta. Deezer dà la data della ristampa, iTunes di solito quella originale: si chiede una volta per album, e se resta solo Deezer su una ristampa l'anno resta vuoto.

**Album omonimi.** Un gruppo può dare il proprio nome a più di un disco: i Weezer l'hanno fatto più volte. Se le uscite trovate sono di anni diversi, vale la prima che contiene quella canzone. Una parentesi che distingue il disco, come «(Green Album)» o «(Taylor's Version)», resta nella ricerca; si tolgono solo quelle che parlano dell'edizione.

### Da sistemare: scritti male

Si confrontano tra loro i brani della libreria, senza internet:

- **titoli** con davanti il numero o l'artista, con l'estensione del file, con i trattini bassi al posto degli spazi, con il nome della ristampa
- **artisti, album e generi** scritti in più modi. Vince il più usato; tutto minuscolo, tutto maiuscolo o senza accenti vale la metà, perché di solito è fretta
- **«(CD1)»** nel nome dell'album, che passa nel campo del disco
- **numeri** che mancano o si ripetono, quando i nomi dei file sono in fila
- **brani con l'etichetta di un altro disco** in mezzo a un album. Che disco sia una cartella lo dice il suo nome, o tre quarti dei suoi brani

*Nel dubbio si tace:* un dato giusto cambiato per errore è peggio di uno brutto lasciato com'è. Un numero davanti al titolo si toglie solo se è quello della traccia. Senza un trattino non basta: devono averlo tutti i titoli dell'album, o cominciare col loro numero tutti i file. Così «7 Days, 7 Weeks», «3 Libras» e «1.19» restano titoli. Tre brani o più che ricominciano da uno sono un secondo disco, non brani fuori posto.

Un brano senza album prende quello della cartella se i file sono numerati, se lo suona uno degli artisti del disco, o se non si sa chi lo suona ma la cartella porta il nome dell'album. Gli si aggiunge solo ciò che manca. Le canzoni di altri lasciate lì in mezzo restano sciolte.

«Lascia così» toglie una proposta per sempre. Si ritrova in un elenco a parte, da cui può tornare.

### Da sistemare: doppioni

È un doppione la stessa canzone, dello stesso album, in due file, con al massimo due secondi di differenza. Una canzone che sta in un disco e in una raccolta non lo è. Due cartelle sono due copie se una delle due è, per più di metà, contenuta nell'altra.

Si sceglie per cartelle e non brano per brano, così un disco non finisce mischiato: resta il più completo, poi quello senza perdita, poi quello con più qualità, poi quello con i dati migliori. «Tieni l'altra» inverte la scelta.

Le copie con l'audio identico, senza contare le etichette, sono già spuntate. Le altre dicono «Audio diverso» o «Altro formato» e non lo sono. Prima di spostare una copia data per identica la si confronta per intero, un'altra volta, con quella che resta; se quella che resta non c'è più, non si tocca niente. Le copie vanno nel **Cestino**. Se Windows non può usarlo per quel file, il file resta dov'è. Playlist, coda, ascolti, testi scritti a mano e file `.lrc` passano alla copia che resta. Se due percorsi portano allo stesso file (un disco con due lettere, una giunzione) non è una copia, e non si tocca.

Se in una cartella non resterebbe altro che la copertina, va nel Cestino la cartella intera, che è più facile da ritrovare. Vale la regola qui sotto: note e immagini vanno via con i brani solo se la cartella porta il nome dell'album.

### Da sistemare: copertine

Un brano rimesso nel suo album può portarsi dietro la copertina di un altro disco. Per ogni album si confrontano le immagini dentro i file, ridotte a 12 × 12 punti: la stessa immagine più piccola o compressa di più resta uguale. Si propone solo se almeno tre brani, e due terzi del totale, sono d'accordo tra loro. Non si guardano le raccolte, dove ogni canzone può avere la sua, né un disco di un cofanetto che ne ha una propria per intero. Ai brani diversi si mette la migliore tra quelle degli altri.

Leggere le immagini costa circa 20 millisecondi per brano: si fa solo mentre qualcuno guarda questa parte. Sulla libreria vera, in 214 album, 16 proposte: guardate una per una, tutte giuste.

### Da sistemare: nomi dei file

Lo schema è `Artista\Album (anno)\NN - Titolo`, con `CD1`, `CD2` quando i dischi sono più di uno e `Artisti vari` per le raccolte. Si può scegliere di cambiare solo i nomi dei file e lasciare le cartelle.

**Un nome che dice già le stesse cose va bene com'è.** Altrimenti metà della libreria risulterebbe sbagliata per un trattino:

- *cartella dell'artista:* se ne esiste già una con le stesse lettere si usa quella, comunque sia scritta. Si sceglie una volta sola per tutti i suoi album. Fa eccezione quella tutta minuscola o tutta maiuscola, quando le etichette sono più curate
- *cartella dell'album:* vale quella che c'è, se dice lo stesso nome e uno degli anni giusti
- *file:* contano le lettere, le cifre, gli accenti e le maiuscole; non la punteggiatura che Windows vieta, sostituita ognuno a modo suo
- un brano già nella cartella del suo disco, anche se si chiama «Disc 2», ci resta

I caratteri vietati diventano un trattino (`:` e `/`), un apostrofo (`"`) o niente (`?`). I percorsi restano sotto i 240 caratteri, accorciando il titolo e mai il numero. I titoli tagliati a trenta lettere dalle vecchie etichette si completano dal nome del file. Una seconda copia dello stesso album non si mescola alla prima: aspetta che si scelga tra i doppioni.

In una cartella con canzoni di dischi e artisti diversi, chi sceglie di cambiare solo i file ottiene `Artista - Titolo`: il numero dell'etichetta è di un disco che lì non c'è. Se i file hanno una loro numerazione, resta quella.

**Che cosa segue i brani.** Conta il nome della cartella, perché da solo un PDF non dice se è il libretto del disco o una fattura:

- *la cartella porta il nome dell'album:* viene via tutto, sottocartelle comprese. Nella libreria vera è così per 669 cartelle su 671
- *una cartella qualsiasi, come Download:* vengono via la copertina, quella che Moosek mostra, e i file con il nome dell'album. Il resto è dell'utente e resta dov'è

Se i brani si dividono tra più cartelle, o se lì resta altra musica, non si sposta nulla. Il testo `.lrc` segue sempre il suo brano. Una cartella rimasta vuota si toglie, mai una cartella della libreria.

**Chi sposta i file.** Doppioni e nomi passano dallo stesso posto, nello stesso turno di chi scrive le etichette: un lavoro alla volta. Niente si sovrascrive e niente si elimina. Ogni passo si annota e «Annulla» li ripercorre al contrario. Il file che FFmpeg sta leggendo si lascia per il tempo dello spostamento. Mentre si lavora la scansione aspetta.

### Testi

Ordine: ciò che l'utente ha scritto in Moosek, file `.lrc` accanto al brano, testo sincronizzato nei tag, cache, LRCLIB, testo semplice nei tag. Se un altro programma cambia in seguito il testo nel file, vale di nuovo il file.

Un testo sincronizzato su un'altra edizione può arrivare presto o tardi. `Ctrl+Maiusc+Sinistra` e `Destra` lo spostano di mezzo secondo alla volta, e Moosek se lo ricorda per quel brano.

### Rete e riservatezza

Ai servizi arrivano solo titolo, artista, album e durata del brano. Nessun account. Quante volte si ascolta un brano lo sa solo questo PC. Senza connessione tutto il resto funziona.

## Errori

- **File illeggibile o sparito:** la riga lo segnala, la riproduzione passa al brano successivo. Dopo tre errori di fila si ferma, per non scorrere tutta la coda.
- **File in sola lettura o bloccato:** il messaggio dice quale file e perché; gli altri del gruppo vengono salvati.
- **Rete assente o servizio fermo:** messaggio nel punto in cui serve, con "Riprova".
- **Nessuna uscita audio:** la musica va in pausa e un avviso dice che cosa fare.
- **Imprevisti:** il dettaglio va in `errori.txt`, la musica prosegue. Se lo stesso errore si ripete senza fine, Moosek si chiude invece di nasconderlo.
- **Indice danneggiato:** si ricostruisce da capo. Playlist e impostazioni stanno in file separati.

## Dove finiscono i dati

- `%APPDATA%\Moosek`: impostazioni (comprese le proposte lasciate così), playlist (`.m3u8`, leggibili da altri lettori), ascolti (`ascolti.txt`), sessione
- `%LOCALAPPDATA%\Moosek`: indice e cache di copertine, testi, forme d'onda e volumi misurati. Si può cancellare.
- `--profilo <cartella>`: tutto in quella cartella, comprese le voci del registro separate. Serve alle prove e a chi vuole Moosek su una chiavetta.

## Prove

`prove.ps1` le esegue a gruppi, ognuno nel suo processo. Fotografie, servizi veri, libreria vera e misure sull'exe girano solo se li si chiede.

- **Unità:** coda, ricerca, raggruppamento, lettura dei nomi file, LRC, M3U, punteggio, colori, indice, ascolti, brani simili, timer, dati scritti male, doppioni, nomi.
- **Integrazione:** tag, decodifica, spostamenti e annullamenti su file sintetici generati con ffmpeg, in tutti i formati. Mai sui file dell'utente. Il volume percepito si confronta con quello che misura FFmpeg.
- **Interfaccia:** la finestra vera, pilotata su un desktop invisibile per non disturbare chi usa il PC, e fotografata in chiaro, scuro, mini, schermo intero e contrasto elevato con dodici dischi inventati.
- **Programma:** l'exe vero, sullo stesso tipo di desktop: file aperti da fuori, seconda istanza, installazione, aggiornamento dalla versione consegnata, disinstallazione.
- **Servizi veri:** poche richieste con brani molto noti.
- **Libreria vera:** le regole di «Da sistemare» e le pagine su quella di chi usa il PC, in sola lettura. È qui che si vedono le proposte sbagliate: gli esempi inventati non bastano.
- **Vincoli:** misurati sull'exe finale. Il tempo di apertura si confronta con quello della versione consegnata.

## Consegna

`compila.ps1` produce la cartella `dist`:

- `Moosek.exe`, che si apre così com'è
- `Moosek-Setup.exe`, lo stesso file con un altro nome

Moosek si installa da solo. Un exe che si chiama "setup" copia sé stesso in `%LOCALAPPDATA%\Programs\Moosek`, crea la voce nel menu Start, si presenta a Windows ("Apri con", app predefinite, App e funzionalità) e apre la copia installata. Se ce n'era già una più vecchia la chiude, la sostituisce in un colpo solo e lo dice: è così che si aggiorna, senza disinstallare. Non serve un programma di installazione a parte, né essere amministratori. Se l'installazione non riesce Moosek si apre lo stesso e dice perché. La disinstallazione toglie tutto ciò che l'installazione ha messo.

Le licenze dei componenti viaggiano dentro l'exe e si leggono dalle impostazioni.

## Che cosa resta fuori, o non verificato

- **MIDI e file protetti da DRM.**
- **Firma digitale.** L'exe non è firmato: al primo avvio Windows può avvisare.
- **Schermi di densità diversa, barra delle applicazioni a scomparsa, dito vero.** Il codice c'è per i primi e per il tocco, ma su questo PC gli schermi hanno la stessa densità e il tocco è stato provato solo simulandolo. La barra a scomparsa con la finestra ingrandita non è gestita in modo particolare.
- **Pannello di aggancio di Windows 11** al passaggio sul pulsante "ingrandisci": non c'è. `Win+frecce` e il trascinamento ai bordi li fa Windows: dipendono dallo stile della finestra, che è quello standard (controllato sull'exe finale).
- **Compilazione con un SDK più recente del 3.1.** Provata solo con il 3.1.426.
- **Uscite audio vere.** Elenco e scelta sono provati su questo PC, ma nessuno ha staccato davvero delle cuffie: il ritorno all'uscita di Windows e viceversa è provato con uscite finte.
- **Equalizzatore e dissolvenza a orecchio.** Sono controllati campione per campione, ma su questo PC le prove sono mute.
- **Ascolti fatti prima della versione 1.1.** Non ci sono: il conteggio comincia da lì.
