using System.Buffers.Binary;

namespace GP32.Link.Core.Fxe;

public static class ImageHeader
{
    private static readonly byte[] PngSignature = [137, 80, 78, 71, 13, 10, 26, 10];

    public static bool TryReadSize(ReadOnlySpan<byte> data, out int width, out int height)
    {
        width = 0;
        height = 0;

        if (data.Length >= 24 && data[..8].SequenceEqual(PngSignature) && data.Slice(12, 4).SequenceEqual("IHDR"u8))
        {
            var pngWidth = BinaryPrimitives.ReadUInt32BigEndian(data[16..]);
            var pngHeight = BinaryPrimitives.ReadUInt32BigEndian(data[20..]);
            if (pngWidth > int.MaxValue || pngHeight > int.MaxValue)
                return false;

            width = (int)pngWidth;
            height = (int)pngHeight;
            return true;
        }

        if (data.Length >= 10 && IsGif(data[..6]))
        {
            width = BinaryPrimitives.ReadUInt16LittleEndian(data[6..]);
            height = BinaryPrimitives.ReadUInt16LittleEndian(data[8..]);
            return true;
        }

        if (data.Length >= 2 && data[0] == (byte)'B' && data[1] == (byte)'M')
            return TryReadBmpSize(data, out width, out height);

        if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xD8)
            return TryReadJpegSize(data, out width, out height);

        return false;
    }

    private static bool IsGif(ReadOnlySpan<byte> header) =>
        header.SequenceEqual("GIF87a"u8) || header.SequenceEqual("GIF89a"u8);

    private static bool TryReadBmpSize(ReadOnlySpan<byte> data, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (data.Length < 18)
            return false;

        var dibSize = BinaryPrimitives.ReadUInt32LittleEndian(data[14..]);
        if (dibSize == 12)
        {
            if (data.Length < 22)
                return false;

            width = BinaryPrimitives.ReadUInt16LittleEndian(data[18..]);
            height = BinaryPrimitives.ReadUInt16LittleEndian(data[20..]);
            return true;
        }

        if (data.Length < 26)
            return false;

        width = BinaryPrimitives.ReadInt32LittleEndian(data[18..]);
        var bmpHeight = BinaryPrimitives.ReadInt32LittleEndian(data[22..]);
        if (bmpHeight == int.MinValue)
        {
            width = 0;
            return false;
        }

        height = Math.Abs(bmpHeight);
        return true;
    }

    private static bool TryReadJpegSize(ReadOnlySpan<byte> data, out int width, out int height)
    {
        width = 0;
        height = 0;
        var position = 2;

        while (position < data.Length)
        {
            if (data[position] != 0xFF)
                return false;

            while (position < data.Length && data[position] == 0xFF)
                position++;
            if (position == data.Length)
                return false;

            var marker = data[position++];
            if (marker == 0x00)
                return false;
            if (marker is 0xD9 or 0xDA)
                return false;
            if (marker == 0x01 || marker is >= 0xD0 and <= 0xD8)
                continue;

            if (data.Length - position < 2)
                return false;

            var segmentLength = BinaryPrimitives.ReadUInt16BigEndian(data[position..]);
            if (segmentLength < 2 || segmentLength > data.Length - position)
                return false;

            if (IsStartOfFrame(marker))
            {
                if (segmentLength < 7)
                    return false;

                height = BinaryPrimitives.ReadUInt16BigEndian(data[(position + 3)..]);
                width = BinaryPrimitives.ReadUInt16BigEndian(data[(position + 5)..]);
                return true;
            }

            position += segmentLength;
        }

        return false;
    }

    private static bool IsStartOfFrame(byte marker) =>
        marker is >= 0xC0 and <= 0xCF && marker is not (0xC4 or 0xC8 or 0xCC);
}
