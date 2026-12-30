# Moosek per macOS: a che punto siamo

**Il DMG non c'è.** Un DMG è solo la scatola: dentro serve un'app per Mac, e quella non esiste ancora. L'exe non si può convertire, perché finestra (WPF) e uscita audio (WASAPI) sono pezzi di Windows.

## Quanto si riusa

| Parte | Righe | Su Mac |
|---|---|---|
| Libreria, etichette, coda, ricerche online | circa 7.400 | si riusa quasi tutta; cambiano i pochi file che parlano con Windows, come Cestino e copertine |
| Audio | circa 3.000 | restano equalizzatore, limitatore, dissolvenza e FFmpeg; si rifanno uscita e decodifica di sistema |
| Finestra | circa 9.000 | si riscrive |
| Installazione, istanza unica, avvio | circa 1.300 | si rifà in gran parte |

## La strada consigliata

Portare il nucleo su .NET attuale e rifare la finestra con Avalonia, che assomiglia a WPF e gira anche su Windows: così gran parte del lavoro si prova da questo PC. L'app peserebbe decine di megabyte, perché su Mac .NET va messo dentro. Riscriverla in Swift la farebbe più leggera, ma sarebbe un secondo programma da tenere aggiornato.

## Che cosa serve

1. **Un Mac su cui provarla**, vero o in affitto. Da Windows non si può sapere se suona, se i tasti multimediali rispondono, se si apre. In alternativa le macchine Mac di GitHub Actions compilano, fanno girare le prove e creano il DMG, ma il codice va caricato in un repository GitHub (anche privato), e l'audio resta da provare su un Mac.
2. **Un account Apple Developer** (a pagamento, ogni anno) per firmarla e farla approvare da Apple. Senza, macOS la blocca al primo avvio e chi la scarica deve sbloccarla a mano dalle impostazioni.
