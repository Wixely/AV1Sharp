namespace AV1Sharp;

internal static class QuantizerMatrices
{
    private const int WeightsPerPlane = 3344;

    private static ReadOnlySpan<int> Offsets => [0, 16, 80, 336, 336, 1360, 1392, 1424, 1552, 1680, 2192,
        336, 336, 2704, 2768, 2832, 3088, 1680, 2192];

    internal static ReadOnlySpan<byte> Get(int level, bool chroma, Av1TransformSize size)
    {
        return Weights.Data.AsSpan((level * 2 + (chroma ? 1 : 0)) * WeightsPerPlane + Offsets[size.Index], size.CoefficientArea);
    }

    private static class Weights
    {
        internal static readonly byte[] Data = Read();

        private static byte[] Read()
        {
            using Stream resource = typeof(QuantizerMatrices).Assembly.GetManifestResourceStream("AV1Sharp.QuantizerMatrices")
                ?? throw new InvalidOperationException("Missing AV1 quantizer matrix weights.");
            var weights = new byte[15 * 2 * WeightsPerPlane];
            resource.ReadExactly(weights);
            return weights;
        }
    }
}
