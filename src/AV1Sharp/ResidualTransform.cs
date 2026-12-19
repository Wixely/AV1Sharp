using System.Collections.Concurrent;
using System.Numerics;

namespace AV1Sharp;

internal static partial class ResidualTransform
{
    private static readonly double[][] Basis4 = Basis(4);
    private static readonly double[][] Basis8 = Basis(8);
    private static readonly double[][] Basis16 = Basis(16);
    private static readonly double[][] Basis32 = Basis(32);
    private static readonly int[] Cosine = Enumerable.Range(0, 256).Select(angle => (int)Math.Round(4096 * Math.Cos(Math.PI * angle / 128))).ToArray();
    private static readonly ConcurrentDictionary<(int Size, int Kind), double[][]> InverseMatrices = new();

    public static int[] Quantize(int[] residual, int size, int quantizer, int transform = 1, int dcDelta = 0)
        => Forward(residual, size, quantizer, [], transform, dcDelta);

    public static int[] Quantize(int[] residual, int size, int quantizer, out double[] targets, int transform = 1, int dcDelta = 0)
    {
        targets = new double[size * size];
        return Forward(residual, size, quantizer, targets, transform, dcDelta);
    }

    internal static int[] QuantizeVideo(int[] residual, int size, int quantizer, int[]? levelBuffer = null, double acBias = .3)
    {
        Span<double> targets = stackalloc double[size * size];
        var levels = QuantizeVideoDct(residual, size, quantizer, targets, levelBuffer, acBias);
        var scan = size == 4 ? CoefficientTables.Scan4 : size == 8 ? CoefficientTables.Scan8 :
            size == 16 ? CoefficientTables.Scan16 : CoefficientTables.Scan32;
        // A distant final coefficient costs both the end position and the run of
        // zeros before it. Only discard weak unit levels close to the 0.7 cutoff.
        int end = scan.Length - 1;
        while (end > 0 && levels[scan[end]] == 0) end--;
        while (end > 0 && Math.Abs(levels[scan[end]]) == 1)
        {
            int previous = end - 1;
            while (previous >= 0 && levels[scan[previous]] == 0) previous--;
            if (previous >= 0 && end - previous < 8) break;
            if (Math.Abs(targets[scan[end]]) >= .8) break;
            levels[scan[end]] = 0;
            end = previous;
        }
        return levels;
    }

    internal static int[] QuantizeVideoDct(int[] residual, int size, int quantizer, Span<double> targets,
        int[]? levelBuffer = null, double acBias = .3) =>
        size == 32 && Vector.IsHardwareAccelerated
            ? WideDct32.Forward(residual, quantizer, targets, levelBuffer, acBias)
            : Forward(residual, size, quantizer, targets, 1, 0, levelBuffer, acBias);

    internal static int[] QuantizeNativeDct(ReadOnlySpan<int> residual, Av1TransformSize size, int quantizer, int bitDepth)
    {
        int width = size.Width, height = size.Height;
        var horizontal = BasisFor(width);
        var vertical = BasisFor(height);
        Span<double> intermediate = stackalloc double[size.Area];
        var levels = new int[size.CoefficientArea];
        int offset = (bitDepth - 8) * 128 + quantizer;
        for (int y = 0; y < height; y++)
            for (int frequency = 0; frequency < width; frequency++)
            {
                double sum = 0;
                for (int x = 0; x < width; x++) sum += residual[y * width + x] * horizontal[frequency][x];
                intermediate[y * width + frequency] = sum;
            }
        for (int fy = 0; fy < size.CoefficientHeight; fy++)
            for (int fx = 0; fx < size.CoefficientWidth; fx++)
            {
                double sum = 0;
                for (int y = 0; y < height; y++) sum += intermediate[y * width + fx] * vertical[fy][y];
                int index = fy * size.CoefficientWidth + fx;
                int step = index == 0 ? CoefficientTables.DcQuant[offset] : CoefficientTables.AcQuant[offset];
                double target = sum * 8 / step;
                levels[index] = index == 0 ? (int)Math.Round(target) :
                    Math.Sign(target) * (int)Math.Floor(Math.Abs(target) + .3);
            }
        return levels;

        static double[][] BasisFor(int length) => length switch { 4 => Basis4, 8 => Basis8, 16 => Basis16, _ => Basis32 };
    }

    private static int[] Forward(int[] residual, int size, int quantizer, Span<double> targets, int transform, int dcDelta,
        int[]? levelBuffer = null, double acBias = .3)
    {
        if (transform != 1) return QuantizeAlternative(residual, size, quantizer, targets, transform, dcDelta);
        double[][] basis = size == 4 ? Basis4 : size == 8 ? Basis8 : size == 16 ? Basis16 : Basis32;
        Span<double> temporary = stackalloc double[size * size];
        var output = levelBuffer ?? new int[size * size];
        for (int y = 0; y < size; y++)
            for (int frequency = 0; frequency < size; frequency++)
            {
                double sum = 0;
                for (int x = 0; x < size; x++) sum += residual[y * size + x] * basis[frequency][x];
                temporary[y * size + frequency] = sum;
            }
        for (int fy = 0; fy < size; fy++)
            for (int fx = 0; fx < size; fx++)
            {
                double sum = 0;
                for (int y = 0; y < size; y++) sum += temporary[y * size + fx] * basis[fy][y];
                int step = fy == 0 && fx == 0 ? CoefficientTables.DcQuant[Math.Clamp(quantizer + dcDelta, 0, 255)] : CoefficientTables.AcQuant[quantizer];
                double scaled = sum * 8 / step;
                if (!targets.IsEmpty) targets[fy * size + fx] = scaled;
                output[fy * size + fx] = fy == 0 && fx == 0 ? (int)Math.Round(scaled) :
                    Math.Sign(scaled) * (int)Math.Floor(Math.Abs(scaled) + acBias);
            }
        return output;
    }

    private static class WideDct32
    {
        private const int Size = 32;
        private static readonly int Lanes = Vector<double>.Count;
        private static readonly Vector<double>[] RowBasis = BuildRowBasis();

        private static Vector<double>[] BuildRowBasis()
        {
            var weights = new Vector<double>[Size * Size / Lanes];
            Span<double> lanes = stackalloc double[Lanes];
            for (int frequency = 0; frequency < Size; frequency += Lanes)
                for (int x = 0; x < Size; x++)
                {
                    for (int lane = 0; lane < Lanes; lane++) lanes[lane] = Basis32[frequency + lane][x];
                    weights[frequency / Lanes * Size + x] = new(lanes);
                }
            return weights;
        }

        internal static int[] Forward(int[] residual, int quantizer, Span<double> targets, int[]? levelBuffer, double acBias)
        {
            Span<double> intermediate = stackalloc double[Size * Size];
            var output = levelBuffer ?? new int[Size * Size];
            // Each lane accumulates a different frequency in scalar sample order.
            for (int y = 0; y < Size; y++)
                for (int frequency = 0; frequency < Size; frequency += Lanes)
                {
                    var sum = Vector<double>.Zero;
                    int weightOffset = frequency / Lanes * Size;
                    for (int x = 0; x < Size; x++)
                        sum += new Vector<double>(residual[y * Size + x]) * RowBasis[weightOffset + x];
                    sum.CopyTo(intermediate[(y * Size + frequency)..]);
                }
            Span<double> row = stackalloc double[Size];
            for (int frequency = 0; frequency < Size; frequency++)
            {
                var weights = Basis32[frequency];
                for (int x = 0; x < Size; x += Lanes)
                {
                    var sum = Vector<double>.Zero;
                    for (int y = 0; y < Size; y++)
                        sum += new Vector<double>(intermediate[(y * Size + x)..]) * new Vector<double>(weights[y]);
                    sum.CopyTo(row[x..]);
                }
                for (int x = 0; x < Size; x++)
                {
                    int index = frequency * Size + x;
                    int step = index == 0 ? CoefficientTables.DcQuant[quantizer] : CoefficientTables.AcQuant[quantizer];
                    double scaled = row[x] * 8 / step;
                    targets[index] = scaled;
                    output[index] = index == 0 ? (int)Math.Round(scaled) : Math.Sign(scaled) * (int)Math.Floor(Math.Abs(scaled) + acBias);
                }
            }
            return output;
        }
    }

    public static int[] Reconstruct(int[] quantized, int size, int quantizer, int transform = 1, int dcDelta = 0)
    {
        var output = new int[size * size];
        ReconstructInto(quantized, output, size, quantizer, transform, dcDelta);
        return output;
    }

    // Input and output may share storage. The column pass reads only intermediate values.
    internal static void ReconstructInto(int[] quantized, int[] output, int size, int quantizer, int transform, int dcDelta = 0,
        ReadOnlySpan<byte> matrix = default) =>
        ReconstructInto(quantized, output, new Av1TransformSize(size, size), quantizer, transform, dcDelta, matrix);

    private static ReadOnlySpan<int> RowShifts => [0, 1, 2, 2, 2, 0, 0, 1, 1, 1, 1, 1, 1, 1, 1, 2, 2, 2, 2];

    internal static void ReconstructInto(int[] quantized, Span<int> output, Av1TransformSize size, int quantizer, int transform, int dcDelta,
        ReadOnlySpan<byte> matrix, int bitDepth = 8)
    {
        int width = size.Width, height = size.Height;
        int quantizerOffset = (bitDepth - 8) * 128;
        int dc = CoefficientTables.DcQuant[quantizerOffset + Math.Clamp(quantizer + dcDelta, 0, 255)];
        int ac = CoefficientTables.AcQuant[quantizerOffset + quantizer];
        int rowClamp = 1 << (bitDepth + 7);
        int columnClamp = 1 << (Math.Max(bitDepth + 6, 16) - 1);
        if (transform == 0 && width == 8 && height == 8)
        {
            // Both identity passes double the sample, with a one-bit shift between them.
            for (int i = 0; i < 64; i++)
            {
                int value = Math.Clamp(MaskQuantizedProduct((long)quantized[i] * (i == 0 ? dc : ac)), -rowClamp, rowClamp - 1);
                output[i] = (Math.Clamp(value, -columnClamp, columnClamp - 1) + 4) >> 3;
            }
            return;
        }
        Span<int> intermediate = stackalloc int[size.Area];
        Span<int> line = stackalloc int[64];
        bool rectangularScale = size.MaxLog - size.MinLog == 1;
        int denominator = size.Area >= 2048 ? 4 : size.Area >= 512 ? 2 : 1;
        int shift = RowShifts[size.Index];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (y >= size.CoefficientHeight || x >= size.CoefficientWidth)
                {
                    line[x] = 0;
                    continue;
                }
                int position = y * size.CoefficientWidth + x;
                int step = position == 0 ? dc : ac;
                if (!matrix.IsEmpty) step = (step * matrix[position] + 16) >> 5;
                long product = (long)quantized[position] * step;
                int value = MaskQuantizedProduct(product) / denominator;
                line[x] = Math.Clamp(value, -rowClamp, rowClamp - 1);
                if (rectangularScale) line[x] = (line[x] * 2896 + 2048) >> 12;
            }
            Inverse1D(line[..width], RowKind(transform), rowClamp);
            for (int x = 0; x < width; x++) intermediate[y * width + x] = shift == 0 ? line[x] : (line[x] + (1 << (shift - 1))) >> shift;
        }
        for (int x = 0; x < width; x++)
        {
            for (int y = 0; y < height; y++) line[y] = Math.Clamp(intermediate[y * width + x], -columnClamp, columnClamp - 1);
            Inverse1D(line[..height], ColumnKind(transform), columnClamp);
            for (int y = 0; y < height; y++) output[y * width + x] = (line[y] + 8) >> 4;
        }
    }

    private static int MaskQuantizedProduct(long product) => Math.Sign(product) * (int)(Math.Abs(product) & 0xFFFFFF);

    internal static void ReconstructLossless(Span<int> block, int quantizer, int dcDelta, int bitDepth)
    {
        // A superblock delta can change the quantizer in a segment that uses the Walsh-Hadamard transform.
        int offset = (bitDepth - 8) * 128;
        int dc = CoefficientTables.DcQuant[offset + Math.Clamp(quantizer + dcDelta, 0, 255)];
        int ac = CoefficientTables.AcQuant[offset + quantizer];
        int clamp = 1 << (bitDepth + 7);
        for (int i = 0; i < 16; i++)
        {
            int dequantized = MaskQuantizedProduct((long)block[i] * (i == 0 ? dc : ac));
            block[i] = Math.Clamp(dequantized, -clamp, clamp - 1) >> 2;
        }
        for (int row = 0; row < 4; row++)
            InverseWalshHadamard(ref block[4 * row], ref block[4 * row + 1], ref block[4 * row + 2], ref block[4 * row + 3]);
        for (int col = 0; col < 4; col++)
            InverseWalshHadamard(ref block[col], ref block[col + 4], ref block[col + 8], ref block[col + 12]);
    }

    private static void InverseWalshHadamard(ref int x0, ref int x1, ref int x2, ref int x3)
    {
        int a = x0 + x1, d = x2 - x3;
        int half = (a - d) >> 1;
        int b = half - x3, c = half - x1;
        x0 = a - b;
        x1 = b;
        x2 = c;
        x3 = d + c;
    }

    private static double[][] Basis(int size) => Enumerable.Range(0, size).Select(frequency =>
        Enumerable.Range(0, size).Select(x => Math.Sqrt((frequency == 0 ? 1d : 2d) / size) * Math.Cos(Math.PI * (2 * x + 1) * frequency / (2 * size))).ToArray()).ToArray();

    internal const int VerticalDct = 5, HorizontalDct = 6, VerticalAdst = 7, HorizontalAdst = 8,
        VerticalFlipAdst = 9, HorizontalFlipAdst = 10, FlipAdstDct = 11, DctFlipAdst = 12,
        FlipAdstFlipAdst = 13, AdstFlipAdst = 14, FlipAdstAdst = 15;

    internal static int TransformClass(int transform) => transform switch
    {
        HorizontalDct or HorizontalAdst or HorizontalFlipAdst => 1,
        VerticalDct or VerticalAdst or VerticalFlipAdst => 2,
        _ => 0
    };

    private static int RowKind(int transform) => transform switch
    {
        0 or VerticalDct or VerticalAdst or VerticalFlipAdst => 2,
        2 or 4 or HorizontalAdst or FlipAdstAdst => 1,
        HorizontalFlipAdst or DctFlipAdst or FlipAdstFlipAdst or AdstFlipAdst => 3,
        _ => 0
    };

    private static int ColumnKind(int transform) => transform switch
    {
        0 or HorizontalDct or HorizontalAdst or HorizontalFlipAdst => 2,
        2 or 3 or VerticalAdst or AdstFlipAdst => 1,
        VerticalFlipAdst or FlipAdstDct or FlipAdstFlipAdst or FlipAdstAdst => 3,
        _ => 0
    };

    private static int[] QuantizeAlternative(int[] residual, int size, int quantizer, Span<double> targets, int transform, int dcDelta)
    {
        double[][] rows = InverseMatrices.GetOrAdd((size, RowKind(transform)), key => InvertBasis(key.Size, key.Kind));
        double[][] columns = InverseMatrices.GetOrAdd((size, ColumnKind(transform)), key => InvertBasis(key.Size, key.Kind));
        Span<double> temporary = stackalloc double[size * size]; var output = new int[size * size];
        for (int y = 0; y < size; y++)
            for (int frequency = 0; frequency < size; frequency++)
            {
                double sum = 0;
                for (int x = 0; x < size; x++) sum += rows[frequency][x] * residual[y * size + x];
                temporary[y * size + frequency] = sum;
            }
        double factor = 16 * (size == 4 ? 1 : size == 8 ? 2 : 4);
        for (int fy = 0; fy < size; fy++)
            for (int fx = 0; fx < size; fx++)
            {
                double sum = 0;
                for (int y = 0; y < size; y++) sum += columns[fy][y] * temporary[y * size + fx];
                int step = fy == 0 && fx == 0 ? CoefficientTables.DcQuant[Math.Clamp(quantizer + dcDelta, 0, 255)] : CoefficientTables.AcQuant[quantizer];
                double scaled = sum * factor / step;
                if (!targets.IsEmpty) targets[fy * size + fx] = scaled;
                output[fy * size + fx] = fy == 0 && fx == 0 ? (int)Math.Round(scaled) : Math.Sign(scaled) * (int)Math.Floor(Math.Abs(scaled) + .3);
            }
        return output;
    }

    private static double[][] InvertBasis(int size, int kind)
    {
        var matrix = new double[size, size * 2];
        for (int column = 0; column < size; column++)
        {
            var input = new int[size]; input[column] = 4096;
            Inverse1D(input, kind);
            for (int row = 0; row < size; row++) matrix[row, column] = input[row] / 4096d;
            matrix[column, size + column] = 1;
        }
        for (int pivot = 0; pivot < size; pivot++)
        {
            int largest = pivot;
            for (int row = pivot + 1; row < size; row++) if (Math.Abs(matrix[row, pivot]) > Math.Abs(matrix[largest, pivot])) largest = row;
            for (int column = 0; column < size * 2; column++) (matrix[pivot, column], matrix[largest, column]) = (matrix[largest, column], matrix[pivot, column]);
            double divisor = matrix[pivot, pivot];
            for (int column = 0; column < size * 2; column++) matrix[pivot, column] /= divisor;
            for (int row = 0; row < size; row++)
            {
                if (row == pivot) continue;
                double multiple = matrix[row, pivot];
                for (int column = 0; column < size * 2; column++) matrix[row, column] -= multiple * matrix[pivot, column];
            }
        }
        return Enumerable.Range(0, size).Select(row => Enumerable.Range(0, size).Select(column => matrix[row, size + column]).ToArray()).ToArray();
    }

    private static void Inverse1D(Span<int> values, int kind = 0, int clamp = 32768)
    {
        if (kind is 1 or 3)
        {
            InverseAdst(values, clamp);
            if (kind == 3) values.Reverse();
            return;
        }
        if (kind == 2)
        {
            for (int i = 0; i < values.Length; i++)
                values[i] = values.Length switch
                {
                    4 => (int)((values[i] * 5793L + 2048) >> 12),
                    8 => values[i] * 2,
                    16 => (int)((values[i] * 11586L + 2048) >> 12),
                    _ => values[i] * 4
                };
            return;
        }
        InverseDct(values, clamp);
    }

    private static void InverseAdst(Span<int> values, int clamp)
    {
        int size = values.Length;
        if (size == 4)
        {
            long a = values[0], b = values[1], c = values[2], d = values[3];
            long first = 1321 * a + 3803 * c + 2482 * d, second = 2482 * a - 1321 * c - 3803 * d, third = 3344 * b;
            values[0] = (int)((first + third + 2048) >> 12);
            values[1] = (int)((second + third + 2048) >> 12);
            values[2] = (int)((3344 * (a - c + d) + 2048) >> 12);
            values[3] = (int)((first + second - third + 2048) >> 12);
            return;
        }
        Span<int> work = stackalloc int[16];
        for (int i = 0; i < size; i++) work[i] = values[(i & 1) != 0 ? i - 1 : size - i - 1];
        for (int i = 0; i < size / 2; i++) RotateAngle(work, 2 * i, 2 * i + 1, (size == 8 ? 60 : 62) - (size == 8 ? 16 : 8) * i, true);
        for (int i = 0; i < size / 2; i++) SumDifference(work, i, size / 2 + i, clamp);
        if (size == 16)
        {
            for (int i = 0; i < 2; i++)
            {
                RotateAngle(work, 8 + 2 * i, 9 + 2 * i, 56 - 32 * i, true);
                RotateAngle(work, 13 + 2 * i, 12 + 2 * i, 8 + 32 * i, true);
            }
            for (int j = 0; j < 2; j++)
                for (int i = 0; i < 4; i++) SumDifference(work, 8 * j + i, 4 + 8 * j + i, clamp);
        }
        for (int j = 0; j < (size == 8 ? 1 : 2); j++)
            for (int i = 0; i < 2; i++) RotateAngle(work, 4 + 8 * j + 3 * i, 5 + 8 * j + i, 48 - 32 * i, true);
        for (int j = 0; j < size / 4; j++)
            for (int i = 0; i < 2; i++) SumDifference(work, 4 * j + i, 2 + 4 * j + i, clamp);
        for (int i = 0; i < size / 4; i++) RotateAngle(work, 2 + 4 * i, 3 + 4 * i, 32, true);
        int shift = size == 8 ? 1 : 0;
        for (int i = 0; i < size; i++)
        {
            int a = (i >> 3) & 1, b = ((i >> 2) & 1) ^ ((i >> 3) & 1), c = ((i >> 1) & 1) ^ ((i >> 2) & 1), d = (i & 1) ^ ((i >> 1) & 1);
            int index = ((d << 3) | (c << 2) | (b << 1) | a) >> shift;
            values[i] = (i & 1) != 0 ? -work[index] : work[index];
        }
    }

    private static ReadOnlySpan<byte> ReversedIndices => [
        0,16,8,24,4,20,12,28,2,18,10,26,6,22,14,30,
        1,17,9,25,5,21,13,29,3,19,11,27,7,23,15,31];

    private static void InverseDct(Span<int> values, int clamp)
    {
        Span<int> work = stackalloc int[32];
        int count = values.Length;
        if (!values[1..].ContainsAnyExcept(0))
        {
            values.Fill((values[0] * 2896 + 2048) >> 12);
            return;
        }
        if (count == 64)
        {
            InverseDct64(values, clamp);
            return;
        }
        int shift = count == 4 ? 3 : count == 8 ? 2 : count == 16 ? 1 : 0;
        for (int i = 0; i < count; i++) work[i] = values[ReversedIndices[i] >> shift];
        if (count == 32)
            for (int i = 0; i < 8; i++)
            {
                int value = 7 - i, reversed = ((value & 1) << 2) | (value & 2) | (value >> 2);
                RotateAngle(work, 16 + i, 31 - i, 6 + (reversed << 3), false);
            }
        if (count >= 16)
        {
            for (int i = 0; i < 4; i++)
            {
                int reversed = ((3 - i) & 1) * 2 + ((3 - i) >> 1);
                RotateAngle(work, 8 + i, 15 - i, 12 + reversed * 16, false);
            }
        }
        if (count == 32)
            for (int i = 0; i < 8; i++) SumDifference(work, (i & 1) == 0 ? 16 + 2 * i : 17 + 2 * i, (i & 1) == 0 ? 17 + 2 * i : 16 + 2 * i, clamp);
        if (count >= 8)
        {
            Rotate(work, 4, 7, 799, 4017, false);
            Rotate(work, 5, 6, 3406, 2276, false);
        }
        if (count >= 16)
            for (int i = 0; i < 4; i++) SumDifference(work, (i & 1) == 0 ? 8 + 2 * i : 9 + 2 * i, (i & 1) == 0 ? 9 + 2 * i : 8 + 2 * i, clamp);
        if (count == 32)
            for (int i = 0; i < 2; i++)
                for (int j = 0; j < 2; j++) RotateAngle(work, 30 - 4 * i - j, 17 + 4 * i + j, 24 + (j << 6) + ((1 - i) << 5), true);
        Rotate(work, 0, 1, 2896, 2896, true);
        Rotate(work, 2, 3, 1567, 3784, false);
        if (count >= 8)
        {
            SumDifference(work, 4, 5, clamp);
            SumDifference(work, 7, 6, clamp);
        }
        if (count >= 16)
        {
            RotateAngle(work, 14, 9, 48, true);
            RotateAngle(work, 13, 10, 112, true);
        }
        if (count == 32)
            for (int i = 0; i < 4; i++)
                for (int j = 0; j < 2; j++) SumDifference(work, (i & 1) == 0 ? 16 + 4 * i + j : 19 + 4 * i - j, (i & 1) == 0 ? 19 + 4 * i - j : 16 + 4 * i + j, clamp);
        SumDifference(work, 0, 3, clamp);
        SumDifference(work, 1, 2, clamp);
        if (count >= 8)
        {
            Rotate(work, 6, 5, 2896, 2896, true);
        }
        if (count >= 16)
        {
            for (int i = 0; i < 2; i++)
                for (int j = 0; j < 2; j++) SumDifference(work, i == 0 ? 8 + 4 * i + j : 11 + 4 * i - j, i == 0 ? 11 + 4 * i - j : 8 + 4 * i + j, clamp);
        }
        if (count == 32)
            for (int i = 0; i < 4; i++) RotateAngle(work, 29 - i, 18 + i, 48 + (i >> 1) * 64, true);
        if (count >= 8)
        {
            for (int i = 0; i < 4; i++) SumDifference(work, i, 7 - i, clamp);
        }
        if (count >= 16)
        {
            RotateAngle(work, 13, 10, 32, true);
            RotateAngle(work, 12, 11, 32, true);
        }
        if (count == 32)
            for (int i = 0; i < 2; i++)
                for (int j = 0; j < 4; j++) SumDifference(work, i == 0 ? 16 + i * 8 + j : 23 + i * 8 - j, i == 0 ? 23 + i * 8 - j : 16 + i * 8 + j, clamp);
        if (count >= 16)
        {
            for (int i = 0; i < 8; i++) SumDifference(work, i, 15 - i, clamp);
        }
        if (count == 32)
        {
            for (int i = 0; i < 4; i++) RotateAngle(work, 27 - i, 20 + i, 32, true);
            for (int i = 0; i < 16; i++) SumDifference(work, i, 31 - i, clamp);
        }
        work[..count].CopyTo(values);
    }

    private static void InverseDct64(Span<int> values, int clamp)
    {
        Span<int> work = stackalloc int[64];
        for (int i = 0; i < 32; i++)
        {
            work[i] = values[2 * i];
            work[32 + i] = values[2 * ReversedIndices[i] + 1];
        }
        InverseDct(work[..32], clamp);
        for (int i = 0; i < 16; i++)
        {
            int reversed = (ReversedIndices[i] >> 1);
            RotateAngle(work, 32 + i, 63 - i, 63 - 4 * reversed, false);
        }
        for (int i = 0; i < 16; i++) Butterfly(work, 32 + 2 * i, 33 + 2 * i, i, clamp);
        for (int i = 0; i < 4; i++)
            for (int j = 0; j < 2; j++)
                RotateAngle(work, 62 - i * 4 - j, 33 + i * 4 + j, 60 - 16 * (ReversedIndices[i] >> 3) + 64 * j, true);
        for (int i = 0; i < 8; i++)
            for (int j = 0; j < 2; j++) Butterfly(work, 32 + i * 4 + j, 35 + i * 4 - j, i, clamp);
        for (int i = 0; i < 2; i++)
            for (int j = 0; j < 4; j++)
                RotateAngle(work, 61 - i * 8 - j, 34 + i * 8 + j, 56 - i * 32 + (j >> 1) * 64, true);
        for (int i = 0; i < 4; i++)
            for (int j = 0; j < 4; j++) Butterfly(work, 32 + i * 8 + j, 39 + i * 8 - j, i, clamp);
        for (int i = 0; i < 8; i++) RotateAngle(work, 59 - i, 36 + i, i < 4 ? 48 : 112, true);
        for (int i = 0; i < 8; i++)
        {
            SumDifference(work, 32 + i, 47 - i, clamp);
            SumDifference(work, 63 - i, 48 + i, clamp);
        }
        for (int i = 0; i < 8; i++) RotateAngle(work, 55 - i, 40 + i, 32, true);
        for (int i = 0; i < 32; i++) SumDifference(work, i, 63 - i, clamp);
        work.CopyTo(values);
    }

    private static void Butterfly(Span<int> values, int first, int second, int parity, int clamp)
    {
        if ((parity & 1) == 0) SumDifference(values, first, second, clamp);
        else SumDifference(values, second, first, clamp);
    }

    private static void RotateAngle(Span<int> values, int a, int b, int angle, bool swap) =>
        Rotate(values, a, b, Cosine[angle & 255], Cosine[(angle - 64) & 255], swap);

    private static void Rotate(Span<int> values, int a, int b, int cosine, int sine, bool swap)
    {
        int first = (int)(((long)values[a] * cosine - (long)values[b] * sine + 2048) >> 12);
        int second = (int)(((long)values[a] * sine + (long)values[b] * cosine + 2048) >> 12);
        values[a] = swap ? second : first;
        values[b] = swap ? first : second;
    }

    private static void SumDifference(Span<int> values, int a, int b, int clamp)
    {
        int first = values[a], second = values[b];
        values[a] = Math.Clamp(first + second, -clamp, clamp - 1);
        values[b] = Math.Clamp(first - second, -clamp, clamp - 1);
    }
}
