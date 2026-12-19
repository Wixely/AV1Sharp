namespace AV1Sharp;

internal static class IntraSpatialPrediction
{
    internal static void Predict(int[] plane, int stride, int rows, int x, int y, int width, int height, int mode, Span<int> output,
        int bitDepth = 8)
    {
        int middle = 1 << (bitDepth - 1);
        int firstAbove = y > 0 ? plane[(y - 1) * stride + x] : middle + 1;
        int firstLeft = x > 0 ? plane[y * stride + x - 1] : middle - 1;
        Span<int> above = stackalloc int[width], left = stackalloc int[height];
        int sum = 0, count = 0;
        for (int i = 0; i < width; i++)
        {
            above[i] = y > 0 ? plane[(y - 1) * stride + Math.Min(x + i, stride - 1)] : firstLeft;
            if (y > 0) sum += above[i];
        }
        for (int i = 0; i < height; i++)
        {
            left[i] = x > 0 ? plane[Math.Min(y + i, rows - 1) * stride + x - 1] : firstAbove;
            if (x > 0) sum += left[i];
        }
        if (y > 0) count += width;
        if (x > 0) count += height;
        if (mode == 0)
        {
            output.Fill(count == 0 ? middle : (sum + count / 2) / count);
            return;
        }

        int corner = x > 0 && y > 0 ? plane[(y - 1) * stride + x - 1] : y > 0 ? firstAbove : x > 0 ? firstLeft : middle;
        var weightsX = Weights(width);
        var weightsY = Weights(height);
        for (int row = 0; row < height; row++)
            for (int col = 0; col < width; col++)
            {
                int predictorH = weightsX[col] * left[row] + (256 - weightsX[col]) * above[^1];
                int predictorV = weightsY[row] * above[col] + (256 - weightsY[row]) * left[^1];
                output[row * width + col] = mode switch
                {
                    1 => above[col],
                    2 => left[row],
                    9 => (predictorH + predictorV + 256) >> 9,
                    10 => (predictorV + 128) >> 8,
                    11 => (predictorH + 128) >> 8,
                    _ => Paeth(left[row], above[col], corner)
                };
            }
    }

    private static int[] Weights(int size) => size switch
    {
        4 => CoefficientTables.Smooth4, 8 => CoefficientTables.Smooth8, 16 => CoefficientTables.Smooth16,
        32 => CoefficientTables.Smooth32, _ => RectangularTransformTables.Smooth64
    };

    private static int Paeth(int left, int top, int corner)
    {
        int prediction = left + top - corner;
        int leftError = Math.Abs(prediction - left), topError = Math.Abs(prediction - top), cornerError = Math.Abs(prediction - corner);
        return leftError <= topError && leftError <= cornerError ? left : topError <= cornerError ? top : corner;
    }
}
