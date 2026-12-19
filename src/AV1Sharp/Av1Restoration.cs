using System.Numerics;

namespace AV1Sharp;

internal sealed partial class Av1Restoration
{
    private enum Type : byte { None, Wiener, SelfGuided, Switchable }

    private readonly record struct Unit(Type Type, int[]? Wiener, int Set, int FirstWeight, int SourceWeight);
    private readonly record struct Plane(Type Type, int Width, int Height, int SubX, int SubY, int UnitSize, Unit[,] Units);
    private readonly Plane[] planes;
    private readonly int bitDepth;

    private static ReadOnlySpan<byte> RadiusTwoStrength => [12, 15, 18, 21, 24, 29, 36, 45, 56, 68, 0, 0, 0, 0, 30, 75];
    private static ReadOnlySpan<byte> RadiusOneStrength => [4, 6, 8, 9, 10, 11, 12, 13, 14, 15, 5, 8, 11, 14, 0, 0];

    private readonly int superResolutionDenominator;

    private Av1Restoration(Plane[] planes, int bitDepth, int superResolutionDenominator)
    {
        this.planes = planes;
        this.bitDepth = bitDepth;
        this.superResolutionDenominator = superResolutionDenominator;
    }

    internal static Av1Restoration? Read(ref AvifDecoder.Bits bits, Av1SequenceHeader sequence, int width, int height, int superResolutionDenominator)
    {
        int count = sequence.Color.Monochrome ? 1 : 3;
        Span<Type> types = stackalloc Type[count];
        ReadOnlySpan<Type> order = [Type.None, Type.Switchable, Type.Wiener, Type.SelfGuided];
        bool active = false, chroma = false;
        for (int i = 0; i < count; i++)
        {
            types[i] = order[bits.Take(2)];
            active |= types[i] != Type.None;
            chroma |= i != 0 && types[i] != Type.None;
        }
        if (!active) return null;

        int shift = bits.Take(1);
        if (sequence.Use128PixelSuperblocks) shift++;
        else if (shift != 0) shift += bits.Take(1);
        int chromaShift = sequence.Color.SubsamplingX && sequence.Color.SubsamplingY && chroma ? bits.Take(1) : 0;
        var planes = new Plane[count];
        for (int i = 0; i < count; i++)
        {
            if (types[i] == Type.None) continue;
            int subX = i != 0 && sequence.Color.SubsamplingX ? 1 : 0;
            int subY = i != 0 && sequence.Color.SubsamplingY ? 1 : 0;
            int planeWidth = (width + subX) >> subX, planeHeight = (height + subY) >> subY;
            int size = (64 << shift) >> (i == 0 ? 0 : chromaShift);
            var units = new Unit[Math.Max(1, (planeHeight + size / 2) / size), Math.Max(1, (planeWidth + size / 2) / size)];
            planes[i] = new(types[i], planeWidth, planeHeight, subX, subY, size, units);
        }
        return new(planes, sequence.Color.BitDepth, superResolutionDenominator);
    }

    internal int[][] CopyDeblocked(int[][] samples, int[] strides, int[] heights)
    {
        var original = new int[planes.Length][];
        for (int plane = 0; plane < planes.Length; plane++)
            original[plane] = planes[plane].Type == Type.None ? [] :
                samples[plane].AsSpan(0, strides[plane] * heights[plane]).ToArray();
        return original;
    }

    internal void Apply(int[][] samples, int[] strides, int[][] original)
    {
        for (int i = 0; i < planes.Length; i++)
        {
            var plane = planes[i];
            if (plane.Type == Type.None) continue;
            int stride = strides[i];
            var source = new Source(samples[i].AsSpan(0, stride * plane.Height).ToArray(), original[i], stride, plane.Width, plane.Height);
            int xStep = 4 >> plane.SubX, yStep = 4 >> plane.SubY;
            for (int y = 0; y < plane.Height; y += yStep)
            {
                int shiftedY = y + (8 >> plane.SubY);
                int stripe = (shiftedY << plane.SubY) / 64;
                int firstLine = (stripe * 64 - 8) >> plane.SubY;
                source = source with { FirstLine = firstLine, LastLine = firstLine + (64 >> plane.SubY) - 1 };
                int row = Math.Min(plane.Units.GetLength(0) - 1, shiftedY / plane.UnitSize);
                int height = Math.Min(yStep, plane.Height - y);
                for (int x = 0; x < plane.Width; x += xStep)
                {
                    int column = Math.Min(plane.Units.GetLength(1) - 1, x / plane.UnitSize);
                    var unit = plane.Units[row, column];
                    int width = Math.Min(xStep, plane.Width - x);
                    if (unit.Type == Type.Wiener) Wiener(source, unit.Wiener!, samples[i], x, y, width, height);
                    if (unit.Type == Type.SelfGuided) SelfGuided(source, unit, samples[i], x, y, width, height);
                }
            }
        }
    }

    private readonly record struct Source(int[] Deringed, int[] Deblocked, int Stride, int Width, int Height,
        int FirstLine = 0, int LastLine = 0)
    {
        internal int Sample(int x, int y)
        {
            x = Math.Clamp(x, 0, Width - 1);
            y = Math.Clamp(y, 0, Height - 1);
            if (y < FirstLine) return Deblocked[Math.Max(y, FirstLine - 2) * Stride + x];
            if (y > LastLine) return Deblocked[Math.Min(y, LastLine + 2) * Stride + x];
            return Deringed[y * Stride + x];
        }
    }

    private void Wiener(Source source, int[] taps, int[] destination, int x, int y, int width, int height)
    {
        var vertical = taps.AsSpan(0, 7);
        var horizontal = taps.AsSpan(7, 7);
        int round = bitDepth == 12 ? 5 : 3;
        int offset = 1 << (bitDepth + 6 - round);
        Span<int> rows = stackalloc int[40];
        for (int row = 0; row < height + 6; row++)
            for (int col = 0; col < width; col++)
            {
                int sum = 0;
                for (int i = 0; i < 7; i++) sum += horizontal[i] * source.Sample(x + col + i - 3, y + row - 3);
                rows[row * width + col] = Math.Clamp(Round(sum, round), -offset, 3 * offset - 1);
            }
        for (int row = 0; row < height; row++)
            for (int col = 0; col < width; col++)
            {
                int sum = 0;
                for (int i = 0; i < 7; i++) sum += vertical[i] * rows[(row + i) * width + col];
                destination[(y + row) * source.Stride + x + col] = Clip(Round(sum, 14 - round));
            }
    }

    private void SelfGuided(Source source, Unit unit, int[] destination, int x, int y, int width, int height)
    {
        int largeStrength = RadiusTwoStrength[unit.Set], smallStrength = RadiusOneStrength[unit.Set];
        Span<int> large = stackalloc int[16], small = stackalloc int[16];
        if (largeStrength > 0) BoxFilter(source, x, y, width, height, 2, largeStrength, large);
        if (smallStrength > 0) BoxFilter(source, x, y, width, height, 1, smallStrength, small);
        for (int row = 0; row < height; row++)
            for (int col = 0; col < width; col++)
            {
                int at = (y + row) * source.Stride + x + col, i = row * width + col;
                int pixel = source.Deringed[at] << 4;
                int result = pixel << 7;
                if (largeStrength > 0) result += unit.FirstWeight * (large[i] - pixel);
                if (smallStrength > 0) result += (128 - unit.FirstWeight - unit.SourceWeight) * (small[i] - pixel);
                destination[at] = Clip(Round(result, 11));
            }
    }

    private void BoxFilter(Source source, int x, int y, int width, int height, int radius, int strength, Span<int> result)
    {
        int side = 2 * radius + 1, count = side * side;
        int scaling = count * count * strength, scale = ((1 << 20) + scaling / 2) / scaling;
        int reciprocal = (4096 + count / 2) / count;
        int pitch = width + 2;
        Span<int> a = stackalloc int[36], b = stackalloc int[36];
        for (int row = -1; row <= height; row += radius == 2 ? 2 : 1)
            for (int col = -1; col <= width; col++)
            {
                int squareSum = 0, sum = 0;
                for (int dy = -radius; dy <= radius; dy++)
                    for (int dx = -radius; dx <= radius; dx++)
                    {
                        int value = source.Sample(x + col + dx, y + row + dy);
                        squareSum += value * value;
                        sum += value;
                    }
                int mean = Round(sum, bitDepth - 8);
                int variance = Math.Max(0, Round(squareSum, 2 * (bitDepth - 8)) * count - mean * mean);
                int z = (int)(((long)variance * scale + (1 << 19)) >> 20);
                int weight = z < 255 ? Math.Max(1, ((z << 8) + z / 2) / (z + 1)) : 256;
                int at = (row + 1) * pitch + col + 1;
                a[at] = weight;
                b[at] = (int)(((long)(256 - weight) * sum * reciprocal + 2048) >> 12);
            }
        for (int row = 0; row < height; row++)
            for (int col = 0; col < width; col++)
            {
                int first = 0, second = 0;
                for (int dy = -1; dy <= 1; dy++)
                {
                    if (radius == 2 && ((row + dy) & 1) == 0) continue;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int weight = radius == 2 ? (dx == 0 ? 6 : 5) : (dx == 0 || dy == 0 ? 4 : 3);
                        int i = (row + dy + 1) * pitch + col + dx + 1;
                        first += weight * a[i];
                        second += weight * b[i];
                    }
                }
                int shift = radius == 2 && (row & 1) != 0 ? 8 : 9;
                result[row * width + col] = Round(first * source.Deringed[(y + row) * source.Stride + x + col] + second, shift);
            }
    }

    private int Clip(int value) => Math.Clamp(value, 0, (1 << bitDepth) - 1);

    private static int Round(int value, int shift) => shift == 0 ? value : (value + (1 << (shift - 1))) >> shift;

    internal sealed class TileReader(Av1Restoration frame, int originX, int originY)
    {
        private readonly AdaptiveCdf wiener = new([11570, 32768]);
        private readonly AdaptiveCdf selfGuided = new([16855, 32768]);
        private readonly AdaptiveCdf selectable = new([9413, 22581, 32768]);
        private readonly int[][] wienerReference = [[3, -7, 15, 3, -7, 15], [3, -7, 15, 3, -7, 15], [3, -7, 15, 3, -7, 15]];
        private readonly int[][] selfGuidedReference = [[-32, 31], [-32, 31], [-32, 31]];

        internal void TransferCdfs(Av1FrameCdfs state, bool save)
        {
            state.Transfer(nameof(wiener), save, wiener);
            state.Transfer(nameof(selfGuided), save, selfGuided);
            state.Transfer(nameof(selectable), save, selectable);
        }

        internal void Read(SymbolReader reader, int x, int y, int size)
        {
            for (int i = 0; i < frame.planes.Length; i++)
            {
                var plane = frame.planes[i];
                if (plane.Type == Type.None) continue;
                int unitSize = plane.UnitSize;
                int left = (originX + x) >> plane.SubX, top = (originY + y) >> plane.SubY;
                int right = left + (size >> plane.SubX), bottom = top + (size >> plane.SubY);
                int divisor = unitSize * 8, denominator = frame.superResolutionDenominator;
                int firstColumn = (left * denominator + divisor - 1) / divisor, lastColumn = (right * denominator + divisor - 1) / divisor;
                int firstRow = (top + unitSize - 1) / unitSize, lastRow = (bottom + unitSize - 1) / unitSize;
                for (int row = firstRow; row < Math.Min(lastRow, plane.Units.GetLength(0)); row++)
                    for (int col = firstColumn; col < Math.Min(lastColumn, plane.Units.GetLength(1)); col++)
                        plane.Units[row, col] = ReadUnit(reader, plane.Type, i);
            }
        }

        private Unit ReadUnit(SymbolReader reader, Type allowed, int plane)
        {
            var type = allowed switch
            {
                Type.Wiener => reader.Read(wiener) != 0 ? Type.Wiener : Type.None,
                Type.SelfGuided => reader.Read(selfGuided) != 0 ? Type.SelfGuided : Type.None,
                _ => (Type)reader.Read(selectable)
            };
            if (type == Type.Wiener)
            {
                int[] taps = new int[14];
                var reference = wienerReference[plane];
                ReadOnlySpan<int> low = [-5, -23, -17], high = [10, 8, 46];
                for (int axis = 0; axis < 2; axis++)
                {
                    int offset = axis * 7, center = 128;
                    for (int i = plane == 0 ? 0 : 1; i < 3; i++)
                    {
                        int at = axis * 3 + i;
                        int value = Subexponential(reader, low[i], high[i], i + 1, reference[at]);
                        taps[offset + i] = taps[offset + 6 - i] = reference[at] = value;
                        center -= 2 * value;
                    }
                    taps[offset + 3] = center;
                }
                return new(type, taps, 0, 0, 0);
            }
            if (type != Type.SelfGuided) return default;

            int set = reader.Literal(4);
            int[] weights = selfGuidedReference[plane];
            weights[0] = RadiusTwoStrength[set] == 0 ? 0 : Subexponential(reader, -96, 31, 4, weights[0]);
            weights[1] = RadiusOneStrength[set] == 0 ? Math.Clamp(128 - weights[0], -32, 95) :
                Subexponential(reader, -32, 95, 4, weights[1]);
            return new(type, null, set, weights[0], weights[1]);
        }
    }

    private static int Subexponential(SymbolReader reader, int low, int high, int start, int reference)
    {
        int count = high - low + 1, offset = 0, iteration = 0, bits = start;
        while (count > offset + 3 * (1 << bits))
        {
            if (reader.ReadBit() == 0) return Recenter(offset + reader.Literal(bits));
            offset += 1 << bits;
            bits = start + iteration++;
        }
        int remaining = count - offset, width = BitOperations.Log2((uint)remaining) + 1;
        int threshold = (1 << width) - remaining, prefix = reader.Literal(width - 1);
        int value = prefix < threshold ? prefix : 2 * prefix - threshold + reader.ReadBit();
        return Recenter(offset + value);

        int Recenter(int value)
        {
            int middle = reference - low;
            return 2 * middle <= count ? low + Around(middle, value) : high - Around(high - reference, value);
        }
        static int Around(int middle, int value) =>
            value > 2 * middle ? value : (value & 1) != 0 ? middle - (value + 1) / 2 : middle + value / 2;
    }
}
