using System.Numerics;

namespace AV1Sharp;

internal sealed partial class ResidualTile
{
    private readonly SymbolWriter writer = new();
    private readonly AdaptiveCdf[][] partitions = ProbabilityTables.Partition.Select(tables => tables.Select(values => new AdaptiveCdf(values)).ToArray()).ToArray();
    private readonly AdaptiveCdf skip = new([31671, 32768]);
    private readonly AdaptiveCdf[] lumaModes = Enumerable.Range(0, 25).Select(index => new AdaptiveCdf(CoefficientTables.LumaModes.AsSpan(index * 14, 13).ToArray())).ToArray();
    private readonly AdaptiveCdf[] chromaModes = Enumerable.Range(0, 13).Select(index => new AdaptiveCdf(CoefficientTables.ChromaModes.AsSpan(index * 15, 14).ToArray())).ToArray();
    private readonly AdaptiveCdf[] angleDeltas = Enumerable.Range(0, 8).Select(index => new AdaptiveCdf(CoefficientTables.AngleDelta.AsSpan(index * 8, 7).ToArray())).ToArray();
    private readonly AdaptiveCdf cflSigns = new(CoefficientTables.CflSigns.AsSpan(0, 8).ToArray());
    private readonly AdaptiveCdf[] cflAlpha = Enumerable.Range(0, 6).Select(index => new AdaptiveCdf(CoefficientTables.CflAlpha.AsSpan(index * 17, 16).ToArray())).ToArray();
    private readonly CoefficientWriter coefficients;
    private readonly int width;
    private readonly int height;
    private int quantizer;
    private int chromaQuantizer;
    private readonly int baseQuantizer;
    private readonly int chromaQuantizerDelta;
    private readonly int vChromaQuantizerDelta;
    private readonly int lumaDcQuantizerDelta;
    private readonly int adaptiveQuantization;
    private readonly AdaptiveCdf[] segmentCdfs = Enumerable.Range(0, 3).Select(index => new AdaptiveCdf(CoefficientTables.SegmentId.AsSpan(index * 9, 8).ToArray())).ToArray();
    private readonly int[,] segmentIds;
    private readonly double averageContrast;
    private readonly bool subsampled;
    private readonly bool subsampledY;
    private readonly bool enableAlternativeTransforms;
    private readonly bool enableCoefficientOptimization;
    private readonly bool enableAdaptiveRateEstimation;
    private readonly bool extendedSearch;
    private readonly bool fastSearch;
    private const int Grain = 2, Normal = 3, HighContrast = 4;
    private const int LumaModeCount = 13;
    private readonly int[,]? activity;
    private readonly int[][]? fastPredictions;
    private readonly double chromaRateScale;
    private readonly bool enableAngleRefinement;
    private readonly double rateDistortionStrength;
    private readonly int[] strides;
    private readonly int[] heights;
    private readonly int[][] source;
    private int[][] reconstructed;
    private readonly int[,] blockSizes;
    private readonly int[,] modes;
    private readonly VideoDecodeBuffers? videoBuffers;

    public ResidualTile(byte[]? rgb, int width, int height, AvifEncoderOptions options, bool decodeVideo = false,
        ReadOnlySpan<byte> planarIntra = default, VideoDecodeBuffers? videoBuffers = null, bool? chromaSubsamplingY = null)
    {
        this.width = width;
        this.height = height;
        this.videoBuffers = videoBuffers;
        quantizer = options.Quantizer;
        baseQuantizer = quantizer;
        chromaQuantizerDelta = options.ChromaQuantizerDelta;
        vChromaQuantizerDelta = options.VChromaQuantizerDelta ?? chromaQuantizerDelta;
        lumaDcQuantizerDelta = options.LumaDcQuantizerDelta;
        adaptiveQuantization = options.AdaptiveQuantization;
        chromaQuantizer = Math.Clamp(quantizer + chromaQuantizerDelta, 0, 255);
        subsampled = options.ChromaSubsampling;
        subsampledY = chromaSubsamplingY ?? subsampled;
        enableAlternativeTransforms = options.EnableAlternativeTransforms;
        enableCoefficientOptimization = options.EnableCoefficientOptimization;
        enableAdaptiveRateEstimation = options.EnableAdaptiveRateEstimation;
        extendedSearch = options.ExtendedSearch;
        fastSearch = options.FastSearch && !extendedSearch;
        chromaRateScale = options.ChromaRateScale;
        enableAngleRefinement = options.EnableAngleRefinement;
        rateDistortionStrength = options.RateDistortionStrength;
        int paddedWidth = (width + 7) / 8 * 8, paddedHeight = (height + 7) / 8 * 8;
        int divisor = subsampled ? 2 : 1;
        strides = [paddedWidth, paddedWidth / divisor, paddedWidth / divisor];
        int divisorY = subsampledY ? 2 : 1;
        heights = [paddedHeight, paddedHeight / divisorY, paddedHeight / divisorY];
        source = rgb is null && planarIntra.IsEmpty ? [] :
            Enumerable.Range(0, 3).Select(plane => new int[strides[plane] * heights[plane]]).ToArray();
        reconstructed = decodeVideo ? [] : Enumerable.Range(0, 3).Select(plane => new int[strides[plane] * heights[plane]]).ToArray();
        coefficients = new(writer, quantizer, strides, heights);
        blockSizes = videoBuffers?.BlockSizes ?? new int[paddedHeight / 8, paddedWidth / 8];
        modes = videoBuffers?.Modes ?? new int[paddedHeight / 8, paddedWidth / 8];
        segmentIds = videoBuffers?.Segments ?? new int[paddedHeight / 8, paddedWidth / 8];
        if (source.Length == 0) return;
        if (!planarIntra.IsEmpty)
        {
            foreach (int[] plane in source)
            {
                for (int i = 0; i < plane.Length; i++) plane[i] = planarIntra[i];
                planarIntra = planarIntra[plane.Length..];
            }
        }
        else
            ConvertRgb(rgb!, divisor, paddedWidth, paddedHeight);
        if (fastSearch)
        {
            activity = new int[paddedHeight / 8, paddedWidth / 8];
            fastPredictions = new int[3 * LumaModeCount][];
            for (int y = 0; y < paddedHeight; y += 8)
                for (int x = 0; x < paddedWidth; x += 8) activity[y / 8, x / 8] = Classify(x, y);
            return;
        }
        double logContrast = 0; int blocks = 0;
        for (int y = 0; y < paddedHeight; y += 8)
            for (int x = 0; x < paddedWidth; x += 8) { logContrast += Math.Log(Contrast(x, y, 8) + 4); blocks++; }
        averageContrast = Math.Exp(logContrast / blocks);
    }

    private void ConvertRgb(byte[] rgb, int divisor, int paddedWidth, int paddedHeight)
    {
        for (int plane = 0; plane < 3; plane++)
            for (int y = 0; y < heights[plane]; y++)
                for (int x = 0; x < strides[plane]; x++)
                {
                    double sum = 0;
                    int scale = plane == 0 ? 1 : divisor;
                    for (int dy = 0; dy < scale; dy++)
                        for (int dx = 0; dx < scale; dx++)
                        {
                            int at = (Math.Min(y * scale + dy, height - 1) * width + Math.Min(x * scale + dx, width - 1)) * 3;
                            int red = rgb[at], green = rgb[at + 1], blue = rgb[at + 2];
                            double luma = .299 * red + .587 * green + .114 * blue;
                            sum += plane == 0 ? luma : plane == 1 ? 128 + (blue - luma) / 1.772 : 128 + (red - luma) / 1.402;
                        }
                    source[plane][y * strides[plane] + x] = Math.Clamp((int)Math.Round(sum / (scale * scale)), 0, 255);
                }
    }

    private double Contrast(int x, int y, int size)
    {
        double sum = 0, square = 0;
        for (int row = y; row < y + size; row++)
            for (int column = x; column < x + size; column++) { int value = source[0][row * strides[0] + column]; sum += value; square += value * value; }
        return Math.Sqrt(Math.Max(0, square / (size * size) - Math.Pow(sum / (size * size), 2)));
    }

    private int Segment(int x, int y, int size)
    {
        if (adaptiveQuantization == 0) return 3;
        if (activity == null)
            return Math.Clamp(3 + (int)Math.Round(Math.Log2((Contrast(x, y, size) + 4) / averageContrast)), 0, 7);
        if (size != 32) return activity[y / 8, x / 8];

        // Large blocks cover low contrast areas. Protect grain if it spans at least a quarter of the block.
        int textured = 0;
        for (int j = 0; j < 4; j++)
            for (int i = 0; i < 4; i++)
                if (activity[y / 8 + j, x / 8 + i] == Grain) textured++;
        return textured >= 4 ? Grain : Normal;
    }

    private void SelectQuantizer(int x, int y, int size)
    {
        quantizer = Math.Clamp(baseQuantizer + (Segment(x, y, size) - 3) * adaptiveQuantization, 1, 255);
        chromaQuantizer = Math.Clamp(quantizer + chromaQuantizerDelta, 0, 255);
    }

    public byte[] Encode(out byte[] planarReconstruction)
    {
        EncodeIntraTile();
        planarReconstruction = Planes();
        return writer.Finish();
    }

    private void EncodeIntraTile()
    {
        for (int y = 0; y < height; y += 64)
            for (int x = 0; x < width; x += 64)
                Partition(x / 8, y / 8, 8);
    }

    private byte[] Planes()
    {
        int scale = subsampled ? 2 : 1;
        int chromaWidth = (width + scale - 1) / scale, chromaHeight = (height + scale - 1) / scale;
        var planar = new byte[width * height + 2 * chromaWidth * chromaHeight];
        WritePlanes(planar);
        return planar;
    }

    private void WritePlanes(Span<byte> planar, int bitDepth = 8)
    {
        int at = 0;
        for (int plane = 0; plane < reconstructed.Length; plane++)
        {
            int divisor = plane == 0 || !subsampled ? 1 : 2;
            int divisorY = plane == 0 || !subsampledY ? 1 : 2;
            int planeWidth = (width + divisor - 1) / divisor, planeHeight = (height + divisorY - 1) / divisorY;
            for (int y = 0; y < planeHeight; y++)
                for (int x = 0; x < planeWidth; x++)
                {
                    int sample = reconstructed[plane][y * strides[plane] + x];
                    planar[at++] = (byte)sample;
                    if (bitDepth > 8) planar[at++] = (byte)(sample >> 8);
                }
        }
    }

    private void Partition(int x, int y, int size)
    {
        int columns = (width + 7) / 8, rows = (height + 7) / 8;
        if (x >= columns || y >= rows) return;
        bool hasRows = y * 2 + size < rows * 2, hasColumns = x * 2 + size < columns * 2;
        int table = BitOperations.Log2((uint)size);
        int context = (x > 0 && blockSizes[y, x - 1] < size ? 2 : 0) + (y > 0 && blockSizes[y - 1, x] < size ? 1 : 0);
        AdaptiveCdf cdf = partitions[table][context];
        if (x + size <= columns && y + size <= rows) SelectQuantizer(x * 8, y * 8, size * 8);
        Choice? largeChoice = null;
        bool leaf = size == 1 || size is 2 or 4 && x + size <= columns && y + size <= rows &&
            (fastSearch ? QuickPartition(x * 8, y * 8, size * 8) : PreferLargeBlock(x * 8, y * 8, size * 8, out largeChoice));
        if (hasRows && hasColumns) writer.Write(leaf ? 0 : 3, cdf);
        else if (hasRows || hasColumns)
        {
            int[] symbols = hasColumns ? [2, 3, 4, 6, 7, 9] : [1, 3, 4, 5, 6, 8];
            int weight = symbols.Sum(symbol => cdf.Values[symbol] - cdf.Values[symbol - 1]);
            writer.Write(1, [32768 - weight, 32768]);
        }
        if (leaf)
        {
            Block(x * 8, y * 8, size * 8, largeChoice);
            for (int row = y; row < Math.Min(y + size, rows); row++)
                for (int column = x; column < Math.Min(x + size, columns); column++) blockSizes[row, column] = size;
        }
        else
        {
            int half = size / 2;
            Partition(x, y, half);
            Partition(x + half, y, half);
            Partition(x, y + half, half);
            Partition(x + half, y + half, half);
        }
    }

    private (int Prediction, int Context) SegmentContext(int sx, int sy)
    {
        int above = sy > 0 ? segmentIds[sy - 1, sx] : -1, left = sx > 0 ? segmentIds[sy, sx - 1] : -1;
        int corner = sx > 0 && sy > 0 ? segmentIds[sy - 1, sx - 1] : -1;
        return SegmentContext(left, above, corner);
    }

    private static (int Prediction, int Context) SegmentContext(int left, int above, int corner)
    {
        int prediction = above < 0 ? left < 0 ? 0 : left : left < 0 ? above : corner == above ? above : left;
        int ctx = corner < 0 ? 0 : corner == above && corner == left ? 2 : corner == above || corner == left || above == left ? 1 : 0;
        return (prediction, ctx);
    }

    private void Block(int x, int y, int blockSize, Choice? prepared = null)
    {
        SelectQuantizer(x, y, blockSize);
        writer.Write(0, skip);
        if (adaptiveQuantization > 0)
        {
            int sx = x / 8, sy = y / 8;
            var (prediction, ctx) = SegmentContext(sx, sy);
            int segment = Segment(x, y, blockSize), symbol = 0;
            while (Deinterleave(symbol, prediction) != segment) symbol++;
            writer.Write(symbol, segmentCdfs[ctx]);
            for (int row = sy; row < sy + blockSize / 8; row++)
                for (int column = sx; column < sx + blockSize / 8; column++) segmentIds[row, column] = segment;
        }
        Choice selected = prepared ?? ChooseLuma(x, y, blockSize);
        int topMode = y > 0 ? modes[y / 8 - 1, x / 8] : 0;
        int leftMode = x > 0 ? modes[y / 8, x / 8 - 1] : 0;
        int topContext = ModeContext(topMode), leftContext = ModeContext(leftMode);
        writer.Write(selected.Mode, lumaModes[topContext * 5 + leftContext]);
        if (selected.Mode is >= 1 and <= 8) writer.Write(selected.AngleDelta + 3, angleDeltas[selected.Mode - 1]);
        int[] lumaResidual = ResidualTransform.Reconstruct(selected.Quantized, blockSize, quantizer, selected.Transform, lumaDcQuantizerDelta);
        for (int row = 0; row < blockSize; row++)
            for (int column = 0; column < blockSize; column++) reconstructed[0][(y + row) * strides[0] + x + column] = Math.Clamp(selected.Prediction[row * blockSize + column] + lumaResidual[row * blockSize + column], 0, 255);
        ChromaChoice[] chroma = ChooseChroma(x, y, blockSize, selected.Mode);
        bool useCfl = chroma.Any(choice => choice.Alpha != 0);
        int chromaMode = useCfl ? 13 : chroma[0].Mode;
        writer.Write(chromaMode, chromaModes[selected.Mode]);
        if (chromaMode is >= 1 and <= 8) writer.Write(3, angleDeltas[chromaMode - 1]);
        if (useCfl)
        {
            int signU = chroma[0].Alpha < 0 ? 1 : chroma[0].Alpha > 0 ? 2 : 0;
            int signV = chroma[1].Alpha < 0 ? 1 : chroma[1].Alpha > 0 ? 2 : 0;
            writer.Write(signU * 3 + signV - 1, cflSigns);
            if (signU != 0) writer.Write(Math.Abs(chroma[0].Alpha) - 1, cflAlpha[(signU - 1) * 3 + signV]);
            if (signV != 0) writer.Write(Math.Abs(chroma[1].Alpha) - 1, cflAlpha[(signV - 1) * 3 + signU]);
        }
        for (int row = y / 8; row < (y + blockSize) / 8; row++)
            for (int column = x / 8; column < (x + blockSize) / 8; column++) modes[row, column] = selected.Mode;
        for (int plane = 0; plane < 3; plane++)
        {
            int divisor = plane == 0 || !subsampled ? 1 : 2;
            int size = blockSize / divisor;
            int px = x / divisor, py = y / divisor, stride = strides[plane];
            int[] prediction = plane == 0 ? selected.Prediction : chroma[plane - 1].Prediction;
            int[] quantized = plane == 0 ? selected.Quantized : chroma[plane - 1].Quantized;
            int transform = plane == 0 ? selected.Transform : chroma[plane - 1].Transform;
            coefficients.Write(quantized, plane, px, py, size, selected.Mode, transform);
            if (plane == 0) continue; // Luma was reconstructed before chroma prediction.
            int planeQuantizer = plane == 1 ? chromaQuantizer : Math.Clamp(quantizer + vChromaQuantizerDelta, 0, 255);
            int[] reconstructedResidual = ResidualTransform.Reconstruct(quantized, size, planeQuantizer, transform);
            for (int row = 0; row < size; row++)
                for (int column = 0; column < size; column++) reconstructed[plane][(py + row) * stride + px + column] = Math.Clamp(prediction[row * size + column] + reconstructedResidual[row * size + column], 0, 255);
        }
    }

    private int[] LumaAc(int x, int y, int size, int divisor)
        => LumaAc(x, y, size, size, divisor, divisor);

    private int[] LumaAc(int x, int y, int width, int height, int divisor, int divisorY, (int Right, int Bottom)? decodedBounds = null)
    {
        int[] luma = new int[width * height]; int sum = 0;
        for (int row = 0; row < height; row++)
            for (int column = 0; column < width; column++)
            {
                int value = 0;
                int firstX = Math.Min(x + column * divisor, (decodedBounds?.Right ?? strides[0]) - divisor);
                int firstY = Math.Min(y + row * divisorY, (decodedBounds?.Bottom ?? heights[0]) - divisorY);
                for (int dy = 0; dy < divisorY; dy++)
                    for (int dx = 0; dx < divisor; dx++)
                    {
                        int px = firstX + dx, py = firstY + dy;
                        value += px < strides[0] && py < heights[0] ? reconstructed[0][py * strides[0] + px] :
                            decodedLumaEdge!.Get(px, py);
                    }
                value *= 8 / (divisor * divisorY); luma[row * width + column] = value; sum += value;
            }
        int mean = (sum + luma.Length / 2) / luma.Length;
        for (int i = 0; i < luma.Length; i++) luma[i] -= mean;
        return luma;
    }

    private ChromaChoice[] ChooseChroma(int x, int y, int blockSize, int lumaMode)
    {
        int divisor = subsampled ? 2 : 1, size = blockSize / divisor;
        int px = x / divisor, py = y / divisor;
        int[] luma = LumaAc(x, y, size, divisor);
        var choices = new ChromaChoice[2]; var defaults = new ChromaChoice[2];
        var alphaChoices = new List<ChromaChoice>[] { [], [] };
        double lambda = Math.Pow(CoefficientTables.AcQuant[chromaQuantizer] / 8d, 2) * rateDistortionStrength * chromaRateScale;
        for (int plane = 1; plane < 3; plane++)
        {
            int planeQuantizer = plane == 1 ? chromaQuantizer : Math.Clamp(quantizer + vChromaQuantizerDelta, 0, 255);
            int[] dc = Predict(plane, px, py, size, 0);
            double covariance = 0, variance = 0;
            for (int row = 0; row < size; row++)
                for (int column = 0; column < size; column++)
                {
                    int at = row * size + column;
                    covariance += (source[plane][(py + row) * strides[plane] + px + column] - dc[at]) * luma[at];
                    variance += (double)luma[at] * luma[at];
                }
            int estimate = variance == 0 ? 0 : Math.Clamp((int)Math.Round(64 * covariance / variance), -16, 16);
            ChromaChoice? best = null;
            int[] slopes = fastSearch ? [0, estimate] : [0, estimate, Math.Clamp(estimate - 1, -16, 16), Math.Clamp(estimate + 1, -16, 16)];
            foreach (int alpha in slopes.Distinct())
            {
                var prediction = new int[dc.Length]; var residual = new int[dc.Length];
                for (int row = 0; row < size; row++)
                    for (int column = 0; column < size; column++)
                    {
                        int at = row * size + column, product = alpha * luma[at];
                        int adjustment = Math.Sign(product) * ((Math.Abs(product) + 32) >> 6);
                        prediction[at] = Math.Clamp(dc[at] + adjustment, 0, 255);
                        residual[at] = source[plane][(py + row) * strides[plane] + px + column] - prediction[at];
                    }
                int[] quantized = ResidualTransform.Quantize(residual, size, planeQuantizer, out double[] targets);
                CoefficientWriter.RateModel model = coefficients.Model(plane, px, py, size, adaptRates: enableAdaptiveRateEstimation);
                if (enableCoefficientOptimization) model.Optimize(quantized, targets, planeQuantizer, lambda);
                int[] restored = ResidualTransform.Reconstruct(quantized, size, planeQuantizer);
                double cost = 0, rate = alpha == 0 ? 1 : 5;
                for (int i = 0; i < residual.Length; i++)
                {
                    double error = residual[i] - restored[i]; cost += error * error;
                    if (!enableCoefficientOptimization && quantized[i] != 0) rate += 2 + 2 * Math.Log2(1 + Math.Abs(quantized[i]));
                }
                cost += lambda * (enableCoefficientOptimization ? model.Rate(quantized) + (enableAdaptiveRateEstimation ? 0 : alpha == 0 ? 1 : 5) : rate);
                var candidate = new ChromaChoice(alpha, prediction, quantized, cost);
                alphaChoices[plane - 1].Add(candidate);
                if (alpha == 0) defaults[plane - 1] = candidate;
                if (best is null || cost < best.Cost) best = candidate;
            }
            choices[plane - 1] = best!;
        }
        ChromaChoice[] selected = choices.Sum(choice => choice.Cost) + lambda * 4 < defaults.Sum(choice => choice.Cost) ? choices : defaults;
        double selectedCost = selected.Sum(choice => choice.Cost) + lambda * (selected.Any(choice => choice.Alpha != 0) ? 4 : 0);
        double SignalCost(ChromaChoice[] pair)
        {
            if (pair.All(choice => choice.Alpha == 0))
            {
                int mode = pair[0].Mode;
                return ProbabilityCost(chromaModes[lumaMode], mode) + (mode is >= 1 and <= 8 ? ProbabilityCost(angleDeltas[mode - 1], 3) : 0);
            }
            int signU = Math.Sign(pair[0].Alpha) < 0 ? 1 : pair[0].Alpha > 0 ? 2 : 0;
            int signV = Math.Sign(pair[1].Alpha) < 0 ? 1 : pair[1].Alpha > 0 ? 2 : 0;
            double cost = ProbabilityCost(chromaModes[lumaMode], 13) + ProbabilityCost(cflSigns, signU * 3 + signV - 1);
            if (signU != 0) cost += ProbabilityCost(cflAlpha[(signU - 1) * 3 + signV], Math.Abs(pair[0].Alpha) - 1);
            if (signV != 0) cost += ProbabilityCost(cflAlpha[(signV - 1) * 3 + signU], Math.Abs(pair[1].Alpha) - 1);
            return cost;
        }
        if (enableAdaptiveRateEstimation)
        {
            selectedCost = double.PositiveInfinity;
            foreach (ChromaChoice u in alphaChoices[0])
                foreach (ChromaChoice v in alphaChoices[1])
                {
                    ChromaChoice[] pair = [u, v];
                    double cost = u.Cost + v.Cost + lambda * SignalCost(pair);
                    if (cost < selectedCost) { selected = pair; selectedCost = cost; }
                }
        }

        for (int mode = 1; mode < 13; mode++)
        {
            if (fastSearch && mode != lumaMode && mode != 9) continue;
            if (mode == 1 && py == 0 || mode == 2 && px == 0 || mode >= 3 && (px == 0 || py == 0)) continue;
            var pair = new ChromaChoice[2];
            for (int plane = 1; plane < 3; plane++)
            {
                int planeQuantizer = plane == 1 ? chromaQuantizer : Math.Clamp(quantizer + vChromaQuantizerDelta, 0, 255);
                int[] prediction = Predict(plane, px, py, size, mode), residual = new int[size * size];
                for (int row = 0; row < size; row++)
                    for (int column = 0; column < size; column++) residual[row * size + column] = source[plane][(py + row) * strides[plane] + px + column] - prediction[row * size + column];
                int transform = size == 32 ? 1 : mode switch { 1 or 5 or 8 or 10 => 3, 2 or 6 or 7 or 11 => 4, 4 or 9 or 12 => 2, _ => 1 };
                int[] quantized = ResidualTransform.Quantize(residual, size, planeQuantizer, out double[] targets, transform);
                CoefficientWriter.RateModel model = coefficients.Model(plane, px, py, size, adaptRates: enableAdaptiveRateEstimation);
                if (enableCoefficientOptimization) model.Optimize(quantized, targets, planeQuantizer, lambda);
                int[] restored = ResidualTransform.Reconstruct(quantized, size, planeQuantizer, transform);
                double cost = 0;
                for (int i = 0; i < residual.Length; i++) cost += Math.Pow(residual[i] - restored[i], 2);
                cost += lambda * model.Rate(quantized);
                pair[plane - 1] = new(0, prediction, quantized, cost, mode, transform);
            }
            double pairCost = pair.Sum(choice => choice.Cost) + lambda * (enableAdaptiveRateEstimation ? SignalCost(pair) : 4);
            if (pairCost < selectedCost) { selected = pair; selectedCost = pairCost; }
        }
        return selected;
    }

    private Choice ChooseLuma(int x, int y, int size)
    {
        Choice? best = null;
        var candidates = new List<Choice>();
        int topMode = y > 0 ? modes[y / 8 - 1, x / 8] : 0, leftMode = x > 0 ? modes[y / 8, x / 8 - 1] : 0;
        AdaptiveCdf modeCdf = lumaModes[ModeContext(topMode) * 5 + ModeContext(leftMode)];
        double SignalCost(int mode, int delta = 0) => enableAdaptiveRateEstimation ? ProbabilityCost(modeCdf, mode) + (mode is >= 1 and <= 8 ? ProbabilityCost(angleDeltas[mode - 1], delta + 3) : 0) : mode == 0 ? 1 : delta == 0 ? 4 : 6;
        double lambda = Math.Pow(CoefficientTables.AcQuant[quantizer] / 8d, 2) * rateDistortionStrength;
        Choice InitialChoice(int mode, int delta)
        {
            int[] prediction = Predict(0, x, y, size, mode, delta);
            if (fastSearch)
            {
                // A 2x2 Hadamard transform discounts the mean offset, which costs only a DC correction.
                int score = 0;
                for (int row = 0; row < size; row += 2)
                    for (int col = 0; col < size; col += 2)
                    {
                        int offset = (y + row) * strides[0] + x + col, i = row * size + col;
                        int a = source[0][offset] - prediction[i];
                        int b = source[0][offset + 1] - prediction[i + 1];
                        int c = source[0][offset + strides[0]] - prediction[i + size];
                        int d = source[0][offset + strides[0] + 1] - prediction[i + size + 1];
                        score += (Math.Abs(a + b + c + d) >> 3) + Math.Abs(a - b + c - d) + Math.Abs(a + b - c - d) + Math.Abs(a - b - c + d);
                    }
                return new Choice(mode, prediction, [], score + 4 * SignalCost(mode, delta), AngleDelta: delta);
            }
            var residual = new int[size * size];
            for (int row = 0; row < size; row++)
                for (int column = 0; column < size; column++) residual[row * size + column] = source[0][(y + row) * strides[0] + x + column] - prediction[row * size + column];
            int[] quantized = ResidualTransform.Quantize(residual, size, quantizer, dcDelta: lumaDcQuantizerDelta);
            int[] restored = ResidualTransform.Reconstruct(quantized, size, quantizer, dcDelta: lumaDcQuantizerDelta);
            double distortion = 0, rate = mode == 0 ? 1 : 4;
            for (int i = 0; i < residual.Length; i++)
            {
                double error = residual[i] - restored[i]; distortion += error * error;
                if (!enableCoefficientOptimization && quantized[i] != 0) rate += 2 + 2 * Math.Log2(1 + Math.Abs(quantized[i]));
            }
            double cost = distortion + lambda * (enableCoefficientOptimization ? coefficients.Model(0, x, y, size, mode, adaptRates: enableAdaptiveRateEstimation).Rate(quantized) + SignalCost(mode, delta) : rate);
            return new Choice(mode, prediction, quantized, cost, AngleDelta: delta);
        }
        foreach (int mode in Enumerable.Range(0, 13))
        {
            if (mode == 1 && y == 0 || mode == 2 && x == 0 || mode >= 3 && (x == 0 || y == 0)) continue;
            Choice candidate = InitialChoice(mode, 0);
            candidates.Add(candidate);
            if (best is null || candidate.Cost < best.Cost) best = candidate;
        }
        if (enableAngleRefinement && x > 0 && y > 0)
            foreach (Choice direction in candidates.Where(choice => choice.Mode is >= 1 and <= 8).OrderBy(choice => choice.Cost).Take(extendedSearch ? 8 : 2).ToArray())
                foreach (int delta in new[] { -3, -2, -1, 1, 2, 3 })
                {
                    Choice candidate = InitialChoice(direction.Mode, delta);
                    candidates.Add(candidate);
                    if (best is null || candidate.Cost < best.Cost) best = candidate;
                }
        Choice Evaluate(Choice choice)
        {
            var residual = new int[size * size];
            for (int row = 0; row < size; row++)
                for (int column = 0; column < size; column++) residual[row * size + column] = source[0][(y + row) * strides[0] + x + column] - choice.Prediction[row * size + column];
            int[] quantized = ResidualTransform.Quantize(residual, size, quantizer, out double[] targets, choice.Transform, lumaDcQuantizerDelta);
            CoefficientWriter.RateModel model = coefficients.Model(0, x, y, size, choice.Mode, choice.Transform, enableAdaptiveRateEstimation);
            if (enableCoefficientOptimization) model.Optimize(quantized, targets, quantizer, lambda, lumaDcQuantizerDelta);
            int[] restored = ResidualTransform.Reconstruct(quantized, size, quantizer, choice.Transform, lumaDcQuantizerDelta);
            double distortion = 0;
            for (int i = 0; i < residual.Length; i++) distortion += Math.Pow(residual[i] - restored[i], 2);
            return choice with { Quantized = quantized, Cost = distortion + lambda * (model.Rate(quantized) + SignalCost(choice.Mode, choice.AngleDelta)) };
        }
        if (fastSearch || enableCoefficientOptimization || enableAlternativeTransforms)
        {
            Choice[] finalists = candidates.OrderBy(choice => choice.Cost).Take(extendedSearch ? 6 : fastSearch ? 2 : 3).ToArray();
            best = null;
            foreach (Choice finalist in finalists)
            {
                foreach (int transform in size < 32 && enableAlternativeTransforms ? new[] { 1, 0, 2, 3, 4 } : new[] { 1 })
                {
                    Choice candidate = Evaluate(finalist with { Transform = transform });
                    if (best is null || candidate.Cost < best.Cost) best = candidate;
                }
            }
        }
        return best!;
    }

    private int Classify(int x, int y)
    {
        double contrast = Contrast(x, y, 8);
        if (contrast < 1.5) return Normal;
        if (contrast > 22) return HighContrast;
        int detail = 0;
        int stride = strides[0];
        int[] pixels = source[0];
        for (int row = y + 1; row < y + 7; row++)
            for (int col = x + 1; col < x + 7; col++)
            {
                int i = row * stride + col;
                int high = 4 * pixels[i] - pixels[i - 1] - pixels[i + 1] - pixels[i - stride] - pixels[i + stride];
                detail += high * high;
            }
        // Compare mean squared Laplacian over the 36 interior pixels to twice the block variance.
        return detail > 36 * 2 * contrast * contrast ? Grain : Normal;
    }

    private bool QuickPartition(int x, int y, int size)
    {
        if (size == 32) return Contrast(x, y, 32) < 5;
        // Split a mixed 16x16 block so each quadrant can use its own quantizer.
        int row = y / 8, col = x / 8;
        int first = activity![row, col];
        return first == activity[row + 1, col] && first == activity[row, col + 1] && first == activity[row + 1, col + 1];
    }

    private bool PreferLargeBlock(int x, int y, int size, out Choice large)
    {
        large = ChooseLuma(x, y, size);
        int half = size / 2;
        var saved = new int[size * size];
        for (int row = 0; row < size; row++)
            reconstructed[0].AsSpan((y + row) * strides[0] + x, size).CopyTo(saved.AsSpan(row * size));
        double lambda = Math.Pow(CoefficientTables.AcQuant[quantizer] / 8d, 2) * rateDistortionStrength;
        double small = 0;
        foreach ((int dx, int dy) in new[] { (0, 0), (half, 0), (0, half), (half, half) })
        {
            Choice choice = ChooseLuma(x + dx, y + dy, half);
            small += choice.Cost;
            // Each remaining child has nonnegative cost. The final child has no dependent predictions.
            if (large.Cost < small + lambda * 8 || (dx == half && dy == half)) break;
            int[] residual = ResidualTransform.Reconstruct(choice.Quantized, half, quantizer, choice.Transform, lumaDcQuantizerDelta);
            for (int row = 0; row < half; row++)
                for (int column = 0; column < half; column++) reconstructed[0][(y + dy + row) * strides[0] + x + dx + column] = Math.Clamp(choice.Prediction[row * half + column] + residual[row * half + column], 0, 255);
        }
        for (int row = 0; row < size; row++)
            saved.AsSpan(row * size, size).CopyTo(reconstructed[0].AsSpan((y + row) * strides[0] + x, size));
        return large.Cost < small + lambda * 8;
    }

    private int[] Predict(int plane, int x, int y, int size, int mode, int angleDelta = 0, int[]? buffer = null,
        (int X, int Y, int Size) bounds = default)
    {
        int stride = strides[plane];
        int planeScale = plane == 0 || !subsampled ? 1 : 2;
        int maxX = strides[plane] - 1, maxY = heights[plane] - 1;
        Span<int> top = stackalloc int[size * 2];
        Span<int> left = stackalloc int[size * 2];
        int sum = 0, count = 0;
        for (int i = 0; i < size; i++)
        {
            top[i] = y > 0 ? reconstructed[plane][(y - 1) * stride + Math.Min(maxX, x + i)] : 127;
            left[i] = x > 0 ? reconstructed[plane][Math.Min(maxY, y + i) * stride + x - 1] : 129;
            if (y > 0) { sum += top[i]; count++; }
            if (x > 0) { sum += left[i]; count++; }
        }
        int dc = count == 0 ? 128 : (sum + count / 2) / count;
        // Luma candidates stay live until the block is emitted. Each base mode needs its own buffer.
        int[] prediction = buffer ?? (fastPredictions != null && plane == 0 && angleDelta == 0
            ? fastPredictions[(BitOperations.Log2((uint)size) - 3) * LumaModeCount + mode] ??= new int[size * size]
            : new int[size * size]);
        if (mode == 0)
        {
            Array.Fill(prediction, dc);
            return prediction;
        }
        bool useAvailableNeighbor = intraHeader is not null;
        if (useAvailableNeighbor)
        {
            if (x == 0 && y > 0) left[..size].Fill(top[0]);
            if (y == 0 && x > 0) top[..size].Fill(left[0]);
        }
        var (aboveRight, belowLeft) = IntraExtensionEdges(plane, x, y, size, size, planeScale, planeScale,
            (bounds.X, bounds.Y, bounds.Size, bounds.Size));
        for (int i = size; i < size * 2; i++)
        {
            top[i] = y > 0 ? reconstructed[plane][(y - 1) * stride + Math.Min(maxX, x + (aboveRight ? i : size - 1))] : top[size - 1];
            left[i] = x > 0 ? reconstructed[plane][Math.Min(maxY, y + (belowLeft ? i : size - 1)) * stride + x - 1] : left[size - 1];
        }
        int corner = x > 0 && y > 0 ? reconstructed[plane][(y - 1) * stride + x - 1] :
            useAvailableNeighbor && y > 0 ? top[0] : useAvailableNeighbor && x > 0 ? left[0] : 128;
        int[] weights = size == 4 ? CoefficientTables.Smooth4 : size == 8 ? CoefficientTables.Smooth8 : size == 16 ? CoefficientTables.Smooth16 : CoefficientTables.Smooth32;
        for (int row = 0; row < size; row++)
            for (int column = 0; column < size; column++)
            {
                int value = dc;
                if (mode == 1 && angleDelta == 0) value = top[column];
                else if (mode == 2 && angleDelta == 0) value = left[row];
                else if (mode >= 1 && mode <= 8)
                {
                    int angle = CoefficientTables.ModeAngles[mode] + angleDelta * 3;
                    int dx = angle < 90 ? CoefficientTables.AngleDerivative[angle] : angle < 180 ? CoefficientTables.AngleDerivative[180 - angle] : 0;
                    int dy = angle > 90 && angle < 180 ? CoefficientTables.AngleDerivative[angle - 90] : angle > 180 ? CoefficientTables.AngleDerivative[270 - angle] : 0;
                    if (angle < 90)
                    {
                        int index = (row + 1) * dx, at = (index >> 6) + column, fraction = (index >> 1) & 31;
                        value = at < size * 2 - 1 ? (top[at] * (32 - fraction) + top[at + 1] * fraction + 16) >> 5 : top[^1];
                    }
                    else if (angle < 180)
                    {
                        int index = (column << 6) - (row + 1) * dx, at = index >> 6, fraction = (index >> 1) & 31;
                        if (at >= -1) value = ((at == -1 ? corner : top[at]) * (32 - fraction) + top[at + 1] * fraction + 16) >> 5;
                        else
                        {
                            index = (row << 6) - (column + 1) * dy; at = index >> 6; fraction = (index >> 1) & 31;
                            value = ((at == -1 ? corner : left[at]) * (32 - fraction) + left[at + 1] * fraction + 16) >> 5;
                        }
                    }
                    else
                    {
                        int index = (column + 1) * dy, at = (index >> 6) + row, fraction = (index >> 1) & 31;
                        value = (left[at] * (32 - fraction) + left[at + 1] * fraction + 16) >> 5;
                    }
                }
                else if (mode == 9) value = (weights[row] * top[column] + (256 - weights[row]) * left[size - 1] + weights[column] * left[row] + (256 - weights[column]) * top[size - 1] + 256) >> 9;
                else if (mode == 10) value = (weights[row] * top[column] + (256 - weights[row]) * left[size - 1] + 128) >> 8;
                else if (mode == 11) value = (weights[column] * left[row] + (256 - weights[column]) * top[size - 1] + 128) >> 8;
                else if (mode == 12)
                {
                    int baseValue = top[column] + left[row] - corner;
                    int dl = Math.Abs(baseValue - left[row]), dt = Math.Abs(baseValue - top[column]), dcorn = Math.Abs(baseValue - corner);
                    value = dl <= dt && dl <= dcorn ? left[row] : dt <= dcorn ? top[column] : corner;
                }
                prediction[row * size + column] = value;
            }
        return prediction;
    }

    private (bool AboveRight, bool BelowLeft) IntraExtensionEdges(int plane, int x, int y, int width, int height, int scale, int scaleY,
        (int X, int Y, int Width, int Height) bounds)
    {
        if (decodedSuperblock is not null)
            return (DecodedNeighbour(plane, x + width, y - 1, scale, scaleY),
                DecodedNeighbour(plane, x - 1, y + height, scale, scaleY));
        bool aboveRight = y > 0 && x + width < strides[plane] && IntraNeighborExists((x + width) * scale, y * scaleY - 1);
        bool belowLeft = x > 0 && y + height < heights[plane] && IntraNeighborExists(x * scale - 1, (y + height) * scaleY);
        if (bounds.Width > width || bounds.Height > height)
        {
            if (y > bounds.Y) aboveRight = x + width < bounds.X + bounds.Width;
            if (x > bounds.X) belowLeft = false;
        }
        return (aboveRight, belowLeft);
    }

    private bool IntraNeighborExists(int x, int y) => intraBlocks is { } blocks
        ? blocks[y / 4, x / 4].Width != 0 : blockSizes[y / 8, x / 8] != 0;

    private static int ModeContext(int mode) => mode switch { 1 or 10 => 1, 2 or 11 => 2, 3 or 8 => 3, 4 or 5 or 6 or 7 => 4, _ => 0 };
    private static double ProbabilityCost(AdaptiveCdf cdf, int symbol) => -Math.Log2(Math.Max(1, cdf.Values[symbol] - (symbol == 0 ? 0 : cdf.Values[symbol - 1])) / 32768d);
    private static int Deinterleave(int difference, int prediction, int count = 8)
    {
        if (prediction == 0) return difference;
        int last = count - 1;
        if (prediction == last) return last - difference;
        int around = (difference & 1) != 0 ? prediction + ((difference + 1) >> 1) : prediction - (difference >> 1);
        if (2 * prediction < count) return difference <= 2 * prediction ? around : difference;
        return difference <= 2 * (last - prediction) ? around : last - difference;
    }
    private sealed record Choice(int Mode, int[] Prediction, int[] Quantized, double Cost, int Transform = 1, int AngleDelta = 0);
    private sealed record ChromaChoice(int Alpha, int[] Prediction, int[] Quantized, double Cost, int Mode = 0, int Transform = 1);
}
