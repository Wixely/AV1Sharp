namespace AV1Sharp;

public sealed record AvifEncoderOptions
{
    public static AvifEncoderOptions Fast { get; } = new()
    {
        FastSearch = true,
        AdaptiveQuantization = 14,
        ChromaQuantizerDelta = -4,
        EnableAdaptiveRateEstimation = true,
        DeblockingStrength = 6,
        EnableAngleRefinement = false,
        EnableAlternativeTransforms = false
    };

    internal bool FastSearch { get; init; }
    public bool ExtendedSearch { get; init; }
    public double ChromaRateScale { get; init; } = 1;
    public int Quantizer { get; init; } = 60;
    public int LumaDcQuantizerDelta { get; init; }
    public bool ChromaSubsampling { get; init; } = true;
    public bool EnableFilters { get; init; } = true;
    public int ChromaQuantizerDelta { get; init; }
    public int? VChromaQuantizerDelta { get; init; }
    public bool EnableAlternativeTransforms { get; init; } = true;
    public bool EnableAngleRefinement { get; init; } = true;
    public bool EnableCoefficientOptimization { get; init; } = true;
    public bool EnableAdaptiveRateEstimation { get; init; }
    public double RateDistortionStrength { get; init; } = .1;
    public int AdaptiveQuantization { get; init; }
    public int DeblockingStrength { get; init; } = -1;
    public int CdefStrength { get; init; }
    public AvifImageMetadata? Metadata { get; init; }
}
