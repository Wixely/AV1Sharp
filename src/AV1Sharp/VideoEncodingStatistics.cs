namespace AV1Sharp;

internal sealed class VideoEncodingStatistics
{
    internal bool KeyFrame { get; init; }
    internal bool IntraOnlyFrame { get; init; }
    internal bool RepeatedFrame { get; init; }
    internal bool RegularFilter { get; set; }
    internal int PacketBytes { get; set; }
    internal int TileBytes { get; set; }
    internal double PartitionBits;
    internal double MotionBits;
    internal double SkipBits;
    internal double IntraModeBits;
    internal int IntraRefreshBlocks;
    internal readonly double[] ResidualBits = new double[3];
    internal readonly int[] NonzeroLevels = new int[3];
    internal readonly int[] BlocksBySize = new int[2];
    internal readonly int[] OptimizedDctBlocks = new int[3];
    internal readonly int[] MotionBlocks = new int[8];
    internal int SkippedBlocks;
    internal int ZeroResidualBlocks;
    internal int IdentityBlocks;
    internal int Local16Blocks;
    internal int Local32Blocks;
    internal int OlderLocalBlocks;
    internal int DirectionalTransformBlocks;
    internal int DeblockingLevel;
    internal int CdefLevel;
    internal int SplitTransformBlocks;
    internal int WideLocalBlocks;
    internal int ExtendedLocalBlocks;
    internal int FarLocalBlocks;
    internal int FractionalSkippedBlocks;
    internal int EighthPelBlocks;
    internal int WarpedBlocks;
    internal int OverlappedBlocks;
    internal int GlobalWarpBlocks;
    internal int AlternateInterpolationBlocks;
    internal int LargeSkippedBlocks;
}
