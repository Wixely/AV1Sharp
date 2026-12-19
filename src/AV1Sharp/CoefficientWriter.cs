using System.Numerics;
using System.Runtime.CompilerServices;

namespace AV1Sharp;

internal sealed partial class CoefficientWriter(SymbolWriter writer, int quantizer, int[] strides, int[] heights)
{
    private readonly Dictionary<(int[] Table, int Offset), AdaptiveCdf> probabilities = [];
    private RateScratch? scratch;
    internal bool ExpandedInterTransforms { get; set; }
    internal bool TrackTransformMagnitudes { get; set; }
    // Both sides use one quantizer context per tile. Keep the hot distributions
    // directly addressable while sharing their state with the rate estimator.
    private readonly AdaptiveCdf?[] baseCdfs = new AdaptiveCdf?[10 * 42];
    private readonly AdaptiveCdf?[] brCdfs = new AdaptiveCdf?[8 * 21];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private AdaptiveCdf BaseCdf(int group, int context)
    {
        int index = group * 42 + context;
        return baseCdfs[index] ??= Distribution(CoefficientTables.CoeffBase, (qContext * 10 * 42 + index) * 5, 5);
    }

    private AdaptiveCdf BrCdf(int group, int context)
    {
        int index = group * 21 + context;
        return brCdfs[index] ??= Distribution(CoefficientTables.CoeffBr, (qContext * 10 * 21 + index) * 5, 5);
    }

    // One candidate runs at a time in each tile. Only the trial CDFs change during rate estimation.
    private sealed class RateScratch
    {
        public readonly Slot[] Slots = Enumerable.Range(0, 81).Select(_ => new Slot()).ToArray();
        public double[]? InterLevelCosts;
        public int Generation;
    }

    private sealed class Slot
    {
        public int Generation;
        public readonly double[] Costs = new double[16];
        public AdaptiveCdf? Trial;
        public int[] Initial = [];
        public int Offset;
    }

    private readonly int[][] aboveLevel = strides.Select(stride => new int[stride / 4]).ToArray();
    private readonly int[][] leftLevel = heights.Select(height => new int[height / 4]).ToArray();
    private readonly int[][] aboveDc = strides.Select(stride => new int[stride / 4]).ToArray();
    private readonly int[][] leftDc = heights.Select(height => new int[height / 4]).ToArray();
    internal static int QuantizerContext(int value) => value <= 20 ? 0 : value <= 60 ? 1 : value <= 120 ? 2 : 3;
    private int qContext = QuantizerContext(quantizer);
    private Av1FrameCdfs? initialCdfs;

    internal void SetFrameCdfs(Av1FrameCdfs state)
    {
        initialCdfs = state;
        qContext = state.CoefficientContext;
    }

    internal void SaveFrameCdfs(Av1FrameCdfs state)
    {
        foreach (var (key, cdf) in probabilities) state.Coefficients[key] = cdf.Values.ToArray();
    }

    public RateModel Model(int plane, int x, int y, int size, int mode = 0, int transform = 1, bool adaptRates = false,
        bool splitLuma = false) => new(this, plane, x, y, size, mode, transform, adaptRates, splitLuma);

    internal sealed class RateModel
    {
        private readonly CoefficientWriter owner;
        private readonly int size, tx, type, context, signContext, mode, transform;
        private readonly int[] scan;
        private readonly int[][] dependents;
        private readonly bool adaptRates;
        private readonly RateScratch scratch;
        private bool simulating;

        // Use half units so averaging two probability estimates retains its exact precision.
        private static readonly double[] BitCosts = Enumerable.Range(0, 65537)
            .Select(i => -Math.Log2(Math.Max(2, i) / 65536d)).ToArray();

        private static readonly int[][][] Dependents = [BuildDependencies(CoefficientTables.Scan4, 4),
            BuildDependencies(CoefficientTables.Scan8, 8), BuildDependencies(CoefficientTables.Scan16, 16),
            BuildDependencies(CoefficientTables.Scan32, 32)];

        private static int[][] BuildDependencies(int[] scan, int size)
        {
            int[] order = new int[scan.Length];
            for (int i = 0; i < scan.Length; i++) order[scan[i]] = i;
            var result = new int[scan.Length][];
            for (int index = 0; index < scan.Length; index++)
            {
                int position = scan[index];
                var list = new List<int>(6) { index };
                for (int i = 0; i < 5; i++)
                {
                    int row = position / size - CoefficientTables.ReferenceOffsets[i * 2];
                    int column = position % size - CoefficientTables.ReferenceOffsets[i * 2 + 1];
                    if (row >= 0 && column >= 0) list.Add(order[row * size + column]);
                }
                result[index] = list.ToArray();
            }
            return result;
        }

        public RateModel(CoefficientWriter owner, int plane, int x, int y, int size, int mode, int transform, bool adaptRates,
            bool splitLuma)
        {
            this.owner = owner; this.size = size; this.mode = mode; this.transform = transform;
            this.adaptRates = adaptRates;
            scratch = owner.scratch ??= new RateScratch();
            scratch.Generation++;
            tx = BitOperations.Log2((uint)size) - 2; type = plane == 0 ? 0 : 1;
            int steps = size / 4, x4 = x / 4, y4 = y / 4;
            context = owner.BlockContext(plane, x4, y4, steps, splitLuma);
            int signs = SignSum(owner.aboveDc[plane], x4, steps) + SignSum(owner.leftDc[plane], y4, steps);
            signContext = signs < 0 ? 1 : signs > 0 ? 2 : 0;
            scan = size == 4 ? CoefficientTables.Scan4 : size == 8 ? CoefficientTables.Scan8 : size == 16 ? CoefficientTables.Scan16 : CoefficientTables.Scan32;
            dependents = Dependents[tx];
        }

        // Slots are local to one transform size, plane type and prediction mode.
        private const int Base = 0, Br = Base + 42, Eob = Br + 21, Dc = Eob + 4,
            Skip = Dc + 1, Intra = Skip + 1, Point = Intra + 1, Extra = Point + 1, Inter = Extra + 9;

        private double Cost(int slotIndex, int symbol, int[] table, int offset, int length)
        {
            Slot slot = scratch.Slots[slotIndex];
            if (slot.Generation != scratch.Generation) Prepare(slot, table, offset, length - 1);
            if (!simulating) return slot.Costs[symbol];
            AdaptiveCdf cdf = slot.Trial!;
            int probability = cdf.Values[symbol] - (symbol == 0 ? 0 : cdf.Values[symbol - 1]);
            cdf.Observe(symbol);
            return BitCosts[2 * probability];
        }

        private void Prepare(Slot slot, int[] table, int offset, int length)
        {
            slot.Generation = scratch.Generation;
            owner.probabilities.TryGetValue((table, offset), out var current);
            slot.Initial = current?.Values ?? table;
            slot.Offset = current == null ? offset : 0;
            var values = slot.Initial.AsSpan(slot.Offset, length);
            if (simulating)
            {
                if (slot.Trial?.Values.Length != length) slot.Trial = new AdaptiveCdf(new int[length]);
                slot.Trial.Reset(values, current);
            }
            else
                for (int i = 0; i < length; i++)
                    slot.Costs[i] = BitCosts[2 * (values[i] - (i == 0 ? 0 : values[i - 1]))];
        }

        private int End(int[] levels)
        {
            int end = scan.Length;
            while (end > 0 && levels[scan[end - 1]] == 0) end--;
            return end;
        }

        public double Rate(int[] levels)
        {
            if (!adaptRates) return StaticRate(levels);
            scratch.Generation++;
            simulating = true;
            try
            {
                int end = End(levels);
                double rate = Header(end);
                for (int i = end - 1; i >= 0; i--) rate += Level(levels, i, end);
                return rate;
            }
            finally { simulating = false; }
        }

        // Evaluate both inter transforms against the same frozen probabilities.
        internal double InterRate(int[] levels, int interTransform) => StaticRate(levels, interTransform);

        // Reprice the changed suffix and earlier levels that use its last value.
        internal double RemoveLast(int[] levels, int last, int previous, int interTransform = 1)
        {
            double saved = Header(last + 1, interTransform) - Header(previous + 1, interTransform);
            for (int i = Math.Max(0, previous); i <= last; i++) saved += Level(levels, i, last + 1);
            foreach (int i in dependents[last])
                if (i < previous) saved += Level(levels, i, last + 1);
            levels[scan[last]] = 0;
            if (previous >= 0) saved -= Level(levels, previous, previous + 1);
            foreach (int i in dependents[last])
                if (i < previous) saved -= Level(levels, i, previous + 1);
            return saved;
        }

        private double StaticRate(int[] levels, int? interTransform = null)
        {
            int end = End(levels);
            double rate = Header(end, interTransform);
            for (int i = 0; i < end; i++) rate += Level(levels, i, end);
            return rate;
        }

        private double Header(int end, int? interTransform = null)
        {
            int q = owner.qContext;
            double rate = Cost(Skip, end == 0 ? 1 : 0, CoefficientTables.TxbSkip, ((q * 5 + tx) * 13 + context) * 3, 3);
            if (end == 0) return rate;
            if (type == 0 && interTransform.HasValue)
            {
                if (!owner.ExpandedInterTransforms || size == 32)
                    rate += Cost(Inter, interTransform.Value, InterTransforms, tx * 3, 3);
                else
                {
                    var (interTable, offset, interLength, symbols) = ExpandedInterDistribution(tx);
                    rate += Cost(Inter, symbols[interTransform.Value], interTable, offset, interLength);
                }
            }
            else if (type == 0 && size < 32) rate += Cost(Intra, transform, CoefficientTables.IntraTx, (tx * 13 + mode) * 6, 6);
            int point = end == 1 ? 1 : BitOperations.Log2((uint)(end - 1)) + 2;
            int[] table = size == 4 ? CoefficientTables.Eob16 : size == 8 ? CoefficientTables.Eob64 : size == 16 ? CoefficientTables.Eob256 : CoefficientTables.Eob1024;
            int length = tx * 2 + 6;
            rate += Cost(Point, point - 1, table, (size == 32 ? q * 2 + type : q * 4 + type * 2) * length, length);
            if (point >= 3)
            {
                int bits = point - 2, extra = end - ((1 << bits) + 1);
                rate += Cost(Extra + point - 3, extra >> (bits - 1), CoefficientTables.EobExtra, (((q * 5 + tx) * 2 + type) * 9 + point - 3) * 3, 3) + bits - 1;
            }
            return rate;
        }

        private double Level(int[] levels, int index, int end)
        {
            int q = owner.qContext, position = scan[index], level = Math.Abs(levels[position]);
            int y = position >> (tx + 2), x = position & (size - 1);
            double rate;
            if (index == end - 1)
            {
                int ctx = index == 0 ? 0 : index <= levels.Length / 8 ? 1 : index <= levels.Length / 4 ? 2 : 3;
                rate = Cost(Eob + ctx, Math.Min(level, 3) - 1, CoefficientTables.CoeffEob, (((q * 5 + tx) * 2 + type) * 4 + ctx) * 4, 4);
            }
            else
            {
                int magnitude = 0;
                for (int i = 0; i < 5; i++)
                {
                    int row = y + CoefficientTables.ReferenceOffsets[i * 2], column = x + CoefficientTables.ReferenceOffsets[i * 2 + 1];
                    if (row < size && column < size) magnitude += Math.Min(Math.Abs(levels[row * size + column]), 3);
                }
                int ctx = position == 0 ? 0 : Math.Min((magnitude + 1) >> 1, 4) + CoefficientTables.BaseContext[tx * 25 + Math.Min(y, 4) * 5 + Math.Min(x, 4)];
                rate = Cost(Base + ctx, Math.Min(level, 3), CoefficientTables.CoeffBase, (((q * 5 + tx) * 2 + type) * 42 + ctx) * 5, 5);
            }
            if (level >= 3)
            {
                int magnitude = 0;
                if (x + 1 < size) magnitude += Math.Min(Math.Abs(levels[position + 1]), 15);
                if (y + 1 < size) magnitude += Math.Min(Math.Abs(levels[position + size]), 15);
                if (x + 1 < size && y + 1 < size) magnitude += Math.Min(Math.Abs(levels[position + size + 1]), 15);
                int ctx = Math.Min((magnitude + 1) >> 1, 6) + (position == 0 ? 0 : x < 2 && y < 2 ? 7 : 14), remainder = level - 3;
                for (int repeat = 0; repeat < 4; repeat++)
                {
                    int value = Math.Min(3, remainder);
                    rate += Cost(Br + ctx, value, CoefficientTables.CoeffBr, (((q * 5 + tx) * 2 + type) * 21 + ctx) * 5, 5);
                    remainder -= value;
                    if (value < 3) break;
                }
            }
            if (level > 0) rate += index == 0 ? Cost(Dc, levels[position] < 0 ? 1 : 0, CoefficientTables.DcSign, ((q * 2 + type) * 3 + signContext) * 3, 3) : 1;
            if (level > 14) rate += 2 * BitOperations.Log2((uint)(level - 14)) + 1;
            return rate;
        }

        public void Optimize(int[] levels, ReadOnlySpan<double> targets, int quantizer, double lambda, int dcDelta = 0,
            int? interTransform = null)
        {
            if (adaptRates)
            {
                // Fit costs between the starting and simulated final CDFs without changing tile probabilities.
                scratch.Generation++;
                simulating = true;
                int trainingEnd = End(levels);
                _ = Header(trainingEnd, interTransform);
                for (int i = trainingEnd - 1; i >= 0; i--) _ = Level(levels, i, trainingEnd);
                foreach (var slot in scratch.Slots)
                {
                    if (slot.Generation != scratch.Generation) continue;
                    var trained = slot.Trial!.Values;
                    var initial = slot.Initial.AsSpan(slot.Offset, trained.Length);
                    for (int i = 0; i < trained.Length; i++)
                    {
                        int before = initial[i] - (i == 0 ? 0 : initial[i - 1]);
                        int after = trained[i] - (i == 0 ? 0 : trained[i - 1]);
                        slot.Costs[i] = BitCosts[before + after];
                    }
                }
                simulating = false;
            }
            int end = End(levels);
            var interRates = interTransform.HasValue ? scratch.InterLevelCosts ??= new double[1024] : null;
            if (interRates is not null)
                for (int i = 0; i < end; i++) interRates[i] = Level(levels, i, end);
            for (int index = end - 1; index >= 0; index--)
            {
                int position = scan[index], original = levels[position], best = original;
                int[] affected = dependents[index];
                int count = affected.Length;
                double step = (position == 0 ? CoefficientTables.DcQuant[Math.Clamp(quantizer + dcDelta, 0, 255)] : CoefficientTables.AcQuant[quantizer]) / 8d;
                double oldRate = 0;
                for (int i = 0; i < count; i++)
                    if (affected[i] < end) oldRate += interRates is null ? Level(levels, affected[i], end) : interRates[affected[i]];
                double bestDelta = 0, oldError = Math.Pow(original - targets[position], 2) * step * step;
                int floor = (int)Math.Floor(Math.Abs(targets[position]));
                for (int option = floor == 0 ? 1 : 0; option < 3; option++)
                {
                    int candidateMagnitude = option == 0 ? 0 : floor + option - 1;
                    int candidate = Math.Sign(targets[position]) * candidateMagnitude;
                    if (candidate == original) continue;
                    double error = Math.Pow(candidate - targets[position], 2) * step * step;
                    double rateDelta;
                    levels[position] = candidate;
                    int trialEnd = candidate != 0 ? Math.Max(end, index + 1) : index == end - 1 ? End(levels) : end;
                    if (trialEnd < end && interTransform is int txType)
                    {
                        levels[position] = original;
                        rateDelta = -RemoveLast(levels, index, trialEnd - 1, txType);
                    }
                    else if (trialEnd != end)
                    {
                        double newRate = StaticRate(levels, interTransform);
                        levels[position] = original;
                        rateDelta = newRate - StaticRate(levels, interTransform);
                        levels[position] = candidate;
                    }
                    else
                    {
                        double newRate = 0;
                        for (int i = 0; i < count; i++) if (affected[i] < end) newRate += Level(levels, affected[i], end);
                        rateDelta = newRate - oldRate;
                    }
                    double delta = error - oldError + lambda * rateDelta;
                    if (delta < bestDelta) { bestDelta = delta; best = candidate; }
                }
                levels[position] = best;
                int previousEnd = end;
                if (best != 0) end = Math.Max(end, index + 1);
                else while (end > 0 && levels[scan[end - 1]] == 0) end--;
                if (interRates is not null && best != original)
                {
                    if (end > previousEnd)
                        for (int i = Math.Max(0, previousEnd - 1); i < end; i++) interRates[i] = Level(levels, i, end);
                    else if (end > 0 && end < previousEnd) interRates[end - 1] = Level(levels, end - 1, end);
                    foreach (int i in affected)
                        if (i < end) interRates[i] = Level(levels, i, end);
                }
            }
        }
    }

    // AV1 section 10, Default_Inter_Tx_Type_Set3_Cdf for the reduced transform set.
    private static readonly int[] InterTransforms = [16384, 32768, 0, 4167, 32768, 0, 1998, 32768, 0, 748, 32768, 0];
    private static readonly int[] InterSmallCdfs =
    [
        4458, 5560, 7695, 9709, 13330, 14789, 17537, 20266, 21504, 22848, 23934, 25474, 27727, 28915, 30631, 32768, 0,
        1645, 2573, 4778, 5711, 7807, 8622, 10522, 15357, 17674, 20408, 22517, 25010, 27116, 28856, 30749, 32768, 0
    ];
    private static readonly int[] InterLargeCdf = [770, 2421, 5225, 12907, 15819, 18927, 21561, 24089, 26595, 28526, 30529, 32768, 0];
    // Positions for IDTX, DCT_DCT, ADST_ADST, ADST_DCT and DCT_ADST in each alphabet.
    private static readonly int[] SmallInterSymbols = [0, 7, 12, 8, 9];
    private static readonly int[] LargeInterSymbols = [0, 3, 8, 4, 5];

    private static (int[] Table, int Offset, int Length, int[] Symbols) ExpandedInterDistribution(int tx) =>
        tx == 2 ? (InterLargeCdf, 0, 13, LargeInterSymbols) : (InterSmallCdfs, tx * 17, 17, SmallInterSymbols);

    public void Write(int[] coefficients, int plane, int x, int y, int size, int lumaMode = 0, int transform = 1, bool inter = false,
        bool splitLuma = false, bool lossless = false) =>
        Write(coefficients, plane, x, y, new Av1TransformSize(size, size), lumaMode, transform, inter, splitLuma, lossless);

    internal void Write(int[] coefficients, int plane, int x, int y, Av1TransformSize size, int lumaMode = 0,
        int transform = 1, bool inter = false, bool splitLuma = false, bool lossless = false)
    {
        int tx = size.Context;
        int type = plane == 0 ? 0 : 1;
        int x4 = x / 4, y4 = y / 4;
        int stepsX = Math.Min(size.Width / 4, aboveLevel[plane].Length - x4);
        int stepsY = Math.Min(size.Height / 4, leftLevel[plane].Length - y4);
        int context = BlockContext(plane, x4, y4, stepsX, stepsY, splitLuma);
        int[] scan = size.DefaultScan;
        int end = scan.Length;
        while (end > 0 && coefficients[scan[end - 1]] == 0) end--;
        Emit(end == 0 ? 1 : 0, CoefficientTables.TxbSkip, ((qContext * 5 + tx) * 13 + context) * 3, 3);
        if (end > 0)
        {
            if (plane == 0 && inter && !lossless && size.MaxLog <= 3)
            {
                if (!ExpandedInterTransforms || size.MaxLog == 3)
                    Emit(transform, InterTransforms, size.MinLog * 3, 3);
                else
                {
                    var (table, offset, length, symbols) = ExpandedInterDistribution(size.MinLog);
                    Emit(symbols[transform], table, offset, length);
                }
            }
            else if (plane == 0 && !inter && size.MaxLog < 3 && !lossless)
                Emit(transform, CoefficientTables.IntraTx, (size.MinLog * 13 + lumaMode) * 6, 6);
            int point = end == 1 ? 1 : BitOperations.Log2((uint)(end - 1)) + 2;
            int eobSize = size.EobSize;
            int[] eobTable = eobSize switch
            {
                0 => CoefficientTables.Eob16, 1 => RectangularTransformTables.Eob32, 2 => CoefficientTables.Eob64,
                3 => RectangularTransformTables.Eob128, 4 => CoefficientTables.Eob256, 5 => RectangularTransformTables.Eob512,
                _ => CoefficientTables.Eob1024
            };
            int eobLength = eobSize + 6;
            Emit(point - 1, eobTable, (eobSize >= 5 ? qContext * 2 + type : qContext * 4 + type * 2) * eobLength, eobLength);
            if (point >= 3)
            {
                int extraBits = point - 2;
                int extra = end - ((1 << extraBits) + 1);
                Emit(extra >> (extraBits - 1), CoefficientTables.EobExtra, (((qContext * 5 + tx) * 2 + type) * 9 + point - 3) * 3, 3);
                if (extraBits > 1) writer.Literal((uint)(extra & ((1 << (extraBits - 1)) - 1)), extraBits - 1);
            }
            Span<int> decoded = stackalloc int[coefficients.Length];
            decoded.Clear();
            for (int index = end - 1; index >= 0; index--)
            {
                int position = scan[index], level = Math.Abs(coefficients[position]);
                if (index == end - 1)
                {
                    int eobContext = index == 0 ? 0 : index <= coefficients.Length / 8 ? 1 : index <= coefficients.Length / 4 ? 2 : 3;
                    Emit(Math.Min(level, 3) - 1, CoefficientTables.CoeffEob, (((qContext * 5 + tx) * 2 + type) * 4 + eobContext) * 4, 4);
                }
                else
                {
                    int baseContext = BaseContext(decoded, position, size);
                    writer.Write(Math.Min(level, 3), BaseCdf(tx * 2 + type, baseContext));
                }
                if (level >= 3)
                {
                    var brCdf = BrCdf(Math.Min(3, tx) * 2 + type,
                        BrContext(decoded, position, size.CoefficientWidth, size.CoefficientHeight));
                    int remainder = level - 3;
                    for (int repeat = 0; repeat < 4; repeat++)
                    {
                        int value = Math.Min(3, remainder);
                        writer.Write(value, brCdf);
                        remainder -= value;
                        if (value < 3) break;
                    }
                }
                decoded[position] = Math.Min(level, 15);
            }
            for (int index = 0; index < end; index++)
            {
                int value = coefficients[scan[index]], magnitude = Math.Abs(value);
                if (magnitude > 0)
                {
                    int sign = value < 0 ? 1 : 0;
                    if (index == 0)
                    {
                        int neighbors = SignSum(aboveDc[plane], x4, stepsX) + SignSum(leftDc[plane], y4, stepsY);
                        int signContext = neighbors < 0 ? 1 : neighbors > 0 ? 2 : 0;
                        Emit(sign, CoefficientTables.DcSign, ((qContext * 2 + type) * 3 + signContext) * 3, 3);
                    }
                    else writer.Literal((uint)sign, 1);
                }
                if (magnitude > 14)
                {
                    uint golomb = (uint)(magnitude - 14);
                    int bits = BitOperations.Log2(golomb);
                    writer.Literal(0, bits);
                    writer.Literal(golomb, bits + 1);
                }
            }
        }
        UpdateNeighbors(coefficients, scan, end, plane, x4, y4, stepsX, stepsY);
    }

    internal void ClearBlock(int plane, int x, int y, int size) => ClearBlock(plane, x, y, size, size);

    internal void ClearBlock(int plane, int x, int y, int width, int height)
    {
        int x4 = x / 4, y4 = y / 4;
        int columns = Math.Min(width / 4, aboveLevel[plane].Length - x4);
        int rows = Math.Min(height / 4, leftLevel[plane].Length - y4);
        aboveLevel[plane].AsSpan(x4, columns).Clear();
        aboveDc[plane].AsSpan(x4, columns).Clear();
        leftLevel[plane].AsSpan(y4, rows).Clear();
        leftDc[plane].AsSpan(y4, rows).Clear();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int BlockContext(int plane, int x4, int y4, int steps, bool splitLuma) =>
        BlockContext(plane, x4, y4, steps, steps, splitLuma);

    private int BlockContext(int plane, int x4, int y4, int stepsX, int stepsY, bool split)
    {
        if (plane != 0)
            return (split ? 10 : 7) + (Any(aboveLevel[plane], aboveDc[plane], x4, stepsX) ? 1 : 0) +
                (Any(leftLevel[plane], leftDc[plane], y4, stepsY) ? 1 : 0);
        return split ? LumaSplitContext(x4, y4, stepsX, stepsY) : 0;
    }

    private int LumaSplitContext(int x4, int y4, int stepsX, int stepsY)
    {
        int top = 0, left = 0;
        for (int i = 0; i < stepsX; i++) top = Math.Max(top, aboveLevel[0][x4 + i]);
        for (int i = 0; i < stepsY; i++) left = Math.Max(left, leftLevel[0][y4 + i]);
        int max = Math.Max(top, left), min = Math.Min(top, left);
        if (max == 0) return 1;
        if (min == 0) return max > 3 ? 3 : 2;
        if (max <= 3) return 4;
        return min <= 3 ? 5 : 6;
    }

    private void UpdateNeighbors(int[] coefficients, int[] scan, int end, int plane, int x4, int y4, int steps) =>
        UpdateNeighbors(coefficients, scan, end, plane, x4, y4, steps, steps);

    private void UpdateNeighbors(int[] coefficients, int[] scan, int end, int plane, int x4, int y4, int stepsX, int stepsY)
    {
        int level = end == 0 ? 0 : 1;
        if (TrackTransformMagnitudes && plane == 0)
        {
            // The luma skip context only distinguishes zero, one through three, and four or more.
            level = 0;
            for (int i = 0; i < end && level < 4; i++) level += Math.Abs(coefficients[scan[i]]);
            level = Math.Min(level, 4);
        }
        int dc = coefficients[0];
        int category = dc == 0 ? 0 : dc < 0 ? 1 : 2;
        aboveLevel[plane].AsSpan(x4, stepsX).Fill(level);
        aboveDc[plane].AsSpan(x4, stepsX).Fill(category);
        leftLevel[plane].AsSpan(y4, stepsY).Fill(level);
        leftDc[plane].AsSpan(y4, stepsY).Fill(category);
    }

    private void Emit(int symbol, int[] table, int offset, int length) => writer.Write(symbol, Distribution(table, offset, length));

    private AdaptiveCdf Distribution(int[] table, int offset, int length)
    {
        var key = (table, offset);
        if (!probabilities.TryGetValue(key, out AdaptiveCdf? cdf))
        {
            cdf = new(initialCdfs is not null && initialCdfs.Coefficients.TryGetValue(key, out var previous) ?
                previous : table.AsSpan(offset, length - 1).ToArray());
            probabilities.Add(key, cdf);
        }
        return cdf;
    }

    private static int BaseContext(ReadOnlySpan<int> known, int position, Av1TransformSize size)
    {
        int width = size.CoefficientWidth, height = size.CoefficientHeight;
        int y = position / width, x = position % width;
        if (position == 0) return 0;
        int magnitude = 0;
        if (x + 1 < width) magnitude += Math.Min(known[position + 1], 3);
        if (y + 1 < height) magnitude += Math.Min(known[position + width], 3);
        if (x + 1 < width && y + 1 < height) magnitude += Math.Min(known[position + width + 1], 3);
        if (x + 2 < width) magnitude += Math.Min(known[position + 2], 3);
        if (y + 2 < height) magnitude += Math.Min(known[position + width * 2], 3);
        return Math.Min((magnitude + 1) >> 1, 4) + CoefficientTables.BaseContext[size.Index * 25 + Math.Min(y, 4) * 5 + Math.Min(x, 4)];
    }

    private static int BrContext(ReadOnlySpan<int> known, int position, int size) => BrContext(known, position, size, size);

    private static int BrContext(ReadOnlySpan<int> known, int position, int width, int height)
    {
        int y = position / width, x = position % width;
        int magnitude = 0;
        if (x + 1 < width) magnitude += Math.Min(known[position + 1], 15);
        if (y + 1 < height) magnitude += Math.Min(known[position + width], 15);
        if (x + 1 < width && y + 1 < height) magnitude += Math.Min(known[position + width + 1], 15);
        return Math.Min((magnitude + 1) >> 1, 6) + (position == 0 ? 0 : x < 2 && y < 2 ? 7 : 14);
    }

    private static bool Any(int[] levels, int[] dc, int offset, int steps)
    {
        for (int i = 0; i < steps; i++) if ((levels[offset + i] | dc[offset + i]) != 0) return true;
        return false;
    }

    private static int SignSum(int[] values, int offset, int steps)
    {
        int sum = 0;
        for (int i = 0; i < steps; i++) sum += values[offset + i] == 1 ? -1 : values[offset + i] == 2 ? 1 : 0;
        return sum;
    }
}
