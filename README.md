# GP32 Link Studio — Modern Reinstatement

Ricostruzione moderna del tool **gplink** / **PC-Link** per collegare la console **GamePark GP32** a **Windows 11 64-bit** via USB.

## Perché serve

Il driver e il software originali (libusb-win32 1.2.6.0, 2012) non funzionano su Windows 11 24H2 causa driver non firmati e architettura obsoleta. Questa versione usa **WinUSB** (driver Microsoft integrato) e UI desktop moderna **WinUI 3**.

## Requisiti

- Windows 11 64-bit
- [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0)
- [Zadig](https://zadig.akeo.ie/) per installare il driver WinUSB
- GP32 con cavo USB e scheda SMC inserita, in modalità **PC-Link**

## Installazione driver (una tantum)

1. Collega la GP32 al PC e mettila in **PC-Link mode**
2. Apri **Zadig** → `Options → List All Devices`
3. Seleziona **GP32** (VID_0EB6, PID_3232)
4. Scegli **WinUSB** nel menu a tendina → clicca **Replace Driver**
5. (Opzionale) Se Windows blocca l'installazione: `bcdedit /set testsigning on` + riavvio

## Build

```bash
cd modern
.\build.ps1 -Configuration Release
```

Eseguibili:
- `artifacts/bin/GP32.Link.WinUI/x64/Release/net11.0-windows10.0.22621.0/GP32.Link.WinUI.exe` (WinUI 3)

Output build (stabili):
- `artifacts/bin/<ProjectName>/<Platform>/<Configuration>/<TFM>/`
- `artifacts/obj/<ProjectName>/<Platform>/<Configuration>/<TFM>/`

Pulizia:

```bash
cd modern
.\clean.ps1
```

## Struttura del progetto

```
modern/
├── GP32.Link.sln
├── src/
│   ├── GP32.Link.Core/          ← Protocollo USB, FPK, FXE (net9.0)
│   │   ├── Protocol/
│   │   │   ├── Commands.cs       ← Opcode del protocollo (0x10-0xEE)
│   │   │   ├── UsbTransport.cs   ← Wrapper LibUsbDotNet
│   │   │   ├── Gp32Protocol.cs   ← Comandi alto livello
│   │   │   └── Models.cs         ← SmcInfo, FileEntry, Gp32Ids
│   │   ├── Fpk/FpkArchive.cs     ← Lettore archivi .fpk
│   │   └── Fxe/
│   │       ├── FxeDecrypt.cs         ← Decifratura .fxe
│   │       ├── FxeHeader.cs          ← Layout e lettura dell'intestazione
│   │       ├── FxeReader.cs          ← Ispezione file (tipo di payload, coerenza)
│   │       ├── FxeHeaderEditor.cs    ← Modifica sul posto di titolo, autore, icona
│   │       ├── FxeIcon.cs            ← Icona 32×32 e palette GP32
│   │       └── FxeHeaderCache.cs     ← Cache delle intestazioni viste sulla GP32
│   └── GP32.Link.WinUI/         ← WinUI 3 UI (net11.0-windows10.0.22621.0)
│       ├── Views/MainWindow.xaml
│       ├── Views/FxeDetailsDialog.xaml
│       ├── ViewModels/MainViewModel.cs
│       ├── ViewModels/MainViewModel.Fxe.cs
│       └── ViewModels/FxeDetailsViewModel.cs
├── tests/GP32.Link.Tests/       ← Unit test xUnit
├── driver/GP32_WinUSB.inf       ← INF per WinUSB
└── docs/
```

## Protocollo USB (dal codice originale)

| Comando | Byte | Descrizione |
|---------|------|-------------|
| `EndLinkMode` | `0x10` | Esce da PC-Link |
| `GetSmcInfo` | `0x20` | Info SMC (capacità/uso) |
| `GetFile` | `0x70` | Download file |
| `DirList` | `0x95` | Listing directory |
| `PutInit` | `0xD0` | Upload file |
| `MkDir` | `0xA0` | Crea cartella |
| `RmFile` | `0xC0` | Elimina file |
| `RunExe` | `0xEE` | Esegui .fxe/.gxb |
| `GetPduId` | `0xE1` | Leggi PDUID |

- **VID/PID**: `0x0EB6` / `0x3232`
- **Endpoint OUT**: `0x03`, **IN**: `0x81`
- **Pacchetti**: sempre 256 byte (0x100)

## Test

```bash
cd modern
dotnet test
```

## Note operative GUI (WinUI)

- Tutte le operazioni USB sono serializzate in coda (un comando GP32 alla volta).
- I path GP32 sono usati con il case originale restituito da `ls` (nessuna normalizzazione automatica).
- La GUI richiede conferma per:
  - `rm` / `rmdir`
  - sovrascrittura durante `put`
- In caso di errore critico (`0xFE`/timeout) la sessione viene chiusa e viene richiesta la riconnessione manuale prima di nuovi comandi.
- Log trasferimenti:
  - riepilogo: `%LOCALAPPDATA%\GP32.Link.WinUI\logs\transfers.log`
  - dump debug USB (opzionale): `%LOCALAPPDATA%\GP32.Link.WinUI\logs\transfers-debug.log`

## Dettagli dei file .fxe

- Nei pannelli PC e GP32 i file `.fxe` mostrano la propria icona al posto di quella di Windows. Sul pannello GP32 l'icona compare dopo un upload, un download o un'apertura dei Dettagli dello stesso file, perché non serve nessun comando USB in più.
- Il pulsante **Dettagli** (toolbar, menu contestuale, Alt+Invio) apre titolo, autore, icona e dati del formato. Sui file del PC la matita attiva la modifica di titolo, autore e icona, e **Salva** si accende solo con modifiche valide. I file sulla GP32 restano in sola lettura.
- L'icona si carica da png, jpg, gif o bmp: viene adattata a 32×32 mantenendo le proporzioni e portata alla palette fissa a 256 colori della GP32.
- Prima di scrivere, i 1124 byte dell'intestazione vengono copiati in `%LOCALAPPDATA%\GP32.Link.WinUI\backups\fxe`. Chiave e programma contenuti nel file non vengono mai toccati.
- Ogni passo compare nella scheda Log, nella lingua scelta.
- Formato, procedura di scrittura e questioni aperte (tra cui se la GP32 accetta programmi non crunched): [docs/FXE_FORMAT.md](docs/FXE_FORMAT.md).

## Licenza

Basato sul codice originale di Patrick Mauritz (2004) e Orion_ (2014), distribuito sotto GPL.
