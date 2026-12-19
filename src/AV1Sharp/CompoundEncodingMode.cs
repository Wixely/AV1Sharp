namespace AV1Sharp;

internal enum CompoundEncodingMode
{
    None,
    Skip,
    Residual,
    RateDistortion,
    FractionalRateDistortion,
    LocalRateDistortion,
    DistanceWeighted,
    DifferenceWeighted
}
