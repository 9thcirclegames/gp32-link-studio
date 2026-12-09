Stato: implementato (dicembre 2026); il lavoro successivo è tracciato in .opencode/plans/audit.md.

# Piano: sincronizzazione SMC ⇄ cartella PC e conferma di sovrascrittura multi-file

## Contesto

Oggi upload e download gestiscono **un file alla volta** (`SelectedPcFile` e `SelectedGp32File`, `MainViewModel.cs:580` e `:642`), anche se le due liste sono in selezione multipla. Il download sovrascrive **in silenzio**. L'upload chiede conferma, ma con un testo italiano fisso che ignora la chiave `Dlg_OverwriteBody`, e non fa `rm` prima del `put`.

Questo lavoro aggiunge:
1. Un motore di copia che gestisce più elementi (file e cartelle, in modo ricorsivo) con un prompt di sovrascrittura che ha la casella **«Applica anche ai prossimi file»**. Vale per upload, download e sincronizzazione.
2. Il comando **Sincronizza** (toolbar e menu) che confronta la SMC con la cartella aperta nel pannello PC, con tre modalità: Unione, Specchio SMC→PC, Specchio PC→SMC.
3. Una modale che spiega come sincronizzare quando le condizioni non ci sono.

Prerequisito: il lavoro parte dal working tree attuale. Il giro precedente (funzione `.fxe`) ha ancora otto file modificati e non committati: conviene committarli prima di cominciare.

## Decisioni prese con l'utente

| Tema | Scelta |
|---|---|
| Significato di «bidirezionale» | Unione nei due sensi: ciò che manca si copia da entrambe le parti, sui file presenti da entrambe le parti decide l'utente (rm+put oppure rm+get) |
| Eliminazione degli extra | Solo nelle modalità **Specchio**, con conferma esplicita e conteggio. L'Unione non elimina mai. Sul PC le eliminazioni vanno nel Cestino |
| File con lo stesso nome | Opzione, spenta di default: «Salta i file con la stessa dimensione» |
| Cartelle nella selezione | Upload e download multipli includono le cartelle, in modo ricorsivo, con lo stesso motore |
| Cartelle sincronizzate | Cartella aperta nel pannello PC ⇄ **radice della SMC** (`gp:\`) |

## Assunzioni e scostamenti da confermare in approvazione

1. **Validità della cartella PC.** La cartella è valida se è vuota, oppure contiene le quattro cartelle `GAME`, `GPETC`, `GPMM`, `GPSYS` (confronto senza distinzione di maiuscole; altre voci ammesse). I file e le cartelle con attributo Nascosto o Sistema (`desktop.ini`, `Thumbs.db`, `$RECYCLE.BIN`) **non contano** per «vuota» e non vengono mai sincronizzati. Anche i collegamenti simbolici e i punti di giunzione sono ignorati.
2. **Il pulsante Sincronizza è sempre attivo** (tranne durante un'operazione in corso): premuto senza condizioni valide apre la modale. «GP32 non connessa» è una delle condizioni, mostrata nella stessa modale.
3. **«rm + get» sul lato PC diventa sostituzione atomica**: il file arriva in un temporaneo nella stessa cartella e sostituisce l'originale con `File.Move(..., overwrite: true)`. Il risultato visibile è identico a «elimina e scarica», ma se il download fallisce il file locale resta com'era. Lato SMC resta il `rm` + `put` letterale: la GP32 non ha rinomina né sostituzione.
4. **Il checkbox compare solo se restano altri conflitti** nello stesso lavoro (come Explorer), non per ogni lavoro con più file. Con un solo conflitto restante il prompt è quello semplice.
5. **Nomi non 8.3.** Nella sincronizzazione e nel contenuto delle cartelle selezionate, un nome PC che non è un nome 8.3 valido **non viene convertito**: la voce è ignorata e riportata con il motivo. `ConvertTo83` usa cifre casuali e a ogni esecuzione darebbe un nome diverso, quindi la risincronizzazione duplicherebbe i file. Resta la conversione attuale solo per i **file selezionati direttamente** nell'upload, con la riga di log «X → Y».
6. **Guardia degli specchi:** uno specchio non parte mai se la sua origine è vuota (specchio PC→SMC da cartella vuota cancellerebbe tutta la scheda; specchio SMC→PC da SMC vuota cancellerebbe tutta la cartella). Nelle modalità Specchio la cancellazione precede le copie, così si libera spazio sulla SMC.
7. **Download singolo con conferma.** Anche il download di un solo file già presente chiede ora conferma (prima sovrascriveva in silenzio).
8. **Anteprima.** Aggiungo una casella «Solo anteprima (non copia né elimina)» nel dialog di sincronizzazione: stampa il piano nel Log. Non era richiesta, ma è l'unico modo di provare un piano distruttivo sulla GP32 senza rischi. Si può togliere senza altri effetti.
9. **Scorciatoia F11** per Sincronizza, nello schema dei tasti funzione già usati.

## Debito tecnico e domande aperte (da scrivere in `docs/SYNC.md`)

Questa funzione copia i byte dei file **così come sono**, quindi la domanda aperta sui payload crunched o plain (D1 in `docs/FXE_FORMAT.md`) non la riguarda.

| ID | Dubbio | Trattamento |
|---|---|---|
| S1 | La GP32 accetta `put` su un nome appena rimosso con `rm`? (`rm` è verificato su hardware, la sequenza rm+put no) | Anteprima + prima prova su una SMC di scarto; il fallimento dopo l'`rm` è un esito esplicito («file perso, rilancia») |
| S2 | `rmdir` su cartella non vuota: comportamento sconosciuto (`COMMAND_MATRIX.md`: «code identical») | Si elimina sempre prima il contenuto e solo dopo la cartella, mai `rmdir` su cartelle piene |
| S3 | `ls` potrebbe restituire `.` e `..` | Filtrati sempre, con test; senza filtro la ricorsione non terminerebbe |
| S4 | `DirList` si ferma a 2047 voci | Se una cartella arriva al limite il lavoro si interrompe con errore, invece di procedere su un elenco incompleto |
| S5 | Maiuscole dei nomi creati sulla GP32 (`put` non le cambia) e lunghezza massima del percorso | Confronto sempre senza distinzione di maiuscole. Percorsi GP32 oltre 250 caratteri ignorati con motivo |
| S6 | Resistenza dell'USB a migliaia di comandi di fila | Esiste già il ripristino con riconnessione. Il lavoro si ferma con un riepilogo e si riprende rilanciandolo: è idempotente |
| S7 | Nessuna data lato GP32 | Niente «vince il più recente». Si confrontano solo presenza e dimensione |

## Approccio

**La logica sta in `GP32.Link.Core` (testabile su macOS con negozi finti)** e la UI WinUI è sottile. Due negozi con la stessa interfaccia (PC e SMC) rendono il motore indipendente dalla direzione: la direzione cambia solo quale negozio è origine.

### Core (`src/GP32.Link.Core/Sync/`)

- **`Gp32Names`**: `IsValid83(name, isDirectory)` (8+3, caratteri FAT ammessi incluso `~`, niente spazi; cartelle senza estensione) e `IsWithinPathLimit`.
- **`SyncFolderCheck.Evaluate(path)`** → `Valid(Empty | HasStructure)`, `NotFound`, `NotAFolder`, `MissingFolders(lista)`. Costante `RequiredFolders = GAME, GPETC, GPMM, GPSYS`. Una *voce file* chiamata `GAME` non vale come cartella.
- **`ISyncStore`**: `ListAsync(relDir)`, `ReadAsync`, `WriteAsync`, `DeleteFileAsync`, `DeleteDirectoryAsync`, `MakeDirectoryAsync`, `GetFreeSpaceAsync` (null sul PC), `bool WriteReplacesExisting`. Percorsi relativi con `\`.
- **`LocalFileStore`**: scrittura in temporaneo `.gp32sync-<guid>.tmp` + `File.Move(overwrite)` (`WriteReplacesExisting = true`), filtro Nascosto/Sistema/ReparsePoint, rifiuto dei nomi con `..`, `:`, `/` (nomi che arrivano dal dispositivo non devono uscire dalla radice). La cancellazione è un delegato iniettato: il Core usa `File.Delete`, WinUI passa il Cestino.
- **`TreeWalker.ScanAsync(store, roots?, ct)`**: scansione ricorsiva con tetti (profondità 16, 20 000 voci) e filtro di `.`/`..`. L'elenco incompleto (2047 voci) solleva `IncompleteListingException`. In modalità selezione scansiona solo i sottoalberi coinvolti anche nella destinazione.
- **`SyncPlanner.Plan(mode, pcTree, smcTree, options)`** (funzione pura) → `SyncPlan` di passi ordinati: `Delete` (solo specchi, file prima e cartelle più profonde per ultime), `MakeDir` (dal più superficiale), `Copy`, `Conflict`, `Ignore(motivo)`. Modalità: `Union`, `MirrorToPc`, `MirrorToSmc`, `CopyToPc`, `CopyToSmc`. Con `SkipSameSize` i conflitti a dimensione uguale diventano `Skip` automatici. Un file da una parte e una cartella dall'altra con lo stesso nome è `Ignore(TypeMismatch)`. Le voci PC non 8.3 sono `Ignore(NotDos83)` quando la destinazione è la SMC.
- **`SyncRunner.RunAsync(plan, pcStore, smcStore, IConflictResolver, IProgress<SyncProgress>, Action<SyncEvent>, ct)`** → `SyncReport` (copiati, sovrascritti, saltati, eliminati, ignorati, falliti, persi, annullato). Regole:
  - sovrascrittura su SMC: legge la **sorgente per intero prima** dell'`rm`; controlla `free + dimensioneVecchia ≥ nuova` e, se non basta, **non elimina**; poi `rm`, `put`. Un `put` fallito dopo l'`rm` è un esito «perso», evidenziato nel riepilogo;
  - sovrascrittura su PC: nessun `rm`, `WriteAsync` sostituisce in modo atomico;
  - la decisione memorizzata da «Applica anche ai prossimi file» è tenuta dal runner, il resolver viene interpellato una sola volta;
  - errore su un file (file in uso, disco pieno, nome rifiutato): registrato, si prosegue. Errore fatale dell'USB (`SyncAbortException`): si ferma subito con il riepilogo parziale;
  - l'annullamento è controllato tra un'operazione e la successiva, non nel mezzo di un trasferimento USB.
- **`ConflictAction { KeepPc, KeepSmc, Skip }`**, `ConflictInfo` (nome, dimensioni, data PC, conflitti rimasti) e `ConflictAnswer(action, applyToRest)`.

### WinUI

- **`MainViewModel.cs` (refactor mirato).** `ExecuteUsbOperationAsync` mantiene firma e comportamento, ma delega a un nuovo `RunUsbAsync<T>` che applica coda, log e ripristino-con-riconnessione e **rilancia** l'eccezione. Il nuovo percorso lo usa l'adattatore SMC. `startMessage` diventa facoltativo per non far lampeggiare la barra di stato a ogni comando. La riga di `transfers.log` si estrae in `WriteTransferLineAsync(command, path, bytes, outcome, duration)`, oggi duplicata in `AppendTransferLogAsync` e `RecordFxeEditAsync`.
- **`Services/Gp32SyncStore.cs`**: `ISyncStore` sopra `Gp32Protocol` tramite `RunUsbAsync` (`DirList`, `GetFileAsync` in memoria, `PutDataAsync`, `RmFile`, `RmDir`, `MkDir`, `GetInfo`). Mantiene il percorso `gp:\…` con `CombineGpPath`. Lancia `SyncAbortException` quando `RequiresReconnect` è vero.
- **`Services/PcRecycleBin.cs`**: eliminazione nel Cestino (`Microsoft.VisualBasic.FileIO.FileSystem` con `RecycleOption.SendToRecycleBin`, oppure `SHFileOperation`; si sceglie in compilazione).
- **`Services/TransferDialogs.cs`**: tutti i `ContentDialog` del lavoro, costruiti in codice come `MkDirAsync`/`DeleteAsync`: istruzioni, opzioni di sincronizzazione, conferma degli specchi, prompt di sovrascrittura (con o senza casella), prompt di conflitto dell'Unione.
- **`ViewModels/MainViewModel.Transfer.cs`** (nuovo, `partial`): `UploadAsync` e `DownloadAsync` riscritti sopra il motore (selezione multipla, cartelle ricorsive, `rm+put` e sostituzione atomica), con i messaggi di stato localizzati al posto di «caricato.» e «scaricato.». Dopo ogni `.fxe` copiato si riempie la cache delle intestazioni (`RememberGp32Header`) così l'icona compare nel pannello GP32.
- **`ViewModels/MainViewModel.Sync.cs`** (nuovo, `partial`): `SyncCommand`, `CancelBatchCommand`, `IsBatchRunning`, orchestrazione (controlli, dialog, scansione, piano, conferma, esecuzione), localizzazione degli eventi in righe di Log, riga riepilogativa `command=sync` in `transfers.log`, aggiornamento finale dei due pannelli.
- **Selezione.** `MainViewModel` riceve `SelectedPcItems` e `SelectedGp32Items` (escluso `..`), aggiornati da `MainWindow.xaml.cs` negli handler di `SelectionChanged` già presenti.
- **Concorrenza.** Durante un lavoro (`IsBatchRunning`) restano disattivati Connetti, Aggiorna, Upload, Download, Cartella, Elimina, Esegui, Sincronizza, Fine. Tutti passano da `CanExecute` collegato a `IsBatchRunning`.
- **`ProgressValue`** diventa una percentuale complessiva (oggi riceve byte contro `Maximum=100`).

### Flusso della sincronizzazione

```
Sincronizza
  ├─ GP32 connessa e cartella PC valida? no → modale «Come sincronizzare» (con lo stato attuale)
  └─ sì → dialog opzioni (modalità, «Salta stessa dimensione», «Solo anteprima»)
        → scansione PC e SMC → piano
        → specchio con eliminazioni? conferma con conteggio (Cestino sul PC)
        → anteprima? scrive il piano nel Log e finisce
        → esecuzione: eliminazioni (solo specchi), cartelle, copie; prompt sui conflitti
        → riepilogo (Log, barra di stato, transfers.log) e aggiornamento dei pannelli
```

## Modifiche per file

| File | Cosa |
|---|---|
| `src/GP32.Link.Core/Sync/*.cs` (nuovi) | `Gp32Names`, `SyncFolderCheck`, `ISyncStore`, `LocalFileStore`, `TreeWalker`, `SyncPlanner`, `SyncRunner`, tipi di piano, report, eventi, eccezioni |
| `src/GP32.Link.WinUI/ViewModels/MainViewModel.cs` | `RunUsbAsync`, `WriteTransferLineAsync`, `SelectedPcItems`/`SelectedGp32Items`, rimozione dei vecchi corpi di `UploadAsync`/`DownloadAsync`, guardie `IsBatchRunning` |
| `ViewModels/MainViewModel.Transfer.cs`, `MainViewModel.Sync.cs` (nuovi) | come sopra |
| `ViewModels/MainViewModel.Fxe.cs` | usa `WriteTransferLineAsync` (`RecordFxeEditAsync`) |
| `Services/Gp32SyncStore.cs`, `PcRecycleBin.cs`, `TransferDialogs.cs` (nuovi) | come sopra |
| `Views/MainWindow.xaml` | pulsante **Sincronizza** nella toolbar dopo Download, voce nel menu GP32, pulsante **Annulla** nella barra di stato (visibile con `IsBatchRunning`) |
| `Views/MainWindow.xaml.cs` | acceleratore F11, aggiornamento delle selezioni multiple, `Menu_Sync` |
| `Services/LocalizedStrings.cs` | tutte le chiavi nuove in **IT e EN**: `Tb_Sync`, `Tt_Sync`, `Menu_Sync`, `Sync_*`, `Xfer_*`, `Log_Sync*`, `Log_Xfer*`; messaggi di stato di upload e download; l'overwrite usa `Dlg_OverwriteBody` come da chiave esistente. Copy italiano con `italiano-decente` |
| `docs/SYNC.md` (nuovo), `README.md` | comportamento, regole, S1-S7, modo di provare con l'anteprima |
| `tests/GP32.Link.Tests/SyncTests.cs` (nuovo) | vedi Verifica |

## UI

**Brief (flow-frontend-design §1).** Trattamento *utilitario*, Fluent di Windows 11, risorse del tema già in uso, nessun colore nuovo. Pubblico: chi tiene una raccolta di giochi su SMC e la sincronizza con una cartella del PC. Scopo: capire in due secondi cosa sta per succedere e poterlo fermare. Azione primaria: **Avvia** (opzioni) e **Sovrascrivi/Tieni** (prompt). Dettaglio del soggetto: le quattro cartelle `GAME`, `GPETC`, `GPMM`, `GPSYS` in monospace con ✓/✗ nell'istruzione. Stati: modale istruzioni, dialog opzioni, conferma specchio, conflitto, esecuzione con barra e Annulla, riepilogo.

```text
Come sincronizzare la SMC                    Sincronizza la SMC
+------------------------------------+       +------------------------------------------+
| Confronta la SMC con la cartella   |       |  SMC  gp:\   ⇄   C:\Giochi\GP32          |
| aperta nel pannello PC.            |       |  (•) Unione        copia ciò che manca   |
|  1. Collega la GP32 e premi        |       |                    ai due lati; sui file |
|     Connetti.                      |       |                    in comune chiede      |
|  2. Apri una cartella vuota o con  |       |  ( ) Specchio SMC → PC   elimina dal PC  |
|     GAME, GPETC, GPMM e GPSYS.     |       |  ( ) Specchio PC → SMC   elimina dalla   |
|  3. Premi Sincronizza.             |       |                          SMC             |
| Stato attuale                      |       |  [ ] Salta file con stessa dimensione    |
|  ✓ GP32 connessa                   |       |  [ ] Solo anteprima (nel Log)            |
|  ✗ Cartella PC: mancano GPSYS      |       |              [  Avvia  ]  [ Annulla ]    |
|                       [ Chiudi ]   |       +------------------------------------------+
+------------------------------------+

Conflitto (Unione)                           Sovrascrittura (copia, specchi)
+------------------------------------+       +------------------------------------+
| File presente da entrambe le parti |       | Il file esiste già nella           |
| GAME\SAVE01.DAT                    |       | destinazione                       |
|  PC   12,0 KiB   08/12/2026 18:40  |       | GAME\SAVE01.DAT   (12,0 KiB)       |
|  SMC  11,2 KiB                     |       | [ ] Applica anche ai prossimi file |
| [ ] Applica anche ai prossimi file |       | [Sovrascrivi] [Salta]  [Annulla]   |
| [Tieni PC] [Tieni SMC]    [Salta]  |       +------------------------------------+
+------------------------------------+       Esc = Salta (Unione) o Annulla (copia)
```

Barra di stato durante il lavoro: testo `Sincronizzazione 12/87: GAME\X.FXE`, barra al 34 %, pulsante **Annulla** («al termine del file corrente»). Il checkbox compare solo se restano altri conflitti. In Unione i tre pulsanti sono Tieni PC / Tieni SMC / Salta; non esiste «Annulla» nel prompt perché il lavoro si ferma dal pulsante nella barra di stato.

Da controllare: scala 100/125/150 %, tema chiaro e scuro, italiano e inglese (stringhe più lunghe), percorsi lunghi con ellissi e tooltip, tastiera (Tab, Esc, F11), nessun testo tagliato.

## Rischi

| Rischio | Gestione |
|---|---|
| **Perdita di dati sulla SMC** (`rm` riuscito, `put` fallito) | Sorgente letta per intero prima dell'`rm`, controllo dello spazio prima di eliminare, esito «perso» nel riepilogo, operazione idempotente da rilanciare, anteprima e prova su SMC di scarto (S1) |
| **Specchio distruttivo** | Conferma con conteggio e primi nomi, guardia sull'origine vuota, Cestino sul PC, mai `rmdir` su cartelle piene (S2) |
| **Ricorsione infinita o elenchi troncati** | Filtro di `.` e `..` (S3), errore al limite di 2047 voci (S4), tetti di profondità e di numero di voci |
| **Nomi che escono dalla radice** (nomi dal dispositivo → percorsi PC) | `LocalFileStore` rifiuta `..`, `:`, `/`, `\` nei nomi singoli e verifica che il percorso risolto resti sotto la radice |
| Nomi e percorsi non adatti alla GP32 | Voci ignorate e riportate con motivo (non 8.3, percorso troppo lungo), nessuna conversione casuale |
| Memoria | Ogni file è letto per intero (come il `put` attuale): nessun problema per una SMC fino a 128 MB, con un solo file in memoria alla volta |
| Lavori lunghi su USB instabile | Errore fatale = stop con riepilogo, errore per file = si prosegue, riconnessione già gestita, ripresa per rilancio |
| UI | Un solo `ContentDialog` alla volta: i prompt si aprono tra due operazioni, mai dentro la coda USB. Pulsanti disattivati durante il lavoro |
| Regressione dell'upload | La conversione `ConvertTo83` resta per i file selezionati direttamente; il `put` su file esistente ora passa da `rm`, come richiesto |
| **Il codice WinUI non si compila né si esegue su questo Mac** | Logica in Core con test, UI sottile sui pattern esistenti. Il C# di WinUI si compila qui contro il vero Windows App SDK (senza XAML). Il report finale dice cosa è stato eseguito e cosa no |

Note su problemi già presenti, fuori scope e non toccati: le stringhe italiane fisse in `DeleteAsync`, `CtxDeletePc_Click` e `Msg_MockOffline` (contiene un em dash); `FxeDecrypt`.

## Verifica

Ordine: (1) Core e test, (2) adattatori e refactor USB, (3) upload e download multipli, (4) sincronizzazione e dialog, (5) i18n, documento, README.

**Su questo Mac:** `dotnet test` sul progetto di prova che compila i sorgenti del repo (il repo punta a net11 e qui c'è solo .NET 8). Il Core resta senza API solo-net11. Il C# di WinUI si compila come per la funzione `.fxe` (progetto di prova con il vero Windows App SDK, senza XAML).

**Test automatici (`SyncTests.cs`, xUnit, con negozi finti in memoria e cartelle temporanee):**
- `SyncFolderCheck`: vuota; solo file nascosti; con le quattro cartelle (maiuscole diverse, voci extra); ne manca una o più (elenco); `GAME` file invece di cartella; percorso inesistente; percorso che è un file.
- `Gp32Names`: matrice di nomi validi e non validi (8+3, `~`, spazi, punti multipli, lunghezza, cartelle con estensione).
- `SyncPlanner`: Unione (nuovi a ogni lato, conflitto, stessa dimensione con e senza opzione, cartella contro file, voci PC non 8.3 ignorate, SMC→PC senza ignorare); specchi (eliminazioni in ordine, cartelle dopo i file, origine vuota rifiutata); copia da selezione con rinomina dei file di primo livello; confronto senza distinzione di maiuscole; ordine di cartelle e file.
- `SyncRunner`: sequenza di chiamate su SMC = lettura sorgente → controllo spazio → `Delete` → `Write`; sul PC nessun `Delete` e `Write` sostitutivo; spazio insufficiente = nessun `rm`; «Applica ai prossimi» interpella il resolver una sola volta; «Salta tutti»; annullamento a metà; errore per file con prosecuzione; errore fatale con stop; `put` fallito dopo `rm` = «perso»; elenco incompleto = interruzione; `.` e `..` mai seguiti.
- `LocalFileStore` su cartelle vere: sostituzione atomica (nessun temporaneo residuo, anche dopo errore), filtro Nascosto/Sistema/ReparsePoint, rifiuto di nomi pericolosi.
- Percorsi GP32: costruzione e limite di lunghezza.

**Su Windows (da eseguire dall'utente):** `.\build.ps1 -Configuration Debug -Test`, poi checklist manuale:
1. Sincronizza senza GP32 connessa, con cartella non valida (manca una delle quattro) e con una cartella nei dischi: appare la modale con le spunte giuste, nessuna operazione parte.
2. Cartella vuota e SMC piena, Unione: la SMC viene scaricata. Controllo di riepilogo, Log e `transfers.log`.
3. Cartella con le quattro cartelle e file in comune: prompt di conflitto, «Applica anche ai prossimi file» interpella una volta sola, «Salta tutti».
4. «Salta stessa dimensione» e «Solo anteprima» (nessuna scrittura, piano nel Log).
5. Specchio PC→SMC e SMC→PC su una **SMC di scarto**: conferma con conteggio, eliminazioni nel Cestino lato PC, guardia sull'origine vuota.
6. Annulla durante un trasferimento: il lavoro si ferma al termine del file corrente, i pannelli si aggiornano.
7. Upload e download di 3 file con un conflitto e con tre conflitti; con una cartella selezionata; download di un singolo file esistente (nuova conferma).
8. Cambio lingua IT↔EN: modale, dialog, prompt, barra di stato, Log.
9. Pulsanti disattivati durante il lavoro, F11, menu GP32, tema chiaro/scuro e scala 150 %.

Esito atteso del report: **VERIFIED** per il Core se i test girano qui, **PARTIALLY VERIFIED** complessivamente finché la parte WinUI e il comportamento sulla GP32 (S1-S7) non sono provati su Windows con la console.
