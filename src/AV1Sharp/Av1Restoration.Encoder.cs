namespace AV1Sharp;

internal sealed partial class Av1Restoration
{
    internal sealed class WienerEncoder
    {
        private readonly int width;
        private readonly int height;
        private readonly int columns;
        private readonly int rows;
        private readonly int unitCount;
        private readonly int[]?[] selected;
        private readonly VideoFrameEntropy? load;
        private readonly VideoFrameEntropy? save;
        private readonly AdaptiveCdf wiener = new([11570, 32768]);
        private readonly int[][] references = [[3, -7, 15, 3, -7, 15], [3, -7, 15, 3, -7, 15], [3, -7, 15, 3, -7, 15]];
        private static ReadOnlySpan<int> Minimum => [-5, -23, -17];
        private static ReadOnlySpan<int> Maximum => [10, 8, 46];

        internal WienerEncoder(int width, int height, VideoFrameEntropy? load, VideoFrameEntropy? save)
        {
            this.width = width;
            this.height = height;
            this.load = load;
            this.save = save;
            columns = Math.Max(1, (width + 32) / 64);
            rows = Math.Max(1, (height + 32) / 64);
            unitCount = rows * columns;
            selected = new int[3 * unitCount][];
        }

        internal void Record(SymbolWriter writer, int x, int y)
        {
            int row = y / 64, column = x / 64;
            if (row < rows && column < columns) writer.RecordRestoration(row * columns + column);
        }

        internal void Write(SymbolWriter writer, int index)
        {
            if (index == 0) load?.Cdfs.Transfer(nameof(wiener), false, wiener);
            for (int plane = 0; plane < references.Length; plane++)
            {
                int[]? taps = selected[plane * unitCount + index];
                writer.Write(taps is null ? 0 : 1, wiener);
                if (taps is null) continue;
                var reference = references[plane];
                for (int axis = 0; axis < 2; axis++)
                    for (int tap = plane == 0 ? 0 : 1; tap < 3; tap++)
                    {
                        int at = axis * 3 + tap;
                        int value = taps[axis * 7 + tap];
                        WriteTap(writer, Minimum[tap], Maximum[tap], tap + 1, reference[at], value);
                        reference[at] = value;
                    }
            }
            if (index == unitCount - 1) save?.Cdfs.Transfer(nameof(wiener), true, wiener);
        }

        internal void Filter(ReadOnlySpan<byte> original, int[] samples, int[] deblocked, int step, int plane)
        {
            int scale = plane == 0 ? 1 : 2;
            int stride = width / scale, planeHeight = height / scale;
            int unit = 64 / scale, overlap = 8 / scale, granularity = 4 / scale;
            var filter = new Av1Restoration([], 8, 8);
            var source = new Source((int[])samples.Clone(), deblocked, stride, stride, planeHeight);
            var candidate = new int[samples.Length];
            double rate = .15 * step * step / 64 * 24;
            for (int row = 0; row < rows; row++)
                for (int col = 0; col < columns; col++)
                {
                    int left = col * unit, top = Math.Max(0, row * unit - overlap);
                    int right = col == columns - 1 ? stride : left + unit;
                    int bottom = row == rows - 1 ? planeHeight : (row + 1) * unit - overlap;
                    int[]? taps = Fit(original, source, left, top, right, bottom, unit, overlap, plane == 0 ? 0 : 1);
                    if (taps is null) continue;
                    long gain = 0;
                    for (int y = top; y < bottom; y += granularity)
                    {
                        int first = ((y + overlap) / unit) * unit - overlap;
                        var stripe = source with { FirstLine = first, LastLine = first + unit - 1 };
                        for (int x = left; x < right; x += granularity)
                            filter.Wiener(stripe, taps, candidate, x, y, Math.Min(granularity, right - x), Math.Min(granularity, bottom - y));
                    }
                    for (int y = top; y < bottom; y++)
                        for (int x = left; x < right; x++)
                        {
                            int i = y * stride + x;
                            int a = original[i] - samples[i], b = original[i] - candidate[i];
                            gain += a * a - b * b;
                        }
                    if (gain <= rate) continue;
                    selected[plane * unitCount + row * columns + col] = taps;
                    for (int y = top; y < bottom; y++)
                        candidate.AsSpan(y * stride + left, right - left).CopyTo(samples.AsSpan(y * stride + left));
                }
        }

        private static int[]? Fit(ReadOnlySpan<byte> original, Source source, int left, int top, int right, int bottom,
            int unit, int overlap, int firstTap)
        {
            Span<long> matrix = stackalloc long[36];
            Span<long> target = stackalloc long[6];
            Span<int> difference = stackalloc int[6];
            matrix.Clear();
            target.Clear();
            for (int y = top; y < bottom; y += 2)
            {
                int first = ((y + overlap) / unit) * unit - overlap;
                var stripe = source with { FirstLine = first, LastLine = first + unit - 1 };
                for (int x = left; x < right; x += 2)
                {
                    int index = y * source.Stride + x;
                    int value = source.Deringed[index], error = original[index] - value;
                    for (int i = 0; i < 3; i++)
                    {
                        int delta = 3 - i;
                        difference[i] = stripe.Sample(x, y - delta) + stripe.Sample(x, y + delta) - 2 * value;
                        difference[3 + i] = stripe.Sample(x - delta, y) + stripe.Sample(x + delta, y) - 2 * value;
                    }
                    for (int i = 0; i < 6; i++)
                    {
                        target[i] += 128 * error * difference[i];
                        for (int j = 0; j < 6; j++) matrix[i * 6 + j] += difference[i] * difference[j];
                    }
                }
            }
            Span<int> values = stackalloc int[6];
            values.Clear();
            for (int pass = 0; pass < 6; pass++)
                for (int i = 5; i >= 0; i--)
                {
                    if (i % 3 < firstTap) continue;
                    long numerator = target[i];
                    for (int j = 0; j < 6; j++)
                        if (j != i) numerator -= matrix[i * 6 + j] * values[j];
                    values[i] = Math.Clamp((int)Math.Round((double)numerator / (matrix[i * 6 + i] + 1)), Minimum[i % 3], Maximum[i % 3]);
                }
            if (!values.ContainsAnyExcept(0)) return null;
            var taps = new int[14];
            for (int axis = 0; axis < 2; axis++)
            {
                int offset = axis * 7, center = 128;
                for (int tap = 0; tap < 3; tap++)
                {
                    int value = values[axis * 3 + tap];
                    taps[offset + tap] = taps[offset + 6 - tap] = value;
                    center -= 2 * value;
                }
                taps[offset + 3] = center;
            }
            return taps;
        }

        private static void WriteTap(SymbolWriter writer, int low, int high, int start, int reference, int value)
        {
            int count = high - low + 1, middle = reference - low;
            int position = value - low;
            if (2 * middle > count)
            {
                middle = high - reference;
                position = high - value;
            }
            int code = position > 2 * middle ? position :
                position >= middle ? 2 * (position - middle) : 2 * (middle - position) - 1;
            int offset = 0, bits = start, iteration = 0;
            while (count > offset + 3 * (1 << bits))
            {
                int length = 1 << bits;
                bool more = code >= offset + length;
                writer.Literal(more ? 1u : 0u, 1);
                if (!more)
                {
                    writer.Literal((uint)(code - offset), bits);
                    return;
                }
                offset += length;
                bits = start + iteration++;
            }
            writer.Uniform(code - offset, count - offset);
        }
    }
}
