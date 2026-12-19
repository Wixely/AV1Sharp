using System.Numerics;

namespace AV1Sharp;

internal sealed class VideoCdef
{
    internal static readonly int[] EncoderStrengths = [0, 2, 4, 6, 8, 10, 12, 15];
    private const byte Unsignalled = byte.MaxValue;
    private readonly int columns;
    private readonly int bits;
    private readonly int[] strengths;
    private readonly byte[] indices;

    internal VideoCdef(int width, int height, int[] strengths)
    {
        columns = (width + 63) / 64;
        this.strengths = strengths;
        bits = BitOperations.Log2((uint)strengths.Length);
        indices = new byte[columns * ((height + 63) / 64)];
        Array.Fill(indices, Unsignalled);
    }

    internal void Transfer(SymbolReader? reader, SymbolWriter writer, int x, int y, bool skipped)
    {
        if (skipped) return;
        int index = (y / 8) * columns + x / 8;
        if (indices[index] != Unsignalled) return;
        if (reader is null)
        {
            indices[index] = 0;
            writer.RecordLiteral(index, bits);
        }
        else indices[index] = (byte)reader.Literal(bits);
    }

    internal void Select(ReadOnlySpan<byte> source, int[] luma, int width, int height, int[,] skips)
    {
        for (int i = 0; i < indices.Length; i++)
        {
            if (indices[i] == Unsignalled) continue;
            int x = i % columns * 64, y = i / columns * 64;
            indices[i] = (byte)LoopFilters.ChooseCdefIndex(source, luma, width, height, skips, strengths,
                x, y, Math.Min(x + 64, width), Math.Min(y + 64, height));
        }
    }

    internal byte[] StrengthMap()
    {
        var result = new byte[indices.Length];
        for (int i = 0; i < result.Length; i++)
            if (indices[i] != Unsignalled) result[i] = (byte)strengths[indices[i]];
        return result;
    }

    internal byte[] Finish(SymbolWriter writer, Action<SymbolWriter, int>? restoration = null) =>
        writer.FinishRecorded(indices, bits, restoration);
}
