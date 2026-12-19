using System.Numerics;
using static AV1Sharp.AvifDecoder;

namespace AV1Sharp;

internal sealed class Av1TileLayout(int[] columns, int[] rows, int tileIndexBits, int tileSizeBytes, int contextUpdateTile,
    bool explicitSpacing = false)
{
    private const int MaximumColumns = 64;
    private const int MaximumRows = 64;
    private const int MaximumTileWidth = 4096;
    private const int MaximumTileArea = 4096 * 2304;

    internal int Count => (columns.Length - 1) * (rows.Length - 1);
    internal int Columns => columns.Length - 1;
    internal bool ExplicitSpacing => explicitSpacing;
    internal int IndexBits { get; } = tileIndexBits;
    internal int SizeBytes { get; } = tileSizeBytes;
    internal int ContextUpdateTile { get; } = contextUpdateTile;

    internal (int X, int Y, int Width, int Height) Bounds(int index)
    {
        int col = index % (columns.Length - 1), row = index / (columns.Length - 1);
        return (columns[col], rows[row], columns[col + 1] - columns[col], rows[row + 1] - rows[row]);
    }

    internal static Av1TileLayout Uniform(int width, int height, int columnLog2, int rowLog2)
    {
        int cols = (width + 63) / 64, rows = (height + 63) / 64;
        int minimumColumns = MinimumLog2(MaximumTileWidth / 64, cols);
        int minimumTiles = Math.Max(minimumColumns, MinimumLog2(MaximumTileArea / (64 * 64), cols * rows));
        if (columnLog2 < minimumColumns || columnLog2 > Math.Min(2, CeilLog2(cols)))
            throw new ArgumentOutOfRangeException(nameof(columnLog2));
        if (rowLog2 < Math.Max(0, minimumTiles - columnLog2) || rowLog2 > Math.Min(2, CeilLog2(rows)))
            throw new ArgumentOutOfRangeException(nameof(rowLog2));
        if (DivideUp(cols, 1 << columnLog2) * DivideUp(rows, 1 << rowLog2) > MaximumTileArea / (64 * 64))
            throw new ArgumentException("The tile layout exceeds the maximum tile area.");
        return new(UniformStarts(cols, columnLog2, 64, width), UniformStarts(rows, rowLog2, 64, height),
            columnLog2 + rowLog2, 0, 0);
    }

    internal static Av1TileLayout NonUniform(int width, int height, int[] columnWidths, int[] rowHeights)
    {
        int cols = DivideUp(width, 64), rows = DivideUp(height, 64);
        int maxTileWidth = MaximumTileWidth / 64;
        int minTiles = Math.Max(MinimumLog2(maxTileWidth, cols), MinimumLog2(MaximumTileArea / (64 * 64), cols * rows));
        int allowedArea = minTiles == 0 ? cols * rows : (cols * rows) >> (minTiles + 1);
        int[] columnStarts = Starts(columnWidths, cols, maxTileWidth, width);
        int[] rowStarts = Starts(rowHeights, rows, Math.Max(1, allowedArea / columnWidths.Max()), height);
        return new(columnStarts, rowStarts, CeilLog2(columnWidths.Length) + CeilLog2(rowHeights.Length), 0, 0,
            explicitSpacing: true);

        static int[] Starts(int[] spacing, int units, int limit, int pixels)
        {
            var starts = new int[spacing.Length + 1];
            int position = 0;
            for (int i = 0; i < spacing.Length; i++)
            {
                if (spacing[i] < 1 || spacing[i] > limit || spacing[i] > units - position)
                    throw new ArgumentException("Tile spacing exceeds the allowed extent.", nameof(spacing));
                position += spacing[i];
                starts[i + 1] = Math.Min(pixels, position * 64);
            }
            if (position != units)
                throw new ArgumentException("Tile spacing must cover the whole frame.", nameof(spacing));
            return starts;
        }
    }

    internal void WriteExplicit(BitWriter header, int sizeBytes)
    {
        int cols = DivideUp(columns[^1], 64), rowCount = DivideUp(rows[^1], 64);
        int maxTileWidth = MaximumTileWidth / 64;
        int minTiles = Math.Max(MinimumLog2(maxTileWidth, cols), MinimumLog2(MaximumTileArea / (64 * 64), cols * rowCount));
        int allowedArea = minTiles == 0 ? cols * rowCount : (cols * rowCount) >> (minTiles + 1);
        header.Write(0, 1);
        int widest = WriteAxis(columns, cols, maxTileWidth);
        WriteAxis(rows, rowCount, Math.Max(1, allowedArea / widest));
        if (IndexBits != 0)
        {
            header.Write(0, IndexBits);
            header.Write((uint)(sizeBytes - 1), 2);
        }

        int WriteAxis(int[] starts, int extent, int limit)
        {
            int widest = 0;
            for (int i = 0; i + 1 < starts.Length; i++)
            {
                int start = starts[i] / 64;
                int length = DivideUp(starts[i + 1] - starts[i], 64);
                int count = Math.Min(extent - start, limit);
                int bits = CeilLog2(count);
                int shortCodes = (1 << bits) - count;
                int value = length - 1;
                if (value < shortCodes) header.Write((uint)value, bits - 1);
                else header.Write((uint)(value + shortCodes), bits);
                widest = Math.Max(widest, length);
            }
            return widest;
        }
    }

    internal static void WriteUniform(BitWriter header, int width, int height, int columnLog2, int rowLog2, int sizeBytes)
    {
        int cols = (width + 63) / 64, rows = (height + 63) / 64;
        int minimumColumns = MinimumLog2(MaximumTileWidth / 64, cols);
        int minimumTiles = Math.Max(minimumColumns, MinimumLog2(MaximumTileArea / (64 * 64), cols * rows));
        header.Write(1, 1);
        WriteAxis(minimumColumns, CeilLog2(Math.Min(cols, MaximumColumns)), columnLog2);
        WriteAxis(Math.Max(0, minimumTiles - columnLog2), CeilLog2(Math.Min(rows, MaximumRows)), rowLog2);
        if (columnLog2 + rowLog2 > 0)
        {
            header.Write(0, columnLog2 + rowLog2);
            header.Write((uint)(sizeBytes - 1), 2);
        }

        void WriteAxis(int minimum, int maximum, int count)
        {
            for (int i = minimum; i < count; i++) header.Write(1, 1);
            if (count < maximum) header.Write(0, 1);
        }
    }

    internal static Av1TileLayout Read(ref Bits bits, int width, int height, bool largeSuperblocks)
    {
        int unit = largeSuperblocks ? 128 : 64;
        int cols = (width + unit - 1) / unit, rows = (height + unit - 1) / unit;
        int maxTileWidth = MaximumTileWidth / unit, maxArea = MaximumTileArea / (unit * unit);
        int minColumnBits = MinimumLog2(maxTileWidth, cols);
        int minTileBits = Math.Max(minColumnBits, MinimumLog2(maxArea, cols * rows));
        int[] columnStarts, rowStarts;
        int columnBits, rowBits;
        bool uniform = bits.Flag();
        if (uniform)
        {
            columnBits = ReadLog2(ref bits, minColumnBits, CeilLog2(Math.Min(cols, MaximumColumns)));
            rowBits = ReadLog2(ref bits, Math.Max(0, minTileBits - columnBits), CeilLog2(Math.Min(rows, MaximumRows)));
            Require(DivideUp(cols, 1 << columnBits) * DivideUp(rows, 1 << rowBits) <= maxArea);
            columnStarts = UniformStarts(cols, columnBits, unit, width);
            rowStarts = UniformStarts(rows, rowBits, unit, height);
        }
        else
        {
            columnStarts = ReadStarts(ref bits, cols, unit, width, maxTileWidth, MaximumColumns);
            int widest = 0;
            for (int i = 1; i < columnStarts.Length; i++)
                widest = Math.Max(widest, (columnStarts[i] - columnStarts[i - 1] + unit - 1) / unit);
            int allowedArea = minTileBits == 0 ? cols * rows : (cols * rows) >> (minTileBits + 1);
            rowStarts = ReadStarts(ref bits, rows, unit, height, Math.Max(allowedArea / widest, 1), MaximumRows);
            columnBits = CeilLog2(columnStarts.Length - 1);
            rowBits = CeilLog2(rowStarts.Length - 1);
        }
        int indexBits = columnBits + rowBits, sizeBytes = 0, contextUpdateTile = 0;
        if (indexBits != 0)
        {
            contextUpdateTile = bits.Take(indexBits);
            Require(contextUpdateTile < (columnStarts.Length - 1) * (rowStarts.Length - 1));
            sizeBytes = bits.Take(2) + 1;
        }
        return new(columnStarts, rowStarts, indexBits, sizeBytes, contextUpdateTile, explicitSpacing: !uniform);
    }

    private static int CeilLog2(int value) => value <= 1 ? 0 : BitOperations.Log2((uint)(value - 1)) + 1;

    private static int DivideUp(int value, int divisor) => (value + divisor - 1) / divisor;

    private static int MinimumLog2(int tileLimit, int units) => CeilLog2(DivideUp(units, tileLimit));

    private static int ReadLog2(ref Bits bits, int minimum, int maximum)
    {
        int count = minimum;
        Require(count <= maximum);
        while (count < maximum && bits.Flag()) count++;
        return count;
    }

    private static int[] UniformStarts(int units, int countLog2, int unitSize, int pixels)
    {
        int spacing = (units + (1 << countLog2) - 1) >> countLog2;
        var starts = new int[(units + spacing - 1) / spacing + 1];
        for (int i = 1; i < starts.Length - 1; i++) starts[i] = i * spacing * unitSize;
        starts[^1] = pixels;
        return starts;
    }

    private static int[] ReadStarts(ref Bits bits, int units, int unitSize, int pixels, int maxSize, int maxCount)
    {
        var starts = new List<int>();
        for (int i = 0; i < units;)
        {
            Require(starts.Count < maxCount);
            starts.Add(i * unitSize);
            i += bits.NonSymmetric(Math.Min(units - i, maxSize)) + 1;
        }
        starts.Add(pixels);
        return starts.ToArray();
    }
}
