using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GP32.Link.Core;
using GP32.Link.Core.Fxe;
using GP32.Link.Core.Logging;
using GP32.Link.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using GP32.Link.Core.Localization;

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
    private string _title = "";
    private string _author = "";

    [ObservableProperty] private bool _isEditing;
    [ObservableProperty] private bool _isSaving;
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
        FileName = UiMessageSanitizer.SanitizeText(fileName);
        FilePath = UiMessageSanitizer.SanitizeText(path);
        _modifiedText = modified is { } time ? MainViewModel.FormatFileDate(time) : L[UiKeys.Fxe_NotAvailable];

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
        KeyText = FormatByteCount(header.KeySize);
        TagText = header.ReservedText.Length == 0 ? "-" : header.ReservedText;
        KindText = inspection.IsConsistent
            ? FxeMessages.KindText(inspection.PayloadKind, inspection.PayloadTag)
            : L[UiKeys.Fxe_NotAvailable];

        if (source == FxeDetailsSource.Gp32)
            SetStatus(InfoBarSeverity.Informational, L[UiKeys.Fxe_ReadOnlyGp32]);
        else if (!inspection.IsConsistent)
            SetStatus(InfoBarSeverity.Warning, FxeMessages.Describe(inspection.Problem));
    }

    public LocalizedStrings L => LocalizedStrings.Instance;

    public string Title
    {
        get => IsEditing ? _title : UiMessageSanitizer.SanitizeText(_title);
        set
        {
            if (SetProperty(ref _title, value))
                RefreshState();
        }
    }

    public string Author
    {
        get => IsEditing ? _author : UiMessageSanitizer.SanitizeText(_author);
        set
        {
            if (SetProperty(ref _author, value))
                RefreshState();
        }
    }

    public bool HasData { get; }
    public string FileName { get; }
    public string FilePath { get; }
    public string SizeText { get; } = "";
    public string KindText { get; } = "";
    public string KeyText { get; } = "";
    public string TagText { get; } = "";
    public int TextMaxLength => FxeLayout.NameLength;

    public Visibility DataVisibility => HasData ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ViewVisibility => IsEditing ? Visibility.Collapsed : Visibility.Visible;
    public Visibility EditVisibility => IsEditing ? Visibility.Visible : Visibility.Collapsed;
    public bool IsStatusOpen => StatusMessage.Length > 0;

    public bool CanEdit => _localPath is not null && _isConsistent && !IsSaving;

    public string EditToolTip =>
        _source == FxeDetailsSource.Gp32 ? L[UiKeys.Fxe_EditTipGp32]
        : !_isConsistent ? L[UiKeys.Fxe_EditTipInvalid]
        : IsEditing ? L[UiKeys.Fxe_EditTipCancel]
        : L[UiKeys.Fxe_EditTip];

    public string TitleError => FieldError(_title, _originalTitle);
    public string AuthorError => FieldError(_author, _originalAuthor);
    public Visibility TitleErrorVisibility => TitleError.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    public Visibility AuthorErrorVisibility => AuthorError.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    private bool HasChanges =>
        !string.Equals(_title, _originalTitle, StringComparison.Ordinal)
        || !string.Equals(_author, _originalAuthor, StringComparison.Ordinal)
        || IconChanged;

    private bool IconChanged => !_currentIcon.AsSpan().SequenceEqual(_originalIcon);

    public bool IsDirty => IsEditing && HasChanges;

    public bool CanSave => IsDirty && !IsSaving && TitleError.Length == 0 && AuthorError.Length == 0;

    public string CloseButtonText => IsDirty ? L[UiKeys.Fxe_DiscardClose] : L[UiKeys.Fxe_Close];

    public void LogOpened() =>
        _host.LogLocalized(UiKeys.Log_FxeOpened, FileName, _originalTitle, _originalAuthor, KindText);

    partial void OnIsEditingChanged(bool value)
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Author));

        if (!_leavingAfterSave)
        {
            if (value)
            {
                _host.LogLocalized(UiKeys.Log_FxeEditOn, FileName);
            }
            else
            {
                var discarded = HasChanges;
                Revert();
                _host.LogLocalized(discarded ? UiKeys.Log_FxeEditDiscarded : UiKeys.Log_FxeEditOff, FileName);
            }
        }

        RefreshState();
    }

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

            var message = L[result.Lossless ? UiKeys.Fxe_IconExact : UiKeys.Fxe_IconConverted];
            SetStatus(InfoBarSeverity.Informational, message);
            _host.LogLocalized(UiKeys.Log_FxeIconLoaded, fileName, message);
            RefreshState();
        }
        catch (Exception ex)
        {
            // Picker, decoder and file errors all end here: a picture that cannot be used must not take the dialog down.
            var message = ErrorText.Status(ex);
            SetStatus(InfoBarSeverity.Error, message);
            _host.LogLocalized(UiKeys.Log_FxeIconFailed, fileName, message);
        }
    }

    [RelayCommand(CanExecute = nameof(CanRestoreIcon))]
    private void RestoreIcon()
    {
        _currentIcon = (byte[])_originalIcon.Clone();
        IconImage = CreateIcon(_currentIcon);
        ClearStatus();
        _host.LogLocalized(UiKeys.Log_FxeIconRestored, FileName);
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
        // Only what the user changed is sent, so a field edited elsewhere in the meantime is not overwritten with the dialog's stale copy.
        var edit = new FxeHeaderEdit(
            string.Equals(_title, _originalTitle, StringComparison.Ordinal) ? null : _title,
            string.Equals(_author, _originalAuthor, StringComparison.Ordinal) ? null : _author,
            IconChanged ? (byte[])_currentIcon.Clone() : null);
        var oldTitle = _originalTitle;
        var oldAuthor = _originalAuthor;

        IsSaving = true;
        SetStatus(InfoBarSeverity.Informational, L[UiKeys.Fxe_Saving]);
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var result = await Task.Run(() => FxeHeaderEditor.ApplyInPlace(path, edit, backupDirectory));
            stopwatch.Stop();

            _originalTitle = edit.Title ?? _originalTitle;
            _originalAuthor = edit.Author ?? _originalAuthor;
            _originalIcon = edit.Icon ?? _originalIcon;
            ModifiedText = MainViewModel.FormatFileDate(File.GetLastWriteTime(path));
            _leavingAfterSave = true;
            IsEditing = false;
            _leavingAfterSave = false;

            if (result.Changed == FxeFields.None)
            {
                SetStatus(InfoBarSeverity.Informational, L[UiKeys.Fxe_NothingToSave]);
                return;
            }

            SetStatus(InfoBarSeverity.Success, LocalizedStrings.Fmt(UiKeys.Fxe_Saved, result.BackupPath));
            _host.LogLocalized(UiKeys.Log_FxeSaved, FileName, DescribeChanges(result.Changed, oldTitle, _originalTitle, oldAuthor, _originalAuthor),
                result.BackupPath);
            await _host.WriteTransferLineAsync(
                LogCommand.FxeEdit, path, FxeLayout.EditableEnd - FxeLayout.EditableStart,
                LogOutcome.Ok($"changed={result.Changed} backup={result.BackupPath}"), stopwatch.Elapsed);
            _host.OnFxeSaved(path);
        }
        catch (FxeException ex)
        {
            stopwatch.Stop();
            var message = FxeMessages.Describe(ex);
            SetStatus(InfoBarSeverity.Error, message);
            _host.LogLocalized(UiKeys.Log_FxeSaveFailed, FileName, message);
            await _host.WriteTransferLineAsync(
                LogCommand.FxeEdit, path, 0, LogOutcome.Error(ex.Problem.ToString()), stopwatch.Elapsed);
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
            parts.Add(LocalizedStrings.Fmt(UiKeys.Log_FxeChangeTitle, oldTitle, newTitle));
        if (changed.HasFlag(FxeFields.Author))
            parts.Add(LocalizedStrings.Fmt(UiKeys.Log_FxeChangeAuthor, oldAuthor, newAuthor));
        if (changed.HasFlag(FxeFields.Icon))
            parts.Add(LocalizedStrings.Instance[UiKeys.Log_FxeChangeIcon]);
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
    private static string FormatByteCount(long bytes) => bytes >= ByteUnits.KiB
        ? UiFormat.Size(bytes, LocalizedStrings.Instance.Culture)
        : LocalizedStrings.Fmt(bytes == 1 ? UiKeys.Fmt_OneByte : UiKeys.Fmt_Bytes, bytes);
}
