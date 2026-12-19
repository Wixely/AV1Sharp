using System.Numerics;

namespace AV1Sharp;

internal sealed partial class ResidualTile
{
    private const int MinimumIntraPredictionRms = 4;
    private bool[,]? explicitIntraBlocks;
    private AdaptiveCdf[]? interPictureFlag;
    private AdaptiveCdf[]? interPictureModes;
    private AdaptiveCdf[][]? interPictureIntraDepth;

    private sealed record LocalIntraBlock(int Mode, int[][] Levels, int[][] Prediction);

    private int InterPictureContext(int x, int y)
    {
        int neighbors = (x > 0 && explicitIntraBlocks![y, x - 1] ? 1 : 0) +
            (y > 0 && explicitIntraBlocks![y - 1, x] ? 1 : 0);
        return x > 0 && y > 0 ? (neighbors == 2 ? 3 : neighbors) : 2 * neighbors;
    }

    private LocalIntraBlock? ChooseInterPictureIntraBlock(ReadOnlySpan<byte> pixels, byte[] reference,
        VideoMotion motion, int x, int y, int units, bool local)
    {
        int size = units * 8, px = x * 8, py = y * 8, stride = strides[0];
        int step = CoefficientTables.AcQuant[quantizer];
        double lambda = .6 * step * step / 64;
        var candidate = new int[size * size];
        var scaled = ScaledReferenceFor(reference);
        bool filtered = scaled is not null || regularFilter && motion.NeedsInterpolation;
        if (scaled is not null)
            PredictScaledBlock(scaled, 0, px, py, size, motion, candidate);
        else if (filtered)
            VideoInterpolation.Predict(reference, stride, heights[0], px, py, size, size, motion, 1, false, candidate);
        int interError = 0;
        for (int row = 1; row < size; row += 2)
            for (int col = 1; col < size; col += 2)
            {
                int source = pixels[(py + row) * stride + px + col];
                int predicted = filtered ? candidate[row * size + col] :
                    motion.Sample(reference, 0, stride, heights[0], px + col, py + row, 1);
                int difference = source - predicted;
                interError += difference * difference;
            }
        if (interError < size * size / 4 * (MinimumIntraPredictionRms * MinimumIntraPredictionRms)) return null;

        var bestPrediction = new int[size * size];
        int bestMode = 0, bestError = int.MaxValue;
        ReadOnlySpan<int> modeChoices = [0, 1, 2, 9, 10, 11, 12];
        foreach (int mode in modeChoices)
        {
            if ((mode == 1 && y == 0) || (mode == 2 && x == 0)) continue;
            IntraSpatialPrediction.Predict(reconstructed[0], stride, heights[0], px, py, size, size, mode, candidate);
            int error = 0;
            for (int row = 1; row < size; row += 2)
                for (int col = 1; col < size; col += 2)
                {
                    int source = pixels[(py + row) * stride + px + col];
                    int difference = source - candidate[row * size + col];
                    error += difference * difference;
                }
            if (error >= bestError) continue;
            (candidate, bestPrediction) = (bestPrediction, candidate);
            bestMode = mode;
            bestError = error;
        }

        if (bestError >= 2 * interError) return null;

        double intraCost = lambda * (local ? 2 : 10);
        var predictions = new int[3][];
        var levels = new int[3][];
        int offset = 0;
        for (int plane = 0; plane < 3; plane++)
        {
            int divisor = plane == 0 ? 1 : 2;
            int block = size / divisor, left = px / divisor, top = py / divisor;
            int pitch = strides[plane], rows = heights[plane];
            int q = plane == 0 ? quantizer : chromaQuantizer;
            var prediction = predictions[plane] = plane == 0 ? bestPrediction : new int[block * block];
            if (plane != 0)
                IntraSpatialPrediction.Predict(reconstructed[plane], pitch, rows, left, top, block, block, 0, prediction);
            var error = new int[block * block];
            for (int i = 0; i < error.Length; i++)
                error[i] = pixels[offset + (top + i / block) * pitch + left + i % block] - prediction[i];
            levels[plane] = ResidualTransform.Quantize(error, block, q);
            int[] delta = ResidualTransform.Reconstruct(levels[plane], block, q);
            intraCost += VideoError(error, prediction, delta) +
                lambda * coefficients.Model(plane, left, top, block, bestMode).Rate(levels[plane]);
            offset += pitch * rows;
        }
        return intraCost < TrialResidualCost(pixels, reference, null, motion, default, x, y, units, lambda)
            ? new(bestMode, levels, predictions) : null;
    }

    private void TransferExplicitIntraCdfs(Av1FrameCdfs state, bool save)
    {
        state.Transfer(nameof(interPictureFlag), save, interPictureFlag!);
        state.Transfer(nameof(interPictureModes), save, interPictureModes!);
        state.Transfer(nameof(chromaModes), save, chromaModes);
        state.Transfer(nameof(angleDeltas), save, angleDeltas);
        if (interPictureIntraDepth is not null)
            state.Transfer(nameof(interPictureIntraDepth), save, interPictureIntraDepth);
    }

    private void PrepareInterPictureIntraCdfs()
    {
        interPictureFlag ??= BinaryCdfs([806, 16662, 20186, 26538]);
        interPictureModes ??=
        [
            new([22801, 23489, 24293, 24756, 25601, 26123, 26606, 27418, 27945, 29228, 29685, 30349, 32768]),
            new([18673, 19845, 22631, 23318, 23950, 24649, 25527, 27364, 28152, 29701, 29984, 30852, 32768]),
            new([19770, 20979, 23396, 23939, 24241, 24654, 25136, 27073, 27830, 29360, 29730, 30659, 32768]),
            new([20155, 21301, 22838, 23178, 23261, 23533, 23703, 24804, 25352, 26575, 27016, 28049, 32768])
        ];
        if (transformTree is not null)
            interPictureIntraDepth ??= ProbabilityTables.IntraTransformDepth
                .Select(table => table.Select(cdf => new AdaptiveCdf(cdf)).ToArray()).ToArray();
    }

    private void WriteInterPictureIntraBlock(LocalIntraBlock choice, int x, int y, int units)
    {
        double before = videoStatistics is null ? 0 : writer.EstimatedBitCount;
        writer.Write(choice.Mode, interPictureModes![BitOperations.Log2((uint)units) + 1]);
        if (choice.Mode is 1 or 2) writer.Write(3, angleDeltas[choice.Mode - 1]);
        writer.Write(0, chromaModes[choice.Mode]);
        if (transformTree is not null)
        {
            int left = x > 0 ? blockSizes[y, x - 1] : 0;
            int above = y > 0 ? blockSizes[y - 1, x] : 0;
            int context = (left >= units ? 1 : 0) + (above >= units ? 1 : 0);
            writer.Write(0, interPictureIntraDepth![BitOperations.Log2((uint)units)][context]);
            transformTree.Store(x, y, units);
        }
        if (videoStatistics is { } modeStats) modeStats.IntraModeBits += writer.EstimatedBitCount - before;
        for (int plane = 0; plane < 3; plane++)
        {
            int scale = plane == 0 ? 8 : 4;
            int block = units * scale, left = x * scale, top = y * scale;
            int q = plane == 0 ? quantizer : chromaQuantizer;
            before = videoStatistics is null ? 0 : writer.EstimatedBitCount;
            coefficients.Write(choice.Levels[plane], plane, left, top, block, choice.Mode);
            if (videoStatistics is { } residualStats)
            {
                residualStats.ResidualBits[plane] += writer.EstimatedBitCount - before;
                foreach (int level in choice.Levels[plane])
                    if (level != 0) residualStats.NonzeroLevels[plane]++;
            }
            int[] delta = ResidualTransform.Reconstruct(choice.Levels[plane], block, q);
            for (int i = 0; i < delta.Length; i++)
                reconstructed[plane][(top + i / block) * strides[plane] + left + i % block] =
                    Math.Clamp(choice.Prediction[plane][i] + delta[i], 0, 255);
        }
        for (int row = y; row < y + units; row++)
            for (int col = x; col < x + units; col++)
            {
                explicitIntraBlocks![row, col] = true;
                compoundReferences![row, col] = new(new(-1, -1), default, default);
                segmentIds[row, col] = 7;
                blockSizes[row, col] = units;
                modes[row, col] = 0;
            }
        if (videoStatistics is { } stats) stats.IntraRefreshBlocks++;
    }
}
