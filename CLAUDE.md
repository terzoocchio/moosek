# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

Moosek è un lettore musicale per Windows: un exe solo, WPF su .NET Framework 4.8, C# 8. C'è anche una versione per Mac, con lo stesso nucleo e la finestra in Avalonia. Interfaccia, commenti, documenti e nomi delle prove sono in italiano; gli identificatori in inglese.

- [README.md](README.md): che cosa fa, per chi lo usa.
- [docs/superpowers/specs/2026-12-27-moosek-design.md](docs/superpowers/specs/2026-12-27-moosek-design.md): come si comporta e perché. Va letto prima di cambiare un comportamento e aggiornato insieme al codice.
- [social/testi.md](social/testi.md): immagini e testi per i social. Le immagini le rifà `strumenti/social.py` dalle schermate di `foto\social`, copiate in `social/schermate`.
- [docs/macos.md](docs/macos.md): la versione per Mac, che cosa le manca rispetto a Windows e che cosa resta da provare.
- [docs/prossimi-passi.md](docs/prossimi-passi.md): che cosa resta da provare dal vero, gli appunti dell'utente, le migliorie possibili.

## Comandi

```
# Compila soltanto. L'exe va in %LOCALAPPDATA%\Moosek-build\Moosek\bin\Release\net48
dotnet build src/Moosek -c Release

# Prove: tutte, alcuni gruppi, solo quelle con un certo testo nel nome
powershell -NoProfile -ExecutionPolicy Bypass -File prove.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File prove.ps1 -Gruppi finestra,audio
powershell -NoProfile -ExecutionPolicy Bypass -File prove.ps1 -Filtro Allo_scadere_sfuma

# Consegna: prova tutto, poi riscrive dist
powershell -NoProfile -ExecutionPolicy Bypass -File compila.ps1 -Prove

# Apre l'exe con dati suoi, senza toccare quelli dell'utente
Moosek.exe --profilo C:\una\cartella
```

Serve FFmpeg nel `PATH`. Le prove del gruppo `finestra` pilotano la finestra vera su un desktop invisibile, quelle di `programma` l'exe vero: installazione e aggiornamento compresi. Quattro gruppi girano solo se li si nomina e scrivono in `%LOCALAPPDATA%\Moosek-build`:

| Gruppo | A che cosa serve |
|---|---|
| `foto` | l'immagine di ogni pagina, in chiaro, scuro, mini e contrasto elevato, con una libreria inventata. Da guardare dopo ogni modifica all'interfaccia. Quelle in `foto\readme` hanno già il nome che serve in `docs/immagini`; quelle in `foto\social` sono fitte il doppio |
| `vera` | che cosa proporrebbe «Da sistemare» sulla libreria dell'utente, e che cosa cambia rispetto al giro prima. Da usare dopo ogni modifica alle regole: gli esempi inventati non bastano. Legge soltanto |
| `misure` | quanto ci mette ad aprirsi l'exe nuovo, accanto a quello di `dist`; poi prima lettura della libreria, processore e memoria. A computer tranquillo |
| `rete` | Deezer, iTunes e LRCLIB veri, con poche domande |

## Che cosa non si tocca

- **`dist` è la versione che l'utente sta usando.** Si riscrive solo per consegnare, quindi `compila.ps1` non serve per provare. Se Moosek è aperto l'exe è bloccato: lo chiude l'utente.
- **La musica e i dati dell'utente.** Le prove scrivono solo su file sintetici in cartelle temporanee, con `AppPaths.UseFolder`. In `%APPDATA%\Moosek` ci sono le sue playlist, le impostazioni e gli ascolti.
- **I formati salvati si leggono anche dalle versioni vecchie:** indice, impostazioni, sessione, forme d'onda. `LibraryIndex` riconosce la versione dalla firma in testa al file.

## Architettura

`Core.cs` crea le parti, le collega e le chiude nell'ordine giusto. Accetta motore audio, rete e Cestino finti: è così che le prove fanno a meno di scheda sonora, internet e file veri. Tutto tranne `UI` funziona senza finestra.

**Thread.** Lo stato (brani, coda, impostazioni) appartiene al thread dell'interfaccia. I lavori lunghi girano altrove e tornano con `post`. Il motore audio ha un thread suo, che possiede decodificatore e uscita e riceve ordini in fila.

**Dalla cartella alla pagina.** `LibraryService` scandisce e sorveglia le cartelle in sottofondo, costruisce un `Catalog` nuovo (album e artisti) e solo alla fine lo scambia nel thread dell'interfaccia, con `Changed`. La pagina in vista risponde con `Refresh`.

**Dal clic al suono.** `PlayQueue` decide che cosa viene dopo. `Player` mostra subito ciò che si è chiesto e lo passa ad `AudioEngine`, che risponde con avvisi numerati: quelli di un'apertura superata si scartano. `AudioDecoder.Open` sceglie tra i codec di Windows e FFmpeg, un processo a parte. `TrackAnalysis` legge in anticipo i brani che stanno per servire, `Leveler` ne ricava il volume. Nel motore, prima dell'uscita: livello del brano, dissolvenza, `Equalizer`, `Limiter`. Durante una dissolvenza il brano vecchio può non essere più tra i segmenti ma ha ancora il file in mano: per arrivare a tutti si usa `Open()`.

**Scrivere nei file.** Etichette (`TagService`), doppioni e nomi (`FileKeeper`) passano dallo stesso turno, `TagService.InTurn`: un lavoro alla volta. Intanto la scansione aspetta (`LibraryService.Hold`) e il motore lascia il file (`AudioEngine.WhileReleased`). Ogni lavoro restituisce un `EditOutcome` con ciò che non è riuscito e come annullarlo.

**Finestra.** `Shell` contiene tutte le azioni: pulsanti, menu e tasti chiamano quelle, e lì si registra l'annullamento. `IStage` è ciò che solo la finestra sa fare. A sinistra la Copertina (`UI/Sleeve`), a destra lo Scaffale (`UI/Crate`) con le pagine (`IPage`) e i fogli che ci entrano sopra (`ISheet`). In `UI/Fix` ogni parte di «Da sistemare» eredita da `FixPart`; le sue regole stanno in `Library` (`Untidy`, `Duplicates`, `FileNames`) e non sanno niente della finestra.

## La versione per Mac

`src/Moosek.Mac` (.NET 10, Avalonia 11.3, C# 12) compila gli stessi file del nucleo più `Shell`, `AlbumCovers` e `Palette`, con il simbolo `MAC`. **Un file condiviso deve restare C# 8 e compilare per entrambi:** ciò che dipende dal sistema sta in `Here.cs` (percorsi, maiuscole), negli alias `SystemOutput` e `SystemDecoder`, nei file `*.Windows.cs` e `Mac/*`, e solo in ultima istanza dietro `#if MAC`. L'interfaccia (`src/Moosek.Mac/UI`) è scritta a parte: un comportamento cambiato su Windows va riportato lì a mano.

Dal PC non si compila: lo fa GitHub Actions (`.github/workflows/mac.yml`) a ogni push sul ramo `mac`, per processori Apple e Intel. Resoconti e immagini delle pagine finiscono nei rami `risultati-*`, che si leggono con `git fetch`. `tests/Moosek.Mac.Tests` riusa le prove di `tests/Moosek.Tests` e usa la finestra con Avalonia.Headless; `strumenti/prove-mac.py` ne riscrive i percorsi (`C:\Musica` diventa `/C/Musica`) prima di compilarle, quindi nelle prove comuni i percorsi si scrivono alla maniera di Windows. `strumenti/mac.sh` fa il DMG, lo monta e apre l'app da lì.

## Dove ci si aggancia

| Per aggiungere | Si tocca |
|---|---|
| un'opzione | una proprietà in `Settings` (testo, sì/no, numero o elenco di testi: si salva da sola), un metodo in `Shell` che avvisa con `OptionsChanged`, l'interruttore in `SettingsSheet`; se riguarda l'ascolto anche `Menus.ForListening` |
| una regola delle playlist | un campo in `PlaylistRules` (`Apply`, `Describe`, `ToString`, `Parse`), la scelta in `RulesSheet` |
| un'azione sui brani | un metodo in `Shell` che finisce con `Done(testo, annulla)`, la voce in `Menus` |
| una scorciatoia | `MainWindow.Keys.cs`, l'elenco `Shortcuts` in `SettingsSheet`, la tabella del README |
| una pagina | una classe `IPage`, e in `CrateView` la scheda, `Create` e `Select` |
| una parte di «Da sistemare» | le regole in `Library`, una classe `FixPart`, la voce in `FixPage` |
| un dato per ogni brano | `Track`, `TagReader`, `LibraryIndex` con una firma nuova |
| un servizio online | `IWeb`, con il limite di richieste in `Web`. Escono solo titolo, artista, album e durata |
| un formato audio | l'estensione in `AudioFormats`: a leggerlo ci pensa FFmpeg |
| un'icona | il nome in `strumenti/icone.py`, che riscrive `UI/Theme/Icons.xaml` partendo dagli SVG di Phosphor |

## Regole del prodotto

- Nessuna finestra di dialogo e nessuna conferma: ogni azione si annulla, con «Annulla» e con `Ctrl+Z`.
- L'automazione propone e l'utente decide. Nel dubbio non si propone: un dato giusto cambiato per errore è peggio di uno brutto lasciato com'è.
- Nessun file si elimina o si sovrascrive. I doppioni vanno nel Cestino.
- Tutto si fa sia con il mouse sia con la tastiera.
- Leggero vuol dire: aperto in un secondo con 8.000 brani, meno del 3% di un processore mentre suona, niente in funzione a finestra chiusa, nessuna analisi continua della libreria.
- L'aspetto è a inchiostro piatto: niente ombre, sfumature o sfocature. I colori vengono dalla copertina e passano da `Palette`, che ne garantisce il contrasto.

## Trappole

- Con l'SDK 3.1 gli avvisi sono errori. Una variabile `var` usata da una funzione locale dà CS8602: serve il tipo esplicito.
- Le prove devono reggere un computer occupato al 100% (`python strumenti/carico.py 8 300` lo occupa apposta). Si aspetta una condizione (`Until`), mai un tempo fisso; dove conta l'ora si passa un orologio finto.
- L'analisi dei brani ha poca precedenza: a computer pieno la forma d'onda può arrivare dopo decine di secondi.
- I file di testo hanno fine riga LF. I `.ps1` sono in UTF-8 con BOM, senza il quale PowerShell 5.1 sbaglia gli accenti.
- Il progetto sta in OneDrive: `bin` e `obj` finiscono altrove apposta (`Directory.Build.props`).

## Versioni e consegna

Il repository è pubblico: `github.com/terzoocchio/moosek`, licenza MIT. I commit usano l'indirizzo anonimo di GitHub, mai quello vero, e nei file non vanno dati di chi usa Moosek. Ogni versione consegnata ha un'etichetta (`v1.0.0`, `v1.1.0`) e il commit contiene anche gli exe di `dist`, che fanno fede: ricompilando da zero gli stessi sorgenti esce un exe equivalente ma non identico, perché WPF scrive in ordine casuale alcuni riferimenti dentro lo XAML. Un'impronta diversa non vuol dire sorgenti diversi.

Per consegnarne una nuova: si alza `<Version>` in `src/Moosek/Moosek.csproj` (un Moosek installato si aggiorna solo se il numero cresce), si esegue `compila.ps1 -Prove`, si aggiornano README, progetto, immagini e `docs/novita.md` (le note della versione, con i nomi dei DMG), poi commit ed etichetta. Spingendo un'etichetta `v…`, GitHub rifà prove e DMG sui Mac e, se tutto riesce, pubblica la versione con DMG ed exe di `dist`. Il numero della versione per Mac è in `src/Moosek.Mac/Moosek.Mac.csproj`.
