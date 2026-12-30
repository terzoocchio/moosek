# Moosek sui social: che cosa pubblicare e dove

## Le immagini

| Cartella | Misure | Dove |
|---|---|---|
| `profilo` | 1080×1080 | foto del profilo ovunque; il marchio resta intero anche nel ritaglio tondo |
| `copertine` | una per piattaforma | in cima ai profili Facebook, X e YouTube, e alla pagina LinkedIn |
| `carosello` | 1080×1350, otto pagine | Instagram, Facebook, LinkedIn; nell'ordine dei numeri |
| `quadrati` | 1080×1080 | post singoli |
| `orizzontali` | 1600×900 | X e LinkedIn; `anteprima del link` (1200×630) è l'immagine del sito quando si condivide l'indirizzo |
| `storie` | 1080×1920 | storie, e copertine dei video verticali |
| `schermate` | fino a 2360×1520 | il programma com'è, per articoli e schede |

Artisti, dischi e canzoni nelle schermate sono inventati: si possono pubblicare senza chiedere diritti a nessuno.

## Presentazione breve

**Una riga.** Moosek, lettore musicale per Windows. Per chi la musica ce l'ha ancora nei file.

**Per la biografia (Instagram, X).** Il lettore musicale per chi la musica ce l'ha ancora nei file. Per Windows 10 e 11. https://github.com/terzoocchio/moosek/releases/latest

**Per la pagina (Facebook, LinkedIn, YouTube).** Moosek suona la musica che hai sul PC. È un file da 1,7 MB, si apre in circa un secondo anche con migliaia di brani e prende i colori dal disco che stai ascoltando. Mostra i testi, ha un equalizzatore a dieci bande e aiuta a rimettere in ordine una libreria trascurata. Non chiede account e non ha pubblicità.

## Post

### Annuncio, con il carosello

> Hai ancora una cartella piena di musica? Moosek è fatto per quella.
>
> È un lettore per Windows. Un file da 1,7 MB, si apre in circa un secondo e prende i colori dal disco che stai ascoltando.
>
> Mostra il testo della canzone, ha un equalizzatore a dieci bande e trova titoli scritti male, doppioni e copertine sbagliate. Le correzioni le decidi tu, e si annullano tutte.
>
> Si scarica da qui: https://github.com/terzoocchio/moosek/releases/latest
>
> #musica #windows #mp3 #flac

Su Instagram i link nel testo non si aprono: al posto dell'ultima riga scrivi «Il link è nella biografia».

### LinkedIn, con il carosello

> Chi ha comprato dischi per vent'anni di solito ha anche una cartella con migliaia di file, molti con il titolo sbagliato.
>
> Moosek è un lettore musicale per Windows nato per quella cartella. Pesa 1,7 MB e, con quasi 8.000 brani, mentre suona usa meno dell'1% di un processore.
>
> La parte meno comune è quella che mette in ordine la libreria: propone le correzioni, spiega il perché di ognuna e lascia decidere a chi ascolta. Nel dubbio, non propone.
>
> https://github.com/terzoocchio/moosek/releases/latest

### X, con «orizzontali/colore»

> Moosek è un lettore musicale per Windows. Un file da 1,7 MB, niente account, niente pubblicità. Prende i colori dal disco che stai ascoltando. https://github.com/terzoocchio/moosek/releases/latest

### Testo della canzone, con «orizzontali/testo» o la storia 3

> Se di una canzone esiste il testo sincronizzato, Moosek lo trova e lo fa scorrere con la voce. Un clic su una riga, e la canzone va lì. https://github.com/terzoocchio/moosek/releases/latest

### Equalizzatore, con «orizzontali/equalizzatore» o la storia 4

> Alzi i bassi e la musica gracchia? In Moosek no: quando alzi una banda, tutto il resto scende quanto basta. Dieci bande, nove regolazioni pronte. https://github.com/terzoocchio/moosek/releases/latest

### Libreria in ordine, con «orizzontali/in ordine»

> «03 - Tutto bene», «teo marangon», «Moto ondoso (CD1)». Moosek trova i dati scritti male, ti mostra come diventerebbero e aspetta il tuo sì. https://github.com/terzoocchio/moosek/releases/latest

### Mini-player, con «quadrati/mini»

> Ctrl+M e Moosek diventa piccolo, in primo piano, mentre fai altro. https://github.com/terzoocchio/moosek/releases/latest

## Che cosa rispondere

- **Quali formati legge?** MP3, M4A, FLAC, WAV e WMA da solo. Per gli altri, come OGG, Opus, APE o DSD, usa FFmpeg, un programma gratuito a parte: se manca, Moosek propone di installarlo.
- **Windows dice che non lo riconosce.** Il programma non ha ancora una firma digitale. «Ulteriori informazioni», poi «Esegui comunque».
- **C'è per Mac o per telefono?** Per Mac sì, da macOS 14: è una prima versione, senza «Da sistemare» e mini-player. Per telefono no.
- **Che cosa manda su internet?** Titolo, artista, album e durata, quando cerca testi, copertine e dati mancanti. Nient'altro.

## Testo alternativo delle immagini

- **Apertura, chiusura, annuncio:** Il marchio di Moosek, una testa d'alce con i palchi fatti di barre come un'onda sonora, nera su giallo.
- **Colore:** La finestra di Moosek. A sinistra il disco in ascolto su fondo color pesca, a destra le copertine degli album.
- **Testo:** Le righe di una canzone; quella che si sta cantando è più scura delle altre.
- **Equalizzatore:** Dieci cursori verticali, da 31 hertz a 16 mila, con la regolazione «Rock».
- **In ordine:** Un elenco con i dati scritti male a sinistra e la correzione proposta a destra.
- **Playlist:** Il foglio per scegliere genere, anni, ascolti e ordine di una playlist.
- **Leggero, mini:** Il mini-player: copertina, titolo, forma d'onda e comandi.
- **Scuro:** La finestra di Moosek con il tema scuro e l'elenco dei brani.

## Rifarle

`python strumenti/social.py` le ridisegna tutte in mezzo minuto dalle schermate; con una parola in più, per esempio `python strumenti/social.py storie`, solo quelle. Titoli e colori sono in quel file.
