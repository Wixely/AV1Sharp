namespace AV1Sharp;

internal static class Av1WedgeMask
{
    private static readonly (byte Direction, byte X, byte Y)[] Diagonals =
    [
        (2, 4, 4), (3, 4, 4), (4, 4, 4), (5, 4, 4),
        (2, 4, 2), (2, 4, 6), (5, 4, 2), (5, 4, 6), (3, 2, 4), (3, 6, 4), (4, 2, 4), (4, 6, 4)
    ];
    private static readonly (byte Direction, byte X, byte Y)[][] Axes =
    [
        [(0, 4, 2), (0, 4, 4), (0, 4, 6), (1, 4, 4)],
        [(1, 2, 4), (1, 4, 4), (1, 6, 4), (0, 4, 4)],
        [(0, 4, 2), (0, 4, 6), (1, 2, 4), (1, 6, 4)]
    ];

    internal static void Write(Span<byte> mask, int width, int height, int index, bool sign)
    {
        var (direction, offsetX, offsetY) = index < 4 ? Diagonals[index] :
            index < 8 ? Axes[height > width ? 0 : height < width ? 1 : 2][index - 4] : Diagonals[index - 4];
        int x0 = 32 - offsetX * width / 8, y0 = 32 - offsetY * height / 8;
        int sum = 0;
        for (int x = 0; x < width; x++) sum += Master(direction, x0 + x, y0);
        for (int y = 1; y < height; y++) sum += Master(direction, x0, y0 + y);
        int length = width + height - 1;
        bool invert = ((sum + length / 2) / length < 32) != sign;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int weight = Master(direction, x0 + x, y0 + y);
                mask[y * width + x] = (byte)(invert ? 64 - weight : weight);
            }
    }

    private static int Master(int direction, int x, int y) => direction switch
    {
        0 => Transition(y, 29, [2, 7, 21, 43, 57, 62]),
        1 => Transition(x, 29, [2, 7, 21, 43, 57, 62]),
        2 => Oblique63(y, x),
        3 => Oblique63(x, y),
        4 => 64 - Oblique63(63 - x, y),
        _ => 64 - Oblique63(63 - y, x)
    };

    private static int Oblique63(int x, int y)
    {
        int index = x - 16 + (y + 1) / 2;
        return Transition(index, 28, (y & 1) == 0 ? [1, 4, 11, 27, 46, 58, 62, 63] : [1, 2, 6, 18, 37, 53, 60, 63]);
    }

    private static int Transition(int index, int start, ReadOnlySpan<byte> values) =>
        index < start ? 0 : index - start < values.Length ? values[index - start] : 64;
}
