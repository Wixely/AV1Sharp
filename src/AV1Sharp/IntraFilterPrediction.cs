namespace AV1Sharp;

internal static class IntraFilterPrediction
{
    // AV1 Intra_Filter_Taps, in raster order within each 4 by 2 prediction group.
    private static readonly sbyte[][] Taps =
    [
        [-6,10,0,0,0,12,0, -5,2,10,0,0,9,0, -3,1,1,10,0,7,0, -3,1,1,2,10,5,0,
         -4,6,0,0,0,2,12, -3,2,6,0,0,2,9, -3,2,2,6,0,2,7, -3,1,2,2,6,3,5],
        [-10,16,0,0,0,10,0, -6,0,16,0,0,6,0, -4,0,0,16,0,4,0, -2,0,0,0,16,2,0,
         -10,16,0,0,0,0,10, -6,0,16,0,0,0,6, -4,0,0,16,0,0,4, -2,0,0,0,16,0,2],
        [-8,8,0,0,0,16,0, -8,0,8,0,0,16,0, -8,0,0,8,0,16,0, -8,0,0,0,8,16,0,
         -4,4,0,0,0,0,16, -4,0,4,0,0,0,16, -4,0,0,4,0,0,16, -4,0,0,0,4,0,16],
        [-2,8,0,0,0,10,0, -1,3,8,0,0,6,0, -1,2,3,8,0,4,0, 0,1,2,3,8,2,0,
         -1,4,0,0,0,3,10, -1,3,4,0,0,4,6, -1,2,3,4,0,4,4, -1,2,2,3,4,3,3],
        [-12,14,0,0,0,14,0, -10,0,14,0,0,12,0, -9,0,0,14,0,11,0, -8,0,0,0,14,10,0,
         -10,12,0,0,0,0,14, -9,1,12,0,0,0,12, -8,0,0,12,0,1,11, -7,0,0,1,12,1,9]
    ];

    internal static void Predict(int[] plane, int stride, int rows, int x, int y, int width, int height, int filterMode, int[] result,
        int bitDepth = 8)
    {
        int middle = 1 << (bitDepth - 1);
        int topSample = y > 0 ? plane[(y - 1) * stride + x] : middle + 1;
        int leftSample = x > 0 ? plane[y * stride + x - 1] : middle - 1;
        int corner = x > 0 && y > 0 ? plane[(y - 1) * stride + x - 1] : y > 0 ? topSample : x > 0 ? leftSample : middle;
        Span<int> top = stackalloc int[width + 1], left = stackalloc int[height];
        top[0] = corner;
        for (int i = 0; i < width; i++)
            top[i + 1] = y > 0 ? plane[(y - 1) * stride + Math.Min(x + i, stride - 1)] : leftSample;
        for (int i = 0; i < height; i++)
            left[i] = x > 0 ? plane[Math.Min(y + i, rows - 1) * stride + x - 1] : topSample;

        Span<int> context = stackalloc int[7];
        var taps = Taps[filterMode];
        for (int row = 0; row < height; row += 2)
            for (int col = 0; col < width; col += 4)
            {
                for (int i = 0; i < 5; i++)
                    context[i] = row == 0 ? top[col + i] :
                        col == 0 && i == 0 ? left[row - 1] : result[(row - 1) * width + col + i - 1];
                for (int i = 0; i < 2; i++)
                    context[5 + i] = col == 0 ? left[row + i] : result[(row + i) * width + col - 1];
                for (int i = 0; i < 8; i++)
                {
                    int sum = 0;
                    for (int j = 0; j < context.Length; j++) sum += taps[i * 7 + j] * context[j];
                    result[(row + i / 4) * width + col + i % 4] = Math.Clamp((sum + 8) >> 4, 0, (1 << bitDepth) - 1);
                }
            }
    }
}
