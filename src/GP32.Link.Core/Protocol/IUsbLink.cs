namespace GP32.Link.Core.Protocol;

public interface IUsbLink : IUsbTransport, IDisposable
{
    void Connect();
    bool VerboseHexDump { get; set; }
    long DiagCount { get; }
    IReadOnlyList<string> DiagSince(long start);
}
