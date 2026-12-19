namespace AV1Sharp;

internal readonly record struct Av1SegmentMode(int? Reference, bool Skip, bool GlobalMotion)
{
    internal bool ForcesGlobalInterMode => Skip || GlobalMotion;
    internal bool BeforeSkip => Reference.HasValue || ForcesGlobalInterMode;
}

internal sealed record Av1Segmentation(int[] QuantizerDeltas, Av1SegmentMode[] Modes, int ActiveSegments,
    sbyte[]? DeblockingDeltas = null)
{
    internal static Av1Segmentation Disabled { get; } = new([], [], 1);
    internal bool BeforeSkip { get; } = Array.Exists(Modes, mode => mode.BeforeSkip);
}
