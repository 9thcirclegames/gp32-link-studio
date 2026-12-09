Stato: implementato (dicembre 2026); il lavoro successivo è tracciato in .opencode/plans/audit.md.

# Piano: icone .fxe nei pannelli e finestra «Dettagli» modificabile

## Contesto

Un `.fxe` GP32 contiene un header di 1124 byte (titolo, autore, icona 32×32 a 256 colori) seguito da chiave e payload XOR. Il repo di riferimento (`gp32_reverse/fxegui`) documenta il formato (`app/FORMAT_FXE.md`, `app/MECHANICS.md`) e ha un lettore/scrittore in C# (`app/src/FxeFile.cs`, `IconTools.cs`).

Obiettivo:
1. Nei pannelli PC e GP32 l'icona di shell dei `.fxe` viene sostituita dall'icona contenuta nel file, quando disponibile.
2. Il pulsante ℹ About in toolbar diventa **Dettagli**: apre un dialog modale con i dati del `.fxe`. Una matita attiva la modifica di titolo, autore e icona (upload). Il pulsante Salva si attiva solo se qualcosa è cambiato.
3. Tutto in IT/EN e ogni azione del pannello finisce nella tab Log.

Decisioni prese con l'utente:
- Pannello GP32: icone da **cache di header già visti** (nessun comando USB nuovo).
- Dettagli su file GP32: **sola lettura**.
- Icona caricata: **conversione di qualsiasi immagine** (32×32, palette GP32), con anteprima.
- Salvataggio: **backup dei soli 1124 byte di header in AppData**, poi scrittura in-place dei byte modificati.

## Debito tecnico importato: crunched vs plain

**D1 (aperto, senza risposta):** la GP32 accetta nel `.fxe` un payload *plain* (non compresso) oppure solo payload *crunched* (FXP0/2/3 di `b2fxec`, che di default comprime con FXP3)? La ricostruzione fxegui scrive payload plain con chiave `FF` e non è mai stata provata su hardware reale (`MECHANICS.md`, "Still not verified").

Come lo gestisce questo piano:
- La funzione **non ricodifica mai il payload**. Si modificano solo titolo (offset 12..43), autore (44..75) e icona (92..1115). Chiave, dimensioni, offset 4/8, reserved e payload restano byte-identici, quindi D1 non viene mai toccato.
- L'API Core non espone nessun modo di scrivere payload o chiave. Un test lo blocca per payload "crunched-like" e "plain" con chiavi diverse.
- Il dialog mostra in sola lettura il **tipo di payload** (FXP0/2/3 = crunched, `GPA…` = plain, altro = non riconosciuto) e il tag `reserved`. Così, sfogliando la propria raccolta, l'utente raccoglie dati reali per rispondere a D1.
- Il debito va scritto in `docs/FXE_FORMAT.md` (sezione "Domande aperte"). **Niente funzione "crea .fxe da .gxb" né ricompressione finché D1 non è risolto su hardware.** Anche `Gp32Protocol.RunFile` manda il payload decifrato così com'è: stesso dubbio, non toccato qui.

Altri punti aperti documentati nello stesso file:

| ID | Dubbio | Trattamento |
|---|---|---|
| D2 | Significato del dword a offset 4 (dimensione totale) scritto da `b2fxec` | Preservato così com'è |
| D3 | Titolo/autore di 32 caratteri non hanno terminatore; codifica reale (Latin-1 vs CP949 per titoli coreani) | Limite 32 byte come l'originale. Campi non modificati non vengono riscritti, quindi i byte coreani restano intatti |
| D4 | Orientamento dell'icona `raw[x*32 + (31-y)]` dedotto da `unfxe` + rotazione `--r270` (direzione non verificata) e dal lettore BMP di `b2fxec` | Mapping isolato in un solo punto (`FxeIcon.FromRaw/ToRaw`), bloccato da test; **verifica con un `.fxe` reale richiesta all'utente** |
| D5 | Indice di colore "trasparente" della GP32 sconosciuto | Icona trattata come opaca |
| D6 | Chiave cache GP32 = percorso+dimensione: due giochi diversi con stesso nome e dimensione su SMC diverse darebbero l'icona sbagliata | Solo estetico, documentato |

## Approccio

**Logica in `GP32.Link.Core`** (testabile anche su macOS) e UI sottile in WinUI. Si porta da fxegui solo ciò che serve e lo si rende più sicuro:

| Da fxegui | Cosa si fa |
|---|---|
| `FxeFile.Parse` (legge e decifra tutto) | Non si usa. Si legge **solo l'header** (1124 byte) con controlli di limite. Per il tipo di payload si leggono al più 4 byte di chiave + 4 di payload |
| `FxeFile.Build` (riscrive tutto, payload plain) | Non si usa: è la causa di D1 |
| `IconTools` (palette `gpstd.act`, `ToRaw/FromRaw`, `Nearest`, `ToBgra`) | Si porta in Core. Decodifica e ridimensionamento restano a `System.Drawing` (già referenziato in WinUI), la quantizzazione è in Core |
| Avalonia + SkiaSharp | Non si portano |

Riuso nel repo: `FxeDecrypt` resta com'è (nessuna modifica, ha problemi noti, vedi sotto). Si seguono i pattern esistenti: `ContentDialog` (`Options_Click` in `MainWindow.xaml.cs:401`), `LocalizedStrings` (`{Binding L[Key]}` + `Fmt`), `AppendUiLog` e `AppendTransferLogAsync` (`MainViewModel.cs:677,735`), `ExecuteUsbOperationAsync` (`MainViewModel.cs:612`), `FileDisplayItem.IconSource` osservabile (`MainViewModel.cs:28`).

### Scrittura sicura (in-place, header soltanto)

1. Rilegge l'header corrente e lo valida (firma `fxe `, lunghezza ≥ 1124, dimensioni dichiarate coerenti col file; altrimenti modifica rifiutata).
2. Copia i 1124 byte originali in `%LOCALAPPDATA%\GP32.Link.WinUI\backups\fxe\<yyyyMMdd-HHmmss>_<nome>.hdr` (nome sanificato). Se il backup fallisce, **non si scrive**.
3. Costruisce il nuovo header in memoria. Un campo viene riscritto **solo se l'utente lo ha cambiato** (confronto con il valore originale). Poi una singola `Write` della fetta contigua 12..1115 con `FileShare.Read`.
4. Rilegge e verifica: header = atteso, lunghezza file invariata. Se non coincide, ripristina l'header dal backup e segnala errore.
5. File con attributo ReadOnly o bloccato: errore localizzato, nessuna scrittura parziale. Non si toglie mai l'attributo.

### Flusso dati icone

```
PC:   RefreshPcFiles -> item con icona shell subito
        -> cache memoria (percorso|size|mtime) hit? icona .fxe immediata
        -> miss: Task.Run legge 1124 byte -> FxeHeader -> BGRA 16×16 (media 2×2) -> IconSource sul thread UI
        -> CancellationTokenSource sostituito ad ogni refresh (niente aggiornamenti su liste vecchie)
GP32: nessun comando USB nuovo. FxeHeaderCache (su disco, %LOCALAPPDATA%\...\cache\fxe-headers\<sha1(PERCORSO_MAIUSC|size)>.hdr)
        riempita da: upload di un .fxe da questa app, download di un .fxe, Dettagli su file GP32.
        UpdateGp32Files consulta la cache per ogni .fxe (percorso+e.Size) e imposta l'icona.
```

Dettagli su file GP32: download completo in file temporaneo `cache\fxe-tmp\<guid>.fxe` tramite `ExecuteUsbOperationAsync` (stessa coda USB, stesso log `command=…`, percorso `get` già verificato su hardware), parsing, cancellazione del temporaneo, aggiornamento cache e icona nel pannello. Nessuna scrittura sulla SMC.

## Modifiche

### Core (`src/GP32.Link.Core/Fxe/`)

- **`FxeHeader.cs`** — costanti di layout (`HeaderSize=1124`, `Title=12`, `Author=44`, `Reserved=76`, `Icon=92`, `IconBytes=1024`, `FileSize=1116`, `KeySize=1120`, `NameLen=32`, firma) e `record FxeHeader` (Title, Author, Reserved, Icon raw, DeclaredTotal, InfoSize, PayloadSize, KeySize, byte originali). Stringhe Latin-1 (round-trip 1:1 dei byte). `TryParse(ReadOnlySpan<byte>)` con errori tipizzati (troppo corto, firma errata, dimensioni incoerenti) e aritmetica a `long`.
- **`FxeReader.cs`** — `ReadHeader(path)` (solo 1124 byte, `FileShare.ReadWrite|Delete`) e `Inspect(path)`: header + coerenza con la lunghezza reale + `PayloadKind` (`Crunched(FXP0/2/3)`, `Plain(GPA…)`, `Unknown`), decifrando solo i primi 4 byte del payload. Rifiuta `KeySize <= 0` o oltre il file.
- **`FxeHeaderEditor.cs`** — `Validate(title, author)` (≤32 byte, solo Latin-1, niente caratteri di controllo) e `ApplyInPlace(path, FxeHeaderEdit, backupDir)` come sopra. Include il backup (`.hdr` = header grezzo, ripristinabile scrivendo 1124 byte a offset 0; **la UI di ripristino non è in questo piano**).
- **`FxeIcon.cs`** + risorsa incorporata **`Assets/gpstd.act`** (768 byte RGB, copiati da `fxegui/app/Assets`; provenienza annotata in `docs/FXE_FORMAT.md`) — `FromRaw/ToRaw`, `FromRgba(rgba, w, h)` (composizione su bianco + colore più vicino senza dithering, per non sporcare il pixel-art), `TryFromGp32Bmp` (32×32, 8 bit, non compresso, palette uguale alla GP32 ⇒ indici copiati senza perdita), `ToBgra32`, `Downscale2x`, `UpscaleNearest`.
- **`FxeHeaderCache.cs`** — cache su disco degli header GP32 (cartella iniettata, nessun accesso ad AppData dal Core). File corrotti o di dimensione errata = miss.
- **`GP32.Link.Core.csproj`** — `<EmbeddedResource Include="Fxe\Assets\gpstd.act" LogicalName="gpstd.act" />`.

### WinUI (`src/GP32.Link.WinUI/`)

- **`Views/FxeDetailsDialog.xaml(.cs)`** — `ContentDialog` (vedi UI). Il salvataggio gestisce `PrimaryButtonClick` con deferral: `args.Cancel = true`, il dialog resta aperto in vista con i valori aggiornati e un InfoBar di successo.
- **`ViewModels/FxeDetailsViewModel.cs`** — stato `IsEditing`, `Title`, `Author`, `IconRaw`/`IconImage`, `IsDirty` (titolo, autore o icona ≠ originale), `CanSave = IsEditing && IsDirty && valido && !IsSaving`, `CloseButtonText` (Chiudi / Scarta e chiudi), messaggi, validazione. Riceve `Action<string> log`.
- **`ViewModels/MainViewModel.Fxe.cs`** (nuovo, `partial`) — `ActivePane` (Pc/Gp32), `ShowDetailsCommand` con `CanExecute` (elemento attivo `IsFxe`), caricamento icone PC in background con cancellazione, accesso alla `FxeHeaderCache`, flusso Dettagli PC e GP32, helper di log (`LogFxe(key, args)`).
- **`ViewModels/MainViewModel.cs`** — `FileDisplayItem`: `IsFxe` e `SizeBytes`. `RefreshPcFiles` e `UpdateGp32Files` chiamano gli hook. `UploadAsync` riempie la cache dopo un upload riuscito, `DownloadAsync` dopo un download riuscito. `AppendTransferLogAsync` si spezza in `WriteTransferLogFileAsync(line)` + parte UI, così il salvataggio FXE scrive una riga macchina in `transfers.log` senza duplicare nella tab.
- **`Services/FxeIconRenderer.cs`** — BGRA → `WriteableBitmap` (16×16 per le liste, 128×128 nearest-neighbour per il dialog; solo thread UI).
- **`Services/IconImportService.cs`** — `FileOpenPicker` con `InitializeWithWindow`, estensioni png/jpg/jpeg/gif/bmp, tetto sulla dimensione file (es. 20 MB), decodifica `System.Drawing` fuori dal thread UI, ridimensionamento che **mantiene le proporzioni** su tela 32×32 trasparente, poi `FxeIcon.FromRgba`. Restituisce raw + flag `Converted`.
- **`Views/MainWindow.xaml`** — la `Button Click="About_Click"` (righe 110–112) diventa `Button Command="{Binding ShowDetailsCommand}"` con `Tb_Details`/`Tt_Details`. Nuova voce `Ctx_Details` nei due `MenuFlyout`. **La voce About resta nel menu `?`.**
- **`Views/MainWindow.xaml.cs`** — acceleratore Alt+Invio; aggancio di `ActivePane` (`GotFocus`, `ItemClick`, `SelectionChanged` dei due `ListView`); il testo di About passa a chiavi i18n.
- **`Services/LocalizedStrings.cs`** — tutte le chiavi nuove in **entrambe** le mappe (IT e EN). Prefissi `Tb_/Tt_/Ctx_Details`, `Fxe_*` (campi, righe info, tipi payload, errori, pulsanti, hint sola lettura), `Log_Fxe*`, `Dlg_AboutBody`. Il copy italiano va scritto con la skill `italiano-decente`.

### Documentazione e test

- **`docs/FXE_FORMAT.md`** — formato (da `FORMAT_FXE.md`), regole di scrittura sicura, sezione **Domande aperte D1–D6**, provenienza della palette.
- **`README.md`** — albero progetto, funzione Dettagli, percorso dei backup e dei log, link al nuovo documento.
- **`tests/GP32.Link.Tests/FxeTests.cs`** — vedi Verifica.

## UI

**Brief (flow-frontend-design §1)**
- Trattamento: *utilitario*, Fluent di Windows 11. Il dialog vive dentro un'app esistente: si riusano le risorse del tema già in uso (`CardStrokeColorDefaultBrush`, `LayerFillColorDefaultBrush`, `Cascadia Mono` per i valori tecnici), nessun colore nuovo.
- Soggetto/pubblico: chi gestisce giochi GP32 e homebrew su PC; vuole riconoscere un `.fxe` e correggerne i metadati senza strumenti esterni.
- Scopo: leggere i dati di un `.fxe` e, se serve, cambiarne titolo, autore e icona.
- Azione primaria: **Salva** (si accende solo con modifiche valide); il focus iniziale è su **Chiudi**, così Invio non salva per sbaglio.
- Dettaglio del soggetto: l'icona 32×32 è mostrata a 128 px con ingrandimento nearest-neighbour su palette GP32. Le righe tecniche (`info size 0x454`, tag `**StoneCracker**`, chiave, FXP3) sono in monospace.
- Stati: vista, modifica, salvataggio, successo, errore, sola lettura (GP32), file non valido (solo errore + Chiudi), campo non valido (testo di aiuto sotto il campo).
- Matita = `ToggleButton` con `FontIcon` E70F nel titolo del dialog. Disattivata sui file GP32 e su file non coerenti (tooltip con il motivo). Uscire dalla modifica con valori cambiati ripristina gli originali.

```text
+--------------------------------------------------------------+
|  Dettagli FXE                                          [ ✎ ] |
|--------------------------------------------------------------|
|  +----------------+   Titolo                                  |
|  |                |   [ Donkey Kong Jr.                    ]  |
|  |   icona 32×32  |   Autore                                  |
|  |   mostrata     |   [ Orion_                             ]  |
|  |   a 128×128    |   (in modifica)                           |
|  +----------------+   [ Carica icona… ] [ Ripristina icona ]  |
|--------------------------------------------------------------|
|  File          DONKEY.FXE                                    |
|  Percorso      C:\Giochi\GP32\DONKEY.FXE                     |
|  Dimensione    1,2 MiB          Modificato 12/11/2026 18:40  |
|  Payload       1.234.567 B      Tipo  FXP3 (crunched)        |
|  Chiave        4 B              Tag   **StoneCracker**       |
|--------------------------------------------------------------|
|  [i] Messaggio / errore                                      |
|                              [  Salva  ]   [ Chiudi ]        |
+--------------------------------------------------------------+
```

Verifiche visive: la finestra dell'app parte da 1100×650, quindi il dialog (larghezza ~560) va controllato a 100/125/150 % di scala, tema chiaro e scuro, italiano ed inglese (stringhe più lunghe), titolo/autore da 32 caratteri. Nessun troncamento nelle righe info (percorsi lunghi con ellissi + tooltip).

## Rischi

| Rischio | Gestione |
|---|---|
| **Corruzione del file** nella modifica in-place | Backup header obbligatorio prima della scrittura, un solo `Write` da ≤1104 byte, verifica dopo la scrittura con ripristino automatico, payload mai toccato (test) |
| **D1** crunched/plain | Vedi sezione dedicata: il payload non viene mai riscritto |
| Titoli non Latin-1 (coreano) | I campi non modificati restano byte-identici; caratteri non rappresentabili bloccati con messaggio |
| Orientamento icona non provato su un file reale (D4) | Serve un `.fxe` reale con icona riconoscibile per il controllo visivo. Mapping in un solo punto |
| **Il codice WinUI non è compilabile su questo Mac** (solo SDK .NET 8; WinAppSDK e `net11.0-windows` solo su Windows) | Logica in Core, UI sottile e copiata dai pattern esistenti. Il report finale deve dire cosa è stato verificato qui e cosa no |
| Un solo `ContentDialog` alla volta | Nessuna conferma in cascata: stato "sporco" espresso dal testo del pulsante di chiusura (Chiudi / Scarta e chiudi) |
| Lettura header su cartelle grandi o dischi di rete | Task in background, cancellati al refresh, errori per file ignorati (resta l'icona di shell) |
| Immagini non attendibili scelte dall'utente | Tetto di dimensione, decodifica in `try/catch`, nessuna esecuzione di comandi (a differenza di fxegui, che concatenava titolo/autore in `.bat`) |
| Cache GP32 con chiave percorso+dimensione (D6) | Solo estetico, ricalcolata ad ogni Dettagli/download/upload |

Note su problemi già presenti, **fuori scope** e non modificati: stringhe italiane fisse in `MainViewModel`/`MainWindow` (es. corpo del dialog di sovrascrittura che ignora la chiave `Dlg_OverwriteBody`, "caricato.", "eliminato dal PC"); `FxeDecrypt.Decrypt` modifica l'array in ingresso e non controlla i limiti (con `KeySize=0` divide per zero); `RunFile` fa `File.ReadAllBytes` su un percorso `gp:\…`.

## Verifica

Ordine di implementazione: (0) conferma che i test girano qui, (1) Core + test, (2) chiavi i18n e doc, (3) WinUI, (4) README e checklist manuale.

**Passo 0.** Su questo Mac c'è solo .NET SDK 8.0.428 e il repo punta a `net11.0`. Il Core deve restare compatibile con net8 (nessuna API solo-net11) e va provato:
```
dotnet test tests/GP32.Link.Tests/GP32.Link.Tests.csproj -p:TargetFramework=net8.0
```
Se questo non funziona, i test girano solo su Windows e il report deve dirlo.

**Test automatici (`FxeTests.cs`, xUnit, fixture `.fxe` sintetiche costruite nel test):**
- Parse: firma errata, file troppo corto, `KeySize` 0/negativo/oltre il file, dimensioni incoerenti, offset dei campi.
- Compatibilità: `FxeDecrypt.Decrypt` sul fixture restituisce lo stesso payload prima e dopo la modifica.
- Modifica solo titolo / solo autore / solo icona / tutti / nessuno (nessuna scrittura): i byte fuori da 12..1115 sono **identici**, chiave e payload compresi.
- Matrice di payload: "FXP3-like", "GPA-like plain", chiavi da 1 byte, 4 byte `FF` e 3 byte casuali.
- Titolo da 32 byte (senza NUL), 33 byte (errore), carattere > U+00FF (errore), `é` (round-trip), byte non Latin-1 nel campo non modificato (preservati).
- Backup: contenuto = header originale, nome sanificato, scrittura bloccata se il backup fallisce, ripristino automatico se la verifica fallisce.
- File ReadOnly: errore e file immutato.
- Icona: `ToRaw(FromRaw(x))` = x, formula `raw[x*32+(31-y)]` bloccata con un pattern asimmetrico, palette (768 byte, indice 17 = (0,127,84), indice 255 = bianco), colori di palette → indice esatto, alpha composto su bianco, BMP 32×32 8 bit con palette GP32 → copia senza perdita, BMP con palette/bit/compressione diversi → rifiutato come "lossless", `ToBgra32` coerente, `Downscale2x`/`UpscaleNearest` (dimensioni e valori).
- Tipo payload: FXP0/FXP2/FXP3 → Crunched, `GPA…` → Plain, altro/corto → Unknown.
- Cache header: store/lookup, chiave case-insensitive, dimensione diversa = miss, file corrotto = miss.

**Su Windows (da eseguire dall'utente):** `.\build.ps1 -Configuration Debug -Test`, poi checklist manuale:
1. Pannello PC: icone `.fxe` visibili entro ~1 s; non-fxe invariati; `.fxe` corrotto = icona di shell senza crash.
2. Dettagli abilitato solo con un `.fxe` selezionato nel pannello attivo; funziona da toolbar, menu contestuale di entrambi i pannelli e Alt+Invio. About è ancora nel menu `?`.
3. Vista: titolo, autore, icona, tipo payload, dimensioni corretti. Matita → campi editabili, Salva disattivato; modifica → attivo; riportando il valore originale → di nuovo disattivato.
4. Validazione: titolo di 33 caratteri bloccato, carattere non Latin-1 segnalato, PNG non quadrato → anteprima con proporzioni mantenute, immagine corrotta → InfoBar di errore senza chiudere.
5. Salva: confronto con hash prima/dopo del file (`Get-FileHash` su copia): cambiano solo i byte 12..1115; esiste il backup `.hdr`; l'icona nel pannello si aggiorna; log nella tab (IT ed EN) e riga `command=fxe-edit` in `transfers.log`.
6. File ReadOnly o aperto altrove → errore localizzato, file intatto.
7. Cambio lingua IT↔EN: dialog, tooltip, menu e nuove righe di log.
8. GP32 reale: upload di un `.fxe` → dopo il refresh l'icona compare nel pannello GP32 e persiste dopo riconnessione; Dettagli su file GP32 → sola lettura, nessun cambiamento sulla SMC.
9. Controllo orientamento icona con un `.fxe` reale (D4).

Esito atteso del report finale: **VERIFIED** per Core se i test girano qui, **PARTIALLY VERIFIED** complessivamente finché la parte WinUI non è compilata ed esercitata su Windows.
