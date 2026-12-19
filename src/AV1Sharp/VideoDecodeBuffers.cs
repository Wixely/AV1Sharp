namespace AV1Sharp;

internal readonly record struct IntraBlock(byte Width, byte Height, byte Mode, byte ChromaMode, byte Segment,
    byte TransformWidth, byte TransformHeight, bool Skipped, byte Reference = 0, Av1BlockDeblocking Deblocking = default);

internal readonly record struct Av1BlockDeblocking(sbyte Vertical, sbyte Horizontal, sbyte U, sbyte V)
{
    internal int Level(int component) => component switch { 0 => Vertical, 1 => Horizontal, 2 => U, _ => V };
}

internal sealed class VideoDecodeBuffers(int width, int height)
{
    private readonly int columns = width / 8;
    private readonly int rows = height / 8;

    internal readonly int[,] BlockSizes = new int[height / 8, width / 8];
    internal readonly int[,] Segments = new int[height / 8, width / 8];
    internal readonly int[,] Modes = new int[height / 8, width / 8];
    internal readonly int[][] Levels = [new int[16], new int[64], new int[256]];
    private CompoundMvStack.Prediction[,]? motion;
    private bool[,]? compound;
    private int[,]? transformSizes;
    private int[,]? intraSkips;
    private IntraBlock[,]? intraBlocks;
    private int[]? largeLevels;

    internal bool Fits(int frameWidth, int frameHeight) => width == frameWidth && height == frameHeight;
    internal CompoundMvStack.Prediction[,] Motion => motion ??= new CompoundMvStack.Prediction[rows, columns];
    internal bool[,] Compound => compound ??= new bool[rows, columns];
    internal int[,] TransformSizes => transformSizes ??= new int[rows, columns];
    internal int[,] IntraSkips => intraSkips ??= new int[rows, columns];
    internal IntraBlock[,] IntraBlocks => intraBlocks ??= new IntraBlock[rows * 2, columns * 2];
    internal int[] LargeLevels => largeLevels ??= new int[1024];

    internal void Clear()
    {
        Array.Clear(BlockSizes);
        Array.Clear(Segments);
        Array.Clear(Modes);
        if (motion is not null) Array.Clear(motion);
        if (compound is not null) Array.Clear(compound);
        if (transformSizes is not null) Array.Clear(transformSizes);
        if (intraSkips is not null) Array.Clear(intraSkips);
        if (intraBlocks is not null) Array.Clear(intraBlocks);
    }
}
