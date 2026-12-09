using CommunityToolkit.Mvvm.Input;
using GP32.Link.Core.Logging;
using GP32.Link.Core.Protocol;
using GP32.Link.Core.Sync;
using GP32.Link.Core.Ui;
using GP32.Link.WinUI.Services;
using GP32.Link.Core.Localization;

namespace GP32.Link.WinUI.ViewModels;

public partial class MainViewModel
{
    private const string PcDrivesLevelPath = "::drives::";
    private void LoadMockGp32()
    {
        var mock = SyncFolderCheck.RequiredFolders
            .Select(name => (name, isDir: true, size: 0L))
            .Concat(new (string name, bool isDir, long size)[]
            {
                ("MP3", true, 0), ("OGG", true, 0), ("MOVIE", true, 0),
                ("DONKEY~1.7Z", false, 29230), ("TEST", true, 0),
            });
        var items = mock.Select(entry => new FileDisplayItem
            {
                Name = entry.name,
                IsDirectory = entry.isDir,
                Type = entry.isDir ? Services.LocalizedStrings.Instance[UiKeys.Type_Folder] : entry.name[(entry.name.LastIndexOf('.') + 1)..],
                SizeText = entry.isDir ? "" : FormatSize(entry.size),
                FullPath = GpPath.Combine(Gp32CurrentPath, entry.name),
                IconSource = ShellIconProvider.GetForName(entry.name, entry.isDir)
            })
            .ToList();
        items.Sort((a, b) => CompareItems(a, b, GpSortColumn, GpSortAscending));
        Gp32Files.ReplaceAll(items);
        SmcInfoText = Services.LocalizedStrings.Instance[UiKeys.Msg_MockSmc];
    }
    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private Task NavigatePc() => RefreshPcFilesAsync();

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private async Task PcFilesOpen()
    {
        if (SelectedPcFile is null) return;
        if (SelectedPcFile.IsDirectory)
        {
            PcCurrentPath = SelectedPcFile.FullPath;
            await RefreshPcFilesAsync();
        }
    }

    private readonly LatestOperation _pcRefresh = new();

    /// <summary>
    /// Loads the PC panel. Disk enumeration runs on the thread pool; the rows and shell icons
    /// are applied on the UI thread in one list notification.
    /// </summary>
    private async Task RefreshPcFilesAsync()
    {
        var ticket = _pcRefresh.Begin();
        var path = PcCurrentPath;

        try
        {
            if (string.Equals(path, PcDrivesLevelPath, StringComparison.Ordinal))
            {
                var drives = DriveInfo.GetDrives().OrderBy(d => d.Name)
                    .Select(drive => new FileDisplayItem
                    {
                        Name = drive.Name,
                        Type = Services.LocalizedStrings.Instance[UiKeys.Type_Drive],
                        IsDirectory = true,
                        FullPath = drive.RootDirectory.FullName,
                        IconSource = ShellIconProvider.GetForPath(drive.RootDirectory.FullName, true)
                    })
                    .ToList();

                if (!_pcRefresh.IsCurrent(ticket))
                    return;

                drives.Sort((a, b) => CompareItems(a, b, PcSortColumn, PcSortAscending));
                PcFiles.ReplaceAll(drives);
                return;
            }

            if (!Directory.Exists(path))
            {
                if (!_pcRefresh.IsCurrent(ticket))
                    return;

                PcFiles.ReplaceAll([]);
                SelectedPcFile = null;
                StatusMessage = Services.LocalizedStrings.Fmt(UiKeys.Msg_PcPathNotFound, path);
                return;
            }

            var folderType = Services.LocalizedStrings.Instance[UiKeys.Type_Folder];
            var (parent, listing) = await Task.Run(() =>
            {
                var dir = new DirectoryInfo(path);
                var entries = dir.EnumerateDirectories("*", SearchOption.TopDirectoryOnly)
                    .Select(d => new FileDisplayItem
                    {
                        Name = d.Name, Type = folderType, IsDirectory = true, FullPath = d.FullName,
                        Date = d.LastWriteTime,
                        DateText = FormatFileDate(d.LastWriteTime)
                    })
                    .Concat(dir.EnumerateFiles("*", SearchOption.TopDirectoryOnly)
                    .Select(f => new FileDisplayItem
                    {
                        Name = f.Name,
                        Type = f.Extension.ToUpperInvariant().TrimStart('.'),
                        SizeText = FormatSize(f.Length),
                        SizeBytes = f.Length,
                        FullPath = f.FullName,
                        Date = f.LastWriteTime,
                        DateText = FormatFileDate(f.LastWriteTime)
                    }));

                return (dir.Parent?.FullName, PcListing.Take(entries));
            });

            // A newer navigation (another click) superseded this listing: drop it.
            if (!_pcRefresh.IsCurrent(ticket))
                return;

            var parentEntry = parent is not null
                ? new FileDisplayItem
                {
                    Name = "..", Type = folderType, IsDirectory = true, FullPath = parent,
                    IsParentEntry = true,
                    IconSource = ShellIconProvider.GetForPath(parent, true)
                }
                : new FileDisplayItem
                {
                    Name = "..", Type = Services.LocalizedStrings.Instance[UiKeys.Type_Computer], IsDirectory = true,
                    FullPath = PcDrivesLevelPath, IsParentEntry = true,
                    IconSource = ShellIconProvider.GetForName("..", true)
                };
            var items = new List<FileDisplayItem> { parentEntry };

            var directories = listing.Items.Where(item => item.IsDirectory).ToList();
            foreach (var d in directories.Take(PcListing.MaxFoldersWithOwnIcon))
            {
                d.IconSource = ShellIconProvider.GetForPath(d.FullPath, true);
                items.Add(d);
            }

            foreach (var d in directories.Skip(PcListing.MaxFoldersWithOwnIcon))
            {
                d.IconSource = ShellIconProvider.GetForName(d.Name, true);
                items.Add(d);
            }

            foreach (var f in listing.Items.Where(item => !item.IsDirectory))
            {
                f.IconSource = ShellIconProvider.GetForFile(f.FullPath);
                items.Add(f);
            }

            items.Sort((a, b) => CompareItems(a, b, PcSortColumn, PcSortAscending));
            PcFiles.ReplaceAll(items);
            StartPcFxeIconLoad();
            if (listing.IsTruncated)
                StatusMessage = Services.LocalizedStrings.Fmt(UiKeys.Msg_PcListTruncated, path, PcListing.MaxEntries);
        }
        catch (Exception ex)
        {
            if (!_pcRefresh.IsCurrent(ticket))
                return;

            PcFiles.ReplaceAll([]);
            SelectedPcFile = null;
            StatusMessage = ErrorText.Status(ex);
        }
    }
    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private async Task RefreshGp32Async()
    {
        var ticket = _gp32Refresh.Begin();
        Gp32CurrentPath = GpPath.Normalize(Gp32CurrentPath);
        var path = Gp32CurrentPath;

        if (_session.ConnectedGeneration is null)
        {
            LoadMockGp32();
            StatusMessage = Services.LocalizedStrings.Instance[UiKeys.Msg_MockOffline];
            return;
        }

        StatusMessage = Services.LocalizedStrings.Fmt(UiKeys.Msg_ReadingDir, path);
        var outcome = await ExecuteUsbOperationAsync(
            command: LogCommand.Ls,
            path: path,
            startMessage: null,
            work: async protocol =>
            {
                var listing = await Task.Run(() => protocol.ListDirectory(path));
                return new UsbOperationResult<DirListing>(listing, 0);
            },
            isCurrent: () => _gp32Refresh.IsCurrent(ticket));

        if (!_gp32Refresh.IsCurrent(ticket))
            return;

        if (!outcome.Success || outcome.Value is null)
            return;

        UpdateGp32Files(outcome.Value.Entries, path);
        StatusMessage = outcome.Value.IsTruncated
            ? Services.LocalizedStrings.Fmt(UiKeys.Msg_Gp32ListTruncated, path, Gp32Limits.MaxListingEntries)
            : Services.LocalizedStrings.Fmt(UiKeys.Msg_Gp32Items, outcome.Value.Entries.Count, path);
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private Task NavigateGp32Async() => RefreshGp32Async();

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private async Task Gp32FilesOpenAsync()
    {
        if (SelectedGp32File is null) return;
        if (SelectedGp32File.IsDirectory)
        {
            Gp32CurrentPath = SelectedGp32File.FullPath;
            await RefreshGp32Async();
        }
    }
    private void UpdateGp32Files(IReadOnlyCollection<FileEntry> entries, string path)
    {
        var items = new List<FileDisplayItem>();
        if (!GpPath.IsRoot(path))
        {
            items.Add(new FileDisplayItem
            {
                Name = "..",
                Type = Services.LocalizedStrings.Instance[UiKeys.Type_Folder],
                IsDirectory = true,
                IsParentEntry = true,
                FullPath = GpPath.Parent(path),
                IconSource = ShellIconProvider.GetForName("..", true)
            });
        }

        foreach (var e in entries)
        {
            items.Add(new FileDisplayItem
            {
                Name = e.Name,
                Type = e.IsDirectory ? Services.LocalizedStrings.Instance[UiKeys.Type_Folder] : Services.LocalizedStrings.Instance[UiKeys.Type_File],
                SizeText = e.IsDirectory ? "" : FormatSize(e.Size),
                SizeBytes = e.Size,
                IsDirectory = e.IsDirectory,
                FullPath = GpPath.Combine(path, e.Name),
                IconSource = ShellIconProvider.GetForName(e.Name, e.IsDirectory)
            });
        }

        items.Sort((a, b) => CompareItems(a, b, GpSortColumn, GpSortAscending));
        Gp32Files.ReplaceAll(items);
        ApplyCachedGp32Icons();
    }
    public static string FormatSize(long bytes) => UiFormat.Size(bytes, Services.LocalizedStrings.Instance.Culture);
}
