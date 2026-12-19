namespace AV1Sharp;

// Overlapped block motion compensation for the 8-bit square inter subset.
internal sealed class VideoOverlap(int width, int height, byte[] past, byte[]? older, VideoMotion[] globals,
    int[,] segments, int[,] sizes, CompoundMvStack.Prediction[,] vectors, bool regular, VideoSwitchableFilter? filters,
    bool affine, bool[,]? intra = null)
{
    internal int Improvement(ReadOnlySpan<byte> original, byte[] reference, VideoMotion motion,
        int x, int y, int units, WarpedPrediction warp)
    {
        int size = units * 8;
        Span<int> simple = stackalloc int[size * size];
        Span<int> blended = stackalloc int[size * size];
        Predict(reference, 0, x, y, units, motion, 0, simple);
        simple.CopyTo(blended);
        Blend(blended, 0, x, y, units);
        if (warp.Valid) warp.Predict(reference, width, height, x * 8, y * 8, size, 0, simple);
        int improvement = 0;
        for (int row = 0; row < size; row++)
            for (int col = 0; col < size; col++)
            {
                int pixel = original[(y * 8 + row) * width + x * 8 + col];
                int i = row * size + col;
                int a = simple[i] - pixel, b = blended[i] - pixel;
                improvement += a * a - b * b;
            }
        return improvement;
    }

    internal void Predict(byte[] reference, int plane, int x, int y, int units,
        VideoMotion motion, int filter, Span<int> output)
    {
        int scale = plane == 0 ? 1 : 2;
        int size = units * 8 / scale;
        PredictRegion(reference, plane, x * 8 / scale, y * 8 / scale, size, size, motion, filter, output);
    }

    internal void Blend(Span<int> prediction, int plane, int x, int y, int units)
    {
        int scale = plane == 0 ? 1 : 2;
        int size = units * 8 / scale;
        int depth = Math.Min(size / 2, 32 / scale);
        int limit = Math.Min(4, System.Numerics.BitOperations.Log2((uint)units) + 1);
        var weights = Mask(depth);
        Span<int> overlap = stackalloc int[size * depth];
        if (y != 0 && size >= 8) BlendEdge(prediction, overlap, weights, above: true);
        if (x != 0) BlendEdge(prediction, overlap, weights, above: false);

        void BlendEdge(Span<int> block, Span<int> buffer, ReadOnlySpan<byte> mask, bool above)
        {
            int position = 0;
            for (int candidate = 0; candidate < limit && position < units;)
            {
                int col = above ? x + position : x - 1, row = above ? y - 1 : y + position;
                int step = Math.Clamp(sizes[row, col], 1, 8);
                if (intra?[row, col] == true)
                {
                    position += step;
                    continue;
                }
                candidate++;
                int span = Math.Min(units - position, step) * 8 / scale;
                int segment = segments[row, col];
                var motion = segment == 7 || (affine && segment == VideoGlobalMotion.Segment) ?
                    vectors[row, col].Past : globals[segment];
                int offset = position * 8 / scale;
                int px = x * 8 / scale + (above ? offset : 0), py = y * 8 / scale + (above ? 0 : offset);
                int w = above ? span : depth, h = above ? depth : span;
                PredictRegion(motion.Older ? older! : past, plane, px, py, w, h, motion,
                    filters?.FilterAt(col, row) ?? 0, buffer);
                int start = above ? offset : offset * size;
                for (int i = 0; i < h; i++)
                    for (int j = 0; j < w; j++)
                    {
                        int weight = mask[above ? i : j];
                        int index = start + i * size + j;
                        block[index] = (weight * block[index] + (64 - weight) * buffer[i * w + j] + 32) >> 6;
                    }
                position += step;
            }
        }
    }

    internal static ReadOnlySpan<byte> Mask(int depth) => depth switch
    {
        2 => [45, 64],
        4 => [39, 50, 59, 64],
        8 => [36, 42, 48, 53, 57, 61, 64, 64],
        16 => [34, 37, 40, 43, 46, 49, 52, 54, 56, 58, 60, 61, 64, 64, 64, 64],
        _ => [33, 35, 36, 38, 40, 41, 43, 44, 45, 47, 48, 50, 51, 52, 53, 55,
            56, 57, 58, 59, 60, 60, 61, 62, 64, 64, 64, 64, 64, 64, 64, 64]
    };

    private void PredictRegion(byte[] reference, int plane, int x, int y, int w, int h,
        VideoMotion motion, int filter, Span<int> output)
    {
        int scale = plane == 0 ? 1 : 2;
        int stride = width / scale, rows = height / scale;
        int offset = plane == 0 ? 0 : width * height + (plane - 1) * stride * rows;
        if (regular && motion.NeedsInterpolation)
            VideoInterpolation.PredictRectangle(reference.AsSpan(offset), stride, rows, x, y, w, h, motion, scale, filter, output);
        else
            for (int row = 0; row < h; row++)
                for (int col = 0; col < w; col++)
                    output[row * w + col] = motion.Sample(reference, offset, stride, rows, x + col, y + row, scale);
    }
}
