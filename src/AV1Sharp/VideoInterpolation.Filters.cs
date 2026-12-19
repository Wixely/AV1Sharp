namespace AV1Sharp;

internal static partial class VideoInterpolation
{
    // Even phases from the smooth, sharp and narrow smooth AV1 subpixel tables.
    private static ReadOnlySpan<sbyte> Smooth =>
    [
        0, 0, 0, 64, 0, 0, 0, 0,
        0, 0, 13, 31, 18, 2, 0, 0,
        0, 0, 10, 30, 21, 3, 0, 0,
        0, 0, 8, 28, 23, 5, 0, 0,
        0, -1, 7, 26, 26, 7, -1, 0,
        0, 0, 5, 23, 28, 8, 0, 0,
        0, 0, 3, 21, 30, 10, 0, 0,
        0, 0, 2, 18, 31, 13, 0, 0,
    ];

    private static ReadOnlySpan<sbyte> Sharp =>
    [
        0, 0, 0, 64, 0, 0, 0, 0,
        -1, 3, -6, 62, 8, -3, 2, -1,
        -2, 5, -11, 58, 19, -7, 3, -1,
        -2, 5, -12, 50, 30, -10, 4, -1,
        -2, 6, -12, 40, 40, -12, 6, -2,
        -1, 4, -10, 30, 50, -12, 5, -2,
        -1, 3, -7, 19, 58, -11, 5, -2,
        -1, 2, -3, 8, 62, -6, 3, -1,
    ];

    private static ReadOnlySpan<sbyte> NarrowSmooth =>
    [
        0, 0, 0, 64, 0, 0, 0, 0,
        0, 0, 13, 31, 18, 2, 0, 0,
        0, 0, 10, 30, 21, 3, 0, 0,
        0, 0, 8, 28, 23, 5, 0, 0,
        0, 0, 6, 26, 26, 6, 0, 0,
        0, 0, 5, 23, 28, 8, 0, 0,
        0, 0, 3, 21, 30, 10, 0, 0,
        0, 0, 2, 18, 31, 13, 0, 0,
    ];

}
