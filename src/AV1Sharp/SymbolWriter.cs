using System.Numerics;

namespace AV1Sharp;

internal sealed class SymbolWriter
{
    private const int FullBoundary = 0x7fff;
    private int lower;
    private int deferred;
    private int range = 32768;
    private int retainedBits = 15;
    private readonly BitWriter output = new();
    private List<int>? symbols;

    internal double EstimatedBitCount => output.BitCount + deferred + retainedBits - Math.Log2(range);

    public void Write(int symbol, AdaptiveCdf cdf)
    {
        Write(symbol, cdf.Values);
        cdf.Observe(symbol);
    }

    public void Write(int symbol, ReadOnlySpan<int> cumulative)
    {
        if ((uint)symbol >= (uint)cumulative.Length) throw new ArgumentOutOfRangeException(nameof(symbol));
        int upper = symbol == 0 ? range : Boundary(range, cumulative, symbol - 1);
        int bottom = Boundary(range, cumulative, symbol);
        if (symbols is not null)
        {
            int topCode = symbol == 0 ? FullBoundary : BoundaryCode(cumulative, symbol - 1);
            symbols.Add((topCode << 15) | BoundaryCode(cumulative, symbol));
        }
        WriteInterval(upper, bottom);
    }

    private void WriteInterval(int upper, int bottom)
    {
        lower += range - upper;
        range = upper - bottom;
        int bits = 15 - BitOperations.Log2((uint)range);
        lower <<= bits;
        range <<= bits;
        retainedBits += bits;
        int shared = retainedBits - (int)uint.Log2((uint)(lower ^ (lower + range - 1))) - 1;
        if (shared > 0)
        {
            retainedBits -= shared;
            EmitPrefix(lower >> retainedBits, shared);
            lower &= (1 << retainedBits) - 1;
        }

        // The remaining interval straddles the midpoint and is narrower than
        // 2^16. Bits between the leading bit and the low 16 will all be its
        // complement. Defer those bits until the leading bit is known.
        if (retainedBits > 17)
        {
            deferred = checked(deferred + (retainedBits - 17));
            lower -= (1 << (retainedBits - 1)) - 65536;
            retainedBits = 17;
        }
    }

    private void EmitPrefix(int prefix, int count)
    {
        if (deferred != 0)
        {
            count--;
            uint first = (uint)(prefix >> count);
            output.Write(first, 1);
            for (; deferred > 0; deferred--) output.Write(first ^ 1, 1);
            prefix &= (1 << count) - 1;
        }
        output.Write((uint)prefix, count);
    }

    internal static int Boundary(int currentRange, ReadOnlySpan<int> cumulative, int index) =>
        (((currentRange >> 8) * ((32768 - cumulative[index]) >> 6)) >> 1) + 4 * (cumulative.Length - index - 1);

    private static int BoundaryCode(ReadOnlySpan<int> cumulative, int index) =>
        (((32768 - cumulative[index]) >> 6) << 5) | (cumulative.Length - index - 1);

    private int ReplayBoundary(int code) => code == FullBoundary ? range :
        (((range >> 8) * (code >> 5)) >> 1) + 4 * (code & 31);

    internal void RecordSymbols() => symbols = new();

    internal void RecordLiteral(int index, int bits)
    {
        symbols!.Add(~(index << 1));
        for (int bit = 0; bit < bits; bit++) WriteInterval(range, Boundary(range, [16384, 32768], 0));
    }

    internal void RecordRestoration(int index) => symbols!.Add(~((index << 1) | 1));

    internal byte[] FinishRecorded(ReadOnlySpan<byte> values, int bits, Action<SymbolWriter, int>? restoration = null)
    {
        var result = new SymbolWriter();
        foreach (int symbol in symbols!)
        {
            if (symbol >= 0)
                result.WriteInterval(result.ReplayBoundary(symbol >> 15), result.ReplayBoundary(symbol & FullBoundary));
            else
            {
                int marker = ~symbol;
                if ((marker & 1) == 0) result.Literal(values[marker >> 1], bits);
                else restoration!(result, marker >> 1);
            }
        }
        return result.Finish();
    }

    public void Literal(uint value, int count)
    {
        for (int bit = count - 1; bit >= 0; bit--) Write((int)((value >> bit) & 1), [16384, 32768]);
    }

    public void Uniform(int value, int count)
    {
        int bits = BitOperations.Log2((uint)count) + 1;
        int shortCount = (1 << bits) - count;
        if (value < shortCount) Literal((uint)value, bits - 1);
        else
        {
            int extended = value + shortCount;
            Literal((uint)(extended >> 1), bits - 1);
            Literal((uint)(extended & 1), 1);
        }
    }

    public byte[] Finish()
    {
        // Choose a point inside the final interval whose suffix is the required trailing one followed by zeros.
        int point = ((lower + 16383) >> 15 << 15) + 16384;
        if (point < lower || point >= lower + range) throw new InvalidOperationException("No terminating code point.");
        EmitPrefix(point >> 14, retainedBits - 14);
        return output.Finish(trailingOne: false);
    }
}
