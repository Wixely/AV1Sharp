using System.Numerics;

namespace AV1Sharp;

internal static class AvifColorPrimaries
{
    internal static void ConvertLinear(Span<float> pixels, int source, int destination)
    {
        if (source == destination) return;
        var sourceToXyz = ToXyz(source);
        AvifDecoder.Require(Matrix4x4.Invert(ToXyz(destination), out var xyzToDestination));
        var conversion = sourceToXyz * xyzToDestination;
        for (int i = 0; i < pixels.Length; i += 3)
        {
            var sample = Vector3.Transform(new Vector3(pixels[i], pixels[i + 1], pixels[i + 2]), conversion);
            pixels[i] = sample.X;
            pixels[i + 1] = sample.Y;
            pixels[i + 2] = sample.Z;
        }
    }

    private static Matrix4x4 ToXyz(int primaries)
    {
        // ITU-T H.273 defines these three sets with the D65 white point.
        var (red, green, blue) = primaries switch
        {
            1 => (Xyz(.640f, .330f), Xyz(.300f, .600f), Xyz(.150f, .060f)),
            9 => (Xyz(.708f, .292f), Xyz(.170f, .797f), Xyz(.131f, .046f)),
            12 => (Xyz(.680f, .320f), Xyz(.265f, .690f), Xyz(.150f, .060f)),
            _ => throw new InvalidDataException($"Unsupported CICP primaries for gain map conversion ({primaries}).")
        };
        var unscaled = Matrix(red, green, blue);
        AvifDecoder.Require(Matrix4x4.Invert(unscaled, out var inverse));
        var whiteScale = Vector3.Transform(Xyz(.3127f, .3290f), inverse);
        return Matrix(red * whiteScale.X, green * whiteScale.Y, blue * whiteScale.Z);

        static Vector3 Xyz(float x, float y) => new(x / y, 1, (1 - x - y) / y);

        static Matrix4x4 Matrix(Vector3 red, Vector3 green, Vector3 blue) => new(
            red.X, red.Y, red.Z, 0,
            green.X, green.Y, green.Z, 0,
            blue.X, blue.Y, blue.Z, 0,
            0, 0, 0, 1);
    }
}
