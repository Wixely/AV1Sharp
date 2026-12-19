using System.Buffers.Binary;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace AV1Sharp;

// Offsets are signed quarter pixels on the luma grid.
internal readonly record struct VideoMotion(int X, int Y, bool Older = false, bool FineX = false, bool FineY = false)
{
    internal const int MaximumTranslation = 32;
    internal const int MaximumLocalTranslation = 64;
    internal const int MaximumWideLocalTranslation = 128;
    internal const int MaximumExtendedLocalTranslation = 256;
    internal const int MaximumFarLocalTranslation = 512;
    internal bool HasFinePhase => FineX || FineY;
    internal bool NeedsInterpolation => HasFinePhase || ((X | Y) & 7) != 0;
    internal int EighthX => 2 * X + (FineX ? 1 : 0);
    internal int EighthY => 2 * Y + (FineY ? 1 : 0);
    internal static VideoMotion FromEighths(int x, int y, bool older) =>
        new(x >> 1, y >> 1, older, (x & 1) != 0, (y & 1) != 0);

    private static readonly VideoMotion[] Coarse = BuildCoarse();

    private static VideoMotion[] BuildCoarse()
    {
        var offsets = new List<VideoMotion>();
        AddGrid(MaximumTranslation / 4, 2);
        AddGrid(1, 1);
        return offsets.ToArray();

        void AddGrid(int radius, int spacing)
        {
            for (int dy = -radius; dy <= radius; dy += spacing)
                for (int dx = -radius; dx <= radius; dx += spacing)
                    if (dx != 0 || dy != 0) offsets.Add(new(dx * 4, dy * 4));
        }
    }

    // Reserve the first reference name for stationary blocks on the last picture.
    public static VideoMotion[] Estimate(ReadOnlySpan<byte> current, byte[] previous, int width, int height, byte[]? older,
        int futureDistance = 0)
    {
        var votes = new long[Coarse.Length];
        int moving = 0;
        long baseline = 0, remaining = 0;
        for (int y = 0; y < height; y += 8)
            for (int x = 0; x < width; x += 8)
            {
                const int size = 8;
                int stationary = default(VideoMotion).Error(current, previous, width, height, x, y, size, 2, int.MaxValue);
                if (stationary <= size * size / 4) continue;
                moving++;
                baseline += stationary;
                int best = stationary, index = 0;
                for (int i = 0; i < votes.Length; i++)
                {
                    var motion = Coarse[i];
                    int cost = motion.Error(current, previous, width, height, x, y, size, 2, best)
                        + (Math.Abs(motion.X) + Math.Abs(motion.Y)) / 4;
                    if (cost < best) { best = cost; index = i; }
                }
                votes[index] += stationary - best;
                remaining += best;
            }
        bool cleanPan = remaining * 4 < baseline;
        bool filterWeakCoarseCandidates = moving * 2 < width * height / 64 || cleanPan;
        var candidates = new List<VideoMotion> { default };
        foreach (int i in Enumerable.Range(0, votes.Length).OrderByDescending(i => votes[i]))
        {
            if (candidates.Count == 7 || votes[i] == 0) break;
            // Odd shifts need interpolated chroma. Require a majority of the error
            // reduction on clean pans and at least 5% of the initial error otherwise.
            if (filterWeakCoarseCandidates && Coarse[i].NeedsInterpolation && votes[i] * (cleanPan ? 2 : 20) <= baseline) continue;
            candidates.Add(Coarse[i]);
        }
        // Clean whole-frame pans and frames without measured motion need no refinement.
        if ((cleanPan || moving == 0) && futureDistance == 0)
        {
            var coarse = new VideoMotion[7];
            candidates.CopyTo(coarse);
            return coarse;
        }
        int coarseCount = Math.Min(candidates.Count, 3);
        for (int i = 1; i < coarseCount; i++)
        {
            VideoMotion motion = candidates[i];
            for (int dy = -2; dy <= 2; dy += 2)
                for (int dx = -2; dx <= 2; dx += 2)
                {
                    if (dx == 0 && dy == 0) continue;
                    var candidate = new VideoMotion(motion.X + dx, motion.Y + dy);
                    if (Math.Abs(candidate.X) <= MaximumTranslation && Math.Abs(candidate.Y) <= MaximumTranslation &&
                        !candidates.Contains(candidate))
                        candidates.Add(candidate);
                }
        }
        for (int dy = -2; dy <= 2; dy++)
            for (int dx = -2; dx <= 2; dx++)
                if (dx != 0 || dy != 0) candidates.Add(new(dx, dy));

        if (older != null)
            for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                    candidates.Add(new(dx, dy, true));

        if (futureDistance > 0)
        {
            for (int i = 1; i < coarseCount; i++)
            {
                var reverse = new VideoMotion(-candidates[i].X * futureDistance, -candidates[i].Y * futureDistance, true);
                for (int dy = -2; dy <= 2; dy += 2)
                    for (int dx = -2; dx <= 2; dx += 2)
                    {
                        var candidate = reverse with { X = reverse.X + dx, Y = reverse.Y + dy };
                        if (Math.Abs(candidate.X) <= MaximumTranslation && Math.Abs(candidate.Y) <= MaximumTranslation &&
                            !candidates.Contains(candidate))
                            candidates.Add(candidate);
                    }
            }
        }

        return RankCandidates(current, previous, width, height, candidates, older);
    }

    // Sample one 8x8 block in each 16x16 region. The log cost rewards relative
    // reductions in prediction error without letting a single bright edge dominate.
    private static VideoMotion[] RankCandidates(ReadOnlySpan<byte> current, byte[] previous,
        int width, int height, List<VideoMotion> candidates, byte[]? older)
    {
        int count = ((width + 15) / 16) * ((height + 15) / 16);
        var scores = new ushort[candidates.Count * count];
        for (int i = 0; i < candidates.Count; i++)
        {
            var m = candidates[i];
            var source = m.Older ? older! : previous;
            int fx = m.X & 3, fy = m.Y & 3;
            int k = i * count;
            for (int y = 0; y < height; y += 16)
                for (int x = 0; x < width; x += 16)
                {
                    int error = 0;
                    for (int v = y + 1; v < y + 8; v += 2)
                    {
                        int a = Math.Clamp(v + (m.Y >> 2), 0, height - 1) * width;
                        int b = Math.Clamp(v + (m.Y >> 2) + 1, 0, height - 1) * width;
                        for (int u = x + 1; u < x + 8; u += 2)
                        {
                            int l = Math.Clamp(u + (m.X >> 2), 0, width - 1);
                            int r = Math.Clamp(u + (m.X >> 2) + 1, 0, width - 1);
                            int top = (4 - fx) * source[a + l] + fx * source[a + r];
                            int bottom = (4 - fx) * source[b + l] + fx * source[b + r];
                            int diff = current[v * width + u] - (((4 - fy) * top + fy * bottom + 8) >> 4);
                            error += diff * diff;
                        }
                    }
                    scores[k++] = (ushort)(100 * Math.Log2(128 + error) + (m.Older ? 10 : 0));
                }
        }
        // Row zero holds the best score already available to each block.
        var result = new VideoMotion[7];
        for (int slot = 1; slot < result.Length; slot++)
        {
            int gain = 0, choice = 0;
            for (int i = 1; i < candidates.Count; i++)
            {
                int improvement = 0;
                for (int b = 0; b < count; b++)
                    improvement += Math.Max(0, scores[b] - scores[i * count + b]);
                if (improvement > gain) { gain = improvement; choice = i; }
            }
            if (choice == 0) break;
            result[slot] = candidates[choice];
            for (int b = 0; b < count; b++)
                scores[b] = Math.Min(scores[b], scores[choice * count + b]);
        }
        return result;
    }

    internal void Shift(byte[] reference, byte[] result, int width, int height)
    {
        int offset = 0;
        for (int plane = 0; plane < 3; plane++)
        {
            int scale = plane == 0 ? 1 : 2;
            int stride = width / scale, rows = height / scale;
            int dx = X * 2 / scale, dy = Y * 2 / scale;
            int fx = dx & 7, fy = dy & 7;
            var tl = Vector128.Create((ushort)((8 - fx) * (8 - fy)));
            var tr = Vector128.Create((ushort)(fx * (8 - fy)));
            var bl = Vector128.Create((ushort)((8 - fx) * fy));
            var br = Vector128.Create((ushort)(fx * fy));
            int start = Math.Max(0, -(dx >> 3));
            int end = Math.Min(stride, stride - 1 - (dx >> 3));
            for (int y = 0; y < rows; y++)
            {
                int x = 0;
                if (!HasFinePhase && Sse2.IsSupported)
                {
                    int sy = y + (dy >> 3);
                    int a = offset + Math.Clamp(sy, 0, rows - 1) * stride + (dx >> 3);
                    int b = offset + Math.Clamp(sy + 1, 0, rows - 1) * stride + (dx >> 3);
                    for (; x < start; x++)
                        result[offset + y * stride + x] = Sample(reference, offset, stride, rows, x, y, scale);
                    for (; x + 8 <= end; x += 8)
                    {
                        var top = LoadEight(reference, a + x) * tl + LoadEight(reference, a + x + 1) * tr;
                        var bottom = LoadEight(reference, b + x) * bl + LoadEight(reference, b + x + 1) * br;
                        var rounded = (top + bottom + Vector128.Create((ushort)32)) >> 6;
                        var samples = Sse2.PackUnsignedSaturate(rounded.AsInt16(), Vector128<short>.Zero);
                        samples.GetLower().CopyTo(result.AsSpan(offset + y * stride + x));
                    }
                }
                for (; x < stride; x++)
                    result[offset + y * stride + x] = Sample(reference, offset, stride, rows, x, y, scale);
            }
            offset += stride * rows;
        }
    }

    private static Vector128<ushort> LoadEight(byte[] source, int index) =>
        Sse2.UnpackLow(LoadRow(source.AsSpan(index), 8), Vector128<byte>.Zero).AsUInt16();

    // Bilinear weights in eighths cover both luma quarter pixels and 4:2:0
    // chroma eighth pixels. Horizontal filtering is exact at this precision.
    internal byte Sample(byte[] reference, int offset, int stride, int rows, int x, int y, int scale)
    {
        int bits = HasFinePhase ? 4 : 3;
        return (byte)((SampleBilinear(reference, offset, stride, rows, x, y, scale, bits) + (1 << (2 * bits - 1))) >> (2 * bits));
    }

    internal int SampleCompound(byte[] reference, int offset, int stride, int rows, int x, int y, int scale)
    {
        int bits = HasFinePhase ? 4 : 3;
        return (SampleBilinear(reference, offset, stride, rows, x, y, scale, bits) + (1 << (2 * bits - 5))) >> (2 * bits - 4);
    }

    internal int CompoundSearchError(ReadOnlySpan<byte> original, ReadOnlySpan<byte> reference, ReadOnlySpan<short> fixedSamples,
        int width, int height, int left, int top, int size, int limit)
    {
        int dx = EighthX >> 3, dy = EighthY >> 3;
        int fx = EighthX & 7, fy = EighthY & 7;
        int tl = (8 - fx) * (8 - fy), tr = fx * (8 - fy), bl = (8 - fx) * fy, br = fx * fy;
        int sample = 0, error = 0;
        for (int y = top + 1; y < top + size && error < limit; y += 2)
        {
            int a = Math.Clamp(y + dy, 0, height - 1) * width, b = Math.Clamp(y + dy + 1, 0, height - 1) * width;
            for (int x = left + 1; x < left + size; x += 2)
            {
                int l = Math.Clamp(x + dx, 0, width - 1), r = Math.Clamp(x + dx + 1, 0, width - 1);
                int value = (tl * reference[a + l] + tr * reference[a + r] + bl * reference[b + l] + br * reference[b + r] + 2) >> 2;
                int difference = original[y * width + x] - ((value + fixedSamples[sample++] + 16) >> 5);
                error += difference * difference;
            }
        }
        return error;
    }

    private int SampleBilinear(byte[] reference, int offset, int stride, int rows, int x, int y, int scale, int bits)
    {
        int dx = (bits == 4 ? EighthX : X) * 2 / scale, dy = (bits == 4 ? EighthY : Y) * 2 / scale;
        int one = 1 << bits;
        int fx = dx & (one - 1), fy = dy & (one - 1);
        int sx = x + (dx >> bits), sy = y + (dy >> bits);
        int a = offset + Math.Clamp(sy, 0, rows - 1) * stride;
        int b = offset + Math.Clamp(sy + 1, 0, rows - 1) * stride;
        int l = Math.Clamp(sx, 0, stride - 1), r = Math.Clamp(sx + 1, 0, stride - 1);
        int top = (one - fx) * reference[a + l] + fx * reference[a + r];
        int bottom = (one - fx) * reference[b + l] + fx * reference[b + r];
        return (one - fy) * top + fy * bottom;
    }

    public static int Select(VideoMotion[] motions, byte[][] references, ReadOnlySpan<byte> current, int width, int height,
        int x, int y, int size, int predicted, int step, bool prefiltered = false)
    {
        // A 16x16 prediction survives only if its squared error is at most step * step.
        // Cauchy-Schwarz bounds the absolute error across its 384 I420 samples.
        int penalty = Math.Max(1, step / 8);
        int best = size == 16 ? 20 * step + penalty + 1 : int.MaxValue;
        int index = -1;
        for (int i = 0; i < references.Length; i++)
        {
            var previous = references[i];
            if (i > 0 && motions[i] == default) continue;
            VideoMotion offsetMotion = prefiltered || motions[i].NeedsInterpolation ? default : motions[i];
            int cost = offsetMotion.Error(current, previous, width, height, x, y, size, 1, best) + (i == predicted ? 0 : penalty);
            if (cost >= best) continue;
            var chroma = new VideoMotion(offsetMotion.X / 2, offsetMotion.Y / 2);
            for (int plane = 0; plane < 2 && cost < best; plane++)
            {
                int offset = width * height + plane * (width * height / 4);
                cost += chroma.Error(current[offset..], previous.AsSpan(offset), width / 2, height / 2,
                    x / 2, y / 2, size / 2, 1, best - cost);
            }
            if (cost < best) { best = cost; index = i; }
        }
        return index;
    }

    internal int Error(ReadOnlySpan<byte> current, ReadOnlySpan<byte> previous, int width, int height, int left, int top,
        int size, int step, int limit)
    {
        int score = 0;
        int dx = X / 4, dy = Y / 4;
        // Limit the influence of a newly exposed edge on the rest of the block.
        if (Sse2.IsSupported && left + dx >= 0 && left + dx + size <= width && top + dy >= 0 && top + dy + size <= height)
        {
            int offset = (top + step / 2) * width + left;
            int displacement = dy * width + dx;
            var cap = step == 1 ? Vector128.Create((byte)32) : Vector128.Create((ushort)0x2000).AsByte();
            for (int row = step / 2; row < size && score < limit; row += step, offset += step * width)
            {
                var a = LoadRow(current[offset..], size);
                var b = LoadRow(previous[(offset + displacement)..], size);
                var difference = Sse2.Or(Sse2.SubtractSaturate(a, b), Sse2.SubtractSaturate(b, a));
                var sums = Sse2.SumAbsoluteDifferences(Sse2.Min(cap, difference), Vector128<byte>.Zero);
                score += sums.GetElement(0) + sums.GetElement(4);
            }
            return score;
        }
        for (int y = top + step / 2; y < top + size && score < limit; y += step)
        {
            int start = Math.Clamp(y + dy, 0, height - 1) * width;
            for (int x = left + step / 2; x < left + size; x += step)
                score += Math.Min(32, Math.Abs(current[y * width + x] - previous[start + Math.Clamp(x + dx, 0, width - 1)]));
        }
        return score;
    }

    private static Vector128<byte> LoadRow(ReadOnlySpan<byte> pixels, int size) => size switch
    {
        4 => Vector128.CreateScalar(BinaryPrimitives.ReadUInt32LittleEndian(pixels)).AsByte(),
        8 => Vector128.CreateScalar(BinaryPrimitives.ReadUInt64LittleEndian(pixels)).AsByte(),
        _ => Vector128.Create(pixels)
    };
}
