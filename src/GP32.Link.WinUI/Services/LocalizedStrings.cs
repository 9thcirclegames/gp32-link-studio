using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace GP32.Link.WinUI.Services;

/// <summary>
/// Localization service: singleton with IT/EN string maps, XAML-bindable indexer,
/// system-language default and JSON persistence in %LocalAppData%\GP32.Link.WinUI\settings.
/// Language values: "system" (default), "it", "en".
/// </summary>
public sealed class LocalizedStrings : INotifyPropertyChanged
{
    public static LocalizedStrings Instance { get; } = new();

    private Dictionary<string, string> _map;
    private string _language;

    public event PropertyChangedEventHandler? PropertyChanged;

    private LocalizedStrings()
    {
        _language = LoadLanguage();
        _map = BuildMap(ResolveLanguage(_language));
    }

    /// <summary>Stored preference: "system", "it" or "en". Setting it reloads the map and refreshes all indexer bindings.</summary>
    public string Language
    {
        get => _language;
        set
        {
            if (_language == value) return;
            _language = value;
            SaveLanguage(value);
            _map = BuildMap(ResolveLanguage(value));
            // "Item[]" refreshes every {Binding L[...]} in the visual tree
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        }
    }

    /// <summary>XAML indexer: {Binding L[Key]} — returns the key itself when missing.</summary>
    public string this[string key] => _map.GetValueOrDefault(key, key);

    /// <summary>Format helper for code-behind / viewmodel messages.</summary>
    public static string Fmt(string key, params object?[] args)
        => string.Format(CultureInfo.InvariantCulture, Instance[key], args);

    private static string ResolveLanguage(string preference)
    {
        if (preference is "it" or "en") return preference;
        // "system": follow the OS UI language
        var sys = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return sys == "it" ? "it" : "en";
    }

    private static string SettingsDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "GP32.Link.WinUI", "settings");

    private static string LanguagePath => Path.Combine(SettingsDir, "language.json");

    private static string LoadLanguage()
    {
        try
        {
            if (File.Exists(LanguagePath))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(LanguagePath));
                var value = doc.RootElement.GetProperty("language").GetString();
                if (value is "system" or "it" or "en") return value;
            }
        }
        catch { /* fall back to system */ }
        return "system";
    }

    private static void SaveLanguage(string value)
    {
        try
        {
            Directory.CreateDirectory(SettingsDir);
            File.WriteAllText(LanguagePath, JsonSerializer.Serialize(new { language = value }));
        }
        catch { /* best effort */ }
    }

    private static Dictionary<string, string> BuildMap(string lang) => lang == "it" ? Italian : English;

    // ── Italian ──────────────────────────────────────────────
    private static Dictionary<string, string> Italian => new()
    {
        // Menu
        ["Menu_File"] = "File",
        ["Menu_Gp32"] = "GP32",
        ["Menu_Help"] = "?",
        ["Menu_Connect"] = "Connetti / Disconnetti (F2)",
        ["Menu_Refresh"] = "Aggiorna (Ctrl+R)",
        ["Menu_Exit"] = "Esci",
        ["Menu_InfoSmc"] = "Info SMC (F3)",
        ["Menu_Ids"] = "IDs (F4)",
        ["Menu_Run"] = "Esegui file (F9)",
        ["Menu_EndLink"] = "Fine PC-Link (F10)",
        ["Menu_UsbDebug"] = "Debug USB (dump pacchetti)",
        ["Menu_Options"] = "Opzioni…",
        ["Menu_About"] = "About",

        // Toolbar
        ["Tb_Connect"] = "Connetti",
        ["Tb_Refresh"] = "Aggiorna",
        ["Tb_Upload"] = "Upload",
        ["Tb_Download"] = "Download",
        ["Tb_NewFolder"] = "Cartella",
        ["Tb_Delete"] = "Elimina",
        ["Tb_Run"] = "Esegui",
        ["Tb_End"] = "Fine",
        ["Tt_Connect"] = "Connetti/Disconnetti GP32 (F2)",
        ["Tt_Refresh"] = "Aggiorna (F5)",
        ["Tt_Upload"] = "Upload PC → GP32 (F6)",
        ["Tt_Download"] = "Download GP32 → PC (F7)",
        ["Tt_NewFolder"] = "Nuova cartella su GP32 (F8)",
        ["Tt_Delete"] = "Elimina (Del)",
        ["Tt_Run"] = "Esegui .fxe/.gxb (F9)",
        ["Tt_End"] = "Fine PC-Link (F10)",

        // Columns
        ["Col_Name"] = "Nome",
        ["Col_Type"] = "Tipo",
        ["Col_Size"] = "Dimensione",
        ["Col_Date"] = "Data modifica",

        // Types
        ["Type_Folder"] = "Cartella",
        ["Type_File"] = "File",
        ["Type_Drive"] = "Unità",
        ["Type_Computer"] = "Computer",

        // Context menus
        ["Ctx_Open"] = "Apri",
        ["Ctx_Upload"] = "Carica su GP32 (F6)",
        ["Ctx_DeletePc"] = "Elimina dal PC",
        ["Ctx_Download"] = "Scarica su PC (F7)",
        ["Ctx_Run"] = "Esegui (F9)",
        ["Ctx_NewFolder"] = "Nuova cartella (F8)",
        ["Ctx_Delete"] = "Elimina (Del)",
        ["Ctx_InfoSmc"] = "Info SMC (F3)",

        // Panes
        ["Pane_Pc"] = "💻 PC:",
        ["Pane_Gp32"] = "🎮 GP32:",
        ["Pane_PcPlaceholder"] = "Percorso PC",
        ["Pane_Gp32Placeholder"] = "Percorso GP32",
        ["Badge_Offline"] = "OFFLINE",
        ["Tab_Log"] = "Log",

        // Options dialog
        ["Opt_Title"] = "Opzioni",
        ["Opt_Language"] = "Lingua",
        ["Opt_System"] = "Lingua di sistema",
        ["Opt_Italian"] = "Italiano",
        ["Opt_English"] = "Inglese",
        ["Opt_Save"] = "Salva",
        ["Opt_Cancel"] = "Annulla",

        // View model messages
        ["Msg_OfflineReady"] = "Modalità offline. Collega la GP32 e premi Connetti.",
        ["Msg_SmcNotConnected"] = "SMC: non connesso",
        ["Msg_Connecting"] = "Connessione in corso…",
        ["Msg_Connected"] = "GP32 connessa!",
        ["Msg_Error"] = "Errore: {0}",
        ["Msg_DisconnectedIncomplete"] = "Disconnessione incompleta: {0}",
        ["Msg_Disconnected"] = "Disconnesso. Modalità offline.",
        ["Msg_ReadingSmc"] = "Lettura info SMC…",
        ["Msg_SmcUpdated"] = "Info SMC aggiornate.",
        ["Msg_SmcCapacity"] = "SMC: {0} MiB totali, {1} KiB liberi",
        ["Msg_SmcCapacity2"] = "SMC: {0} MiB, {1} KiB liberi",
        ["Msg_ReadingIds"] = "Lettura identificativi…",
        ["Msg_PduId"] = "PDUID: {0} | User: {1}",
        ["Msg_EndingLink"] = "Terminazione PC-Link…",
        ["Msg_LinkEnded"] = "PC-Link terminato.",
        ["Msg_MockOffline"] = "Offline — dati mock.",
        ["Msg_MockSmc"] = "SMC: 125,0 MiB (mock offline)",
        ["Msg_ReadingDir"] = "Lettura contenuto di {0}…",
        ["Msg_Gp32Items"] = "GP32: {0} elementi in {1}",
        ["Msg_CheckingDest"] = "Verifica file di destinazione…",
        ["Msg_UploadCancelled"] = "Upload annullato.",
        ["Msg_UploadStart"] = "Upload di {0}…",
        ["Msg_DownloadStart"] = "Download di {0}…",
        ["Msg_MkdirStart"] = "Creazione cartella {0}…",
        ["Msg_MkdirDone"] = "Cartella {0} creata.",
        ["Msg_DeleteStart"] = "Eliminazione di {0}…",
        ["Msg_RunStart"] = "Esecuzione di {0}…",
        ["Msg_NotConnected"] = "Non connesso (offline).",
        ["Msg_UsbUncertain"] = "Trasporto USB in stato incerto. Riconnetti la GP32 prima di continuare.",
        ["Msg_UsbError"] = "Errore USB ({0}). Riconnetti la GP32 prima di nuovi comandi.",
        ["Msg_LogInit"] = "Log inizializzato. File: {0}",

        // Dialogs
        ["Dlg_OverwriteTitle"] = "Conferma sovrascrittura",
        ["Dlg_OverwriteBody"] = "Il file '{0}' esiste già su GP32.\nSovrascrivere?",
        ["Dlg_Overwrite"] = "Sovrascrivi",
        ["Dlg_NewFolderTitle"] = "Nuova cartella",
        ["Dlg_Create"] = "Crea",
        ["Dlg_NewFolderPlaceholder"] = "Nome (max 8 caratteri)",
        ["Dlg_DeleteDirTitle"] = "Conferma eliminazione cartella",
        ["Dlg_DeleteFileTitle"] = "Conferma eliminazione file",
        ["Dlg_DeleteDirBody"] = "Eliminare la cartella '{0}' e il suo contenuto?",
        ["Dlg_DeleteFileBody"] = "Eliminare il file '{0}'?",
        ["Dlg_Delete"] = "Elimina",
        ["Dlg_Cancel"] = "Annulla",
        ["Status_PcSel"] = "PC: {0} sel. | GP32: {1} sel.",
    };

    // ── English ──────────────────────────────────────────────
    private static Dictionary<string, string> English => new()
    {
        ["Menu_File"] = "File",
        ["Menu_Gp32"] = "GP32",
        ["Menu_Help"] = "?",
        ["Menu_Connect"] = "Connect / Disconnect (F2)",
        ["Menu_Refresh"] = "Refresh (Ctrl+R)",
        ["Menu_Exit"] = "Exit",
        ["Menu_InfoSmc"] = "SMC Info (F3)",
        ["Menu_Ids"] = "IDs (F4)",
        ["Menu_Run"] = "Run file (F9)",
        ["Menu_EndLink"] = "End PC-Link (F10)",
        ["Menu_UsbDebug"] = "USB debug (packet dump)",
        ["Menu_Options"] = "Options…",
        ["Menu_About"] = "About",

        ["Tb_Connect"] = "Connect",
        ["Tb_Refresh"] = "Refresh",
        ["Tb_Upload"] = "Upload",
        ["Tb_Download"] = "Download",
        ["Tb_NewFolder"] = "Folder",
        ["Tb_Delete"] = "Delete",
        ["Tb_Run"] = "Run",
        ["Tb_End"] = "End",
        ["Tt_Connect"] = "Connect/Disconnect GP32 (F2)",
        ["Tt_Refresh"] = "Refresh (F5)",
        ["Tt_Upload"] = "Upload PC → GP32 (F6)",
        ["Tt_Download"] = "Download GP32 → PC (F7)",
        ["Tt_NewFolder"] = "New folder on GP32 (F8)",
        ["Tt_Delete"] = "Delete (Del)",
        ["Tt_Run"] = "Run .fxe/.gxb (F9)",
        ["Tt_End"] = "End PC-Link (F10)",

        ["Col_Name"] = "Name",
        ["Col_Type"] = "Type",
        ["Col_Size"] = "Size",
        ["Col_Date"] = "Date modified",

        ["Type_Folder"] = "Folder",
        ["Type_File"] = "File",
        ["Type_Drive"] = "Drive",
        ["Type_Computer"] = "Computer",

        ["Ctx_Open"] = "Open",
        ["Ctx_Upload"] = "Upload to GP32 (F6)",
        ["Ctx_DeletePc"] = "Delete from PC",
        ["Ctx_Download"] = "Download to PC (F7)",
        ["Ctx_Run"] = "Run (F9)",
        ["Ctx_NewFolder"] = "New folder (F8)",
        ["Ctx_Delete"] = "Delete (Del)",
        ["Ctx_InfoSmc"] = "SMC Info (F3)",

        ["Pane_Pc"] = "💻 PC:",
        ["Pane_Gp32"] = "🎮 GP32:",
        ["Pane_PcPlaceholder"] = "PC path",
        ["Pane_Gp32Placeholder"] = "GP32 path",
        ["Badge_Offline"] = "OFFLINE",
        ["Tab_Log"] = "Log",

        ["Opt_Title"] = "Options",
        ["Opt_Language"] = "Language",
        ["Opt_System"] = "System language",
        ["Opt_Italian"] = "Italian",
        ["Opt_English"] = "English",
        ["Opt_Save"] = "Save",
        ["Opt_Cancel"] = "Cancel",

        ["Msg_OfflineReady"] = "Offline mode. Connect the GP32 and press Connect.",
        ["Msg_SmcNotConnected"] = "SMC: not connected",
        ["Msg_Connecting"] = "Connecting…",
        ["Msg_Connected"] = "GP32 connected!",
        ["Msg_Error"] = "Error: {0}",
        ["Msg_DisconnectedIncomplete"] = "Disconnect incomplete: {0}",
        ["Msg_Disconnected"] = "Disconnected. Offline mode.",
        ["Msg_ReadingSmc"] = "Reading SMC info…",
        ["Msg_SmcUpdated"] = "SMC info updated.",
        ["Msg_SmcCapacity"] = "SMC: {0} MiB total, {1} KiB free",
        ["Msg_SmcCapacity2"] = "SMC: {0} MiB, {1} KiB free",
        ["Msg_ReadingIds"] = "Reading identifiers…",
        ["Msg_PduId"] = "PDUID: {0} | User: {1}",
        ["Msg_EndingLink"] = "Ending PC-Link…",
        ["Msg_LinkEnded"] = "PC-Link ended.",
        ["Msg_MockOffline"] = "Offline — mock data.",
        ["Msg_MockSmc"] = "SMC: 125.0 MiB (offline mock)",
        ["Msg_ReadingDir"] = "Reading contents of {0}…",
        ["Msg_Gp32Items"] = "GP32: {0} items in {1}",
        ["Msg_CheckingDest"] = "Checking destination file…",
        ["Msg_UploadCancelled"] = "Upload cancelled.",
        ["Msg_UploadStart"] = "Uploading {0}…",
        ["Msg_DownloadStart"] = "Downloading {0}…",
        ["Msg_MkdirStart"] = "Creating folder {0}…",
        ["Msg_MkdirDone"] = "Folder {0} created.",
        ["Msg_DeleteStart"] = "Deleting {0}…",
        ["Msg_RunStart"] = "Running {0}…",
        ["Msg_NotConnected"] = "Not connected (offline).",
        ["Msg_UsbUncertain"] = "USB transport in uncertain state. Reconnect the GP32 before continuing.",
        ["Msg_UsbError"] = "USB error ({0}). Reconnect the GP32 before issuing new commands.",
        ["Msg_LogInit"] = "Log initialized. File: {0}",

        ["Dlg_OverwriteTitle"] = "Confirm overwrite",
        ["Dlg_OverwriteBody"] = "File '{0}' already exists on GP32.\nOverwrite?",
        ["Dlg_Overwrite"] = "Overwrite",
        ["Dlg_NewFolderTitle"] = "New folder",
        ["Dlg_Create"] = "Create",
        ["Dlg_NewFolderPlaceholder"] = "Name (max 8 characters)",
        ["Dlg_DeleteDirTitle"] = "Confirm folder deletion",
        ["Dlg_DeleteFileTitle"] = "Confirm file deletion",
        ["Dlg_DeleteDirBody"] = "Delete folder '{0}' and its contents?",
        ["Dlg_DeleteFileBody"] = "Delete file '{0}'?",
        ["Dlg_Delete"] = "Delete",
        ["Dlg_Cancel"] = "Cancel",
        ["Status_PcSel"] = "PC: {0} sel. | GP32: {1} sel.",
    };
}
