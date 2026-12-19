using static AV1Sharp.AvifDecoder;

namespace AV1Sharp;

internal ref struct Av1TileGroup
{
    private readonly Av1TileLayout layout;
    private ReadOnlySpan<byte> data;
    private readonly int end;
    private int next;

    internal Av1TileGroup(ReadOnlySpan<byte> payload, Av1TileLayout layout, int expected)
    {
        this.layout = layout;
        end = layout.Count - 1;
        if (layout.Count > 1)
        {
            var bits = new Bits(payload);
            if (bits.Flag())
            {
                next = bits.Take(layout.IndexBits);
                end = bits.Take(layout.IndexBits);
            }
            data = bits.Tile();
        }
        else data = payload;
        Require(next == expected && end >= next && end < layout.Count);
    }

    internal bool MoveNext(out int index, out ReadOnlySpan<byte> tile)
    {
        index = next;
        tile = default;
        if (next > end) return false;
        int length = data.Length;
        if (next < end)
        {
            Require(data.Length >= layout.SizeBytes);
            uint sizeMinusOne = 0;
            for (int i = 0; i < layout.SizeBytes; i++) sizeMinusOne |= (uint)data[i] << (8 * i);
            data = data[layout.SizeBytes..];
            Require(sizeMinusOne < data.Length);
            length = (int)sizeMinusOne + 1;
        }
        Require(length != 0);
        tile = data[..length];
        data = data[length..];
        next++;
        return true;
    }
}
