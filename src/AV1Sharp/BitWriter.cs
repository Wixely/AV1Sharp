namespace AV1Sharp;

internal sealed class BitWriter
{
    private readonly List<byte> bytes = [];
    private int used;

    internal long BitCount => (long)bytes.Count * 8 - ((8 - used) & 7);

    public void Write(uint value, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, 32);
        if (count < 32 && (value >> count) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }

        for (int bit = count - 1; bit >= 0; bit--)
        {
            if (used == 0) bytes.Add(0);
            bytes[^1] |= (byte)(((value >> bit) & 1) << (7 - used));
            used = (used + 1) & 7;
        }
    }

    public byte[] Finish(bool trailingOne)
    {
        if (trailingOne) Write(1, 1);
        while (used != 0) Write(0, 1);
        return [.. bytes];
    }
}
