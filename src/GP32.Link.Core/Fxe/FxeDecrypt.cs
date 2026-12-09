namespace GP32.Link.Core.Fxe;

/// <summary>
/// Decrypts GP32 .fxe executables.
/// Ported from fxecheck() in gp32cmds.c.
/// FXE files start with "fxe " magic. The stored key and payload use XOR encryption.
/// </summary>
public static class FxeDecrypt
{
    /// <summary>
    /// If data is an encrypted FXE, decrypt it and return the payload.
    /// Otherwise return the original data unchanged.
    /// </summary>
    /// <param name="data">Raw file bytes.</param>
    /// <param name="decryptedSize">Size of the decrypted payload.</param>
    /// <returns>Decrypted (or original) payload bytes.</returns>
    public static byte[] Decrypt(byte[] data, out int decryptedSize)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!FxeHeader.HasSignature(data))
        {
            decryptedSize = data.Length;
            return data;
        }

        var header = FxeHeader.Parse(data);
        var problem = header.CheckSizes(data.LongLength);
        if (problem != FxeProblem.None)
            throw new FxeException(problem, "FXE key or payload sizes are invalid.");

        decryptedSize = header.PayloadSize;
        var keySize = header.KeySize;
        var working = (byte[])data.Clone();
        var keyOffset = FxeLayout.HeaderSize;
        var payloadOffset = keyOffset + keySize;

        for (var i = 0; i < keySize; i++)
            working[keyOffset + i] ^= FxeLayout.KeyMask;

        for (var i = 0; i < decryptedSize; i++)
            working[payloadOffset + i] ^= working[keyOffset + (i % keySize)];

        // Return just the payload
        var result = new byte[decryptedSize];
        Array.Copy(working, payloadOffset, result, 0, decryptedSize);
        return result;
    }
}
