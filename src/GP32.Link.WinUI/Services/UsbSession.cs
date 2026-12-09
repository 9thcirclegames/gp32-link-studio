using GP32.Link.Core.Protocol;
using GP32.Link.Core.Logging;

namespace GP32.Link.WinUI.Services;

/// <summary>One serialised, logged USB command.</summary>
internal interface IUsbSession
{
    /// <param name="log">False for housekeeping commands (listings, capacity) that would only add noise to the log.</param>
    Task<T> RunAsync<T>(LogCommand command, string path, bool log, Func<Gp32Protocol, Task<(T Value, long Bytes)>> work);
}
