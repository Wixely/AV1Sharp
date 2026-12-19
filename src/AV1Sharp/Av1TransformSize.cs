using System.Numerics;

namespace AV1Sharp;

internal readonly record struct Av1TransformSize(int Width, int Height)
{
    internal int Index => (Width, Height) switch
    {
        (4, 4) => 0, (8, 8) => 1, (16, 16) => 2, (32, 32) => 3, (64, 64) => 4,
        (4, 8) => 5, (8, 4) => 6, (8, 16) => 7, (16, 8) => 8, (16, 32) => 9,
        (32, 16) => 10, (32, 64) => 11, (64, 32) => 12, (4, 16) => 13, (16, 4) => 14, (8, 32) => 15,
        (32, 8) => 16, (16, 64) => 17, (64, 16) => 18,
        _ => throw new InvalidDataException("Unsupported AV1 transform dimensions.")
    };

    internal int Area => Width * Height;
    internal int CoefficientWidth => Math.Min(32, Width);
    internal int CoefficientHeight => Math.Min(32, Height);
    internal int CoefficientArea => CoefficientWidth * CoefficientHeight;
    internal int MinLog => BitOperations.Log2((uint)Math.Min(Width, Height)) - 2;
    internal int MaxLog => BitOperations.Log2((uint)Math.Max(Width, Height)) - 2;
    internal int Context => (MinLog + MaxLog + 1) >> 1;
    internal int EobSize => Math.Min(MinLog, 3) + Math.Min(MaxLog, 3);

    internal Av1TransformSize Split() => Width == Height
        ? new(Math.Max(4, Width / 2), Math.Max(4, Height / 2))
        : Width > Height ? new(Width / 2, Height) : new(Width, Height / 2);

    internal int[] DefaultScan => Index switch
    {
        0 => CoefficientTables.Scan4,
        1 => CoefficientTables.Scan8,
        2 => CoefficientTables.Scan16,
        3 or 4 or 11 or 12 => CoefficientTables.Scan32,
        5 => RectangularTransformTables.Scan4x8,
        6 => RectangularTransformTables.Scan8x4,
        7 => RectangularTransformTables.Scan8x16,
        8 => RectangularTransformTables.Scan16x8,
        9 or 17 => RectangularTransformTables.Scan16x32,
        10 or 18 => RectangularTransformTables.Scan32x16,
        13 => RectangularTransformTables.Scan4x16,
        14 => RectangularTransformTables.Scan16x4,
        15 => RectangularTransformTables.Scan8x32,
        _ => RectangularTransformTables.Scan32x8
    };

    internal static readonly Av1TransformSize[] Supported =
    [
        new(4,4), new(8,8), new(16,16), new(32,32), new(64,64), new(4,8), new(8,4), new(8,16), new(16,8),
        new(16,32), new(32,16), new(32,64), new(64,32), new(4,16), new(16,4), new(8,32), new(32,8),
        new(16,64), new(64,16)
    ];
}
