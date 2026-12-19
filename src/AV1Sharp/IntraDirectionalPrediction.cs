namespace AV1Sharp;

internal static class IntraDirectionalPrediction
{
    private const int Corner = 2;

    internal static void Predict(int[] plane, int stride, int rows, int x, int y, int width, int height, int angle, bool smoothNeighbor,
        bool aboveRight, bool belowLeft, bool filterEdges, Span<int> prediction, int bitDepth = 8)
    {
        int middle = 1 << (bitDepth - 1);
        int firstAbove = y > 0 ? plane[(y - 1) * stride + x] : middle + 1;
        int firstLeft = x > 0 ? plane[y * stride + x - 1] : middle - 1;
        int corner = x > 0 && y > 0 ? plane[(y - 1) * stride + x - 1] : y > 0 ? firstAbove : x > 0 ? firstLeft : middle;
        int dimensionSum = width + height;
        Span<int> top = stackalloc int[dimensionSum * 2 + Corner], left = stackalloc int[dimensionSum * 2 + Corner];
        top[Corner - 1] = left[Corner - 1] = corner;
        int topLength = angle < 90 ? dimensionSum : width;
        int leftLength = angle > 180 ? dimensionSum : height;
        for (int i = 0; i < topLength; i++)
            top[Corner + i] = y > 0 ? plane[(y - 1) * stride + Math.Min(stride - 1, x + Math.Min(i, (aboveRight ? 2 : 1) * width - 1))] : firstLeft;
        for (int i = 0; i < leftLength; i++)
            left[Corner + i] = x > 0 ? plane[Math.Min(rows - 1, y + Math.Min(i, (belowLeft ? 2 : 1) * height - 1)) * stride + x - 1] : firstAbove;
        if (angle == 90 || angle == 180)
        {
            for (int row = 0; row < height; row++)
                for (int col = 0; col < width; col++)
                    prediction[row * width + col] = angle == 90 ? top[Corner + col] : left[Corner + row];
            return;
        }

        int topScale = 0, leftScale = 0;
        if (filterEdges)
        {
            if (angle is > 90 and < 180 && dimensionSum >= 24)
                top[Corner - 1] = left[Corner - 1] = (5 * left[Corner] + 6 * corner + 5 * top[Corner] + 8) >> 4;
            int topDelta = Math.Abs(angle - 90), leftDelta = Math.Abs(angle - 180);
            if (y > 0) Filter(top, Math.Min(width, stride - x) + (angle < 90 ? height : 0) + 1, Strength(dimensionSum, smoothNeighbor, topDelta));
            if (x > 0) Filter(left, Math.Min(height, rows - y) + (angle > 180 ? width : 0) + 1, Strength(dimensionSum, smoothNeighbor, leftDelta));
            topScale = Upsample(top, topLength, topDelta, dimensionSum, smoothNeighbor, bitDepth);
            leftScale = Upsample(left, leftLength, leftDelta, dimensionSum, smoothNeighbor, bitDepth);
        }
        int dx = angle < 90 ? CoefficientTables.AngleDerivative[angle] :
            angle < 180 ? CoefficientTables.AngleDerivative[180 - angle] : 0;
        int dy = angle > 180 ? CoefficientTables.AngleDerivative[270 - angle] :
            angle > 90 ? CoefficientTables.AngleDerivative[angle - 90] : 0;

        for (int row = 0; row < height; row++)
            for (int col = 0; col < width; col++)
            {
                int value;
                if (angle < 90)
                    value = Sample(top, topLength, topScale, col, (row + 1) * dx);
                else if (angle > 180)
                    value = Sample(left, leftLength, leftScale, row, (col + 1) * dy);
                else
                {
                    int fromTop = (col << 6) - (row + 1) * dx;
                    value = fromTop >= -64 ? Sample(top, topLength, topScale, 0, fromTop) :
                        Sample(left, leftLength, leftScale, 0, (row << 6) - (col + 1) * dy);
                }
                prediction[row * width + col] = value;
            }
    }

    private static int Sample(ReadOnlySpan<int> edge, int length, int scale, int offset, int motion)
    {
        int index = (motion >> (6 - scale)) + (offset << scale);
        int last = (length - 1) << scale;
        if (index >= last) return edge[Corner + last];
        int shift = ((motion << scale) >> 1) & 31;
        return (edge[Corner + index] * (32 - shift) + edge[Corner + index + 1] * shift + 16) >> 5;
    }

    private static int Strength(int size, bool smooth, int delta)
    {
        if (smooth)
        {
            if (size <= 8) return delta >= 64 ? 2 : delta >= 40 ? 1 : 0;
            if (size <= 16) return delta >= 48 ? 2 : delta >= 20 ? 1 : 0;
            if (size <= 24) return delta >= 4 ? 3 : 0;
            return 3;
        }
        if (size <= 16) return delta >= (size <= 8 ? 56 : 40) ? 1 : 0;
        if (size <= 24) return delta >= 32 ? 3 : delta >= 16 ? 2 : delta >= 8 ? 1 : 0;
        if (size <= 32) return delta >= 32 ? 3 : delta >= 4 ? 2 : 1;
        return 3;
    }

    private static void Filter(Span<int> edge, int length, int strength)
    {
        if (strength == 0) return;
        ReadOnlySpan<int> weights = strength switch
        {
            1 => [0, 4, 8, 4, 0],
            2 => [0, 5, 6, 5, 0],
            _ => [2, 4, 4, 4, 2]
        };
        Span<int> original = stackalloc int[length];
        edge.Slice(Corner - 1, length).CopyTo(original);
        for (int i = 1; i < length; i++)
        {
            int sum = 0;
            for (int j = 0; j < weights.Length; j++) sum += weights[j] * original[Math.Clamp(i + j - 2, 0, length - 1)];
            edge[Corner + i - 1] = (sum + 8) >> 4;
        }
    }

    private static int Upsample(Span<int> edge, int length, int delta, int size, bool smooth, int bitDepth)
    {
        if (delta is <= 0 or >= 40 || size > (smooth ? 8 : 16)) return 0;
        Span<int> samples = stackalloc int[length + 3];
        edge.Slice(Corner - 1, length + 1).CopyTo(samples[1..]);
        samples[0] = samples[1];
        samples[^1] = samples[^2];
        edge[Corner - 2] = samples[0];
        for (int i = 0; i < length; i++)
        {
            int value = -samples[i] + 9 * (samples[i + 1] + samples[i + 2]) - samples[i + 3];
            edge[Corner + 2 * i - 1] = Math.Clamp((value + 8) >> 4, 0, (1 << bitDepth) - 1);
            edge[Corner + 2 * i] = samples[i + 2];
        }
        return 1;
    }
}
