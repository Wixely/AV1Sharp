using System.Buffers;
using System.Numerics;
using System.Runtime.Intrinsics;

namespace AV1Sharp;

internal static class LoopFilters
{
    internal static int[][]? ApplyIntra(int[][] planes, int[] strides, int[] heights, int width, int height, bool subsampled,
        IntraBlock[,] blocks, Av1IntraHeader header, byte[,]? cdefPresets, Av1TransformSize[,]? interTxSizes = null)
    {
        var segmentDeltas = header.Segmentation.DeblockingDeltas;
        if (header.Deblocking.Enabled)
        {
            for (int plane = 0; plane < planes.Length; plane++)
            {
                int scale = plane == 0 || !subsampled ? 1 : 2;
                int scaleY = plane == 0 || !header.SubsamplingY ? 1 : 2;
                DeblockIntra(planes[plane], strides[plane], (width + scale - 1) / scale,
                    (height + scaleY - 1) / scaleY, blocks, header.Deblocking, plane, scale, interTxSizes,
                    header.BitDepth, scaleY, segmentDeltas, header.LosslessSegments);
            }
        }
        var deblocked = header.Restoration?.CopyDeblocked(planes, strides, heights);
        if (cdefPresets is not null && header.Cdef.Any(strength => strength.Enabled))
        {
            var skips = new int[blocks.GetLength(0) / 2, blocks.GetLength(1) / 2];
            MarkCdefSkips(blocks, skips);
            ApplyIntraCdef(planes, strides, heights, subsampled, skips, cdefPresets, header.Cdef, header.CdefDamping,
                header.BitDepth, header.SubsamplingY);
        }
        if (header.SuperResolutionDenominator != 8) return deblocked;
        if (deblocked is not null) header.Restoration!.Apply(planes, strides, deblocked);
        return null;
    }

    internal static void MarkCdefSkips(IntraBlock[,] blocks, int[,] skips)
    {
        for (int y = 0; y < skips.GetLength(0); y++)
            for (int x = 0; x < skips.GetLength(1); x++)
                skips[y, x] = blocks[2 * y, 2 * x].Skipped && blocks[2 * y, 2 * x + 1].Skipped &&
                    blocks[2 * y + 1, 2 * x].Skipped && blocks[2 * y + 1, 2 * x + 1].Skipped ? 1 : 0;
    }

    public static void Apply(int[] pixels, int stride, int width, int height, int[,] blocks, int level, int primary,
        int[,]? skippedBlocks = null, ReadOnlySpan<byte> strengthsBySuperblock = default)
    {
        if (level != 0)
        {
            // Deblock in four-pixel strips. CDEF still uses the entire padded eight-pixel block.
            int rows = (height + 3) & ~3, columns = (width + 3) & ~3;
            for (int y = 0; y < height; y += 8)
                for (int x = 8; x < width; x += 8)
                {
                    int units = blocks[y / 8, x / 8];
                    if (x / 8 % units != 0) continue;
                    bool wide = units > 1 && blocks[y / 8, x / 8 - 1] > 1;
                    for (int i = 0; i < 8 && y + i < rows; i++) Edge(pixels, (y + i) * stride + x, 1, level, wide);
                }
            for (int y = 8; y < height; y += 8)
                for (int x = 0; x < width; x += 8)
                {
                    int units = blocks[y / 8, x / 8];
                    if (y / 8 % units != 0) continue;
                    bool wide = units > 1 && blocks[y / 8 - 1, x / 8] > 1;
                    for (int i = 0; i < 8 && x + i < columns; i++) Edge(pixels, y * stride + x + i, stride, level, wide);
                }
        }
        if (primary == 0 && strengthsBySuperblock.IsEmpty) return;
        int paddedHeight = (height + 7) & ~7;
        int samples = stride * paddedHeight;
        int superblockColumns = (width + 63) / 64;
        int[] source = ArrayPool<int>.Shared.Rent(samples);
        try
        {
            pixels.AsSpan(0, samples).CopyTo(source);
            for (int y = 0; y < height; y += 8)
                for (int x = 0; x < width; x += 8)
                {
                    if (skippedBlocks?[y / 8, x / 8] == 1) continue;
                    int blockPrimary = strengthsBySuperblock.IsEmpty ? primary :
                        strengthsBySuperblock[y / 64 * superblockColumns + x / 64];
                    if (blockPrimary == 0) continue;
                    int dir = Direction(source, y * stride + x, stride, out int variance);
                    int strength = AdjustCdefStrength(blockPrimary, variance);
                    if (Vector128.IsHardwareAccelerated && x >= 2 && y >= 2 && x + 10 <= stride && y + 10 <= paddedHeight)
                        FilterInteriorBlock(source, pixels, stride, x, y, dir, strength);
                    else
                        for (int row = y; row < y + 8; row++)
                            for (int col = x; col < x + 8; col++)
                                pixels[row * stride + col] = Filter(source, stride, paddedHeight, col, row, dir, strength);
                }
        }
        finally
        {
            ArrayPool<int>.Shared.Return(source, clearArray: true);
        }
    }

    internal static void CdefChroma(int[] chroma, int[] luma, int width, int height, int[,] skips, int strength)
    {
        int[] source = ArrayPool<int>.Shared.Rent(width * height);
        try
        {
            chroma.AsSpan(0, width * height).CopyTo(source);
            for (int y = 0; y < height; y += 4)
                for (int x = 0; x < width; x += 4)
                {
                    if (skips[y / 4, x / 4] == 1) continue;
                    int direction = Direction(luma, y * 4 * width + x * 2, width * 2, out _);
                    for (int row = y; row < y + 4; row++)
                        for (int col = x; col < x + 4; col++)
                            chroma[row * width + col] = Filter(source, width, height, col, row, direction, strength, damping: 2);
                }
        }
        finally
        {
            ArrayPool<int>.Shared.Return(source, clearArray: true);
        }
    }

    internal static void ApplyIntraCdef(int[][] planes, int[] strides, int[] heights, bool subsampled, int[,] skips,
        byte[,] indices, Av1CdefStrength[] strengths, int damping, int bitDepth = 8, bool? subsampledY = null)
    {
        int depthShift = bitDepth - 8;
        damping += depthShift;
        var source = new int[planes.Length][];
        try
        {
            for (int plane = 0; plane < source.Length; plane++)
            {
                int length = strides[plane] * heights[plane];
                source[plane] = ArrayPool<int>.Shared.Rent(length);
                planes[plane].AsSpan(0, length).CopyTo(source[plane]);
            }
            for (int y = 0; y < heights[0]; y += 8)
                for (int x = 0; x < strides[0]; x += 8)
                {
                    int index = indices[y / 64, x / 64] - 1;
                    if (index < 0 || skips[y / 8, x / 8] != 0 || !strengths[index].Enabled) continue;
                    var strength = strengths[index];
                    int direction = Direction(source[0], y * strides[0] + x, strides[0], out int variance, depthShift);
                    int adjusted = AdjustCdefStrength(strength.LumaPrimary << depthShift, variance);
                    ApplyCdefBlock(source[0], planes[0], strides[0], heights[0], x, y, 8, 8,
                        strength.LumaPrimary == 0 ? 0 : direction, adjusted, strength.LumaSecondary << depthShift, damping, depthShift);
                    int scale = subsampled ? 2 : 1;
                    int scaleY = (subsampledY ?? subsampled) ? 2 : 1;
                    if (scale != scaleY)
                    {
                        ReadOnlySpan<byte> horizontal = [7, 0, 2, 4, 5, 6, 6, 6], vertical = [1, 2, 2, 2, 3, 4, 6, 0];
                        direction = (scale == 2 ? horizontal : vertical)[direction];
                    }
                    for (int plane = 1; plane < planes.Length; plane++)
                        ApplyCdefBlock(source[plane], planes[plane], strides[plane], heights[plane], x / scale, y / scaleY, 8 / scale, 8 / scaleY,
                            strength.ChromaPrimary == 0 ? 0 : direction, strength.ChromaPrimary << depthShift,
                            strength.ChromaSecondary << depthShift, damping - 1, depthShift);
                }
        }
        finally
        {
            foreach (var plane in source)
                if (plane is not null) ArrayPool<int>.Shared.Return(plane, clearArray: true);
        }
    }

    private static void ApplyCdefBlock(int[] source, int[] plane, int stride, int height, int x, int y, int width, int blockHeight,
        int direction, int primary, int secondary, int damping, int depthShift)
    {
        if ((primary | secondary) == 0) return;
        if (depthShift == 0 && width == 8 && blockHeight == 8 && damping == 3 && secondary == 1 && Vector128.IsHardwareAccelerated &&
            x >= 2 && y >= 2 && x + 10 <= stride && y + 10 <= height)
        {
            FilterInteriorBlock(source, plane, stride, x, y, direction, primary);
            return;
        }
        for (int row = y; row < y + blockHeight; row++)
            for (int col = x; col < x + width; col++)
                plane[row * stride + col] = Filter(source, stride, height, col, row, direction, primary, damping, secondary, depthShift);
    }

    internal static int ChooseCdefStrength(ReadOnlySpan<byte> original, int[] luma, int width, int height, int[,]? skippedBlocks)
    {
        ReadOnlySpan<int> candidates = [0, 2, 4, 6, 8, 12];
        return candidates[ChooseCdefIndex(original, luma, width, height, skippedBlocks, candidates, 0, 0, width, height)];
    }

    internal static int ChooseCdefIndex(ReadOnlySpan<byte> original, int[] luma, int width, int height,
        int[,]? skippedBlocks, ReadOnlySpan<int> candidates, int left, int top, int right, int bottom)
    {
        Span<long> errors = stackalloc long[candidates.Length];
        Span<int> strengths = stackalloc int[candidates.Length];
        errors.Clear();
        for (int by = top; by < bottom; by += 8)
            for (int bx = left + ((by / 8) & 1) * 8; bx < right; bx += 16)
            {
                if (skippedBlocks?[by / 8, bx / 8] == 1) continue;
                int direction = Direction(luma, by * width + bx, width, out int variance);
                for (int i = 1; i < candidates.Length; i++)
                    strengths[i] = AdjustCdefStrength(candidates[i], variance);
                for (int y = by; y < by + 8; y += 2)
                    for (int x = bx; x < bx + 8; x += 2)
                    {
                        int index = y * width + x;
                        int difference = original[index] - luma[index];
                        errors[0] += difference * difference;
                        for (int i = 1; i < candidates.Length; i++)
                        {
                            difference = original[index] - Filter(luma, width, height, x, y, direction, strengths[i]);
                            errors[i] += difference * difference;
                        }
                    }
            }
        int best = 0;
        for (int i = 1; i < candidates.Length; i++)
            if (errors[i] < errors[best]) best = i;
        return best;
    }

    private static int AdjustCdefStrength(int primary, int variance)
    {
        int scale = Math.Min(12, BitOperations.Log2((uint)variance >> 6));
        return variance == 0 ? 0 : (primary * (4 + scale) + 8) >> 4;
    }

    internal static void DeblockChroma(Span<int> pixels, int width, int height, int[,] blocks, int level)
    {
        for (int y = 0; y < height; y += 4)
            for (int x = 4; x < width; x += 4)
            {
                int units = blocks[y / 4, x / 4];
                if (x / 4 % units != 0) continue;
                bool wide = units > 1 && blocks[y / 4, x / 4 - 1] > 1;
                for (int row = y; row < y + 4; row++) ChromaEdge(pixels, row * width + x, 1, level, wide);
            }
        for (int y = 4; y < height; y += 4)
            for (int x = 0; x < width; x += 4)
            {
                int units = blocks[y / 4, x / 4];
                if (y / 4 % units != 0) continue;
                bool wide = units > 1 && blocks[y / 4 - 1, x / 4] > 1;
                for (int col = x; col < x + 4; col++) ChromaEdge(pixels, y * width + col, width, level, wide);
            }
    }

    internal static void DeblockIntra(Span<int> pixels, int stride, int width, int height, IntraBlock[,] blocks,
        Av1IntraDeblock filter, int plane, int scale, Av1TransformSize[,]? interTxSizes = null, int bitDepth = 8,
        int? verticalScale = null, sbyte[]? segmentDeltas = null, int losslessSegments = 0)
    {
        int depthShift = bitDepth - 8;
        int scaleY = verticalScale ?? scale;
        int levelV = plane == 0 ? filter.Vertical : plane == 1 ? filter.U : filter.V;
        int levelH = plane == 0 ? filter.Horizontal : levelV;
        if ((levelV | levelH) == 0) return;
        for (int pass = 0; pass < 2; pass++)
        {
            int baseLevel = pass == 0 ? levelV : levelH;
            int component = plane == 0 ? pass : plane + 1;
            int edgeScale = pass == 0 ? scale : scaleY;
            int shift = filter.Sharpness > 4 ? 2 : filter.Sharpness > 0 ? 1 : 0;
            for (int y = 0; y < height; y += 4)
                for (int x = 0; x < width; x += 4)
                {
                    int edge = pass == 0 ? x : y;
                    if (edge == 0) continue;
                    int col = x / 4 * scale + scale - 1, row = y / 4 * scaleY + scaleY - 1;
                    var current = blocks[row, col];
                    int previousRow = pass == 0 ? row : row - scaleY, previousCol = pass == 0 ? col - scale : col;
                    var previous = blocks[previousRow, previousCol];
                    int size = IntraEdgeTransform(current, plane, edgeScale, pass, interTxSizes?[row, col], losslessSegments);
                    if (edge % size != 0) continue;
                    if (interTxSizes is not null && current is { Skipped: true, Reference: > 0 })
                    {
                        int blockSize = Math.Max(4, (pass == 0 ? current.Width : current.Height) * 4 / edgeScale);
                        if (edge % blockSize != 0) continue;
                    }
                    int level = Level(current, baseLevel, filter, segmentDeltas, component);
                    if (level == 0) level = Level(previous, baseLevel, filter, segmentDeltas, component);
                    if (level == 0) continue;
                    int limit = filter.Sharpness == 0 ? level : Math.Clamp(level >> shift, 1, 9 - filter.Sharpness);
                    int boundaryLimit = 2 * (level + 2) + limit;
                    int previousSize = IntraEdgeTransform(previous, plane, edgeScale, pass, interTxSizes?[previousRow, previousCol], losslessSegments);
                    int taps = Math.Min(size, previousSize);
                    taps = taps == 4 ? 4 : plane != 0 ? 6 : Math.Min(taps, 16);
                    int across = pass == 0 ? 1 : stride, along = pass == 0 ? stride : 1;
                    int offset = y * stride + x;
                    for (int i = 0; i < 4; i++)
                        DeblockSample(pixels, offset + i * along, across, level, limit << depthShift,
                            boundaryLimit << depthShift, taps, depthShift);
                }
        }
    }

    private static int Level(IntraBlock block, int level, Av1IntraDeblock filter, sbyte[]? segmentDeltas, int component)
    {
        level = Math.Clamp(level + block.Deblocking.Level(component), 0, 63);
        if (segmentDeltas is not null) level = Math.Clamp(level + segmentDeltas[block.Segment * 4 + component], 0, 63);
        if (!filter.DeltaEnabled) return level;
        var deltas = filter.Deltas!;
        int reference = block.Reference;
        int delta = deltas.References[reference] + (reference == 0 ? 0 : deltas.Modes[block.Mode]);
        return Math.Clamp(level + (delta << (level >> 5)), 0, 63);
    }

    private static int IntraEdgeTransform(IntraBlock block, int plane, int scale, int pass, Av1TransformSize? interSize, int losslessSegments)
    {
        if ((losslessSegments & (1 << block.Segment)) != 0) return 4;
        if (plane == 0)
            return pass == 0 ? interSize?.Width ?? block.TransformWidth : interSize?.Height ?? block.TransformHeight;
        return Math.Clamp((pass == 0 ? block.Width : block.Height) * 4 / scale, 4, 32);
    }

    private static void DeblockSample(Span<int> data, int at, int step, int level, int limit, int boundaryLimit, int taps, int depthShift)
    {
        int p = data[at - step], q = data[at], a = data[at - 2 * step], b = data[at + step];
        if (2 * Math.Abs(p - q) + Math.Abs(a - b) / 2 > boundaryLimit) return;
        bool flat = taps > 4;
        for (int i = 1; i <= Math.Min(3, taps / 2 - 1); i++)
        {
            int l = at - i * step, r = at + i * step;
            if (Math.Abs(data[l] - data[l - step]) > limit || Math.Abs(data[r] - data[r - step]) > limit) return;
            flat &= Math.Abs(data[l - step] - p) <= (1 << depthShift) && Math.Abs(data[r] - q) <= (1 << depthShift);
        }
        if (!flat)
        {
            NarrowEdge(data, at, step, level, p, q, a, b, depthShift);
            return;
        }
        bool wide = taps == 16;
        for (int i = 4; wide && i <= 6; i++)
            wide = Math.Abs(data[at - (i + 1) * step] - p) <= (1 << depthShift) &&
                Math.Abs(data[at + i * step] - q) <= (1 << depthShift);
        int radius = taps == 6 ? 2 : wide ? 6 : 3;
        WideEdge(data, at, step, radius, taps == 6 || wide ? 1 : 0, wide ? 4 : 3);
    }

    private static void ChromaEdge(Span<int> data, int at, int step, int level, bool wide)
    {
        int p = data[at - step], q = data[at], a = data[at - 2 * step], b = data[at + step];
        if (2 * Math.Abs(p - q) + Math.Abs(a - b) / 2 > 3 * level + 4 ||
            Math.Abs(a - p) > level || Math.Abs(b - q) > level) return;
        if (wide)
        {
            int p2 = data[at - 3 * step], q2 = data[at + 2 * step];
            if (Math.Abs(p2 - a) > level || Math.Abs(q2 - b) > level) return;
            if (Math.Abs(a - p) <= 1 && Math.Abs(b - q) <= 1 && Math.Abs(p2 - p) <= 1 && Math.Abs(q2 - q) <= 1)
            {
                WideEdge(data, at, step, radius: 2, center: 1, shift: 3);
                return;
            }
        }
        NarrowEdge(data, at, step, level, p, q, a, b);
    }

    private static void Edge(int[] data, int at, int step, int level, bool wide)
    {
        int p = data[at - step], q = data[at], a = data[at - 2 * step], b = data[at + step];
        if (2 * Math.Abs(p - q) + Math.Abs(a - b) / 2 > 3 * level + 4) return;
        bool flat = true;
        for (int i = 1; i <= 3; i++)
        {
            int l = at - i * step, r = at + i * step;
            if (Math.Abs(data[l] - data[l - step]) > level || Math.Abs(data[r] - data[r - step]) > level) return;
            flat &= Math.Abs(data[l - step] - p) <= 1 && Math.Abs(data[r] - q) <= 1;
        }
        if (flat)
        {
            for (int i = 4; wide && i <= 6; i++)
                wide = Math.Abs(data[at - (i + 1) * step] - p) <= 1 && Math.Abs(data[at + i * step] - q) <= 1;
            WideEdge(data, at, step, radius: wide ? 6 : 3, center: wide ? 1 : 0, shift: wide ? 4 : 3);
            return;
        }
        NarrowEdge(data, at, step, level, p, q, a, b);
    }

    private static void WideEdge(Span<int> data, int at, int step, int radius, int center, int shift)
    {
        Span<int> values = stackalloc int[12];
        for (int i = -radius; i < radius; i++)
        {
            int sum = 0;
            for (int j = -radius; j <= radius; j++)
                sum += data[at + Math.Clamp(i + j, -radius - 1, radius) * step] * (Math.Abs(j) <= center ? 2 : 1);
            values[i + radius] = (sum + (1 << (shift - 1))) >> shift;
        }
        for (int i = -radius; i < radius; i++) data[at + i * step] = values[i + radius];
    }

    private static void NarrowEdge(Span<int> data, int at, int step, int level, int p, int q, int a, int b, int depthShift = 0)
    {
        int half = 128 << depthShift, max = 2 * half - 1;
        bool sharp = Math.Max(Math.Abs(a - p), Math.Abs(b - q)) > ((level >> 4) << depthShift);
        int delta = Math.Clamp((sharp ? Math.Clamp(a - b, -half, half - 1) : 0) + 3 * (q - p), -half, half - 1);
        int right = Math.Min(half - 1, delta + 4) >> 3;
        data[at] = Math.Clamp(q - right, 0, max);
        data[at - step] = Math.Clamp(p + (Math.Min(half - 1, delta + 3) >> 3), 0, max);
        if (sharp) return;
        int outer = (right + 1) >> 1;
        data[at + step] = Math.Clamp(b - outer, 0, max);
        data[at - 2 * step] = Math.Clamp(a + outer, 0, max);
    }

    private static int Direction(int[] source, int start, int stride, out int variance, int depthShift = 0)
    {
        Span<int> sums = stackalloc int[120];
        sums.Clear();
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
            {
                int value = (source[start + y * stride + x] >> depthShift) - 128;
                sums[y + x] += value;
                sums[15 + y + x / 2] += value;
                sums[30 + y] += value;
                sums[48 + y - x / 2] += value;
                sums[67 + y - x] += value;
                sums[78 + x - y / 2] += value;
                sums[90 + x] += value;
                sums[105 + x + y / 2] += value;
            }
        Span<int> score = stackalloc int[8];
        int best = 0;
        for (int d = 0; d < 8; d++)
        {
            int total = 0;
            int count = d % 4 == 0 ? 15 : d % 2 == 0 ? 8 : 11;
            for (int i = 0; i < count; i++)
            {
                int length = Math.Min(8, Math.Min(i + 1, count - i) * (count == 15 ? 1 : count == 11 ? 2 : 8));
                int value = sums[d * 15 + i];
                total += value * value * (840 / length);
            }
            score[d] = total;
            if (total > score[best]) best = d;
        }
        variance = (score[best] - score[best ^ 4]) >> 10;
        return best;
    }

    private static ReadOnlySpan<int> CdefX => [1, 2, 1, 2, 1, 2, 1, 2, 1, 2, 0, 1, 0, 0, 0, -1];
    private static ReadOnlySpan<int> CdefY => [-1, -2, 0, -1, 0, 0, 0, 1, 1, 2, 1, 2, 1, 2, 1, 2];

    private static void FilterInteriorBlock(int[] source, int[] pixels, int stride, int x, int y, int direction, int strength)
    {
        int primary0 = Offset(direction, 0, stride), primary1 = Offset(direction, 1, stride);
        int left0 = Offset((direction + 6) & 7, 0, stride), left1 = Offset((direction + 6) & 7, 1, stride);
        int right0 = Offset((direction + 2) & 7, 0, stride), right1 = Offset((direction + 2) & 7, 1, stride);
        var primaryThreshold = Vector128.Create(strength);
        int primaryShift = Math.Max(0, 3 - BitOperations.Log2((uint)strength));
        var secondaryThreshold = Vector128.Create(1);
        for (int row = y; row < y + 8; row++)
            for (int col = x; col < x + 8; col += 4)
            {
                int position = row * stride + col;
                var center = Vector128.LoadUnsafe(ref source[position]);
                var min = center;
                var max = center;
                var first = Pair(primary0, primaryThreshold, primaryShift);
                var second = Pair(primary1, primaryThreshold, primaryShift);
                var primary = (strength & 1) == 0 ? (first << 2) + (second << 1) : (first + second) * 3;
                var secondary = ((Pair(left0, secondaryThreshold, 3) + Pair(right0, secondaryThreshold, 3)) << 1) +
                    Pair(left1, secondaryThreshold, 3) + Pair(right1, secondaryThreshold, 3);
                var sum = primary + secondary;
                var rounding = Vector128.Create(8) + Vector128.LessThan(sum, Vector128<int>.Zero);
                var value = center + ((sum + rounding) >> 4);
                Vector128.Max(min, Vector128.Min(max, value)).CopyTo(pixels.AsSpan(position, 4));

                Vector128<int> Pair(int offset, Vector128<int> threshold, int shift)
                {
                    var a = Vector128.LoadUnsafe(ref source[position + offset]);
                    var b = Vector128.LoadUnsafe(ref source[position - offset]);
                    min = Vector128.Min(min, Vector128.Min(a, b));
                    max = Vector128.Max(max, Vector128.Max(a, b));
                    return Constrain(a - center, threshold, shift) + Constrain(b - center, threshold, shift);
                }
            }

        static int Offset(int direction, int tap, int stride) =>
            CdefY[direction * 2 + tap] * stride + CdefX[direction * 2 + tap];

        static Vector128<int> Constrain(Vector128<int> difference, Vector128<int> threshold, int shift)
        {
            var sign = Vector128.LessThan(difference, Vector128<int>.Zero);
            var magnitude = (difference ^ sign) - sign;
            var clipped = Vector128.Min(magnitude, Vector128.Max(Vector128<int>.Zero, threshold - (magnitude >> shift)));
            return (clipped ^ sign) - sign;
        }
    }

    private static int Filter(int[] data, int stride, int rows, int x, int y, int dir, int strength, int damping = 3,
        int secondary = 1, int depthShift = 0)
    {
        int center = data[y * stride + x], min = center, max = center, sum = 0;
        for (int offset = -2; offset <= 2; offset += 2)
        {
            int threshold = offset == 0 ? strength : secondary;
            int shift = Math.Max(0, damping - BitOperations.Log2((uint)threshold));
            for (int k = 0; k < 2; k++)
            {
                int tap = offset != 0 ? 2 - k : ((strength >> depthShift) & 1) != 0 ? 3 : 4 - 2 * k;
                int index = ((dir + offset) & 7) * 2 + k;
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    int col = x + sign * CdefX[index], row = y + sign * CdefY[index];
                    if ((uint)col >= stride || (uint)row >= rows) continue;
                    int neighbor = data[row * stride + col];
                    min = Math.Min(min, neighbor);
                    max = Math.Max(max, neighbor);
                    int diff = Math.Abs(neighbor - center);
                    sum += tap * Math.Sign(neighbor - center) * Math.Clamp(threshold - (diff >> shift), 0, diff);
                }
            }
        }
        return Math.Clamp(center + ((sum + (sum < 0 ? 7 : 8)) >> 4), min, max);
    }
}
