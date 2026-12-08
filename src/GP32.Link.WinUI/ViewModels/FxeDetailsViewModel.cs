using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GP32.Link.Core.Fxe;
using GP32.Link.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace GP32.Link.WinUI.ViewModels;

public enum FxeDetailsSource { Pc, Gp32 }

/// <summary>
/// State of the .fxe details dialog. A file on the GP32 is shown read-only; a PC file can be edited
/// (title, author, icon) and written back through <see cref="FxeHeaderEditor"/>.
/// </summary>
public sealed partial class FxeDetailsViewModel : ObservableObject
{
    private readonly MainViewModel _host;
    private readonly FxeDetailsSource _source;
    private readonly string? _localPath;
    private readonly bool _isConsistent;
    private string _originalTitle = "";
    private string _originalAuthor = "";
    private byte[] _originalIcon = new byte[FxeLayout.IconLength];
    private byte[] _currentIcon = new byte[FxeLayout.IconLength];
    private bool _leavingAfterSave;

    [ObservableProperty] private bool _isEditing;
    [ObservableProperty] private bool _isSaving;
    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _author = "";
    [ObservableProperty] private ImageSource? _iconImage;
    [ObservableProperty] private string _modifiedText;
    [ObservableProperty] private string _statusMessage = "";
    [ObservableProperty] private InfoBarSeverity _statusSeverity = InfoBarSeverity.Informational;

    /// <param name="inspection">The parsed file, or null when it could not be read; <paramref name="error"/> says why.</param>
    public FxeDetailsViewModel(
        MainViewModel host, FxeDetailsSource source, string fileName, string path,
        FxeInspection? inspection, FxeException? error, DateTime? modified)
    {
        _host = host;
        _source = source;
        _localPath = source == FxeDetailsSource.Pc ? path : null;
        FileName = fileName;
        FilePath = path;
        _modifiedText = modified is { } time ? MainViewModel.FormatFileDate(time) : L["Fxe_NotAvailable"];

        if (inspection is null)
        {
            SetStatus(InfoBarSeverity.Error, FxeMessages.Describe(error!));
            return;
        }

        var header = inspection.Header;
        HasData = true;
        _isConsistent = inspection.IsConsistent;
        _originalTitle = _title = header.Title;
        _originalAuthor = _author = header.Author;
        _originalIcon = header.Icon.ToArray();
        _currentIcon = (byte[])_originalIcon.Clone();
        _iconImage = CreateIcon(_currentIcon);

        SizeText = MainViewModel.FormatSize(inspection.FileLength);
        PayloadText = FormatByteCount(header.PayloadSize);
        KeyText = FormatByteCount(header.KeySize);
        TagText = header.ReservedText.Length == 0 ? "-" : header.ReservedText;
        KindText = inspection.IsConsistent
            ? FxeMessages.KindText(inspection.PayloadKind, inspection.PayloadTag)
            : L["Fxe_NotAvailable"];

        if (source == FxeDetailsSource.Gp32)
            SetStatus(InfoBarSeverity.Informational, L["Fxe_ReadOnlyGp32"]);
        else if (!inspection.IsConsistent)
            SetStatus(InfoBarSeverity.Warning, FxeMessages.Describe(inspection.Problem));
    }

    public LocalizedStrings L => LocalizedStrings.Instance;

    public bool HasData { get; }
    public string FileName { get; }
    public string FilePath { get; }
    public string SizeText { get; } = "";
    public string PayloadText { get; } = "";
    public string KindText { get; } = "";
    public string KeyText { get; } = "";
    public string TagText { get; } = "";

    public Visibility DataVisibility => HasData ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ViewVisibility => IsEditing ? Visibility.Collapsed : Visibility.Visible;
    public Visibility EditVisibility => IsEditing ? Visibility.Visible : Visibility.Collapsed;
    public bool IsStatusOpen => StatusMessage.Length > 0;

    public bool CanEdit => _localPath is not null && _isConsistent && !IsSaving;

    public string EditToolTip =>
        _source == FxeDetailsSource.Gp32 ? L["Fxe_EditTipGp32"]
        : !_isConsistent ? L["Fxe_EditTipInvalid"]
        : IsEditing ? L["Fxe_EditTipCancel"]
        : L["Fxe_EditTip"];

    public string TitleError => FieldError(Title, _originalTitle);
    public string AuthorError => FieldError(Author, _originalAuthor);
    public Visibility TitleErrorVisibility => TitleError.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    public Visibility AuthorErrorVisibility => AuthorError.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    private bool HasChanges =>
        !string.Equals(Title, _originalTitle, StringComparison.Ordinal)
        || !string.Equals(Author, _originalAuthor, StringComparison.Ordinal)
        || IconChanged;

    private bool IconChanged => !_currentIcon.AsSpan().SequenceEqual(_originalIcon);

    public bool IsDirty => IsEditing && HasChanges;

    public bool CanSave => IsDirty && !IsSaving && TitleError.Length == 0 && AuthorError.Length == 0;

    public string CloseButtonText => IsDirty ? L["Fxe_DiscardClose"] : L["Fxe_Close"];

    public void LogOpened() =>
        _host.LogFxe("Log_FxeOpened", FileName, _originalTitle, _originalAuthor, KindText);

    partial void OnIsEditingChanged(bool value)
    {
        if (!_leavingAfterSave)
        {
            if (value)
            {
                _host.LogFxe("Log_FxeEditOn", FileName);
            }
            else
            {
                var discarded = HasChanges;
                Revert();
                _host.LogFxe(discarded ? "Log_FxeEditDiscarded" : "Log_FxeEditOff", FileName);
            }
        }

        RefreshState();
    }

    partial void OnTitleChanged(string value) => RefreshState();

    partial void OnAuthorChanged(string value) => RefreshState();

    partial void OnIsSavingChanged(bool value) => RefreshState();

    partial void OnStatusMessageChanged(string value) => OnPropertyChanged(nameof(IsStatusOpen));

    [RelayCommand(CanExecute = nameof(CanChangeIcon))]
    private async Task UploadIconAsync()
    {
        var fileName = "";
        try
        {
            var path = await IconImportService.PickFileAsync();
            if (path is null)
                return;

            fileName = Path.GetFileName(path);
            var result = await IconImportService.ImportAsync(path);
            _currentIcon = result.Raw;
            IconImage = CreateIcon(_currentIcon);

            var message = L[result.Lossless ? "Fxe_IconExact" : "Fxe_IconConverted"];
            SetStatus(InfoBarSeverity.Informational, message);
            _host.LogFxe("Log_FxeIconLoaded", fileName, message);
            RefreshState();
        }
        catch (Exception ex)
        {
            // Picker, decoder and file errors all end here: a picture that cannot be used must not take the dialog down.
            var message = ex is InvalidDataException ? ex.Message : LocalizedStrings.Fmt("Fxe_Err_IconRead", ex.Message);
            SetStatus(InfoBarSeverity.Error, message);
            _host.LogFxe("Log_FxeIconFailed", fileName, message);
        }
    }

    [RelayCommand(CanExecute = nameof(CanRestoreIcon))]
    private void RestoreIcon()
    {
        _currentIcon = (byte[])_originalIcon.Clone();
        IconImage = CreateIcon(_currentIcon);
        ClearStatus();
        _host.LogFxe("Log_FxeIconRestored", FileName);
        RefreshState();
    }

    private bool CanChangeIcon() => IsEditing && !IsSaving;

    private bool CanRestoreIcon() => IsEditing && !IsSaving && IconChanged;

    /// <summary>Writes the changes in place. Failures are shown in the dialog and the file is left as it was.</summary>
    public async Task SaveAsync()
    {
        if (!CanSave || _localPath is null)
            return;

        var path = _localPath;
        var backupDirectory = _host.FxeBackupDirectory;
        var edit = new FxeHeaderEdit(Title, Author, (byte[])_currentIcon.Clone());
        var oldTitle = _originalTitle;
        var oldAuthor = _originalAuthor;

        IsSaving = true;
        SetStatus(InfoBarSeverity.Informational, L["Fxe_Saving"]);
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var result = await Task.Run(() => FxeHeaderEditor.ApplyInPlace(path, edit, backupDirectory));
            stopwatch.Stop();

            _originalTitle = edit.Title!;
            _originalAuthor = edit.Author!;
            _originalIcon = edit.Icon!;
            ModifiedText = MainViewModel.FormatFileDate(File.GetLastWriteTime(path));
            _leavingAfterSave = true;
            IsEditing = false;
            _leavingAfterSave = false;

            if (result.Changed == FxeFields.None)
            {
                SetStatus(InfoBarSeverity.Informational, L["Fxe_NothingToSave"]);
                return;
            }

            SetStatus(InfoBarSeverity.Success, LocalizedStrings.Fmt("Fxe_Saved", result.BackupPath));
            _host.LogFxe("Log_FxeSaved", FileName, DescribeChanges(result.Changed, oldTitle, edit.Title!, oldAuthor, edit.Author!),
                result.BackupPath);
            await _host.RecordFxeEditAsync(
                path, FxeLayout.EditableEnd - FxeLayout.EditableStart,
                $"ok changed={result.Changed} backup={result.BackupPath}", stopwatch.Elapsed);
            _host.OnFxeSaved(path);
        }
        catch (FxeException ex)
        {
            stopwatch.Stop();
            var message = FxeMessages.Describe(ex);
            SetStatus(InfoBarSeverity.Error, message);
            _host.LogFxe("Log_FxeSaveFailed", FileName, message);
            await _host.RecordFxeEditAsync(path, 0, $"error: {ex.Problem}", stopwatch.Elapsed);
        }
        finally
        {
            IsSaving = false;
        }
    }

    private static string DescribeChanges(FxeFields changed, string oldTitle, string newTitle, string oldAuthor, string newAuthor)
    {
        var parts = new List<string>();
        if (changed.HasFlag(FxeFields.Title))
            parts.Add(LocalizedStrings.Fmt("Log_FxeChangeTitle", oldTitle, newTitle));
        if (changed.HasFlag(FxeFields.Author))
            parts.Add(LocalizedStrings.Fmt("Log_FxeChangeAuthor", oldAuthor, newAuthor));
        if (changed.HasFlag(FxeFields.Icon))
            parts.Add(LocalizedStrings.Instance["Log_FxeChangeIcon"]);
        return string.Join("; ", parts);
    }

    private void Revert()
    {
        Title = _originalTitle;
        Author = _originalAuthor;
        _currentIcon = (byte[])_originalIcon.Clone();
        IconImage = CreateIcon(_currentIcon);
        ClearStatus();
    }

    private void RefreshState()
    {
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(CloseButtonText));
        OnPropertyChanged(nameof(ViewVisibility));
        OnPropertyChanged(nameof(EditVisibility));
        OnPropertyChanged(nameof(EditToolTip));
        OnPropertyChanged(nameof(TitleError));
        OnPropertyChanged(nameof(AuthorError));
        OnPropertyChanged(nameof(TitleErrorVisibility));
        OnPropertyChanged(nameof(AuthorErrorVisibility));
        UploadIconCommand.NotifyCanExecuteChanged();
        RestoreIconCommand.NotifyCanExecuteChanged();
    }

    private void SetStatus(InfoBarSeverity severity, string message)
    {
        StatusSeverity = severity;
        StatusMessage = message;
    }

    private void ClearStatus() => StatusMessage = "";

    // A text equal to the file's own is never an error: the file may hold bytes the editor would refuse to write.
    private static string FieldError(string value, string original)
    {
        if (string.Equals(value, original, StringComparison.Ordinal))
            return "";
        var problem = FxeHeaderEditor.CheckText(value);
        return problem == FxeProblem.None ? "" : FxeMessages.Describe(problem);
    }

    private static ImageSource CreateIcon(byte[] raw) =>
        FxeIconRenderer.ToBitmap(FxeIconRenderer.ToDialogBgra(raw), FxeIconRenderer.DialogSide);

    /// <summary>Byte-level sizes get a spelled-out unit; multiples keep the KiB/MiB convention of the file lists.</summary>
    private static string FormatByteCount(long bytes) =>
        bytes >= 1024
            ? MainViewModel.FormatSize(bytes)
            : LocalizedStrings.Fmt(bytes == 1 ? "Fmt_OneByte" : "Fmt_Bytes", bytes);
}
