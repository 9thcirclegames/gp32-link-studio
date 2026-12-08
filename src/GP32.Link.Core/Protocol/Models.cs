namespace GP32.Link.Core.Protocol;

/// <summary>SMC (SmartMedia Card) capacity and usage info.</summary>
public record SmcInfo(uint Capacity, uint BytesUsed, uint BytesFree);

/// <summary>A single entry in a GP32 directory listing.</summary>
public record FileEntry(bool IsDirectory, string Name, uint Size);

/// <summary>GP32 device IDs (PDUID, SMCID, user, pass).</summary>
public record Gp32Ids(string PduId, string SmcId, string User, string Pass);
