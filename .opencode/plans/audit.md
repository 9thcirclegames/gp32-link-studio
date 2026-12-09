Stato: chiuso, salvo le voci rinviate o da provare

## Stato dopo i lotti 1-6

| Voce | Stato | Nota |
|---|---|---|
| P0-1, eliminazione PC della riga `..` | chiusa | `CtxDeletePc_Click` esclude `IsParentEntry`, usa gli elementi selezionati e `PcRecycleBin`. |
| P0-2, eliminazione GP32 della riga `..` | chiusa | `DeleteAsync` e `CanDelete` rifiutano `IsParentEntry`. |
| P0-3, esecuzione dal pannello attivo | da provare su hardware | `RunFileAsync` sceglie il file PC o GP32 in base a `ActivePane`; il flusso `Run` sul firmware non è stato provato. |
| P0-4, trasporto tra sessioni | da provare su hardware | `Gp32Session` usa una factory per un link nuovo a ogni connessione e i test coprono riconnessioni; manca la prova con dispositivo reale. |
| P0-5, timeout WinUSB | da provare su hardware | `UsbTransport` applica timeout alle pipe IN e OUT, 30 secondi per trasferimento; resta la prova con dispositivo reale. |
| P0-6, attributi Hidden nei test | da provare su Windows | Le fixture impostano `FileAttributes.Hidden`; il test va eseguito su Windows. |
| P1 USB, validazione di `SendPath` | chiusa | `Gp32Packet.Path` rifiuta testo non valido o oltre il limite del pacchetto; coperto da `UsbTransportTests`. |
| P1 USB, elenco directory | da provare su hardware | `DirListCore` valida risposte e dimensioni, drena oltre 2.047 voci e limita a 65.536 pacchetti; S8 resta aperto per distinguere il terminatore reale di una cartella vuota. |
| P1 USB, download segmentato e I/O sul thread chiamante | chiusa | `GetFileAsync` rifiuta segmenti zero o maggiori del residuo e invalida la transazione dopo un errore; i chiamanti UI lo eseguono con `Task.Run`. Coperto da `ProtocolTransferTests`. |
| P1 USB, risposta `GetInfo` e nomi 8.3 | chiusa | `GetInfo` verifica l'opcode; `ConvertTo83` usa `Gp32Names` e i test coprono i casi limite. |
| P1 USB, confronto del prefisso GP32 | chiusa | `GpPath` usa confronti espliciti e non dipendenti dalla cultura. |
| P1 USB, nomi ricevuti dal dispositivo | chiusa | `Gp32Packet.ParseDirEntry` valida il testo al confine del protocollo; il planner applica inoltre i controlli dei nomi SMC. |
| P1 USB, rilevamento disconnessione | chiusa | `UsbLinkException` e `Gp32SessionException` forniscono classificazioni tipizzate, usate da `MainViewModel.Usb`. |
| P1 USB, diagnostica illimitata e scaffolding | chiusa | `DiagLogBuffer` conserva al massimo 10.000 righe e il transport non le invia alla console per impostazione predefinita. |
| P1 USB, ricerca delle DLL native | chiusa | `UsbTransport` dichiara `DefaultDllImportSearchPaths(System32)`. |
| P1 FPK, dimensioni e conteggio dichiarati | chiusa | `FpkArchive` controlla il numero massimo di voci, il buffer residuo e i limiti prima di leggere; coperto da test di parsing e fuzz. |
| P1 FXE, decifratura malformata e campo morto | chiusa | `FxeDecrypt` valida l'header; il `MagicOffset` segnalato non è più codice morto in `FxeDecrypt`. |
| P1 FXE, `CheckSizes` oltre il limite | chiusa | `FxeHeader.CheckSizes` applica `FxeLayout.MaxFileSize`, con casi limite nei test FXE. |
| P1 FXE, salvataggio interrotto o sostituzione | da provare su Windows | `FxeHeaderEditor` prepara e verifica un file temporaneo, sostituisce in modo fail-closed e prova il ripristino; il comportamento di `File.Replace` e dei metadati resta da provare su Windows. |
| P1 FXE, identità e pulizia cache | chiusa | `FxeHeaderCache` include identità/capacità della scheda, percorso e dimensione; `DefaultMaxEntries` e `DefaultMaxAge` fissano le soglie, ma la pulizia viene avviata una volta quando `SetGp32Card` inizializza la scheda alla connessione, poi dopo ogni 200 salvataggi riusciti (`PruneEveryStores`), quindi può superarle temporaneamente. |
| P1 FXE, preflight import immagini | chiusa | La prova manuale su Windows deve includere un JPEG fino a 20 MiB con metadati oltre 1 MiB e marker SOF oltre il primo MiB, rifiutato oppure importato senza picco di memoria; resta da verificare il tempo di allocazione GDI+. |
| P1 FXE, decodifica dello snapshot verificato | chiusa nel codice | La decodifica usa gli stessi byte verificati dal preflight, eliminando la race tra controllo e apertura; da provare su Windows per il comportamento GDI+. |
| P1 UI, sanitizzazione dei testi mostrati | chiusa | La formattazione localizzata limita e maschera gli argomenti testuali; il dialogo FXE applica la regola ai nomi, ai percorsi e ai campi in sola lettura, mantenendo intatti i valori modificabili. |
| P1 log, escape del separatore negli argomenti UI | chiusa | `|` negli argomenti del log UI viene codificato. |
| P1 sync, sorgente senza file copiabili | chiusa | `SyncPlanner` rifiuta uno specchio distruttivo quando la sorgente non offre file copiabili; coperto da test del planner e di convergenza. |
| P1 sync, messaggi di abort e del resolver | chiusa | Gli abort e i dettagli di eventi sync mostrati nello stato, nei dialoghi e nel log UI vengono sanitizzati e limitati. |
| P1 sync, file nascosto PC sovrascritto | chiusa | `LocalFileStore` rifiuta target nascosti o di sistema; coperto da `LocalFileStoreTests`. |
| P1 sync, errore del resolver di conflitto | chiusa | `SyncRunner` arresta il lavoro se la risoluzione del conflitto fallisce; coperto da test del runner. |
| P1 sync, percorsi bloccati e collisioni di maiuscole | chiusa | `SyncPlanner` conserva le collisioni e non pianifica copie o eliminazioni per i percorsi ambigui; test dedicati nel planner. |
| P1 sync, nomi Windows riservati | chiusa | `Gp32Names` e `LocalFileStore` riconoscono i nomi non validi, inclusi i dispositivi riservati; coperto da test. |
| P1 sync, dettaglio evento letto come stringa enum | chiusa | `SyncEvent` espone `SkipReason`, `IgnoreReason` e `FailureReason` tipizzati; il ViewModel li tratta per tipo. |
| P1 ViewModel, nome predefinito cartella | chiusa | `Gp32Names.DefaultNewFolderName` è valido come directory 8.3 e `MkDirAsync` valida l'input prima di comporre il percorso. |
| P1 ViewModel, testo per eliminare una cartella | da provare su hardware | Il messaggio localizzato ora dice che la cartella deve essere vuota; l'effettivo comportamento `rmdir` resta S2. |
| P1 ViewModel, aggiornamento asincrono obsoleto | chiusa | I ticket `LatestOperation` invalidano refresh superati; le sessioni USB usano anche generazioni. |
| P1 UI, acceleratore Delete nei campi di testo | da provare su Windows | `SetupKeyboardAccelerators` controlla `IsTextEditorFocused` prima di invocare Delete; serve prova con WinUI. |
| P1 UI, gestione dialoghi e handler asincroni | rinviata (mitigazione parziale) | `TransferDialogs.ShowAsync` riprova fino a 120 volte con intervalli di 250 ms; non è stato aggiunto un coordinatore unico né verificata su Windows tutta la gestione degli handler `async void`. |
| P1 UI, handler del cambio lingua | chiusa | `OnLanguageChanged` contiene gli errori in un `try`/`catch` e li registra senza propagare eccezioni dall'handler asincrono. |
| P1 UI, chiusura ordinata della finestra | rinviata | richiede di bloccare la chiusura, annullare il lavoro in corso e attendere la coda USB: senza un runtime Windows il rischio di un blocco in chiusura supera il beneficio. Verifica: da provare su Windows e con la console. |
| P1 UI, menu Aggiorna e Ctrl+R | chiusa | Il menu e gli acceleratori usano F5; la voce non dichiara più Ctrl+R. |
| P1 log, rotazione e caratteri di controllo | chiusa | `RotatingLogFile` applica i limiti di rotazione e `TransferLogFormat.Escape` protegge i valori scritti nei log; la lettura iniziale è fuori dal thread UI. |
| P1 log, record del comando Fine PC-Link | chiusa | `EndLinkAsync` scrive un record `LogCommand.EndLink` in `transfers.log` con esito e durata. |
| P1 ViewModel, notifica CanExecute di GetInfo e GetIds | chiusa | `IsBatchRunning` notifica entrambi i comandi; `NotifyUsbCommandsCanExecuteChanged` aggiorna anche i comandi quando cambia lo stato USB. |
| P1 USB, invariante tra stato UI e sessione | chiusa | `ApplyLinkClosedUi` controlla sia `IsConnected` sia `_session.IsConnected`; il percorso di errore della connessione scollega una sessione già pubblicata prima di dichiarare lo stato offline. |
| P1 UI, report di progresso tardivi e liste | chiusa | I ticket `LatestOperation` impediscono risultati stantii e `BulkObservableCollection` sostituisce la lista con una notifica unica; il runner coalesca il progresso. |
| P1 UI, DPI e posizionamento finestra | da provare su Windows | `WindowPlacementPolicy` scala, ripristina e limita la finestra alle aree visibili; la prova WinUI resta aperta. |
| P1 UI, colori ad alto contrasto | da provare su Windows | I colori interessati usano risorse del tema; il comportamento con temi ad alto contrasto non è stato verificato. |
| P1 UI, ordinamento da tastiera | da provare su Windows | `SortableColumnHeader` espone nome di automazione e supporto tastiera; serve prova manuale. |
| P1 UI, orientamento JPEG EXIF | da provare su Windows | L'orientamento è applicato dopo il ridimensionamento alla tela finale e ha test Core; resta la verifica dell'importatore WinUI. |
| P2 README e istruzioni obsolete | chiusa | README aggiornato a .NET 11, root del repository e trasporto WinUSB. |
| P2 `build.ps1` e gestione exit code | chiusa | Gli exit code di restore, build, test e publish sono controllati. |
| P2 `clean.ps1` | chiusa | La pulizia è limitata agli output previsti sotto `artifacts`. |
| P2 soluzione senza Gp32Test | chiusa | `tools/Gp32Test/Gp32Test.csproj` è in `GP32.Link.sln`. |
| P2 dipendenza Moq inutilizzata | chiusa | La referenza Moq è stata rimossa dal progetto test. |
| P2 binari e licenza libusb legacy | chiusa | Rimossi con `git rm` nel commit di chiusura; Gp32Test usa solo WinUSB e non usa né distribuisce componenti libusb. |
| P2 INF WinUSB | da provare su Windows | L'INF usa `USBDevice` con GUID corretto, include `winusb.inf` e richiede le sezioni Microsoft; il repository non contiene un catalogo firmato e l'installazione non è verificata. |
| P2 avviso test-signing | chiusa | README avverte che `bcdedit /set testsigning on` cambia una policy valida per tutto il sistema e riduce le protezioni; sconsiglia l'uso su una macchina normale, indica Zadig o una macchina temporanea/virtuale e richiede di disattivare la modalità e riavviare dopo l'installazione. |
| P2 distribuzione WinUI | da provare su Windows | README documenta i runtime della build standard e lo switch `-Publish`; il percorso self-contained è indicato come non verificato su macchina pulita. |
| P2 programma Gp32Test | chiusa | Il tool usa solo WinUSB, non usa né distribuisce componenti libusb e non contiene più i placeholder segnalati. |
| P2 stato dei piani precedenti | chiusa | `sync-and-multifile-transfer.md` e `fxe-details-icons.md` riportano già una riga `Stato:`; non sono stati modificati in questo controllo. |
| P3 codice morto e chiavi non usate | chiusa | Il metodo `LogResizer_ManipulationDelta` e le chiavi segnalate non compaiono più; test di localizzazione controllano le chiavi non usate. Il `MagicOffset` rimasto in `FpkArchive` è utilizzato. |
| P3 duplicazione Upload, Download, Delete e MkDir | rinviata (mancano test ViewModel e serve una prova runtime) | La duplicazione non è stata refattorizzata. |
| P3 classe MainViewModel monolitica | chiusa | La classe è stata suddivisa nei partial `.Commands`, `.Fxe`, `.Log`, `.Panels`, `.Sync`, `.Transfer` e `.Usb`. |
| P3 `App.MainWindowRef` e `LocalizedStrings.Instance` statici | rinviata (fuori dal refactoring dei lotti) | Le dipendenze statiche restano presenti. |
| P3 testi fissi in italiano e formattazione numerica | chiusa | Le stringhe UI sono passate a chiavi localizzate e `UiFormat` riceve la cultura selezionata. |
| P3 complessità di `SyncRunner.RunAsync` e `MainWindow.LoadColumnSettings` | rinviata (refactoring separato) | Le due estrazioni suggerite dal grafo non fanno parte dei lotti completati. |
| P3 complessità di `SyncPlanner.PlanTransfer` e `UsbTransport.FindDevicePath` | rinviata (refactoring separato) | Le due estrazioni suggerite dal grafo non fanno parte dei lotti completati. |
| P3 ridimensionamento colonne da tastiera | rinviata (non implementato nei lotti) | Il ridimensionamento resta basato sull'interazione mouse. |
| P3 caricamento icone shell solo per le righe visibili | rinviata (ottimizzazione separata) | Le icone vengono limitate alle prime 256 cartelle; non c'è caricamento virtualizzato per le sole righe visibili. |
| P3 opacità `0.7` del testo secondario in High Contrast | rinviata (verifica e risorsa visiva separate) | Il valore XAML resta letterale; il contrasto va riesaminato in WinUI. |
| P3 valori numerici XAML come risorse | rinviata (risorse XAML non create) | I valori numerici rimangono nel markup. |
| Stringhe, chiavi di localizzazione | chiusa | `UiKeys`, `UiText` e `LocalizationTests` coprono chiavi, parità, uso e argomenti di formato. |
| Stringhe, `SyncEvent.Detail` | chiusa | I motivi di skip, ignore e failure sono proprietà enum tipizzate. |
| Stringhe, nomi comando e risultato log | chiusa | `LogCommand` e `LogOutcome` centralizzano i valori del formato di trasferimento. |
| Stringhe, percorsi GP32 | chiusa | `GpPath` centralizza radice, normalizzazione, unione, divisione e genitore. |
| Stringhe, limiti e offset di protocollo | chiusa | `Gp32Limits`, `Gp32Layout`, `Gp32Names` e `FxeLayout` nominano i limiti e gli offset; `ByteUnits` centralizza le unità. |
| Stringhe, cartelle applicazione | chiusa | `AppPaths` compone i percorsi di log, impostazioni, cache e backup. |
| Stringhe, schema JSON delle impostazioni | chiusa | `UiSettings` usa nomi JSON espliciti e un campo versione; `SettingsFile` legge con default e limiti. |
| Stringhe, cartelle richieste dalla sync | chiusa | `SyncFolderCheck.RequiredFolders` è usato anche per generare il testo UI e l'elenco simulato. |
| Stringhe, risorse XAML, font e formati data | rinviata (valori numerici XAML ancora letterali) | Font e formati data sono centralizzati; retry e limiti hanno costanti nominate. Le risorse numeriche XAML restano un intervento separato. |
| Stringhe, conversioni di unità | chiusa | `ByteUnits` centralizza le unità usate nel Core. |
| Test richiesto, pacchetti comando e percorso | chiusa | `PacketTests`, `GpPathWireTests`, `FakeTransport` e `ProtocolStateTests` coprono pacchetti e trasporto finto. |
| Test richiesto, terminatori, nome limite e cap elenco | chiusa | `ProtocolDirListTests` copre terminatori, parsing, limite voci e cap pacchetti. |
| Test richiesto, segmenti download | chiusa | `ProtocolTransferTests` copre file vuoto, segmento zero, segmento oltre il residuo, annullamento ed errori. |
| Test richiesto, handshake upload e ACK | chiusa | `ProtocolPutAckTests` copre handshake, confini blocchi e ACK errati. |
| Test richiesto, timeout e riconnessione | chiusa | `UsbTransportTests` e `Gp32SessionTests` coprono timeout, più sessioni e collegamenti. |
| Test richiesto, proprietà planner | chiusa | `SyncConvergenceTests` genera alberi deterministici e controlla convergenza, assenza di perdite e idempotenza. |
| Test richiesto, idempotenza del runner dopo errore | chiusa | `SyncConvergenceTests` ripete il runner dopo un errore parziale e controlla le sorgenti. |
| Test richiesto, `LocalFileStore` su Windows e link | da provare su Windows | `LocalFileStoreTests` copre scrittura atomica, link e target protetti; i casi Windows o con privilegi specifici sono marcati. |
| Test richiesto, scrittura FXE e ripristino | chiusa | `FxeHeaderEditorAtomicTests` copre sostituzione, interruzioni, errori e percorso di recupero con store di file controllato. |
| Test richiesto, logica ViewModel | rinviata (mancano test ViewModel) | Selezione, comandi, annullamento e dialoghi non sono coperti da test dedicati. |
| Test esistenti, `MemoryStore` crea cartelle padre | rinviata (limite del fake) | Il comportamento del fake non replica il vincolo dello store SMC. |
| Test esistenti, ordine lettura/spazio/rm/put | rinviata (asserzione non sequenziale) | Il test non prova l'ordine tra le liste separate delle chiamate. |
| Test esistenti, test dei link senza privilegi | chiusa | I casi usano `SymlinkFact` e risultano esplicitamente saltati quando il sistema non consente la creazione del link. |

La sezione «Voci scartate o ridimensionate» è rimasta invariata.

# Audit di GP32 Link Studio

Data: 9 dicembre 2026. Stato del codice: working tree con funzioni .fxe e sincronizzazione non ancora committate.

## Come è stato fatto

- Sette revisioni in parallelo, ognuna su una parte: protocollo USB, formati Fxe/Fpk, motore di sincronizzazione, ViewModel, viste e servizi WinUI, build/test/documentazione, inventario di stringhe e numeri magici.
- Analizzatori Roslyn (`AnalysisLevel=latest-all`) sul Core, e metriche di complessità dal grafo del codice.
- Ogni voce porta una di due etichette. **[verificato]**: ho letto io il codice e confermo. **[segnalato]**: la dice un revisore, non l'ho ricontrollata.
- Windows, WinUI e GP32 reale non sono verificabili da questo Mac: tutto ciò che riguarda runtime, driver e hardware resta da provare lì.

## P0: perdita di dati, funzioni rotte, blocchi

| # | Dove | Problema | Correzione |
|---|---|---|---|
| P0-1 | `MainWindow.xaml.cs:457-478` [verificato] | «Elimina dal PC» del menu contestuale: sulla riga `..` il percorso è quello del genitore, quindi `Directory.Delete(genitore, true)` cancella **in modo permanente** la cartella superiore. Agisce su un solo elemento anche con selezione multipla e non usa il Cestino. | Rifiutare `IsParentEntry`; usare l'insieme selezionato; passare da `PcRecycleBin`; testo localizzato |
| P0-2 | `MainViewModel.cs:617` [verificato] | Elimina sul lato GP32 non esclude la riga `..`: manda `rmdir` sul genitore. | Uscire se `IsParentEntry` e disattivare il comando |
| P0-3 | `MainViewModel.cs:657`, `Gp32Protocol.cs:365` [verificato] | «Esegui» passa un percorso `gp:\...` a `RunFile`, che lo legge con `File.ReadAllBytes` sul PC: sul file della SMC fallisce sempre. Non funziona mai come l'interfaccia lo presenta. | Decidere la semantica (eseguire il file PC selezionato, come gplink, o scaricare prima il file SMC) e correggere il pannello di origine |
| P0-4 | `UsbTransport.cs:355`, `MainViewModel.cs:54,354` [verificato] | Un solo `UsbTransport` riusato per tutte le sessioni: `Dispose` mette `_disposed = true`, così alla **seconda** disconnessione `Dispose` esce subito e non chiude gli handle. Alla terza connessione gli handle restano aperti e la connessione può fallire fino al riavvio dell'app. Manca anche un finalizzatore (CA2216). | Un transport nuovo per sessione, oppure `Connect` che azzera `_disposed`; `Disconnect` esplicito nel ciclo di vita |
| P0-5 | `UsbTransport.cs:253` [verificato] | Nessun timeout sulle letture WinUSB (non c'è `WinUsb_SetPipePolicy` con `PIPE_TRANSFER_TIMEOUT`): se la GP32 smette di rispondere la `Read` blocca per sempre il thread, `_usbQueue` non viene mai rilasciato e Annulla non può intervenire (agisce solo tra un passo e l'altro). Il controllo `RequiresReconnect` cerca «timeout» nel messaggio, ma quel caso non può mai verificarsi. | Impostare il timeout di pipe alla connessione, mappare l'errore in un'eccezione tipizzata |
| P0-6 | `SyncTests.cs:209-214,946-952` [verificato] | I miei due test dei file nascosti usano nomi con il punto (`.DS_Store`, `.hidden`), nascosti solo su Unix. Su Windows, dove girano davvero, falliranno. | Impostare `FileAttributes.Hidden` nelle fixture |

## P1: bug e rischi di robustezza

**Protocollo USB**
- `UsbTransport.SendPath:285` [verificato]: la lunghezza è un `byte` e la copia viene troncata. Un percorso di 256 byte invia lunghezza 0 e un percorso diverso. Il limite di 245 caratteri è controllato solo dalla sincronizzazione. Rifiutare in `SendPath`.
- `Gp32Protocol.DirList:110-122` [verificato]: ogni risposta diversa da `0x96` chiude l'elenco come se fosse completo, quindi un errore del dispositivo produce un elenco parziale (e uno specchio PC → SMC lo userebbe per eliminare). Con `nameLen` ≥ 250 `ReadLE32` esce dal pacchetto. Al limite di 2047 voci non si consuma il terminatore e il protocollo resta a metà.
- `Gp32Protocol.GetFileAsync:154-186` [verificato]: un segmento di dimensione 0 fa girare il ciclo esterno all'infinito; un segmento più grande del residuo scrive byte in eccesso; l'annullamento a metà trasferimento lascia aperta la transazione, e il comando successivo viene letto come dato. Il metodo `async` fa I/O USB bloccante sul thread chiamante (l'ispezione `.fxe` dalla GP32 lo chiama senza `Task.Run`). [segnalato la parte sul thread]
- `Gp32Protocol.GetInfo:65` [segnalato]: non si controlla l'opcode di risposta prima di leggere capacità e spazio libero.
- `Gp32Protocol.ConvertTo83:190` [segnalato]: non garantisce un nome 8.3 valido (estensione di 4 caratteri passa, i caratteri non ASCII diventano `?`).
- `Gp32Protocol.cs:39` [verificato, CA1310]: `StartsWith` sul prefisso `gp:\` dipende dalla cultura; deve essere ordinale.
- `Gp32Protocol.cs:115` [segnalato]: i nomi arrivati dal dispositivo non sono validati al confine del protocollo (solo la scansione di sync scarta `.`/`..`).
- `MainViewModel.cs:798-805` [verificato]: la riconnessione si decide cercando «0xFE» e «timeout» nel testo dell'eccezione. Un file chiamato `0xFE.fxe` in un messaggio di errore chiude una sessione sana; l'errore 1167 (dispositivo scollegato) non viene riconosciuto. Servono eccezioni tipizzate.
- `UsbTransport.cs:134-151` [verificato]: `DiagLog` cresce senza limite e ogni riga va anche su `Console.Error`; gli «Step 1..3» di `Connect` sono scaffolding di debug rimasto. [segnalato che la riga PASS di `GetIds` finisca nel file di debug, `MainViewModel.cs:829`]
- `[DllImport]` senza `DefaultDllImportSearchPaths` (13 volte, CA5392) [verificato dagli analizzatori]: in un'app non pacchettizzata la cartella dell'eseguibile entra nella ricerca delle DLL. Limitare a `System32`.

**Formati Fxe e Fpk**
- `FpkArchive.cs:54,72,75,109` [segnalato]: il numero di voci e le dimensioni arrivano dal file e vengono usati per allocare senza controlli (un `.fpk` di pochi byte può chiedere gigabyte), `ReadLE32` indicizza una lettura troncata, il totale è `uint` senza controllo di overflow.
- `FxeDecrypt.cs:35` [segnalato]: decifra senza passare da `FxeHeader.Parse`/`CheckSizes`: file corti o con chiave di lunghezza 0 danno eccezioni non controllate o divisione per zero. Il campo `MagicOffset` è inutilizzato (CA1823, [verificato]).
- `FxeHeader.cs:131` [segnalato]: `CheckSizes` accetta file oltre `MaxFileSize`, contro il commento della costante.
- `FxeHeaderEditor.cs:69` [segnalato]: la scrittura dell'intestazione avviene sul posto: il backup e il ripristino coprono gli errori, non un'interruzione brusca.
- `FxeHeaderCache.cs:49,65` [segnalato]: la chiave non include l'identità della scheda (due schede con lo stesso percorso e la stessa dimensione mostrano l'icona sbagliata) e i file `.hdr` non vengono mai eliminati.

**Sincronizzazione**
- `SyncPlanner.cs:110` [verificato nella logica]: la guardia «sorgente vuota» conta le voci, non i file copiabili. Una cartella PC con solo le quattro cartelle vuote (lo scheletro tipico) la supera e lo specchio PC → SMC elimina tutta la SMC, con la sola conferma dei conteggi. Contare i file da copiare.
- `LocalFileStore.WriteAsync:63` [segnalato]: un file nascosto sul PC non compare nella scansione, quindi viene trattato come nuovo e sovrascritto da `File.Move(overwrite: true)`.
- `SyncRunner.cs:113` [segnalato]: se `ResolveAsync` solleva un'eccezione, il conflitto è registrato come errore e l'esecuzione continua sugli altri passi, invece di fermarsi.
- `SyncPlanner.IsBlocked:210`, `TreeWalker.cs:45` [segnalato]: scansione lineare dei percorsi bloccati; voci che differiscono solo per maiuscole vengono scartate in silenzio.
- `Gp32Names.cs:26` [segnalato]: `CON`, `NUL` passano il controllo 8.3 ma `LocalFileStore` li rifiuta: il download fallisce invece di essere ignorato con il suo motivo.
- `SyncEvent.Detail` [verificato]: contiene nomi di enum come stringhe (`nameof(SkipReason...)`) su cui l'interfaccia fa `switch`; un motivo nuovo cade nel ramo generico «Kept».

**ViewModel e viste**
- `MainViewModel.cs:590` [verificato]: il nome di default della nuova cartella è `NEWFOLDER`, 9 caratteri, oltre il limite 8.3, e nessun nome viene validato prima di combinarlo nel percorso (separatori compresi). Usare `Gp32Names.IsValid83`.
- `MainViewModel.cs:642`, testo `Dlg_DeleteDirBody` [verificato]: il dialogo dice «e il suo contenuto» ma si manda un solo `rmdir` (comportamento su cartelle piene non provato, S2): o si elimina prima il contenuto, o il testo deve dire «vuota».
- `MainViewModel.cs:554` [segnalato]: l'elenco GP32 legge `Gp32CurrentPath` dentro il lavoro asincrono e applica il risultato senza controllo di generazione: un elenco lento può essere mostrato con percorsi della cartella successiva.
- `MainWindow.xaml.cs:97` [segnalato, non verificabile qui]: l'acceleratore `Delete` è sulla radice e può scattare mentre si scrive in una casella di testo.
- `MainWindow.xaml.cs:Options_Click` e altri `async void` [segnalato]: nessun try/catch, nessun coordinatore unico dei dialoghi (WinUI ammette un solo `ContentDialog` per volta).
- Menu «Aggiorna (Ctrl+R)», `LocalizedStrings.cs:99,398` [verificato]: l'acceleratore registrato è solo F5.
- Log: `transfers.log` e il file di debug non hanno rotazione, e all'avvio si legge tutto il file sul thread UI [segnalato]. Nomi del dispositivo con CR/LF finiscono nel log non filtrati [segnalato].
- Progress: report ritardati possono sovrascrivere il riepilogo finale [segnalato]. Elenchi lunghi riempiono la `ObservableCollection` una voce alla volta [segnalato].
- Finestra: `AppWindow.Resize(1100, 650)` in pixel fisici, dimensioni non ripristinate [segnalato]. Colori fissi `#FF999999`, `#E81123` non adattati ai temi a contrasto elevato; intestazioni di ordinamento non raggiungibili da tastiera [segnalato]. JPEG senza orientamento EXIF [segnalato].

## P2: build, documentazione, licenze, repo

- `README.md:27,40,94` [verificato]: `cd modern` non esiste (il repo è già alla radice); l'albero dice net9.0 e «Wrapper LibUsbDotNet», mentre i progetti sono net11 e `UsbTransport` usa P/Invoke su WinUSB.
- `build.ps1:12-17` [verificato]: `$ErrorActionPreference='Stop'` non intercetta gli exit code dei comandi nativi: dopo un `dotnet build` fallito si stampa «Build completata.». Controllare `$LASTEXITCODE`.
- `clean.ps1:10` [verificato]: elimina ricorsivamente ogni cartella chiamata `bin` o `obj` ovunque, mentre gli output sono già in `artifacts`.
- `GP32.Link.sln` [verificato]: `tools/Gp32Test` non è nella soluzione, quindi `build.ps1` non lo compila.
- `tests/GP32.Link.Tests.csproj:15` [verificato]: `Moq` è referenziato e mai usato.
- I vecchi binari LGPL del tool diagnostico [chiusa nel lotto 6]: non erano necessari perché Gp32Test usa solo WinUSB; sono stati rimossi con `git rm` nel commit di chiusura.
- `driver/GP32_WinUSB.inf` [segnalato, da provare su Windows]: classe e GUID, sezioni WinUSB, catalogo firmato assente: il percorso manuale con `pnputil` potrebbe non funzionare.
- `README.md:22` [verificato]: consiglia `bcdedit /set testsigning on` senza dire di disattivarlo dopo.
- `GP32.Link.WinUI.csproj`: app non pacchettizzata, non self-contained: serve documentare i runtime richiesti o pubblicare l'insieme completo [segnalato].
- `tools/Gp32Test/Program.cs:73,80,139` [segnalato]: stampa il campo PASS in chiaro; il percorso di default usa `GP:\` maiuscolo, che `MkGpPath` non riconosce; resta un commento «patch placeholder».
- I piani in `.opencode/plans/` descrivono come da fare lavori già fatti: segnarli come chiusi.

## P3: pulizia

Codice morto: `LogResizer_ManipulationDelta` ([segnalato]), chiavi `Ctx_InfoSmc`, `Pane_Pc`, `Pane_Gp32` mai usate ([verificato]), `MagicOffset`. Codice duplicato tra Upload, Download, Delete, MkDir. `MainViewModel` è una classe da 1.162 righe con USB, pannelli, log, icone e orchestrazione insieme; `App.MainWindowRef` e `LocalizedStrings.Instance` sono dipendenze statiche che impediscono di testare il ViewModel. Testo fisso in italiano fuori da `LocalizedStrings`: `MainWindow.xaml:55`, `MainWindow.xaml.cs:463-466,476,528`, `MainViewModel.cs:590,652,674,819`, più messaggi di eccezione che arrivano all'utente. `Fmt` usa la cultura invariante, quindi i decimali non seguono la lingua scelta.

Complessità (grafo): `SyncRunner.RunAsync` cognitiva 40, `MainWindow.LoadColumnSettings` 23, `SyncPlanner.PlanTransfer` 20, `UsbTransport.FindDevicePath` 19: i primi due meritano una divisione.

## Stringhe e numeri magici

| Gruppo | Gravità | Cosa | Correzione |
|---|---|---|---|
| Chiavi di localizzazione | alta | ~265 chiavi come stringhe letterali (più 48 passate indirettamente e `"Sync_ModeName" + enum`); `LocalizedStrings` restituisce la chiave stessa se manca, quindi un refuso si vede solo a runtime | Classe di costanti (o generatore) per le chiavi e un test di parità IT/EN e di chiavi inutilizzate, da eseguire in CI |
| `SyncEvent.Detail` | alta | Enum scritti come testo e riletti con `nameof()` in `MainViewModel.Transfer.cs:305-314`; `"Kept"` emesso in `SyncRunner.cs:160` | Campi tipizzati `SkipReason?`/`IgnoreReason?` nell'evento |
| Nomi di comando del log | media | `"ls"`, `"put"`, `"get"`, `"rm"`, `"rmdir"`, `"mkdir"`, `"info"`, `"run"`, `"fxe-edit"`, `"sync"` in 15 punti, più `TransferKind.ToString().ToLowerInvariant()`; esiti `"ok"`, `"incomplete"`, `"error:"` scritti ma mai letti | `enum LogCommand` e un tipo per l'esito |
| Percorsi GP32 | media | `"gp:\\"`, `'\\'`, `Length > 4`, spezzatura e unione rifatte in circa dieci file | Un solo tipo o helper `GpPath` (radice, normalizza, unisci, dividi, genitore) |
| Limiti di protocollo | media | 2047 voci duplicato in `Gp32Protocol.cs:122` e `Gp32SyncStore.cs:11`; 245 caratteri solo in `Gp32Names`; offset dei pacchetti in linea (`Gp32Protocol.cs:67,114,377`); `0xFF` di FxeDecrypt accanto a `FxeLayout.KeyMask`; 256/768 colori ripetuti in `FxeIcon.cs` | Costanti condivise in `Commands.cs`/`Gp32Names`; offset con nome |
| Cartelle dell'app | media | `%LOCALAPPDATA%\GP32.Link.WinUI` ricomposto in 8 punti (`LocalizedStrings`, `MainWindow`, `MainViewModel`, `.Fxe`), con nomi `ui-columns.json`, `language.json`, `transfers.log`, `fxe-headers`, `backups/fxe` | Una classe `AppPaths` |
| Impostazioni JSON | media | Il file `ui-columns.json` serializza le proprietà con il nome CLR: rinominarne una azzera le impostazioni dell'utente | Attributi `JsonPropertyName` e versione |
| Cartelle richieste | bassa | GAME/GPETC/GPMM/GPSYS in `SyncFolderCheck`, ripetute nei testi (`LocalizedStrings.cs:297,588`); l'elenco simulato (`MainViewModel.cs:273`) omette GPETC | Derivare i testi da `RequiredFolders` |
| Interfaccia | bassa | `"Cascadia Mono"` 4 volte, 125 valori numerici nei tre XAML, retry 120×250 ms in `TransferDialogs.cs:27`, formati data `dd/MM/yyyy HH:mm` in due punti | Risorse condivise e costanti con nome |
| Dimensioni | bassa | `1024`, `1024*1024` in 5 punti | Costanti di unità |

## Test: i dieci mancanti più utili

1. Pacchetti del protocollo (comando e percorso) con un trasporto finto. 2. Parsing dell'elenco: terminatori, `nameLen` limite, 2047 voci. 3. Download a segmenti: file vuoto, segmento 0, lunghezze malformate. 4. Upload: handshake, confine dei blocchi, errori di ACK. 5. Timeout e riconnessione: ciclo di vita del transport in più sessioni. 6. Proprietà dell'unione e dello specchio nel planner (test sui generatori casuali). 7. Idempotenza del runner dopo errori parziali. 8. `LocalFileStore` su Windows: link, scrittura atomica fallita. 9. Scrittura e rilettura dell'intestazione `.fxe` con errore di ripristino. 10. Logica del ViewModel (selezione, comandi bloccati, annullamento, dialoghi di eliminazione) dopo aver iniettato dialoghi e finestra.

Note sui test esistenti: `MemoryStore` crea le cartelle padre da solo e consente scritture senza padre, a differenza della SMC vera ([segnalato]); il test sull'ordine lettura, spazio, `rm`, `put` non prova che la lettura preceda lo spazio libero perché le chiamate sono su liste separate ([segnalato]); i test sui link tornano senza asserire quando manca il privilegio, quindi risultano verdi senza esercitare il controllo ([verificato]).

## Voci scartate o ridimensionate

- Planner che non valida i nomi dei file già presenti sui due lati: la SMC non può contenere nomi non 8.3, quindi il caso è teorico (bassa).
- `SyncPlan` che conserva la lista mutabile dell'invocante: i soli chiamanti sono interni.
- Cancel dal resolver senza ultimo report di progresso: l'interfaccia azzera la barra in `finally`.
- `longPathAware` nel manifest: .NET gestisce i percorsi lunghi quando il sistema li abilita; incide solo sulle API native (Cestino).
- Elenchi di `CA1062` (36), `CA2007` (20), `CA1032` (13), `CA1002`: rumore tipico di una libreria pubblica, non indicativi qui.

## Ordine di lavoro suggerito

1. **Subito (piccoli e sicuri):** P0-1, P0-2, P0-6, `NEWFOLDER`, testo «Ctrl+R», `StartsWith` ordinale, `build.ps1`, `clean.ps1`, Moq, README, testi fissi in italiano del dialogo di eliminazione PC.
2. **Robustezza USB (con prova su hardware):** P0-4, P0-5, P0-3, validazione in `DirList`/`GetFileAsync`/`SendPath`, eccezioni tipizzate al posto del confronto sui messaggi, transazioni da chiudere dopo l'annullamento.
3. **Sincronizzazione:** guardia dello specchio sui file copiabili, file nascosti sul PC, motivi tipizzati negli eventi.
4. **Struttura:** `GpPath`, `AppPaths`, chiavi di localizzazione tipizzate con test di parità, `LogCommand`, divisione di `MainViewModel` lungo `IUsbSession`.
5. **Test e distribuzione:** trasporto finto per il protocollo, test del ViewModel, verifica dell'INF e documentazione dei runtime.

## Cosa non è stato coperto

Esecuzione dell'app su Windows, comportamento su una GP32 reale (compresi S1 rm+put e S2 rmdir su cartella piena), compilazione reale di WinUI e net11, test con tecnologie di assistenza.
