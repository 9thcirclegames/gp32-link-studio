# GP32 Link Studio

GP32 Link Studio gestisce i file di una console GamePark GP32 collegata via USB in modalità PC-Link. Include un'interfaccia WinUI 3 per Windows e una libreria Core che contiene protocollo, sincronizzazione e strumenti per i formati GP32.

## Requisiti

- Windows 11 a 64 bit per l'app desktop.
- .NET 11 SDK per compilare e provare il progetto.
- .NET 11 Desktop Runtime x64 e Windows App Runtime 1.8 x64 per eseguire la build framework-dependent.
- GP32, cavo USB, scheda SMC inserita e console in modalità PC-Link per usare il collegamento.
- Zadig per l'installazione supportata del driver WinUSB.

La versione esatta di Windows App SDK usata dal progetto è dichiarata in [GP32.Link.WinUI.csproj](src/GP32.Link.WinUI/GP32.Link.WinUI.csproj). La build richiede il SDK .NET 11.

## Build, test ed esecuzione

Da PowerShell, nella cartella del repository:

```powershell
.\build.ps1 -Configuration Release
.\build.ps1 -Configuration Release -Test
dotnet test .\tests\GP32.Link.Tests\GP32.Link.Tests.csproj
```

Il progetto dei test Core ha target `net11.0` e può essere eseguito anche su macOS o Linux con il SDK e il runtime .NET 11. I test non richiedono una GP32; quelli che dipendono da Windows sono marcati e quelli sui collegamenti simbolici possono essere saltati quando il sistema non consente di crearli. Su macchine sotto carico si possono escludere i test con trait `Timing`:

```powershell
dotnet test .\tests\GP32.Link.Tests\GP32.Link.Tests.csproj --filter "Category!=Timing"
```

Per avviare la build framework-dependent, eseguire `artifacts\bin\GP32.Link.WinUI\x64\Release\net11.0-windows10.0.22621.0\GP32.Link.WinUI.exe`. Per ripulire gli output usare lo script seguente.

```powershell
.\clean.ps1
```

Lo switch facoltativo `-Publish` pubblica una build self-contained per `win-x64` in `artifacts\publish\GP32.Link.WinUI`. Il percorso di pubblicazione non è ancora stato verificato su una macchina pulita.

## Installazione del driver

Il progetto usa esclusivamente WinUSB e non usa né distribuisce componenti libusb. Il percorso supportato per installare il driver è Zadig: libwdi genera e firma il catalogo della propria installazione. Collega la console in modalità PC-Link, apri `Options → List All Devices`, seleziona GP32 con VID `0EB6` e PID `3232`, scegli WinUSB e avvia la sostituzione del driver.

Il repository non include un catalogo firmato. Il file [driver/GP32_WinUSB.inf](driver/GP32_WinUSB.inf) segue il modello universale WinUSB di Microsoft, ma la sua installazione non è stata verificata su Windows. Un'installazione manuale con `pnputil /add-driver` richiede un catalogo `.cat` firmato da un certificato attendibile: può essere generato con Inf2Cat del WDK e firmato con un certificato di test che sia stato importato come attendibile. Usa cautela. Se Windows richiede la modalità di test, il comando `bcdedit /set testsigning on` cambia una policy di firma valida per tutto il sistema e riduce le protezioni della macchina. Evitala su un computer di uso normale; preferisci Zadig o una macchina temporanea o virtuale. Dopo l'installazione, esegui `bcdedit /set testsigning off` e riavvia ancora.

L'app individua il dispositivo tramite `GUID_DEVINTERFACE_USB_DEVICE`. Il GUID d'interfaccia dichiarato nell'INF serve agli altri strumenti WinUSB.

## Funzioni

- Pannelli PC e SMC per navigare, caricare, scaricare ed eliminare file e cartelle.
- Trasferimenti multipli con richiesta di sovrascrittura e opzione «Applica anche ai prossimi file».
- Sincronizzazione con modalità Unione, Specchio SMC → PC e Specchio PC → SMC, anteprima e conferma delle eliminazioni.
- Finestra Dettagli `.fxe` con titolo, autore, tipo di payload e icona; consente di modificare i metadati dei file PC e mantiene quelli sulla SMC in sola lettura.
- Importazione icone PNG, JPG, JPEG, GIF o BMP. Sono applicati i limiti di 20 MiB, 16 megapixel e 8.192 pixel per lato; l'orientamento EXIF è applicato alla tela finale 32×32 e le GIF animate usano il primo fotogramma. L'intestazione dell'immagine viene controllata prima della decodifica.
- Intestazioni di ordinamento accessibili da tastiera con Tab, Invio e barra spaziatrice.
- Dimensione, posizione e stato massimizzato della finestra salvati e ripristinati; le coordinate sono adattate a DPI e aree di lavoro visibili.
- Interfaccia in italiano e inglese.
- Elenco PC limitato a 5.000 voci per cartella, con avviso visibile. Solo le prime 256 cartelle ricevono l'icona specifica di Esplora file; le altre mostrano un'icona generica.

I dettagli del formato e della scrittura `.fxe` sono in [docs/FXE_FORMAT.md](docs/FXE_FORMAT.md). Regole e domande aperte sulla sincronizzazione sono in [docs/SYNC.md](docs/SYNC.md).

La struttura dei componenti e i confini tra Core e WinUI sono descritti in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Limiti noti e verifiche aperte

Il codice Core è verificabile con test, ma non sostituisce le prove con il firmware e la scheda reali. Restano da verificare la risposta Q5 a un file mancante, il terminatore di una cartella vuota (S8), la sequenza `rm` più `put` (S1), `rmdir` su una cartella non vuota (S2), l'opcode di successo di `Run` e la differenza degli identificativi SMC tra schede. Le domande e le cautele sono riportate nella [matrice dei comandi](docs/COMMAND_MATRIX.md) e nella [guida alla sincronizzazione](docs/SYNC.md).

WinUSB è l'unico trasporto USB supportato; l'installazione del driver resta da verificare su Windows.

La cartella scelta dall'utente come radice PC può essere essa stessa una junction, un collegamento simbolico o un altro reparse point, per esempio una cartella OneDrive. Gli elementi di questo tipo incontrati al suo interno vengono esclusi o rifiutati, ma la radice scelta non è bloccata. Le verifiche sui collegamenti e l'uso successivo del percorso sono soggetti a race di tipo time-of-check/time-of-use, che non sono eliminate.

Le letture di file interi per trasferimenti e sincronizzazione sono limitate da `Gp32Limits.MaxFileSize` a 256 MiB. L'avvio di un file locale è limitato a 16 MiB per scelta prudenziale del software (`Gp32Limits.MaxExecutableSize`), senza dedurre il limite da una specifica sulla memoria della console: qualsiasi cifra sulla RAM effettivamente disponibile sulla GP32 resta un presupposto esterno da verificare. L'app usa `%TEMP%\GP32.Link.WinUI` come ripiego se Windows restituisce un percorso LocalApplicationData vuoto. Il limite è software.

La chiusura è incompleta. L'handler di chiusura salva solo le impostazioni: non invia il comando di fine collegamento, non annulla il lavoro in corso e non disconnette la sessione; all'uscita del processo Windows rilascia l'handle USB, ma la console non riceve il comando per uscire dalla modalità PC-Link e un trasferimento interrotto può restare incompleto. Prima di chiudere, usa «Fine PC-Link (F10)» e attendi che il trasferimento o il batch termini.

Da provare su Windows. Usa un JPEG di al massimo 20 MiB con metadati oltre 1 MiB e il marker SOF oltre il primo MiB; l'importazione deve essere rifiutata oppure completarsi senza un picco anomalo di memoria durante la lettura del file originale.

Il menu per il dump esadecimale USB esiste soltanto nelle build Debug. Se attivato, `transfers-debug.log` registra i primi 32 byte dei pacchetti trasmessi e ricevuti, salvo le risposte marcate come sensibili. I dati possono includere nomi di file e frammenti del contenuto. Disattiva il dump quando non serve e condividi il log con cautela.

Lo stato dell'audit e le verifiche rinviate sono riepilogati in [.opencode/plans/audit.md](.opencode/plans/audit.md). Le voci di protocollo e sincronizzazione ancora da provare sono indicate in [docs/COMMAND_MATRIX.md](docs/COMMAND_MATRIX.md) e [docs/SYNC.md](docs/SYNC.md).

## Log e impostazioni

La cartella predefinita è `%LOCALAPPDATA%\GP32.Link.WinUI`. Se LocalApplicationData è vuoto, il percorso passa a `%TEMP%\GP32.Link.WinUI`.

- `logs\transfers.log`: riepilogo dei comandi, ruotato a 1 MiB con tre archivi.
- `logs\transfers-debug.log`: diagnostica USB opzionale, ruotata a 2 MiB con due archivi.
- `logs\crash.log`: informazioni di avvio e arresto anomalo.
- `settings\ui-columns.json`: larghezze, ordinamento, dimensione e posizione della finestra.
- `settings\language.json`: lingua dell'interfaccia.
- `cache\fxe-headers`: intestazioni `.fxe` viste sulla SMC; le soglie di pulizia sono `FxeHeaderCache.DefaultMaxEntries` (2.000) e `FxeHeaderCache.DefaultMaxAge` (180 giorni). La pulizia viene avviata una volta quando `SetGp32Card` inizializza la scheda alla connessione, poi dopo ogni 200 salvataggi riusciti (`PruneEveryStores`), quindi la cache può superarle temporaneamente.
- `backups\fxe`: copie delle intestazioni originali salvate prima delle modifiche ai file `.fxe`.

I log possono contenere percorsi e nomi dei file trasferiti. Il dump USB può includere anche frammenti di dati.

## Struttura del repository

```text
GP32.Link.sln
build.ps1
clean.ps1
src/
├── GP32.Link.Core/
│   ├── Protocol/       Commands.cs, Gp32Session.cs, GpPath.cs, IUsbLink.cs, IUsbTransport.cs, LinkExceptions.cs, Gp32Protocol.cs, UsbTransport.cs, Gp32Packet.cs, Models.cs, DiagLogBuffer.cs
│   ├── Sync/           Gp32Names.cs, LocalFileStore.cs, SyncFolderCheck.cs, SyncPlan.cs, SyncPlanner.cs, SyncRunner.cs, SyncRunner.Types.cs, SyncStore.cs, TreeWalker.cs
│   ├── Fxe/            FxeDecrypt.cs, FxeHeader.cs, FxeHeaderCache.cs, FxeHeaderEditor.cs, FxeIcon.cs, FxeReader.cs, ImageImportPolicy.cs, ImageHeader.cs, ImageOrientation.cs, Assets/gpstd.act
│   ├── Fpk/            FpkArchive.cs
│   ├── Logging/        LogCommand.cs, LogLimits.cs, RotatingLogFile.cs, TransferLogFormat.cs, UiLogBuffer.cs
│   ├── Settings/       ColumnLimits.cs, LanguageSetting.cs, SettingsFile.cs, UiSettings.cs, WindowPlacement.cs
│   ├── Ui/             PcListing.cs, LatestOperation.cs, BulkObservableCollection.cs
│   ├── Localization/   UiKeys.cs, UiText.cs, UiFormat.cs, UiMessage.cs, ErrorMessages.cs
│   ├── AppPaths.cs
│   └── ByteUnits.cs
└── GP32.Link.WinUI/
    ├── ViewModels/     MainViewModel.cs e partials .Commands, .Fxe, .Log, .Panels, .Sync, .Transfer, .Usb, FileDisplayItem.cs, FxeDetailsViewModel.cs
    ├── Views/          MainWindow.xaml(.cs), FxeDetailsDialog.xaml(.cs), SortableColumnHeader.xaml(.cs), ResizeHandle.cs
    ├── Services/       ErrorText.cs, FxeIconRenderer.cs, FxeMessages.cs, Gp32SyncStore.cs, IconImportService.cs, LocalizedStrings.cs, PcRecycleBin.cs, ShellIconProvider.cs, TransferDialogs.cs, UsbSession.cs, WindowPlacementService.cs
    └── Assets/
tests/GP32.Link.Tests/
tools/Gp32Test/        Gp32Test.csproj, Program.cs
driver/GP32_WinUSB.inf
docs/
├── ARCHITECTURE.md
├── COMMAND_MATRIX.md
├── FXE_FORMAT.md
└── SYNC.md
```

## Opcode del protocollo

La tabella riporta i valori dichiarati in `src/GP32.Link.Core/Protocol/Commands.cs`. I comportamenti firmware non verificati sono descritti nella [matrice dei comandi](docs/COMMAND_MATRIX.md).

| Nome | Byte | Nome | Byte |
|---|---:|---|---:|
| `EndLinkMode` | `0x10` | `GetSmcInfo` | `0x20` |
| `SmcInfoReply` | `0x21` | `GetUser` | `0x42` |
| `GetPass` | `0x43` | `GetFile` | `0x70` |
| `GetSegment` | `0x71` | `GetData` | `0x72` |
| `GetEnd` | `0x73` | `Format1` | `0x80` |
| `Format2` | `0x81` | `Format3` | `0x82` |
| `DirList` | `0x95` | `DirEntry` | `0x96` |
| `DirEnd` | `0x97` | `MkDir` | `0xA0` |
| `MkDirAck` | `0xA1` | `RmDir` | `0xB0` |
| `RmDirAck` | `0xB1` | `RmFile` | `0xC0` |
| `RmFileAck` | `0xC1` | `PutInit` | `0xD0` |
| `PutDirAck` | `0xD1` | `PutSizeAck` | `0xD2` |
| `PutBlockAck` | `0xD3` | `PutEnd` | `0xD4` |
| `PutNameAck` | `0xD7` | `GetSmcId` | `0xE0` |
| `GetPduId` | `0xE1` | `RunExe` | `0xEE` |
| `BadPath` | `0xFE` | `Refused` | `0xFF` |
| `Ack` | `0x03` |  |  |

I pacchetti PC-Link sono di 256 byte; endpoint OUT `0x03`, endpoint IN `0x81`, VID `0x0EB6` e PID `0x3232`.

## Licenza

Il codice deriva dal progetto originale di Patrick Mauritz e Orion_ ed è distribuito secondo la GNU GPL versione 2; vedi [LICENSE](LICENSE). I vecchi binari di test libusb-win32 e la relativa cartella delle licenze sono stati rimossi dal repository in questa modifica.
