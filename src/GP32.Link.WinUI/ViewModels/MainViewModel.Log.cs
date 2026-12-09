using GP32.Link.Core;
using GP32.Link.Core.Logging;
using GP32.Link.Core.Protocol;
using GP32.Link.WinUI.Services;
using GP32.Link.Core.Localization;

namespace GP32.Link.WinUI.ViewModels;

public partial class MainViewModel
{
    private const int MaxUiLogLines = 600;
    private UiLogBuffer _uiLog = null!;
    private RotatingLogFile _transferLog = null!;
    private RotatingLogFile _transferDebugLog = null!;
    private bool _logPreviewLoading = true;
    private readonly List<string> _pendingUiLogLines = [];

    private void InitializeLog()
    {
        AppPaths.Default.EnsureCreated();
        _transferLog = new RotatingLogFile(
            AppPaths.Default.TransferLog, LogLimits.TransferLogMaxBytes, LogLimits.TransferLogArchives);
        _transferDebugLog = new RotatingLogFile(
            AppPaths.Default.TransferDebugLog, LogLimits.TransferDebugLogMaxBytes, LogLimits.TransferDebugLogArchives);
        _uiLog = new UiLogBuffer(MaxUiLogLines, int.MaxValue);
        _ = LoadLogPreviewAndInitAsync();
    }

    private async Task LoadLogPreviewAndInitAsync()
    {
        IEnumerable<string> preview = [];
        try
        {
            preview = await Task.Run(() => _transferLog.ReadTail(
                LogLimits.PreviewMaxLines, LogLimits.PreviewMaxBytes));
        }
        catch
        {
        }

        AppendUiLogPreview(preview);

        try
        {
            AppendUiLog(LocalizedStrings.Fmt(UiKeys.Msg_LogInit, AppPaths.Default.TransferLog));
        }
        catch
        {
        }
    }

    internal async Task WriteTransferLineAsync(
        LogCommand command, string path, long bytes, LogOutcome outcome, TimeSpan duration)
    {
        var entry = new TransferLogEntry(DateTimeOffset.Now, command, path, bytes, outcome, duration);
        AppendUiLog(TransferLogFormat.FormatUi(entry));
        if (!await _transferLog.AppendAsync(TransferLogFormat.FormatLine(entry)))
        {
            StatusMessage = LocalizedStrings.Fmt(UiKeys.Msg_TransferLogNotSaved, StatusMessage);
            LogLocalized(UiKeys.Log_FxeLogFileError, AppPaths.Default.TransferLog);
        }
    }

    internal async Task LogUsbCommandAsync(UsbCommandRecord record)
    {
        try
        {
            var writeDebug = UsbDebugLoggingEnabled || record.Diagnostics is not null;
            var entry = new TransferLogEntry(
                DateTimeOffset.Now, record.Command, record.Path, record.Bytes, record.Outcome, record.Duration);
            var line = TransferLogFormat.FormatLine(entry);
            AppendUiLog(TransferLogFormat.FormatUi(entry));
            if (!await _transferLog.AppendAsync(line))
                LogFileError(new IOException(AppPaths.Default.TransferLog));

            if (!writeDebug)
                return;

            if (!await _transferDebugLog.AppendAsync(line))
                LogFileError(new IOException(AppPaths.Default.TransferDebugLog));
            if (record.Diagnostics is not { Count: > 0 } diagnostics)
                return;

            if (!await _transferDebugLog.AppendAsync("debug:"))
                LogFileError(new IOException(AppPaths.Default.TransferDebugLog));
            foreach (var diagnostic in diagnostics)
                if (!await _transferDebugLog.AppendAsync($"  {TransferLogFormat.Escape(diagnostic)}"))
                    LogFileError(new IOException(AppPaths.Default.TransferDebugLog));
            if (!await _transferDebugLog.AppendAsync(string.Empty))
                LogFileError(new IOException(AppPaths.Default.TransferDebugLog));
        }
        catch (Exception ex)
        {
            LogFileError(ex);
        }
    }

    private void LogFileError(Exception exception)
    {
        try
        {
            LogLocalized(UiKeys.Log_FxeLogFileError, exception.Message);
        }
        catch
        {
        }
    }

    private void AppendUiLog(string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss} {message}";
        if (_logPreviewLoading)
        {
            _pendingUiLogLines.Add(line);
            return;
        }

        _uiLog.Append(line);
        LogText = _uiLog.Text;
    }

    private void AppendUiLogPreview(IEnumerable<string> lines)
    {
        _uiLog.AppendRange(lines.Select(TransferLogFormat.MaskForDisplay));
        _uiLog.AppendRange(_pendingUiLogLines);
        _pendingUiLogLines.Clear();
        _logPreviewLoading = false;
        LogText = _uiLog.Text;
    }

    internal void LogLocalized(string key, params object?[] args) =>
        AppendUiLog(LocalizedStrings.Fmt(key, args.Select(a => a is string text ? TransferLogFormat.Escape(text) : a).ToArray()));
}
