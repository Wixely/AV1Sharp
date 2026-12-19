using System.Numerics;

namespace AV1Sharp;

internal sealed class PaletteTile(byte[] rgb, int width, int height, byte[] reconstruction)
{
    private readonly SymbolWriter writer = new();
    private readonly int columns = (width + 7) / 8;
    private readonly int rows = (height + 7) / 8;
    private readonly Dictionary<(int X, int Y), int[]> greenPalettes = [];
    private readonly Dictionary<(int X, int Y), int[]> bluePalettes = [];
    private readonly AdaptiveCdf lumaMode = new(ProbabilityTables.LumaMode);
    private readonly AdaptiveCdf chromaMode = new(ProbabilityTables.ChromaMode);
    private readonly AdaptiveCdf[] skip = ProbabilityTables.Skip.Select(value => new AdaptiveCdf([value, 32768])).ToArray();
    private readonly AdaptiveCdf[] paletteMode = ProbabilityTables.PaletteMode.Select(value => new AdaptiveCdf([value, 32768])).ToArray();
    private readonly AdaptiveCdf lumaSize = new(ProbabilityTables.LumaSize);
    private readonly AdaptiveCdf chromaSize = new(ProbabilityTables.ChromaSize);
    private readonly AdaptiveCdf chromaPaletteMode = new([21488, 32768]);
    private readonly AdaptiveCdf[] lumaColors = ProbabilityTables.PaletteLuma.Select(values => new AdaptiveCdf(values)).ToArray();
    private readonly AdaptiveCdf[] chromaColors = ProbabilityTables.PaletteChroma.Select(values => new AdaptiveCdf(values)).ToArray();
    private readonly AdaptiveCdf[][] partitions = ProbabilityTables.Partition.Select(tables => tables.Select(values => new AdaptiveCdf(values)).ToArray()).ToArray();

    public byte[] Encode()
    {
        for (int y = 0; y < height; y += 64)
            for (int x = 0; x < width; x += 64)
                Partition(x / 8, y / 8, 8);
        return writer.Finish();
    }

    private void Partition(int x, int y, int size)
    {
        if (x >= columns || y >= rows) return;
        int half = size / 2;
        bool hasRows = y * 2 + size < rows * 2;
        bool hasColumns = x * 2 + size < columns * 2;
        int table = BitOperations.Log2((uint)size);
        int context = size == 1 ? 0 : (x > 0 ? 2 : 0) + (y > 0 ? 1 : 0);
        AdaptiveCdf partitionCdf = partitions[table][context];
        int[] cdf = partitionCdf.Values;
        if (hasRows && hasColumns)
        {
            int symbol = size == 1 ? 0 : 3;
            writer.Write(symbol, partitionCdf);
        }
        else if (hasRows || hasColumns)
        {
            int[] symbols = hasColumns ? [2, 3, 4, 6, 7, 9] : [1, 3, 4, 5, 6, 8];
            int splitWeight = symbols.Sum(s => cdf[s] - cdf[s - 1]);
            writer.Write(1, [32768 - splitWeight, 32768]);
        }

        if (size == 1)
        {
            Block(x, y);
        }
        else
        {
            Partition(x, y, half);
            Partition(x + half, y, half);
            Partition(x, y + half, half);
            Partition(x + half, y + half, half);
        }
    }

    private void Block(int blockX, int blockY)
    {
        int neighborCount = (blockX > 0 ? 1 : 0) + (blockY > 0 ? 1 : 0);
        writer.Write(1, skip[neighborCount]);
        writer.Write(0, lumaMode);
        writer.Write(0, chromaMode);

        var green = new int[64];
        var blue = new int[64];
        var red = new int[64];
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
            {
                int source = (Math.Min(blockY * 8 + y, height - 1) * width + Math.Min(blockX * 8 + x, width - 1)) * 3;
                red[y * 8 + x] = rgb[source];
                green[y * 8 + x] = rgb[source + 1];
                blue[y * 8 + x] = rgb[source + 2];
            }

        int first = Math.Min(green.Min(), 248);
        int last = Math.Max(green.Max(), first + 7);
        int[] greens = Enumerable.Range(0, 8).Select(i => first + (last - first) * i / 7).ToArray();
        var centers = FitPairs(blue, red);
        int[] blues = centers.Select(c => c.Blue).ToArray();
        int[] reds = centers.Select(c => c.Red).ToArray();
        writer.Write(1, paletteMode[neighborCount]);
        writer.Write(6, lumaSize);
        WritePalette(greens, greenPalettes, blockX, blockY, strictlyIncreasing: true);
        writer.Write(1, chromaPaletteMode);
        writer.Write(6, chromaSize);
        WritePalette(blues, bluePalettes, blockX, blockY, strictlyIncreasing: false);
        writer.Literal(0, 1); // Emit red entries directly rather than delta coding.
        foreach (int value in reds) writer.Literal((uint)value, 8);

        int[] lumaMap = green.Select(value => Nearest(value, 0, greens, null)).ToArray();
        int[] chromaMap = blue.Select((value, i) => Nearest(value, red[i], blues, reds)).ToArray();
        Render(blockX, blockY, reds, greens, blues, lumaMap, chromaMap);
        ProcessMap(lumaMap, lumaColors);
        ProcessMap(chromaMap, chromaColors);
        greenPalettes[(blockX, blockY)] = greens;
        bluePalettes[(blockX, blockY)] = blues;
    }

    private void Render(int blockX, int blockY, int[] reds, int[] greens, int[] blues, int[] lumaMap, int[] chromaMap)
    {
        for (int y = 0; y < 8 && blockY * 8 + y < height; y++)
            for (int x = 0; x < 8 && blockX * 8 + x < width; x++)
            {
                int destination = ((blockY * 8 + y) * width + blockX * 8 + x) * 3;
                int at = y * 8 + x;
                reconstruction[destination] = (byte)reds[chromaMap[at]];
                reconstruction[destination + 1] = (byte)greens[lumaMap[at]];
                reconstruction[destination + 2] = (byte)blues[chromaMap[at]];
            }
    }

    private void WritePalette(int[] values, Dictionary<(int X, int Y), int[]> previous, int x, int y, bool strictlyIncreasing)
    {
        var cached = new HashSet<int>();
        if (x > 0) cached.UnionWith(previous[(x - 1, y)]);
        if ((y * 8) % 64 != 0) cached.UnionWith(previous[(x, y - 1)]);
        var remainingValues = values.ToList();
        foreach (int value in cached.Order())
        {
            bool use = remainingValues.Remove(value);
            writer.Literal(use ? 1u : 0u, 1);
            if (remainingValues.Count == 0) break;
        }
        if (remainingValues.Count == 0) return;
        writer.Literal((uint)remainingValues[0], 8);
        if (remainingValues.Count == 1) return;
        int largest = 0;
        for (int i = 1; i < remainingValues.Count; i++)
            largest = Math.Max(largest, remainingValues[i] - remainingValues[i - 1] - (strictlyIncreasing ? 1 : 0));
        int bits = Math.Max(5, largest == 0 ? 0 : BitOperations.Log2((uint)largest) + 1);
        writer.Literal((uint)(bits - 5), 2);
        for (int i = 1; i < remainingValues.Count; i++)
        {
            writer.Literal((uint)(remainingValues[i] - remainingValues[i - 1] - (strictlyIncreasing ? 1 : 0)), bits);
            int remaining = 256 - remainingValues[i] - (strictlyIncreasing ? 1 : 0);
            bits = Math.Min(bits, remaining <= 1 ? 0 : BitOperations.Log2((uint)(remaining - 1)) + 1);
        }
    }

    private void ProcessMap(int[] map, AdaptiveCdf[] tables)
    {
        writer.Uniform(map[0], 8);
        Span<int> order = stackalloc int[8];
        for (int diagonal = 1; diagonal < 15; diagonal++)
            for (int x = Math.Min(diagonal, 7); x >= Math.Max(0, diagonal - 7); x--)
            {
                int y = diagonal - x;
                int context = ColorContext(map, 8, x, y, order);
                writer.Write(order.IndexOf(map[y * 8 + x]), tables[context]);
            }
    }

    internal static int ColorContext(ReadOnlySpan<int> map, int stride, int x, int y, Span<int> order)
    {
        Span<int> scores = stackalloc int[8];
        scores.Clear();
        if (x > 0) scores[map[y * stride + x - 1]] += 2;
        if (y > 0) scores[map[(y - 1) * stride + x]] += 2;
        if (x > 0 && y > 0) scores[map[(y - 1) * stride + x - 1]]++;
        for (int i = 0; i < order.Length; i++) order[i] = i;
        for (int i = 0; i < Math.Min(3, order.Length); i++)
        {
            int selected = i;
            for (int j = i + 1; j < order.Length; j++)
                if (scores[order[j]] > scores[order[selected]]) selected = j;
            int color = order[selected];
            for (int j = selected; j > i; j--) order[j] = order[j - 1];
            order[i] = color;
        }
        int hash = scores[order[0]] + 2 * scores[order[1]] + (order.Length > 2 ? 2 * scores[order[2]] : 0);
        return hash switch { 2 => 0, 5 => 4, 6 => 3, 7 => 2, 8 => 1, _ => throw new InvalidDataException("Invalid palette context.") };
    }

    private static (int Blue, int Red)[] FitPairs(int[] blue, int[] red)
    {
        int[] order = Enumerable.Range(0, 64).OrderBy(i => blue[i]).ThenBy(i => red[i]).ToArray();
        var centers = Enumerable.Range(0, 8).Select(i => (Blue: blue[order[i * 9]], Red: red[order[i * 9]])).ToArray();
        for (int iteration = 0; iteration < 6; iteration++)
        {
            var sums = new int[8, 3];
            for (int i = 0; i < 64; i++)
            {
                int selected = 0, distance = int.MaxValue;
                for (int j = 0; j < 8; j++)
                {
                    int db = blue[i] - centers[j].Blue, dr = red[i] - centers[j].Red;
                    int candidate = db * db + dr * dr;
                    if (candidate < distance) { distance = candidate; selected = j; }
                }
                sums[selected, 0] += blue[i]; sums[selected, 1] += red[i]; sums[selected, 2]++;
            }
            for (int j = 0; j < 8; j++)
                if (sums[j, 2] > 0) centers[j] = ((sums[j, 0] + sums[j, 2] / 2) / sums[j, 2], (sums[j, 1] + sums[j, 2] / 2) / sums[j, 2]);
        }
        return centers.OrderBy(c => c.Blue).ThenBy(c => c.Red).ToArray();
    }

    private static int Nearest(int first, int second, int[] firstPalette, int[]? secondPalette)
    {
        int best = 0, distance = int.MaxValue;
        for (int i = 0; i < firstPalette.Length; i++)
        {
            int delta = first - firstPalette[i];
            int other = secondPalette is null ? 0 : second - secondPalette[i];
            int candidate = delta * delta + other * other;
            if (candidate < distance) { best = i; distance = candidate; }
        }
        return best;
    }
}
