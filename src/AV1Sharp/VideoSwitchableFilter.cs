namespace AV1Sharp;

internal sealed class VideoSwitchableFilter(int width, int height)
{
    private readonly AdaptiveCdf[] distributions =
    [
        new([31935, 32720, 32768]), new([5568, 32719, 32768]), new([422, 2938, 32768]), new([28244, 32608, 32768]),
        new([31206, 31953, 32768]), new([4862, 32121, 32768]), new([770, 1152, 32768]), new([20889, 25637, 32768])
    ];
    private readonly (int References, int Filter)[,] neighbors = new (int, int)[height / 8, width / 8];

    internal int FilterAt(int x, int y) => neighbors[y, x].Filter;

    internal void TransferCdfs(Av1FrameCdfs state, bool save) =>
        state.Transfer(nameof(VideoSwitchableFilter), save, distributions);

    internal AdaptiveCdf Context(int x, int y, int reference, bool compound = false)
    {
        int mask = 1 << reference;
        int left = x > 0 && (neighbors[y, x - 1].References & mask) != 0 ? neighbors[y, x - 1].Filter : 3;
        int above = y > 0 && (neighbors[y - 1, x].References & mask) != 0 ? neighbors[y - 1, x].Filter : 3;
        int context = left == above || above == 3 ? left : left == 3 ? above : 3;
        return distributions[context + (compound ? 4 : 0)];
    }

    internal void Remember(int x, int y, int units, int reference, int filter, int secondReference = -1)
    {
        int references = 1 << reference;
        if (secondReference >= 0) references |= 1 << secondReference;
        for (int row = y; row < y + units; row++)
            for (int col = x; col < x + units; col++) neighbors[row, col] = (references, filter);
    }

    internal static int Choose(ReadOnlySpan<byte> original, byte[] reference, int width, int height,
        int x, int y, int size, VideoMotion motion, int quantizer, AdaptiveCdf distribution)
    {
        Span<int> prediction = stackalloc int[size * size];
        int chosen = 0;
        double bestCost = double.PositiveInfinity;
        int step = CoefficientTables.AcQuant[quantizer];
        double lambda = .6 * step * step / 64;
        for (int filter = 0; filter < 3; filter++)
        {
            VideoInterpolation.Predict(reference, width, height, x, y, size, size, motion, 1, false, prediction, filter);
            int error = 0;
            for (int row = 0; row < size; row++)
                for (int col = 0; col < size; col++)
                {
                    int difference = original[(y + row) * width + x + col] - prediction[row * size + col];
                    error += difference * difference;
                }
            int probability = distribution.Values[filter] - (filter == 0 ? 0 : distribution.Values[filter - 1]);
            double cost = error - lambda * Math.Log2(Math.Max(1, probability) / 32768d);
            if (cost >= bestCost) continue;
            bestCost = cost;
            chosen = filter;
        }
        return chosen;
    }
}
