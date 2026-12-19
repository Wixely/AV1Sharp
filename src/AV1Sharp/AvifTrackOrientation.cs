using static AV1Sharp.AvifContainer;
using static System.Buffers.Binary.BinaryPrimitives;

namespace AV1Sharp;

internal static class AvifTrackOrientation
{
    private const int Unit = 1 << 16;
    private const uint PerspectiveUnit = 1u << 30;

    internal static (int Turns, AvifMirrorAxis? Mirror) Read(ReadOnlySpan<byte> matrix)
    {
        AvifDecoder.Require(matrix.Length == 36 && ReadInt32BigEndian(matrix[8..]) == 0 &&
            ReadInt32BigEndian(matrix[20..]) == 0 && ReadUInt32BigEndian(matrix[32..]) == PerspectiveUnit);
        var coefficients = (ReadInt32BigEndian(matrix), ReadInt32BigEndian(matrix[4..]),
            ReadInt32BigEndian(matrix[12..]), ReadInt32BigEndian(matrix[16..]));
        for (int turns = 0; turns < 4; turns++)
        {
            if (coefficients == Coefficients(turns, null)) return (turns, null);
            if (coefficients == Coefficients(turns, AvifMirrorAxis.LeftToRight)) return (turns, AvifMirrorAxis.LeftToRight);
        }
        throw new InvalidDataException("Unsupported AVIF sequence track orientation.");
    }

    internal static byte[] Write(int turns, AvifMirrorAxis? mirror, int width, int height)
    {
        var (a, b, c, d) = Coefficients(turns, mirror);
        // Move the transformed image bounds back to the display origin.
        int x = -Math.Min(0, a * width + c * height);
        int y = -Math.Min(0, b * width + d * height);
        return [.. U32((uint)a), .. U32((uint)b), .. U32(0), .. U32((uint)c), .. U32((uint)d), .. U32(0),
            .. U32((uint)x), .. U32((uint)y), .. U32(PerspectiveUnit)];
    }

    private static (int A, int B, int C, int D) Coefficients(int turns, AvifMirrorAxis? mirror)
    {
        (int a, int b, int c, int d) = turns switch
        {
            0 => (Unit, 0, 0, Unit),
            1 => (0, -Unit, Unit, 0),
            2 => (-Unit, 0, 0, -Unit),
            3 => (0, Unit, -Unit, 0),
            _ => throw new ArgumentOutOfRangeException(nameof(turns))
        };
        return mirror switch
        {
            null => (a, b, c, d),
            AvifMirrorAxis.LeftToRight => (-a, b, -c, d),
            AvifMirrorAxis.TopToBottom => (a, -b, c, -d),
            _ => throw new ArgumentOutOfRangeException(nameof(mirror))
        };
    }
}
