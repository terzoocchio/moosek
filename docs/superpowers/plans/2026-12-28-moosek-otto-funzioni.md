# Moosek, otto funzioni in più: piano

28 dicembre 2026. Richiesta: correggere il difetto delle ristampe e aggiungere le otto funzioni proposte. Il progetto generale è in [2026-12-27-moosek-design.md](../specs/2026-12-27-moosek-design.md); qui ci sono le decisioni prese prima di scrivere il codice e l'ordine del lavoro.

**Regole che valgono per tutto**

- Avvio, memoria e processore restano quelli di prima. Nessuna analisi continua in sottofondo: si misura solo ciò che si sta per ascoltare, e si cerca solo quando si apre la pagina.
- Nessuna finestra di dialogo. Ogni azione si annulla.
- Le prove usano file sintetici. La cartella Musica dell'utente non si tocca.
- Gli indici, le impostazioni e le sessioni della versione precedente si leggono ancora.
- Prima la prova che fallisce, poi il codice.

## 0. Ristampe nel correttore

- [x] I titoli proposti perdono «(2011 Remaster)» e simili, a meno che le parole siano nel titolo o nel nome del file dell'utente.
- [x] L'anno è quello in cui l'album uscì la prima volta. Deezer dà spesso la data della ristampa; iTunes conserva quella originale. Si chiede una volta per album. Se resta solo Deezer e si tratta di una ristampa, l'anno resta vuoto.
- [x] I generi dei due servizi arrivano nella stessa lingua.

## 1. Volume uniforme

- Misura secondo ITU-R BS.1770 (LUFS con le due soglie), nello stesso passaggio che calcola la forma d'onda. Obiettivo −16 LUFS; un brano piano si alza solo finché il suo picco lo permette, e mai più di 12 dB.
- Il risultato sta accanto alla forma d'onda, nella cache del brano, e non nell'indice della libreria: così l'indice resta quello di prima. Le etichette ReplayGain non servono.
- Si misurano il brano in ascolto e i prossimi due. Un album ascoltato in ordine conserva i suoi dislivelli: tutti i suoi brani prendono la stessa correzione, e per calcolarla si misurano una volta sola.
- La correzione si applica ai campioni di quel brano, quindi il confine tra due brani attaccati resta esatto. Se arriva a musica iniziata, sale o scende poco alla volta.

- [x] `Audio/LoudnessMeter.cs`: misuratore, provato contro ffmpeg `ebur128`
- [x] `Audio/Analysis.cs`: forma, volume e picco in una lettura sola, e la loro cache
- [x] `AudioEngine`: un livello per brano, che si può cambiare mentre suona
- [x] `Playback/TrackAnalysis.cs`: decide che cosa misurare e in che ordine; la Copertina ne riceve la forma d'onda
- [x] `Playback/Leveler.cs`: dal brano e dal suo album alla correzione

## 2. Playlist automatiche

- «Aggiunti di recente», «Più ascoltati», «Mai ascoltati», in cima alla pagina Playlist. Non si modificano, ma se ne può fare una copia.
- «Aggiunto» è la data di creazione del file: ha senso dal primo giorno e sopravvive alla cache cancellata.
- Un ascolto conta dopo metà brano, o quattro minuti, di musica sentita davvero. I conteggi stanno in `%APPDATA%\Moosek\ascolti.txt` e non escono dal PC.
- Si ricalcolano quando si apre la pagina, non mentre la si guarda.

- [x] `Library/ListeningLog.cs`, `Playback/ListeningCounter.cs`, `Library/SmartPlaylists.cs`, voci nella pagina

## 3. Dati scritti male

- Regole locali, senza internet: numero, artista, estensione o trattini bassi nel titolo; parole della ristampa; disco nel nome dell'album; artista, genere o album scritti in più modi; generi che non dicono nulla; numeri che mancano o si ripetono, quando i nomi dei file sono in fila; brani con l'etichetta di un altro disco.
- I segnaposto («Artista sconosciuto», «Traccia 3») valgono come campi vuoti e finiscono tra i dati mancanti.
- Nel dubbio non si propone. Un numero si toglie solo se coincide con la traccia o col nome del file e se i titoli dell'album restano diversi tra loro: «1 Ghosts I» è il titolo giusto.
- Ciò che va bene com'è si può lasciare così, e non viene più proposto.

- [x] `Library/Untidy.cs`, `Library/FolderAlbum.cs`, `Library/Placeholder.cs`, `Library/Genres.cs`

## 4. Doppioni

- Stesso brano, stesso album, durata entro due secondi, file diversi. Una canzone in un disco e in una raccolta non è un doppione.
- Si decide per coppie di cartelle, non brano per brano. Resta il disco più completo; a parità, quello senza perdita, poi quello col bitrate più alto, poi quello con i dati più completi.
- Sono spuntate solo le copie con l'audio identico. Prima di spostarle si confrontano per intero.
- Si va nel Cestino, mai oltre: se Windows non può usarlo (disco senza Cestino, file troppo grande) il file resta dov'è. «Annulla» lo riporta al suo posto.
- Playlist, coda, ascolti e testi passano alla copia che resta.

- [x] `Library/Duplicates.cs`, `Tags/AudioShape.cs`, `Library/RecycleBin.cs`, `Library/FileKeeper.cs`

## 5. Continua da solo

- Finita la coda si prosegue con brani simili della libreria. Si vedono nella coda, in un gruppo a parte, già dall'ultimo brano: così si sa che cosa viene dopo e il passaggio resta senza pause.
- Somiglianza da genere, epoca e artista, tutto in memoria. Mai due volte lo stesso artista di fila, mai ciò che si è appena sentito, niente intermezzi sotto i 45 secondi né concerti oltre i 20 minuti.
- Si somiglia sempre al brano scelto da chi ascolta, per non allontanarsi un passo alla volta.
- Acceso all'inizio. «Svuota» sulla coda vuol dire anche «qui fermati».

- [x] `Playback/Similar.cs`, terza parte di `PlayQueue`

## 6. Timer di spegnimento

- Tra 15, 30, 45, 60 minuti, a fine brano, a fine album. Negli ultimi dodici secondi la musica sfuma, poi va in pausa sul punto in cui era.

- [x] `Playback/SleepTimer.cs`

## 7. Uscita audio

- «Quella di Windows», oppure una precisa. Se quella scelta non è collegata si usa quella di Windows; quando torna, la musica ci torna.

- [x] `Audio/WasapiOutput.cs` (elenco delle uscite), `AudioEngine.Device`

## 8. Nomi dei file

- `Artista\Album (Anno)\NN - Titolo`, con `CD1`, `CD2` e `Artisti vari`. Si può scegliere di cambiare solo i nomi dei file.
- Un nome che dice già le stesse cose va bene com'è, anche se la punteggiatura è diversa. Sulla libreria vera le proposte sono scese da quasi mille a 75.
- Anteprima album per album; nulla è spuntato all'inizio, perché è una preferenza e non un errore.
- Copertine e testi `.lrc` seguono i brani. Il resto li segue solo se la cartella porta il nome dell'album: in una qualsiasi può esserci di tutto. Una cartella rimasta vuota si toglie. «Annulla» rimette tutto.

- [x] `Library/FileNames.cs`, `Library/FileKeeper.cs`, `LibraryService.Relocate`

## Interfaccia

- **Da sistemare** ha quattro parti: Dati mancanti, Scritti male, Doppioni, Nomi dei file. Stessa riga, stessi gesti (spazio spunta, invio apre). Il codice sta in `UI/Fix`.
- **Opzioni di ascolto**: un solo pulsante nella Copertina, tra «Coda» e il volume, con timer, uscita audio, volume uniforme e continua da solo.
- **Impostazioni** ha un gruppo «Ascolto» con le scelte permanenti.
- La versione passa a 1.1.0: l'aggiornamento parte solo se il numero cresce.

## Trovato per strada

- Due dischi diversi con lo stesso nome e lo stesso artista (Killing Joke, 1980 e 2003) diventavano uno solo. Ora restano due se stanno in cartelle diverse e i loro titoli non combaciano.
- La coda, scorsa in basso, restava lì anche quando se ne avviava un'altra.

## Rilettura indipendente

Due letture del codice fatte da chi non l'aveva scritto, una su ascolto e finestra e una su libreria e file. Hanno trovato diciassette difetti, tutti riprodotti con una prova prima di correggerli.

**Ascolto (8).** I più seri: un brano messo a mano tra quelli simili spariva con loro; «Annulla» sulla coda faceva ricominciare ciò che si era già sentito; un'uscita scelta ma occupata da un altro programma lasciava Moosek muto.

**File (9).** I più seri:

- rinominando i brani di una cartella qualsiasi si portava via tutto il resto, e togliendo una copia si mandava nel Cestino la cartella intera anche con dentro note e foto dell'utente
- «Annulla» non rimetteva due cartelle tolte insieme, una dentro l'altra
- «3 Libras» e «7 Rings» perdevano il numero, se era anche quello della traccia
- le canzoni sciolte di una cartella diventavano una raccolta, perdendo anno e numero
- un album che si chiama come chi lo suona prendeva l'anno del primo con quel nome

## Chiusura

- [x] Progetto e README aggiornati
- [x] Fotografie in chiaro, scuro, mini, contrasto elevato
- [x] Rilettura indipendente
- [x] Tutte le prove (693), tempi di avvio, memoria, processore, exe finale
- [x] Aggiornamento dalla 1.0 alla 1.1 con Moosek aperto, su una copia del profilo vero
- [x] Prove ripetute con tutti i processori occupati: cinque dipendevano dalla velocità del computer, corrette

Misure alternate delle due versioni sulla libreria vera, 7.775 brani:

| | 1.0 | 1.1 |
|---|---|---|
| Finestra pronta | 0,81 s | 0,81 s |
| Prima lettura di tutta la libreria | 6,8 s | 5,5 s |
| Processore mentre suona | 1,27% di un core | 1,27% di un core |
| Memoria mentre suona | 117 MB | 115 MB |
| Exe | 1,3 MB | 1,6 MB |
