using System.Numerics;

namespace AV1Sharp;

internal sealed class IntraPaletteReader(int rows, int columns, int bitDepth = 8)
{
    private readonly int[]?[] previousLuma = new int[]?[rows * columns];
    private readonly int[]?[] previousChroma = new int[]?[rows * columns];
    private readonly AdaptiveCdf[] lumaMode = MakeCdfs(PaletteTables.LumaMode, 3);
    private readonly AdaptiveCdf[] chromaMode = MakeCdfs(PaletteTables.ChromaMode, 3);
    private readonly AdaptiveCdf[] lumaSize = MakeCdfs(PaletteTables.LumaSize, 8);
    private readonly AdaptiveCdf[] chromaSize = MakeCdfs(PaletteTables.ChromaSize, 8);
    private readonly AdaptiveCdf[][] lumaTokens = MakeTokenCdfs([PaletteTables.LumaColor2, PaletteTables.LumaColor3,
        PaletteTables.LumaColor4, PaletteTables.LumaColor5, PaletteTables.LumaColor6, PaletteTables.LumaColor7, PaletteTables.LumaColor8]);
    private readonly AdaptiveCdf[][] chromaTokens = MakeTokenCdfs([PaletteTables.ChromaColor2, PaletteTables.ChromaColor3,
        PaletteTables.ChromaColor4, PaletteTables.ChromaColor5, PaletteTables.ChromaColor6, PaletteTables.ChromaColor7, PaletteTables.ChromaColor8]);

    internal readonly record struct Colors(int[]? Y, int[]? U, int[]? V);

    internal void TransferCdfs(Av1FrameCdfs state, bool save)
    {
        state.Transfer(nameof(lumaMode), save, lumaMode);
        state.Transfer(nameof(chromaMode), save, chromaMode);
        state.Transfer(nameof(lumaSize), save, lumaSize);
        state.Transfer(nameof(chromaSize), save, chromaSize);
        state.Transfer(nameof(lumaTokens), save, lumaTokens);
        state.Transfer(nameof(chromaTokens), save, chromaTokens);
    }

    internal readonly record struct Palette(int[]? Entries, int[]? Map, int X, int Y, int Width)
    {
        internal bool Available => Entries is not null;

        internal void Predict(int x, int y, Av1TransformSize size, Span<int> output)
        {
            for (int row = 0; row < size.Height; row++)
                for (int col = 0; col < size.Width; col++)
                    output[row * size.Width + col] = Entries![Map![(y - Y + row) * Width + x - X + col]];
        }
    }

    internal Colors ReadColors(SymbolReader reader, int x, int y, int unitsX, int unitsY, bool lumaDc, bool chromaDc)
    {
        int context = BitOperations.Log2((uint)(unitsX * unitsY)) - 2;
        var (aboveY, leftY) = Neighbors(previousLuma, x, y);
        int neighbors = (y > 0 && previousLuma[(y - 1) * columns + x] is not null ? 1 : 0) + (leftY is null ? 0 : 1);
        bool hasLuma = lumaDc && reader.Read(lumaMode[context * 3 + neighbors]) != 0;
        var luma = hasLuma ? ReadSorted(reader, reader.Read(lumaSize[context]) + 2, aboveY, leftY, step: 1, bitDepth) : null;
        bool hasChroma = chromaDc && reader.Read(chromaMode[hasLuma ? 1 : 0]) != 0;
        int[]? u = null, v = null;
        if (hasChroma)
        {
            var (above, left) = Neighbors(previousChroma, x, y);
            int amount = reader.Read(chromaSize[context]) + 2;
            u = ReadSorted(reader, amount, above, left, step: 0, bitDepth);
            v = ReadUnsorted(reader, amount, bitDepth);
        }
        int length = Math.Min(unitsX, columns - x);
        for (int row = y; row < Math.Min(rows, y + unitsY); row++)
        {
            if (luma is not null) previousLuma.AsSpan(row * columns + x, length).Fill(luma);
            if (u is not null) previousChroma.AsSpan(row * columns + x, length).Fill(u);
        }
        return new(luma, u, v);
    }

    internal int[]? ReadMap(SymbolReader reader, int[]? entries, int width, int height, int visibleWidth, int visibleHeight, bool chroma)
    {
        if (entries is null) return null;
        int colors = entries.Length;
        var cdfs = (chroma ? chromaTokens : lumaTokens)[colors - 2];
        var map = new int[width * height];
        map[0] = reader.NonSymmetric(colors);
        Span<int> order = stackalloc int[8];
        for (int diagonal = 1; diagonal < visibleWidth + visibleHeight - 1; diagonal++)
            for (int x = Math.Min(diagonal, visibleWidth - 1); x >= Math.Max(0, diagonal - visibleHeight + 1); x--)
            {
                int y = diagonal - x;
                int context = PaletteTile.ColorContext(map, width, x, y, order[..colors]);
                map[y * width + x] = order[reader.Read(cdfs[context])];
            }
        for (int y = 0; y < visibleHeight; y++)
            map.AsSpan(y * width + visibleWidth, width - visibleWidth).Fill(map[y * width + visibleWidth - 1]);
        for (int y = visibleHeight; y < height; y++)
            map.AsSpan((visibleHeight - 1) * width, width).CopyTo(map.AsSpan(y * width, width));
        return map;
    }

    private (int[]? Above, int[]? Left) Neighbors(int[]?[] previous, int x, int y) =>
        (y % 16 != 0 ? previous[(y - 1) * columns + x] : null, x > 0 ? previous[y * columns + x - 1] : null);

    internal static int[] ReadSorted(SymbolReader reader, int count, int[]? above, int[]? left, int step, int bitDepth = 8)
    {
        Span<int> cache = stackalloc int[16];
        int cached = 0;
        int i = 0, j = 0;
        while (i < (above?.Length ?? 0) || j < (left?.Length ?? 0))
        {
            int next = j == (left?.Length ?? 0) || (i < (above?.Length ?? 0) && above![i] < left![j]) ? above![i++] : left![j++];
            if (cached == 0 || cache[cached - 1] != next) cache[cached++] = next;
        }
        var result = new int[count];
        int at = 0;
        for (int c = 0; c < cached && at < result.Length; c++)
            if (reader.ReadBit() != 0) result[at++] = cache[c];
        if (at < result.Length) result[at++] = reader.Literal(bitDepth);
        if (at < result.Length)
        {
            int bits = bitDepth - 3 + reader.Literal(2), rangeLimit = 1 << bitDepth;
            for (; at < result.Length; at++)
            {
                result[at] = Math.Min(rangeLimit - 1, result[at - 1] + step + reader.Literal(bits));
                int range = rangeLimit - result[at] - step;
                bits = Math.Min(bits, range <= 1 ? 0 : BitOperations.Log2((uint)(range - 1)) + 1);
            }
        }
        Array.Sort(result);
        return result;
    }

    private static int[] ReadUnsorted(SymbolReader reader, int count, int bitDepth)
    {
        var colors = new int[count];
        if (reader.ReadBit() == 0)
        {
            for (int i = 0; i < count; i++) colors[i] = reader.Literal(bitDepth);
            return colors;
        }
        int bits = bitDepth - 4 + reader.Literal(2), mask = (1 << bitDepth) - 1;
        colors[0] = reader.Literal(bitDepth);
        for (int i = 1; i < count; i++)
        {
            int delta = reader.Literal(bits);
            if (delta != 0 && reader.ReadBit() != 0) delta = -delta;
            colors[i] = (colors[i - 1] + delta) & mask;
        }
        return colors;
    }

    private static AdaptiveCdf[][] MakeTokenCdfs(int[][] tables) =>
        tables.Select((table, i) => MakeCdfs(table, i + 3)).ToArray();

    private static AdaptiveCdf[] MakeCdfs(int[] table, int stride)
    {
        var cdfs = new AdaptiveCdf[table.Length / stride];
        for (int i = 0; i < cdfs.Length; i++) cdfs[i] = new(table.AsSpan(i * stride, stride - 1).ToArray());
        return cdfs;
    }
}
