namespace AV1Sharp;

internal static class VideoGlobalMotion
{
    internal const int Segment = 6;
    internal static readonly VideoMotion Placeholder = new(1, 0);

    private readonly record struct Sample(int X, int Y, int Dx, int Dy);
    private readonly record struct PlaneFit(double Offset, double X, double Y)
    {
        internal double At(int x, int y) => Offset + X * x + Y * y;
    }

    internal static (WarpedPrediction Warp, VideoMotion Motion) Choose(ReadOnlySpan<byte> original, byte[] reference,
        byte[]? alternate, int width, int height, VideoMotion[] translations, bool regular)
    {
        var past = Estimate(original, reference, width, height, translations, useAlternate: false);
        var other = alternate is null ? default : Estimate(original, alternate, width, height, translations, useAlternate: true);
        if (!past.Valid && !other.Valid) return default;
        long baseline = 0, pastError = 0, otherError = 0;
        Span<int> prediction = stackalloc int[64];
        for (int y = 0; y + 8 <= height; y += 32)
            for (int x = 0; x + 8 <= width; x += 32)
            {
                int conventional = int.MaxValue;
                for (int i = 0; i < Segment; i++) conventional = Math.Min(conventional, TranslationError(original, x, y, i, prediction));
                baseline += Math.Min(conventional, TranslationError(original, x, y, Segment, prediction));
                if (past.Valid) pastError += Math.Min(conventional, WarpError(original, reference, x, y, past, prediction));
                if (other.Valid) otherError += Math.Min(conventional, WarpError(original, alternate!, x, y, other, prediction));
            }
        bool useOther = other.Valid && (!past.Valid || otherError < pastError);
        if ((useOther ? otherError : pastError) * 100 >= baseline * 99) return default;
        return useOther ? (other, Placeholder with { Older = true }) : (past, Placeholder);

        int TranslationError(ReadOnlySpan<byte> source, int x, int y, int index, Span<int> buffer)
        {
            var motion = translations[index];
            byte[] pixels = motion.Older ? alternate! : reference;
            if (regular && motion.NeedsInterpolation)
                VideoInterpolation.Predict(pixels, width, height, x, y, 8, 8, motion, 1, false, buffer);
            else
                for (int row = 0; row < 8; row++)
                    for (int col = 0; col < 8; col++) buffer[row * 8 + col] = motion.Sample(pixels, 0, width, height, x + col, y + row, 1);
            return PredictionError(source, width, x, y, buffer);
        }

        int WarpError(ReadOnlySpan<byte> source, byte[] pixels, int x, int y, WarpedPrediction warp, Span<int> buffer)
        {
            warp.Predict(pixels, width, height, x, y, 8, 0, buffer);
            return PredictionError(source, width, x, y, buffer);
        }
    }

    private static int PredictionError(ReadOnlySpan<byte> original, int width, int x, int y, ReadOnlySpan<int> prediction)
    {
        int error = 0;
        for (int row = 1; row < 8; row += 2)
            for (int col = 1; col < 8; col += 2)
            {
                int difference = original[(y + row) * width + x + col] - prediction[row * 8 + col];
                error += difference * difference;
            }
        return error;
    }

    private static WarpedPrediction Estimate(ReadOnlySpan<byte> original, byte[] reference, int width, int height,
        VideoMotion[] translations, bool useAlternate)
    {
        var samples = new List<Sample>();
        for (int y = 0; y + 16 <= height; y += 32)
            for (int x = 0; x + 16 <= width; x += 32)
            {
                var motion = Match(original, reference, width, height, x, y, translations, useAlternate, out int improvement);
                if (improvement > 16) samples.Add(new(x + 7, y + 7, motion.X, motion.Y));
            }
        if (samples.Count < 12) return default;

        Sample[] inliers = samples.ToArray();
        PlaneFit horizontal = default, vertical = default;
        for (int round = 0; round < 4; round++)
        {
            (horizontal, vertical) = Fit(inliers);
            if (round == 3) break;
            inliers = samples.OrderBy(sample => Error(sample, horizontal, vertical)).Take(samples.Count * 4 / 5).ToArray();
        }
        int a = 65536 + 2 * Quantized(horizontal.X * 8192);
        int b = 2 * Quantized(horizontal.Y * 8192);
        int c = 2 * Quantized(vertical.X * 8192);
        int d = 65536 + 2 * Quantized(vertical.Y * 8192);
        if (a == 65536 && b == 0 && c == 0 && d == 65536) return default;
        return WarpedPrediction.Create(1024 * Quantized(horizontal.Offset * 16),
            1024 * Quantized(vertical.Offset * 16), a, b, c, d);
    }

    private static VideoMotion Match(ReadOnlySpan<byte> original, byte[] reference, int width, int height, int left, int top,
        VideoMotion[] seeds, bool useAlternate, out int improvement)
    {
        int stationary = default(VideoMotion).Error(original, reference, width, height, left, top, 16, 2, int.MaxValue);
        int best = stationary;
        VideoMotion motion = default;
        foreach (var seed in seeds)
            if (seed.Older == useAlternate) Consider(original, new(4 * (seed.X / 4), 4 * (seed.Y / 4)));
        for (int step = 16; step >= 4; step /= 2)
        {
            var center = motion;
            for (int y = -step; y <= step; y += step)
                for (int x = -step; x <= step; x += step)
                    if (x != 0 || y != 0) Consider(original, new(center.X + x, center.Y + y));
        }
        improvement = stationary - best;
        return motion;

        void Consider(ReadOnlySpan<byte> source, VideoMotion candidate)
        {
            int error = candidate.Error(source, reference, width, height, left, top, 16, 2, best);
            if (error >= best) return;
            best = error;
            motion = candidate;
        }
    }

    private static double Error(Sample sample, PlaneFit x, PlaneFit y)
    {
        double dx = sample.Dx - x.At(sample.X, sample.Y), dy = sample.Dy - y.At(sample.X, sample.Y);
        return dx * dx + dy * dy;
    }

    private static (PlaneFit X, PlaneFit Y) Fit(Sample[] samples)
    {
        double meanX = samples.Average(sample => sample.X), meanY = samples.Average(sample => sample.Y);
        double meanDx = samples.Average(sample => sample.Dx), meanDy = samples.Average(sample => sample.Dy);
        double xx = 0, yy = 0, xy = 0, xdx = 0, ydx = 0, xdy = 0, ydy = 0;
        foreach (var sample in samples)
        {
            double x = sample.X - meanX, y = sample.Y - meanY;
            double dx = sample.Dx - meanDx, dy = sample.Dy - meanDy;
            xx += x * x;
            yy += y * y;
            xy += x * y;
            xdx += x * dx;
            ydx += y * dx;
            xdy += x * dy;
            ydy += y * dy;
        }
        double determinant = xx * yy - xy * xy;
        if (determinant == 0) return default;
        return (Solve(xdx, ydx, meanDx), Solve(xdy, ydy, meanDy));

        PlaneFit Solve(double vx, double vy, double average)
        {
            double x = (yy * vx - xy * vy) / determinant, y = (xx * vy - xy * vx) / determinant;
            return new(average - x * meanX - y * meanY, x, y);
        }
    }

    private static int Quantized(double value) => (int)Math.Clamp(Math.Round(value), -4096, 4096);

    internal static void Shift(byte[] reference, byte[] wide, byte[] narrow, int width, int height, WarpedPrediction warp,
        bool regular, bool highPrecision)
    {
        Span<int> prediction = stackalloc int[64];
        int offset = 0;
        for (int plane = 0; plane < 3; plane++)
        {
            int scale = plane == 0 ? 1 : 2;
            int stride = width / scale, rows = height / scale;
            for (int y = 0; y < rows; y += 8)
                for (int x = 0; x < stride; x += 8)
                {
                    warp.Predict(reference.AsSpan(offset), stride, rows, x, y, 8, plane == 0 ? 0 : 1, prediction);
                    for (int row = 0; row < Math.Min(8, rows - y); row++)
                        for (int col = 0; col < Math.Min(8, stride - x); col++)
                            wide[offset + (y + row) * stride + x + col] = (byte)prediction[row * 8 + col];
                }
            if (plane == 0) wide.AsSpan(0, width * height).CopyTo(narrow);
            else
                for (int y = 0; y < rows; y += 4)
                    for (int x = 0; x < stride; x += 4)
                    {
                        var motion = warp.CenterMotion(x * 2, y * 2, 8, highPrecision);
                        if (regular) VideoInterpolation.Predict(reference.AsSpan(offset), stride, rows, x, y, 4, 4,
                            motion, 2, true, prediction);
                        for (int row = 0; row < 4; row++)
                            for (int col = 0; col < 4; col++)
                                narrow[offset + (y + row) * stride + x + col] = regular ? (byte)prediction[row * 4 + col] :
                                    motion.Sample(reference, offset, stride, rows, x + col, y + row, 2);
                    }
            offset += stride * rows;
        }
    }
}
