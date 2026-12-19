namespace AV1Sharp;

internal static class VideoAnchorFilter
{
    internal static byte[] Apply(byte[][] frames, int centerFrame, int count, int width, int height, int strength)
    {
        byte[] source = frames[centerFrame];
        byte[] result = new byte[source.Length];
        var sums = new int[source.Length];
        var weights = new int[source.Length];
        for (int i = 0; i < source.Length; i++)
        {
            sums[i] = 14 * source[i];
            weights[i] = 14;
        }
        for (int delta = -Math.Min(3, centerFrame); delta <= Math.Min(3, count - centerFrame - 1); delta++)
        {
            if (delta == 0) continue;
            int distance = Math.Abs(delta);
            byte[] reference = frames[centerFrame + delta];
            var seeds = VideoMotion.Estimate(source, reference, width, height, null);
            for (int y = 0; y < height; y += 16)
                for (int x = 0; x < width; x += 16)
                {
                    int block = x + 16 <= width && y + 16 <= height ? 16 : 8;
                    for (int dy = 0; dy < Math.Min(16, height - y); dy += block)
                        for (int dx = 0; dx < Math.Min(16, width - x); dx += block)
                            FilterBlock(x + dx, y + dy, block, reference, seeds, distance);
                }
        }
        for (int i = 0; i < source.Length; i++)
            result[i] = (byte)((sums[i] + weights[i] / 2) / weights[i]);
        return result;

        void FilterBlock(int x, int y, int size, byte[] reference, VideoMotion[] seeds, int distance)
        {
            var motion = default(VideoMotion);
            int best = int.MaxValue;
            foreach (var seed in seeds)
                Consider(seed);
            for (int step = 16; step > 0; step >>= 1)
            {
                var center = motion;
                for (int dy = -step; dy <= step; dy += step)
                    for (int dx = -step; dx <= step; dx += step)
                        if ((dx | dy) != 0) Consider(new(center.X + dx, center.Y + dy));
            }
            int mean = (4 * best + size * size / 2) / (size * size);
            int baseWeight = Math.Max(0, 7 - distance - mean / 3);
            if (baseWeight == 0) return;
            for (int plane = 0, offset = 0; plane < 3; plane++)
            {
                int scale = plane == 0 ? 1 : 2;
                int stride = width / scale, rows = height / scale;
                for (int py = y / scale; py < (y + size) / scale; py++)
                    for (int px = x / scale; px < (x + size) / scale; px++)
                    {
                        int i = offset + py * stride + px;
                        int predicted = motion.Sample(reference, offset, stride, rows, px, py, scale);
                        int residual = Math.Abs(source[i] - predicted);
                        int weight = Math.Max(0, baseWeight - residual / strength);
                        sums[i] += weight * predicted;
                        weights[i] += weight;
                    }
                offset += stride * rows;
            }

            void Consider(VideoMotion vector)
            {
                if (Math.Abs(vector.X) > 160 || Math.Abs(vector.Y) > 160) return;
                int score = 0;
                for (int row = 1; row < size && score < best; row += 2)
                    for (int col = 1; col < size; col += 2)
                    {
                        int offset = (y + row) * width + x + col;
                        int predicted = vector.Sample(reference, 0, width, height, x + col, y + row, 1);
                        score += Math.Min(32, Math.Abs(source[offset] - predicted));
                    }
                if (score >= best) return;
                best = score;
                motion = vector;
            }
        }
    }
}
