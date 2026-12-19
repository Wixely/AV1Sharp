using System.Numerics;

namespace AV1Sharp;

// Local affine fit and warped interpolation from AV1 sections 7.11.3.5–8.
internal readonly partial record struct WarpedPrediction(
    int XOffset, int YOffset, int A, int B, int C, int D, int Alpha, int Beta, int Gamma, int Delta)
{
    private const int Precision = 16;
    private const int One = 1 << Precision;
    private const int MaxTranslation = 1 << 23;
    private const int MaxAffineDelta = (1 << 13) - 1;
    internal bool Valid => A != 0;

    internal readonly record struct Sample(int X, int Y, VideoMotion Motion);

    internal static WarpedPrediction Fit(ReadOnlySpan<Sample> samples, int x, int y, int size, VideoMotion motion)
        => Fit(samples, x, y, size, size, motion);

    internal static WarpedPrediction Fit(ReadOnlySpan<Sample> samples, int x, int y, int width, int height, VideoMotion motion)
    {
        int centerX = x + width / 2 - 1, centerY = y + height / 2 - 1;
        long xx = 0, xy = 0, yy = 0, bx0 = 0, bx1 = 0, by0 = 0, by1 = 0;
        foreach (var sample in samples)
        {
            int sx = (sample.X - centerX) * 8, sy = (sample.Y - centerY) * 8;
            int mx = sample.Motion.EighthX - motion.EighthX, my = sample.Motion.EighthY - motion.EighthY;
            if (Math.Abs(mx) >= 256 || Math.Abs(my) >= 256) continue;
            int dx = sx + mx, dy = sy + my;
            xx += Product(sx, sx) + 8;
            xy += Product(sx, sy) + 4;
            yy += Product(sy, sy) + 8;
            bx0 += Product(sx, dx) + 8;
            bx1 += Product(sy, dx) + 4;
            by0 += Product(sx, dy) + 4;
            by1 += Product(sy, dy) + 8;
        }

        long determinant = xx * yy - xy * xy;
        if (determinant == 0) return default;
        var (factor, shift) = Divisor(determinant);
        shift -= Precision;
        if (shift < 0)
        {
            factor <<= -shift;
            shift = 0;
        }
        int a = FitCoefficient(yy * bx0 - xy * bx1, One);
        int b = FitCoefficient(xx * bx1 - xy * bx0, 0);
        int c = FitCoefficient(yy * by0 - xy * by1, 0);
        int d = FitCoefficient(xx * by1 - xy * by0, One);

        int offsetX = motion.EighthX * (One / 8) - centerX * (a - One) - centerY * b;
        int offsetY = motion.EighthY * (One / 8) - centerX * c - centerY * (d - One);
        return Create(Math.Clamp(offsetX, -MaxTranslation, MaxTranslation - 1),
            Math.Clamp(offsetY, -MaxTranslation, MaxTranslation - 1), a, b, c, d);

        int FitCoefficient(long numerator, int center) =>
            (int)Math.Clamp(RoundSigned(numerator * factor, shift), center - MaxAffineDelta, center + MaxAffineDelta);
    }

    internal static WarpedPrediction Create(int offsetX, int offsetY, int a, int b, int c, int d)
    {
        var (shearFactor, shearShift) = Divisor(a);
        int alpha = ReduceShear(a - One);
        int beta = ReduceShear(b);
        int gamma = ReduceShear(RoundSigned((long)c * One * shearFactor, shearShift));
        int delta = ReduceShear(d - One - RoundSigned((long)b * c * shearFactor, shearShift));
        if (4 * Math.Abs(alpha) + 7 * Math.Abs(beta) >= One || 4 * (Math.Abs(gamma) + Math.Abs(delta)) >= One)
            return default;

        return new(offsetX, offsetY, a, b, c, d, alpha, beta, gamma, delta);
    }

    internal VideoMotion CenterMotion(int x, int y, int size, bool highPrecision = false)
    {
        x += size / 2 - 1;
        y += size / 2 - 1;
        int bits = highPrecision ? 3 : 2;
        int col = (int)RoundSigned((A - One) * x + B * y + XOffset, Precision - bits);
        int row = (int)RoundSigned(C * x + (D - One) * y + YOffset, Precision - bits);
        return highPrecision ? VideoMotion.FromEighths(col, row, false) : new(col, row);
    }

    internal void Predict(ReadOnlySpan<byte> reference, int stride, int rows, int x, int y, int size,
        int subsampling, Span<int> prediction)
        => Predict(reference, stride, rows, x, y, size, size, subsampling, prediction);

    internal void Predict(ReadOnlySpan<byte> reference, int stride, int rows, int x, int y, int width, int height,
        int subsampling, Span<int> prediction, int bitDepth = 8, int? subsamplingY = null, bool compound = false)
    {
        Span<int> horizontal = stackalloc int[15 * 8];
        int bytes = bitDepth == 8 ? 1 : 2;
        int horizontalShift = bitDepth == 12 ? 5 : 3, verticalShift = compound ? 7 : bitDepth == 12 ? 9 : 11;
        int horizontalRound = 1 << (horizontalShift - 1), verticalRound = 1 << (verticalShift - 1);
        int max = (1 << bitDepth) - 1;
        int subY = subsamplingY ?? subsampling;
        var filters = Filters;
        for (int by = 0; by < height; by += 8)
            for (int bx = 0; bx < width; bx += 8)
            {
                int centerX = (x + bx + 4) << subsampling, centerY = (y + by + 4) << subY;
                int projectedX = (A * centerX + B * centerY + XOffset) >> subsampling;
                int projectedY = (C * centerX + D * centerY + YOffset) >> subY;
                int px = projectedX >> Precision, py = projectedY >> Precision;
                int fx = projectedX & (One - 1), fy = projectedY & (One - 1);
                for (int row = -7; row < 8; row++)
                {
                    int source = Math.Clamp(py + row, 0, rows - 1) * stride;
                    for (int col = -4; col < 4; col++)
                    {
                        int phase = Phase(fx + Alpha * col + Beta * row);
                        int sum = 0, left = px + col - 3;
                        if (left >= 0 && left + 7 < stride)
                            for (int tap = 0; tap < 8; tap++) sum += filters[phase + tap] * AvifDecoder.ReadSample(reference, source + left + tap, bytes);
                        else
                            for (int tap = 0; tap < 8; tap++)
                                sum += filters[phase + tap] * AvifDecoder.ReadSample(reference, source + Math.Clamp(left + tap, 0, stride - 1), bytes);
                        horizontal[(row + 7) * 8 + col + 4] = (sum + horizontalRound) >> horizontalShift;
                    }
                }
                for (int row = 0; row < 8; row++)
                    for (int col = 0; col < 8; col++)
                    {
                        int phase = Phase(fy + Gamma * (col - 4) + Delta * (row - 4));
                        int sum = 0;
                        for (int tap = 0; tap < 8; tap++) sum += filters[phase + tap] * horizontal[(row + tap) * 8 + col];
                        int value = (sum + verticalRound) >> verticalShift;
                        prediction[(by + row) * width + bx + col] = compound ? value : Math.Clamp(value, 0, max);
                    }
            }
    }

    private static int Product(int a, int b) => ((a * b) >> 2) + a + b;
    private static int Phase(int position) => (((position + 512) >> 10) + 64) * 8;
    private static int ReduceShear(long value) => (int)RoundSigned(Math.Clamp(value, short.MinValue, short.MaxValue), 6) << 6;

    private static long RoundSigned(long value, int shift)
    {
        if (shift == 0) return value;
        long magnitude = (Math.Abs(value) + (1L << (shift - 1))) >> shift;
        return value < 0 ? -magnitude : magnitude;
    }

    private static (long Factor, int Shift) Divisor(long value)
    {
        ulong magnitude = (ulong)Math.Abs(value);
        int exponent = BitOperations.Log2(magnitude);
        ulong remainder = magnitude - (1UL << exponent);
        int index = exponent <= 8 ? (int)(remainder << (8 - exponent)) :
            (int)((remainder + (1UL << (exponent - 9))) >> (exponent - 8));
        // The 257 normative reciprocals are rounded 2^22 / (256 + index).
        int denominator = 256 + index;
        int factor = ((1 << 22) + denominator / 2) / denominator;
        return (value < 0 ? -factor : factor, exponent + 14);
    }
}
