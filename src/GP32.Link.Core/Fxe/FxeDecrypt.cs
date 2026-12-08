namespace GP32.Link.Core.Fxe;

/// <summary>
/// Decrypts GP32 .fxe executables.
/// Ported from fxecheck() in gp32cmds.c.
/// FXE files start with "fxe " magic. Encryption is a simple XOR with a key
/// stored at offset 0x460, applied to data starting at 0x464+keysize.
/// </summary>
public static class FxeDecrypt
{
    private const int MagicOffset   = 0x000;
    private const int SizeOffset    = 0x45C;
    private const int KeySizeOffset = 0x460;
    private const int KeyOffset     = 0x464;

    /// <summary>
    /// If data is an encrypted FXE, decrypt it and return the payload.
    /// Otherwise return the original data unchanged.
    /// </summary>
    /// <param name="data">Raw file bytes.</param>
    /// <param name="decryptedSize">Size of the decrypted payload.</param>
    /// <returns>Decrypted (or original) payload bytes.</returns>
    public static byte[] Decrypt(byte[] data, out int decryptedSize)
    {
        // Check "fxe " magic
        if (data.Length < 4 ||
            data[0] != (byte)'f' || data[1] != (byte)'x' ||
            data[2] != (byte)'e' || data[3] != (byte)' ')
        {
            decryptedSize = data.Length;
            return data;
        }

        // Read size and key size (little-endian uint32)
        decryptedSize = BitConverter.ToInt32(data, SizeOffset);
        int keySize = BitConverter.ToInt32(data, KeySizeOffset);

        // Un-XOR the key itself
        for (int i = 0; i < keySize; i++)
            data[KeyOffset + i] ^= 0xFF;

        // Decrypt payload: XOR with repeating key
        int payloadStart = KeyOffset + keySize;
        for (int i = 0; i < decryptedSize; i++)
            data[payloadStart + i] ^= data[KeyOffset + (i % keySize)];

        // Return just the payload
        var result = new byte[decryptedSize];
        Array.Copy(data, payloadStart, result, 0, decryptedSize);
        return result;
    }
}
