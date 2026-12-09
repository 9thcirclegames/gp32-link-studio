namespace GP32.Link.Core.Fxe;

/// <summary>Orientation to apply to the final 32x32 canvas, not to the source bitmap.</summary>
public readonly record struct ImageOrientation(int QuarterTurnsClockwise, bool MirrorHorizontal)
{
    public static ImageOrientation FromExif(int orientation) => orientation switch
    {
        2 => new ImageOrientation(0, true),
        3 => new ImageOrientation(2, false),
        4 => new ImageOrientation(2, true),
        5 => new ImageOrientation(1, true),
        6 => new ImageOrientation(1, false),
        7 => new ImageOrientation(3, true),
        8 => new ImageOrientation(3, false),
        _ => new ImageOrientation(0, false)
    };

    public byte[] ApplyToSquareBgra(ReadOnlySpan<byte> bgra, int side)
    {
        var byteLength = (long)side * side * 4;
        if (side <= 0 || byteLength > int.MaxValue || bgra.Length != byteLength)
            throw new ArgumentException("The BGRA data must contain exactly side × side pixels.", nameof(bgra));

        var result = new byte[(int)byteLength];
        var turns = ((QuarterTurnsClockwise % 4) + 4) % 4;
        for (var y = 0; y < side; y++)
        {
            for (var x = 0; x < side; x++)
            {
                var targetX = x;
                var targetY = y;
                for (var turn = 0; turn < turns; turn++)
                {
                    (targetX, targetY) = (side - 1 - targetY, targetX);
                }

                if (MirrorHorizontal)
                    targetX = side - 1 - targetX;

                var sourceOffset = (y * side + x) * 4;
                var targetOffset = (targetY * side + targetX) * 4;
                bgra.Slice(sourceOffset, 4).CopyTo(result.AsSpan(targetOffset, 4));
            }
        }

        return result;
    }
}
