using System.Numerics;

namespace AV1Sharp;

internal sealed partial class CoefficientWriter
{
    private readonly record struct Neighbors(int Right, int Down, int Diagonal, int FarRight, int FarDown, int Context);

    private sealed record ReadLayout(int[] DefaultScan, int[] HorizontalScan, int[] VerticalScan,
        Neighbors[] DefaultContexts, Neighbors[] HorizontalContexts, Neighbors[] VerticalContexts);

    private static readonly ReadLayout[] ReadLayouts = BuildReadLayouts();
    private static readonly int[] IntraExtendedSymbols = [0, 1, ResidualTransform.VerticalDct, ResidualTransform.HorizontalDct, 2, 3, 4];
    private static readonly int[] FullInterSmallSymbols =
    [
        0, ResidualTransform.VerticalDct, ResidualTransform.HorizontalDct, ResidualTransform.VerticalAdst,
        ResidualTransform.HorizontalAdst, ResidualTransform.VerticalFlipAdst, ResidualTransform.HorizontalFlipAdst,
        1, 3, 4, ResidualTransform.FlipAdstDct, ResidualTransform.DctFlipAdst, 2, ResidualTransform.FlipAdstFlipAdst,
        ResidualTransform.AdstFlipAdst, ResidualTransform.FlipAdstAdst
    ];
    private static readonly int[] FullInterLargeSymbols =
    [
        0, ResidualTransform.VerticalDct, ResidualTransform.HorizontalDct, 1, 3, 4, ResidualTransform.FlipAdstDct,
        ResidualTransform.DctFlipAdst, 2, ResidualTransform.FlipAdstFlipAdst, ResidualTransform.AdstFlipAdst, ResidualTransform.FlipAdstAdst
    ];

    // Each tile has a fixed quantizer context. Index the recurring header
    // distributions by transform size, plane type and local context only.
    private AdaptiveCdf?[]? readHeaders;
    private AdaptiveCdf?[]? externalInterCdfs;
    private const int InterStart = 5 * 13, PointStart = InterStart + 4, ExtraStart = PointStart + 7 * 4;
    private const int EndStart = ExtraStart + 10 * 9, SignStart = EndStart + 10 * 4;

    private static ReadLayout[] BuildReadLayouts()
    {
        var result = new ReadLayout[19];
        foreach (var size in Av1TransformSize.Supported)
            result[size.Index] = new(size.DefaultScan, BuildDirectionalScan(size, false), BuildDirectionalScan(size, true),
                BuildContexts(size, 0), BuildContexts(size, 1), BuildContexts(size, 2));
        return result;
    }

    private static Neighbors[] BuildContexts(Av1TransformSize size, int transformClass)
    {
        var result = new Neighbors[size.CoefficientArea];
        int width = size.CoefficientWidth, height = size.CoefficientHeight;
        for (int i = 0; i < result.Length; i++)
        {
            int x = i % width, y = i / width;
            int Offset(int index)
            {
                int at = transformClass * 10 + index * 2;
                int row = y + CoefficientTables.ReferenceOffsets[at], col = x + CoefficientTables.ReferenceOffsets[at + 1];
                // The current position is still zero when read. Use it for missing neighbours.
                return row < height && col < width ? row * width + col : i;
            }
            int context = transformClass == 0 ? CoefficientTables.BaseContext[size.Index * 25 + Math.Min(y, 4) * 5 + Math.Min(x, 4)] :
                26 + 5 * Math.Min(transformClass == 1 ? x : y, 2);
            result[i] = new(Offset(0), Offset(1), Offset(2), Offset(3), Offset(4), context);
        }
        return result;
    }

    private static int[] BuildDirectionalScan(Av1TransformSize size, bool vertical)
    {
        var scan = new int[size.CoefficientArea];
        for (int i = 0; i < scan.Length; i++)
            scan[i] = vertical ? i : (i % size.CoefficientHeight) * size.CoefficientWidth + i / size.CoefficientHeight;
        return scan;
    }

    public int[] Read(SymbolReader reader, int plane, int x, int y, int size, int lumaMode, ref int transform, bool inter = false)
    {
        var levels = new int[size * size];
        ReadInto(reader, plane, x, y, size, lumaMode, ref transform, inter, levels);
        return levels;
    }

    internal int ReadInto(SymbolReader reader, int plane, int x, int y, int size, int lumaMode, ref int transform, bool inter,
        int[] coefficients, bool splitLuma = false, bool extendedIntraTransforms = false) =>
        ReadInto(reader, plane, x, y, new Av1TransformSize(size, size), lumaMode, ref transform, inter, coefficients,
            splitLuma, extendedIntraTransforms);

    internal int ReadInto(SymbolReader reader, int plane, int x, int y, Av1TransformSize size, int lumaMode, ref int transform,
        bool inter, int[] coefficients, bool split = false, bool extendedIntraTransforms = false, bool lossless = false,
        bool? reducedInterTransforms = null, bool signalTransformType = true)
    {
        int Symbol(int index, int[] table, int offset, int length)
        {
            var headers = readHeaders ??= new AdaptiveCdf?[SignStart + 6];
            return reader.Read(headers[index] ??= Distribution(table, offset, length));
        }

        int tx = size.Context;
        int type = plane == 0 ? 0 : 1;
        int x4 = x / 4, y4 = y / 4;
        int stepsX = Math.Min(size.Width / 4, aboveLevel[plane].Length - x4);
        int stepsY = Math.Min(size.Height / 4, leftLevel[plane].Length - y4);
        int context = BlockContext(plane, x4, y4, stepsX, stepsY, split);
        var layout = ReadLayouts[size.Index];
        int[] scan = layout.DefaultScan;
        int end = 0;
        if (Symbol(tx * 13 + context, CoefficientTables.TxbSkip, ((qContext * 5 + tx) * 13 + context) * 3, 3) == 0)
        {
            Array.Clear(coefficients);
            if (plane == 0 && !signalTransformType) transform = 1;
            else if (plane == 0 && inter && reducedInterTransforms is { } reduced)
            {
                if (lossless || size.MaxLog > 3) transform = 1;
                else if (reduced || size.MaxLog == 3)
                    transform = ExternalInterSymbol(size.MinLog, InterTransforms, size.MinLog * 3, 3);
                else
                {
                    var (table, offset, length, _) = ExpandedInterDistribution(size.MinLog);
                    int symbol = ExternalInterSymbol(4 + size.MinLog, table, offset, length);
                    transform = (size.MinLog == 2 ? FullInterLargeSymbols : FullInterSmallSymbols)[symbol];
                }
            }
            else if (plane == 0 && inter)
            {
                if (!ExpandedInterTransforms || size.MaxLog == 3)
                    transform = Symbol(InterStart + tx, InterTransforms, tx * 3, 3);
                else
                {
                    var (table, offset, length, symbols) = ExpandedInterDistribution(tx);
                    transform = Array.IndexOf(symbols, Symbol(InterStart + tx, table, offset, length));
                    AvifDecoder.Require(transform >= 0);
                }
            }
            else if (plane == 0 && size.MaxLog < 3 && !lossless)
                transform = extendedIntraTransforms && size.MinLog < 2
                    ? IntraExtendedSymbols[reader.Read(Distribution(ProbabilityTables.IntraExtendedTransforms, (size.MinLog * 13 + lumaMode) * 8, 8))]
                    : reader.Read(Distribution(CoefficientTables.IntraTx, (size.MinLog * 13 + lumaMode) * 6, 6));
            int transformClass = ResidualTransform.TransformClass(transform);
            if (transformClass != 0) scan = transformClass == 1 ? layout.HorizontalScan : layout.VerticalScan;
            int eobSize = size.EobSize;
            int pointContext = transformClass == 0 || eobSize >= 5 ? 0 : 1;
            int[] eobTable = eobSize switch
            {
                0 => CoefficientTables.Eob16, 1 => RectangularTransformTables.Eob32, 2 => CoefficientTables.Eob64,
                3 => RectangularTransformTables.Eob128, 4 => CoefficientTables.Eob256, 5 => RectangularTransformTables.Eob512,
                _ => CoefficientTables.Eob1024
            };
            int eobLength = eobSize + 6;
            int pointOffset = eobSize >= 5 ? qContext * 2 + type : qContext * 4 + type * 2 + pointContext;
            int point = 1 + Symbol(PointStart + eobSize * 4 + type * 2 + pointContext, eobTable, pointOffset * eobLength, eobLength);
            end = point;
            if (point >= 3)
            {
                int bits = point - 3;
                int high = Symbol(ExtraStart + (tx * 2 + type) * 9 + bits, CoefficientTables.EobExtra, (((qContext * 5 + tx) * 2 + type) * 9 + bits) * 3, 3);
                end = 1 + ((2 + high) << bits) + reader.Literal(bits);
            }
            int group = (qContext * 5 + tx) * 2 + type;
            var contexts = transformClass == 0 ? layout.DefaultContexts : transformClass == 1 ? layout.HorizontalContexts : layout.VerticalContexts;
            int brGroup = Math.Min(3, tx) * 2 + type;
            // Base contexts use levels capped at three, before reading any extra bits.
            Span<byte> clipped = stackalloc byte[coefficients.Length];
            clipped.Clear();
            ulong nonzero = 0;
            for (int index = end - 1; index >= 0; index--)
            {
                int position = scan[index], level;
                if (index == end - 1)
                {
                    int ctx = index == 0 ? 0 : index <= coefficients.Length / 8 ? 1 : index <= coefficients.Length / 4 ? 2 : 3;
                    level = 1 + Symbol(EndStart + (tx * 2 + type) * 4 + ctx, CoefficientTables.CoeffEob, (group * 4 + ctx) * 4, 4);
                }
                else
                {
                    int ctx = 0;
                    if (position != 0 || transformClass != 0)
                    {
                        ref readonly var n = ref contexts[position];
                        int magnitude = clipped[n.Right] + clipped[n.Down] + clipped[n.Diagonal]
                            + clipped[n.FarRight] + clipped[n.FarDown];
                        ctx = n.Context + Math.Min((magnitude + 1) >> 1, 4);
                    }
                    level = reader.ReadFour(BaseCdf(tx * 2 + type, ctx));
                }
                clipped[position] = (byte)level;
                if (level == 3)
                {
                    int brContext = transformClass == 0 ? BrContext(coefficients, position, size.CoefficientWidth, size.CoefficientHeight) :
                        DirectionalBrContext(coefficients, position, size.CoefficientWidth, size.CoefficientHeight, transformClass);
                    var brCdf = BrCdf(brGroup, brContext);
                    for (int j = 0; j < 4; j++)
                    {
                        int extra = reader.ReadFour(brCdf);
                        level += extra;
                        if (extra < 3) break;
                    }
                }
                coefficients[position] = level;
                nonzero = (nonzero << 1) | (level != 0 ? 1UL : 0UL);
            }
            // The mask covers scan positions 0 through 63. Longer scans use the full array.
            if (coefficients[0] != 0)
            {
                int sum = SignSum(aboveDc[plane], x4, stepsX) + SignSum(leftDc[plane], y4, stepsY);
                int ctx = sum < 0 ? 1 : sum > 0 ? 2 : 0;
                int sign = Symbol(SignStart + type * 3 + ctx, CoefficientTables.DcSign, ((qContext * 2 + type) * 3 + ctx) * 3, 3);
                coefficients[0] = SignedLevel(reader, coefficients[0], sign);
            }
            if (end <= 64)
            {
                nonzero &= ~1UL;
                while (nonzero != 0)
                {
                    ref int value = ref coefficients[scan[BitOperations.TrailingZeroCount(nonzero)]];
                    value = SignedLevel(reader, value, reader.ReadBit());
                    nonzero &= nonzero - 1;
                }
            }
            else
            {
                for (int i = 1; i < end; i++)
                {
                    ref int value = ref coefficients[scan[i]];
                    if (value != 0) value = SignedLevel(reader, value, reader.ReadBit());
                }
            }
        }

        int ExternalInterSymbol(int index, int[] table, int offset, int length) =>
            reader.Read((externalInterCdfs ??= new AdaptiveCdf?[7])[index] ??= Distribution(table, offset, length));
        if (end == 0) ClearBlock(plane, x, y, size.Width, size.Height);
        else UpdateNeighbors(coefficients, scan, end, plane, x4, y4, stepsX, stepsY);
        return end;
    }

    private static int DirectionalBrContext(ReadOnlySpan<int> levels, int position, int width, int height, int transformClass)
    {
        int x = position % width, y = position / width;
        int magnitude = x + 1 < width ? Math.Min(levels[position + 1], 15) : 0;
        if (y + 1 < height) magnitude += Math.Min(levels[position + width], 15);
        bool horizontal = transformClass == 1;
        if (horizontal ? x + 2 < width : y + 2 < height)
            magnitude += Math.Min(levels[position + (horizontal ? 2 : 2 * width)], 15);
        return Math.Min((magnitude + 1) >> 1, 6) + (position == 0 ? 0 : (horizontal ? x : y) == 0 ? 7 : 14);
    }

    private static int SignedLevel(SymbolReader reader, int value, int sign)
    {
        if (value == 15)
        {
            int bits = 0;
            while (reader.ReadBit() == 0) AvifDecoder.Require(++bits <= 20);
            value = (14 + (1 << bits) + reader.Literal(bits)) & 0xFFFFF;
        }
        return (value ^ -sign) + sign;
    }
}
