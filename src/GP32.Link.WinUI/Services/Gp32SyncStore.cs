using GP32.Link.Core.Protocol;
using GP32.Link.Core.Sync;
using GP32.Link.Core.Logging;

namespace GP32.Link.WinUI.Services;

/// <summary>The SMC as one side of a synchronisation, over the serialised USB session. Paths are relative to <c>gp:\</c>.</summary>
/// <param name="onFile">Called with each file read from or written to the SMC, to learn from what passes through.</param>
internal sealed class Gp32SyncStore(IUsbSession usb, Action<string, byte[]>? onFile = null) : ISyncStore
{
    public bool WriteReplacesExisting => false;

    public async Task<IReadOnlyList<StoreEntry>> ListAsync(string directory, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var listing = await RunAsync(LogCommand.Ls, directory, log: false, async protocol =>
            (await Task.Run(() => protocol.ListDirectory(directory)), 0L));
        if (listing.IsTruncated)
            throw new IncompleteListingException(directory);

        return listing.Entries.Select(e => new StoreEntry(e.Name, e.IsDirectory, e.Size, null)).ToList();
    }

    // Core protocol calls perform blocking USB I/O and run on worker threads; the USB session queue serialises them.
    public async Task<byte[]> ReadAsync(string path, IProgress<long>? bytes)
    {
        var data = await RunAsync(LogCommand.Get, path, log: true, async protocol =>
        {
            using var buffer = new MemoryStream();
            await Task.Run(() => protocol.GetFileAsync(path, buffer, bytes));
            return (buffer.ToArray(), buffer.Length);
        });
        onFile?.Invoke(path, data);
        return data;
    }

    public async Task WriteAsync(string path, byte[] data, IProgress<long>? bytes)
    {
        var (directory, name) = GpPath.SplitRelative(path);
        await RunAsync(LogCommand.Put, path, log: true, async protocol =>
        {
            await Task.Run(() => protocol.PutDataAsync(data, directory, name, bytes));
            return (true, (long)data.Length);
        });
        onFile?.Invoke(path, data);
    }

    public Task DeleteFileAsync(string path) =>
        RunAsync(LogCommand.Rm, path, log: true, async protocol =>
        {
            await Task.Run(() => protocol.RmFile(GpPath.ToWire(path, isDirectory: false)));
            return (true, 0L);
        });

    public Task DeleteDirectoryAsync(string path, bool recursive)
    {
        if (recursive)
            throw new NotSupportedException("The SMC removes only empty folders.");

        return RunAsync(LogCommand.Rmdir, path, log: true, async protocol =>
        {
            await Task.Run(() => protocol.RmDir(path));
            return (true, 0L);
        });
    }

    public Task MakeDirectoryAsync(string path) =>
        RunAsync(LogCommand.Mkdir, path, log: true, async protocol =>
        {
            await Task.Run(() => protocol.MkDir(path));
            return (true, 0L);
        });

    public async Task<long?> GetFreeSpaceAsync() =>
        await RunAsync(LogCommand.Info, "", log: false, async protocol =>
            ((long?)(await Task.Run(protocol.GetInfo)).BytesFree, 0L));

    private Task<T> RunAsync<T>(LogCommand command, string path, bool log, Func<Gp32Protocol, Task<(T, long)>> work) =>
        usb.RunAsync(command, GpPath.ToWire(path, isDirectory: false), log, work);
}
