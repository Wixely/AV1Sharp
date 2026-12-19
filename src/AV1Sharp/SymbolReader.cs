using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace AV1Sharp;

internal sealed class SymbolReader
{
    private readonly byte[] data;
    private readonly int length;
    private readonly bool updateCdf;
    private int next = 4;
    private int consumed;
    private int refillAt;
    private int range = 32768;
    private long code;
    internal double EstimatedBitCount => (next - 4L) * 8 + consumed + 15 - Math.Log2(range);

    public SymbolReader(ReadOnlySpan<byte> tile, bool updateCdf = true)
    {
        this.updateCdf = updateCdf;
        length = tile.Length;
        if (length == 0) throw new InvalidDataException("Truncated AV1 tile.");
        refillAt = Math.Min(16, length * 8);
        data = new byte[length + 4];
        tile.CopyTo(data);
        code = BinaryPrimitives.ReadUInt32BigEndian(data);
    }

    // The low 17 bits hold lookahead. The range code starts with 15 bits and
    // can grow to 16 after normalization.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Normalize()
    {
        int bits = 15 - BitOperations.Log2((uint)range);
        range <<= bits;
        code <<= bits;
        consumed += bits;
        if (consumed >= refillAt) Refill();
    }

    private void Refill()
    {
        int remaining = (length - next + 4) * 8;
        if (consumed >= remaining) throw new InvalidDataException("Truncated AV1 tile.");
        consumed -= 16;
        refillAt = Math.Min(16, remaining - 16);
        code |= (uint)BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(next)) << consumed;
        next += 2;
    }

    public int Read(AdaptiveCdf cdf)
    {
        int symbol = Read(cdf.Values);
        if (updateCdf) cdf.Observe(symbol);
        return symbol;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int ReadFour(AdaptiveCdf cdf)
    {
        int[] values = cdf.Values;
        if (values.Length != 4) throw new InvalidDataException("Expected a four-symbol distribution.");
        int current = (int)(code >> 17);
        int start = 0, end = range - SymbolWriter.Boundary(range, values, 0);
        int symbol = 0;
        if (current >= end)
        {
            start = end;
            end = range - SymbolWriter.Boundary(range, values, 1);
            symbol = 1;
            if (current >= end)
            {
                start = end;
                end = range - SymbolWriter.Boundary(range, values, 2);
                symbol = 2;
                if (current >= end)
                {
                    start = end;
                    end = range;
                    symbol = 3;
                }
            }
        }
        code -= (long)start << 17;
        range = end - start;
        Normalize();
        if (updateCdf) cdf.ObserveFour(symbol);
        return symbol;
    }

    public int Read(ReadOnlySpan<int> cumulative)
    {
        int start = 0;
        for (int symbol = 0; symbol < cumulative.Length; symbol++)
        {
            int end = range - SymbolWriter.Boundary(range, cumulative, symbol);
            if ((code >> 17) < end)
            {
                code -= (long)start << 17;
                range = end - start;
                Normalize();
                return symbol;
            }
            start = end;
        }
        throw new InvalidDataException("Invalid range code.");
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int ReadBit()
    {
        int upper = ((range >> 8) << 7) + 4;
        int split = range - upper;
        int bit = (code >> 17) >= split ? 1 : 0;
        code -= (long)(bit * split) << 17;
        range = bit == 0 ? split : upper;
        Normalize();
        return bit;
    }

    public int Literal(int bits)
    {
        int value = 0;
        while (bits-- > 0) value = value * 2 + ReadBit();
        return value;
    }

    internal int NonSymmetric(int count)
    {
        int bits = BitOperations.Log2((uint)count) + 1;
        int shortCodes = (1 << bits) - count;
        int value = Literal(bits - 1);
        return value < shortCodes ? value : (value << 1) - shortCodes + ReadBit();
    }

    public void Finish()
    {
        int stop = (next - 4) * 8 + consumed;
        if ((uint)stop >= (uint)(length * 8))
            throw new InvalidDataException("Invalid tile termination.");
        int index = stop >> 3, mask = 128 >> (stop & 7);
        if ((data[index] & (mask * 2 - 1)) != mask ||
            data.AsSpan(index + 1, length - index - 1).ContainsAnyExcept((byte)0))
            throw new InvalidDataException("Invalid tile termination.");
    }
}
