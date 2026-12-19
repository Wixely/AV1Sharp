namespace AV1Sharp;

internal sealed class LocalWarpMode(bool[,]? intra = null)
{
    // Square block contexts from AV1 section 10.4.
    private readonly AdaptiveCdf[] modes = [new([7651, 24760, 32768]), new([19419, 26810, 32768]),
        new([26260, 29116, 32768]), new([29516, 30701, 32768])];
    private readonly AdaptiveCdf[] useOverlap =
        [new([10437, 32768]), new([17432, 32768]), new([25817, 32768]), new([30128, 32768])];
    private readonly WarpedPrediction.Sample[] samples = new WarpedPrediction.Sample[8];

    internal void TransferCdfs(Av1FrameCdfs state, bool save)
    {
        state.Transfer(nameof(LocalWarpMode) + nameof(modes), save, modes);
        state.Transfer(nameof(LocalWarpMode) + nameof(useOverlap), save, useOverlap);
    }

    internal WarpedPrediction Transfer(SymbolReader? reader, SymbolWriter writer, int[,] segments, int[,] sizes,
        CompoundMvStack.Prediction[,] vectors, VideoMotion[] globals, int x, int y, int units,
        int reference, VideoMotion vector, bool considerWarp, ReadOnlySpan<byte> source, byte[] referencePicture,
        bool regular, int quantizer, VideoOverlap? overlap, out bool signalled, out bool overlapping)
    {
        signalled = false;
        overlapping = false;
        // Warp samples come from neighbours with one matching reference.
        if (x == 0 && y == 0) return default;
        if (intra is not null && !HasOverlappableNeighbor()) return default;
        int count = FindSamples(segments, sizes, vectors, globals, x, y, units, reference, vector);
        int context = System.Numerics.BitOperations.Log2((uint)units);
        AdaptiveCdf cdf = count == 0 ? useOverlap[context] : modes[context];
        if (reader is not null)
        {
            int symbol = reader.Read(cdf);
            overlapping = symbol == 1;
            signalled = symbol == 2;
            return signalled ? WarpedPrediction.Fit(samples.AsSpan(0, count), x * 8, y * 8, units * 8, vector) : default;
        }

        var warp = count == 0 || !considerWarp ? default :
            WarpedPrediction.Fit(samples.AsSpan(0, count), x * 8, y * 8, units * 8, vector);
        if (warp.Valid && !PreferWarp(warp, source, referencePicture, sizes.GetLength(1) * 8, sizes.GetLength(0) * 8,
            x * 8, y * 8, units * 8, vector, regular, quantizer, cdf)) warp = default;
        if (considerWarp && overlap is not null)
        {
            int improvement = overlap.Improvement(source, referencePicture, vector, x, y, units, warp);
            int step = CoefficientTables.AcQuant[quantizer];
            int currentProbability = warp.Valid ? 32768 - cdf.Values[1] : cdf.Values[0];
            int overlapProbability = cdf.Values[1] - cdf.Values[0];
            double extraBits = Math.Log2((double)Math.Max(1, currentProbability) / Math.Max(1, overlapProbability));
            if (improvement > Math.Max(0, extraBits) * .6 * step * step / 64)
            {
                overlapping = true;
                writer.Write(1, cdf);
                return default;
            }
        }
        signalled = warp.Valid;
        writer.Write(signalled ? 2 : 0, cdf);
        return warp;

        bool HasOverlappableNeighbor()
        {
            if (y > 0)
                for (int col = x; col < x + units; col++)
                    if (!intra![y - 1, col]) return true;
            if (x > 0)
                for (int row = y; row < y + units; row++)
                    if (!intra![row, x - 1]) return true;
            return false;
        }
    }

    private int FindSamples(int[,] segments, int[,] sizes, CompoundMvStack.Prediction[,] vectors, VideoMotion[] globals,
        int x, int y, int units, int reference, VideoMotion center)
    {
        int count = 0, scanned = 0;
        bool topLeft = true, topRight = true;
        if (y > 0)
        {
            int above = sizes[y - 1, x];
            if (above >= units)
            {
                int offset = -(x & (above - 1));
                topLeft = offset == 0;
                topRight = offset + above <= units;
                Add(x, y - 1);
            }
            else
                for (int col = x; col < x + units; col += Math.Max(1, sizes[y - 1, col])) Add(col, y - 1);
        }
        if (x > 0)
        {
            int left = sizes[y, x - 1];
            if (left >= units)
            {
                topLeft &= (y & (left - 1)) == 0;
                Add(x - 1, y);
            }
            else
                for (int row = y; row < y + units; row += Math.Max(1, sizes[row, x - 1])) Add(x - 1, row);
        }
        if (topLeft) Add(x - 1, y - 1);
        if (topRight) Add(x + units, y - 1);
        return count == 0 && scanned != 0 ? 1 : count;

        void Add(int col, int row)
        {
            if (scanned == samples.Length || (uint)col >= (uint)sizes.GetLength(1) ||
                (uint)row >= (uint)sizes.GetLength(0)) return;
            int size = sizes[row, col];
            if (size == 0 || intra?[row, col] == true) return;
            int segment = segments[row, col];
            if (segment == 7 && vectors[row, col].Pair.Future >= 0) return;
            int neighborReference = segment == 7 ? vectors[row, col].Pair.Past : segment;
            if (neighborReference != reference) return;
            VideoMotion motion = segment == 7 ? vectors[row, col].Past : globals[segment];
            int difference = Math.Abs(motion.EighthX - center.EighthX) + Math.Abs(motion.EighthY - center.EighthY);
            bool valid = difference <= Math.Max(16, units * 8);
            scanned++;
            if (!valid && scanned > 1) return;
            int midX = (col & ~(size - 1)) * 8 + size * 4 - 1;
            int midY = (row & ~(size - 1)) * 8 + size * 4 - 1;
            samples[count] = new(midX, midY, motion);
            if (valid) count++;
        }
    }

    private static bool PreferWarp(WarpedPrediction warp, ReadOnlySpan<byte> source, byte[] reference, int width, int height,
        int x, int y, int size, VideoMotion motion, bool regular, int quantizer, AdaptiveCdf cdf)
    {
        Span<int> warped = stackalloc int[size * size];
        Span<int> simple = stackalloc int[size * size];
        warp.Predict(reference, width, height, x, y, size, 0, warped);
        if (regular && motion.NeedsInterpolation)
            VideoInterpolation.Predict(reference, width, height, x, y, size, size, motion, 1, false, simple);
        else
            for (int row = 0; row < size; row++)
                for (int col = 0; col < size; col++)
                    simple[row * size + col] = motion.Sample(reference, 0, width, height, x + col, y + row, 1);
        int improvement = 0;
        for (int row = 0; row < size; row++)
            for (int col = 0; col < size; col++)
            {
                int pixel = source[(y + row) * width + x + col];
                int a = simple[row * size + col] - pixel, b = warped[row * size + col] - pixel;
                improvement += a * a - b * b;
            }
        int step = CoefficientTables.AcQuant[quantizer];
        double extraBits = Math.Log2((double)cdf.Values[0] / (32768 - cdf.Values[1]));
        return improvement > Math.Max(0, extraBits) * .6 * step * step / 64;
    }
}
