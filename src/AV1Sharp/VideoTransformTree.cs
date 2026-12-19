using System.Numerics;

namespace AV1Sharp;

internal sealed class VideoTransformTree(int width, int height, int[,]? sizes = null)
{
    // Default transform split probabilities from AV1 section 10.
    internal static readonly int[] SplitCumulative =
    [
        28581, 23846, 20847, 24315, 18196, 12133, 18791, 10887, 11005, 27179, 20004,
        11281, 26549, 19308, 14224, 28015, 21546, 14400, 28165, 22401, 16088
    ];
    private readonly AdaptiveCdf[] distributions = SplitCumulative.Select(value => new AdaptiveCdf([value, 32768])).ToArray();
    public int[,] Sizes { get; } = sizes ?? new int[height / 8, width / 8];

    internal void TransferCdfs(Av1FrameCdfs state, bool save) =>
        state.Transfer(nameof(VideoTransformTree), save, distributions);

    internal bool Transfer(SymbolReader? reader, SymbolWriter writer, int x, int y, int units, bool skipped, bool split = false)
    {
        int group = (3 - BitOperations.Log2((uint)units)) * 6;
        if (!skipped)
        {
            var root = Distribution(x, y, units, group);
            if (reader is null) writer.Write(split ? 1 : 0, root);
            else split = reader.Read(root) == 1;
            AvifDecoder.Require(!split || units is 2 or 4);
        }
        if (split)
        {
            int childUnits = units / 2;
            for (int row = y; row < y + units; row += childUnits)
                for (int column = x; column < x + units; column += childUnits)
                {
                    var child = Distribution(column, row, childUnits, group + 3);
                    if (reader is null) writer.Write(0, child);
                    else AvifDecoder.Require(reader.Read(child) == 0);
                    Store(column, row, childUnits);
                }
        }
        else Store(x, y, units);
        return split;
    }

    private AdaptiveCdf Distribution(int x, int y, int units, int group)
    {
        int above = y > 0 && Sizes[y - 1, x] < units ? 1 : 0;
        int left = x > 0 && Sizes[y, x - 1] < units ? 1 : 0;
        return distributions[group + above + left];
    }

    internal void Store(int x, int y, int units)
    {
        for (int row = y; row < y + units; row++)
            for (int col = x; col < x + units; col++)
                Sizes[row, col] = units;
    }
}
