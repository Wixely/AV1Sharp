using AV1Sharp;

internal static class MotionStudy
{
    internal static void Run(string sourcePath, string decodedPath, string size, int quantizer,
        int firstPicture = 1, int pictureStep = 4)
    {
        string[] dimensions = size.Split('x');
        if (dimensions.Length != 2 || !int.TryParse(dimensions[0], out int width) ||
            !int.TryParse(dimensions[1], out int height) || !Av1Syntax.ValidSize(width, height))
            throw new ArgumentException("Expected a supported WIDTHxHEIGHT.", nameof(size));
        ArgumentOutOfRangeException.ThrowIfLessThan(quantizer, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(quantizer, 255);
        ArgumentOutOfRangeException.ThrowIfLessThan(firstPicture, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pictureStep, 1);
        using var source = File.OpenRead(sourcePath);
        using var decoded = File.OpenRead(decodedPath);
        int frameBytes = width * height * 3 / 2;
        if (source.Length != decoded.Length || source.Length % frameBytes != 0 || source.Length < 3L * frameBytes)
            throw new InvalidDataException("Expected matching I420 streams with at least three complete frames.");
        long frameCount = source.Length / frameBytes;
        if (firstPicture + 1L >= frameCount)
            throw new ArgumentOutOfRangeException(nameof(firstPicture), "The sampled picture needs a past and a future picture.");
        byte[] current = new byte[frameBytes], past = new byte[frameBytes], future = new byte[frameBytes];
        var model = new CoefficientWriter(new SymbolWriter(), quantizer, [8, 4, 4], [8, 4, 4]);
        long[] predictionError = new long[6], reconstructedError = new long[6];
        double[] estimatedBits = new double[6];
        int[] changed = new int[6];
        double step = CoefficientTables.AcQuant[quantizer] / 8d;
        double lambda = .6 * step * step;
        int samples = 0;
        for (long frame = firstPicture; frame + 1 < frameCount; frame += pictureStep)
        {
            source.Position = frame * frameBytes;
            source.ReadExactly(current);
            decoded.Position = (frame - 1) * frameBytes;
            decoded.ReadExactly(past);
            decoded.Position = (frame + 1) * frameBytes;
            decoded.ReadExactly(future);
            var palette = VideoMotion.Estimate(current, past, width, height, null);
            int shift = (int)(frame % 19) * 8;
            for (int y = shift % Math.Min(height, 64); y + 8 <= height; y += 64)
                for (int x = shift % Math.Min(width, 128); x + 8 <= width; x += 128)
                {
                    VideoMotion global = palette.MinBy(motion => Error(current, past, width, height, x, y, motion));
                    VideoMotion local = FindLocal(current, past, width, height, x, y, global);
                    VideoMotion forward = FindLocal(current, future, width, height, x, y, default);
                    var baseline = Score(0, global, 4);
                    var localPast = Score(1, local, 16);
                    var localFuture = Score(2, forward, 16);
                    var blend = Score(3, local, 32);
                    var pastSelected = localPast.Cost(lambda) < baseline.Cost(lambda) ? localPast : baseline;
                    var selected = localFuture.Cost(lambda) < pastSelected.Cost(lambda) ? localFuture : pastSelected;
                    if (blend.Cost(lambda) < selected.Cost(lambda)) selected = blend;
                    Add(4, pastSelected);
                    Add(5, selected);
                    if (pastSelected != baseline) changed[4]++;
                    if (selected != baseline) changed[5]++;
                    samples++;

                    void Add(int row, BlockScore score)
                    {
                        predictionError[row] += score.Prediction;
                        reconstructedError[row] += score.Reconstruction;
                        estimatedBits[row] += score.Bits;
                    }

                    BlockScore Score(int row, VideoMotion motion, int overheadBits)
                    {
                        var score = ScoreBlock(model, current, row == 2 ? future : past, motion,
                            row == 3 ? future : null, forward, width, height, x, y, quantizer, overheadBits);
                        Add(row, score);
                        return score;
                    }
                }
        }
        Console.WriteLine("Prediction,SampledBlocks,PredictionSSE,ReconstructionSSE,EstimatedBits,ChangedBlocks");
        string[] names = ["global-past", "local-past", "local-future", "local-average", "select-past", "select-bidirectional"];
        for (int i = 0; i < names.Length; i++)
            Console.WriteLine(FormattableString.Invariant(
                $"{names[i]},{samples},{predictionError[i]},{reconstructedError[i]},{estimatedBits[i]:F3},{changed[i]}"));
    }

    internal static void CompareBufferedReferences(string sourcePath, string decodedPath, string size, int quantizer,
        int groupSize, int keyFrameInterval)
    {
        string[] dimensions = size.Split('x');
        if (dimensions.Length != 2 || !int.TryParse(dimensions[0], out int width) ||
            !int.TryParse(dimensions[1], out int height) || !Av1Syntax.ValidSize(width, height))
            throw new ArgumentException("Expected a supported WIDTHxHEIGHT.", nameof(size));
        ArgumentOutOfRangeException.ThrowIfLessThan(quantizer, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(quantizer, 255);
        ArgumentOutOfRangeException.ThrowIfLessThan(groupSize, 3);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(keyFrameInterval, groupSize);
        using var source = File.OpenRead(sourcePath);
        using var decoded = File.OpenRead(decodedPath);
        int frameBytes = width * height * 3 / 2;
        if (source.Length != decoded.Length || source.Length % frameBytes != 0 || source.Length < 3L * frameBytes)
            throw new InvalidDataException("Expected matching I420 streams with at least three complete frames.");
        long frameCount = source.Length / frameBytes;
        byte[] current = new byte[frameBytes], left = new byte[frameBytes], previous = new byte[frameBytes];
        byte[] near = new byte[frameBytes], far = new byte[frameBytes];
        var model = new CoefficientWriter(new SymbolWriter(), quantizer, [8, 4, 4], [8, 4, 4]);
        double step = CoefficientTables.AcQuant[quantizer] / 8d, lambda = .6 * step * step;
        long samples = 0, changed = 0;
        BlockScore baseline = default, expanded = default;
        for (long key = 0; key < frameCount; key += keyFrameInterval)
        {
            long end = Math.Min(frameCount - 1, key + keyFrameInterval - 1);
            for (long leftIndex = key; leftIndex + groupSize < end; leftIndex += groupSize)
            {
                long nearIndex = leftIndex + groupSize;
                Read(decoded, leftIndex, left);
                Read(decoded, nearIndex, near);
                Read(decoded, Math.Min(end, nearIndex + groupSize), far);
                for (long frame = leftIndex + 1; frame < nearIndex; frame++)
                {
                    Read(source, frame, current);
                    Read(decoded, frame - 1, previous);
                    int shift = (int)(frame % 19) * 8;
                    for (int y = shift % 64; y + 8 <= height; y += 64)
                        for (int x = shift % 128; x + 8 <= width; x += 128)
                        {
                            VideoMotion leftMotion = FindLocal(current, left, width, height, x, y, default);
                            VideoMotion previousMotion = frame - 1 == leftIndex ? leftMotion :
                                FindLocal(current, previous, width, height, x, y, default);
                            VideoMotion nearMotion = FindLocal(current, near, width, height, x, y, default);
                            VideoMotion farMotion = FindLocal(current, far, width, height, x, y, default);
                            var currentBest = Best(Score(left, leftMotion), Score(previous, previousMotion));
                            currentBest = Best(currentBest, Score(near, nearMotion));
                            currentBest = Best(currentBest, Score(left, leftMotion, near, nearMotion));
                            currentBest = Best(currentBest, Score(previous, previousMotion, near, nearMotion));
                            var nextBest = Best(currentBest, Score(far, farMotion, extraBits: 2));
                            nextBest = Best(nextBest, Score(left, leftMotion, far, farMotion, extraBits: 2));
                            nextBest = Best(nextBest, Score(previous, previousMotion, far, farMotion, extraBits: 2));
                            nextBest = Best(nextBest, Score(near, nearMotion, far, farMotion, extraBits: 2));
                            baseline += currentBest;
                            expanded += nextBest;
                            samples++;
                            if (nextBest != currentBest) changed++;

                            BlockScore Score(byte[] reference, VideoMotion motion, byte[]? second = null,
                                VideoMotion secondMotion = default, int extraBits = 0) =>
                                ScoreBlock(model, current, reference, motion, second, secondMotion, width, height,
                                    x, y, quantizer, (second is null ? 16 : 32) + extraBits);
                        }
                }
            }
        }
        if (samples == 0) throw new InvalidDataException("The clip has no buffered groups followed by a second anchor.");
        Console.WriteLine("Prediction,SampledBlocks,PredictionSSE,ReconstructionSSE,EstimatedBits,ChangedBlocks");
        Write("near-anchor", baseline, 0);
        Write("extra-future-anchor", expanded, changed);

        void Read(Stream stream, long frame, byte[] pixels)
        {
            stream.Position = frame * frameBytes;
            stream.ReadExactly(pixels);
        }

        BlockScore Best(BlockScore a, BlockScore b) => a.Cost(lambda) <= b.Cost(lambda) ? a : b;

        void Write(string name, BlockScore score, long changedBlocks) => Console.WriteLine(FormattableString.Invariant(
            $"{name},{samples},{score.Prediction},{score.Reconstruction},{score.Bits:F3},{changedBlocks}"));
    }

    internal static void CompareRectangularPartitions(string sourcePath, string decodedPath, string size, int quantizer,
        int keyFrameInterval)
    {
        string[] dimensions = size.Split('x');
        if (dimensions.Length != 2 || !int.TryParse(dimensions[0], out int width) ||
            !int.TryParse(dimensions[1], out int height) || !Av1Syntax.ValidSize(width, height))
            throw new ArgumentException("Expected a supported WIDTHxHEIGHT.", nameof(size));
        if (quantizer is < 1 or > 255) throw new ArgumentOutOfRangeException(nameof(quantizer));
        ArgumentOutOfRangeException.ThrowIfLessThan(keyFrameInterval, 2);
        using var source = File.OpenRead(sourcePath);
        using var decoded = File.OpenRead(decodedPath);
        int frameBytes = checked(width * height * 3 / 2);
        if (source.Length != decoded.Length || source.Length % frameBytes != 0 || source.Length < 2L * frameBytes)
            throw new InvalidDataException("Expected matching I420 streams with at least two complete frames.");
        long frameCount = source.Length / frameBytes;
        var current = new byte[frameBytes];
        var previous = new byte[frameBytes];
        var model = new CoefficientWriter(new SymbolWriter(), quantizer, [8, 4, 4], [8, 4, 4]);
        double step = CoefficientTables.AcQuant[quantizer] / 8d, lambda = .6 * step * step;
        long samples = 0, horizontal = 0, vertical = 0;
        BlockScore squares = default, rectangles = default;
        for (long frame = 1; frame < frameCount; frame++)
        {
            if (frame % keyFrameInterval == 0) continue;
            source.Position = frame * frameBytes;
            source.ReadExactly(current);
            decoded.Position = (frame - 1) * frameBytes;
            decoded.ReadExactly(previous);
            var global = VideoMotion.Estimate(current, previous, width, height, null).Where(motion => !motion.Older);
            int shift = (int)(frame % 8) * 16;
            for (int y = shift % 64; y + 16 <= height; y += 64)
                for (int x = shift; x + 16 <= width; x += 128)
                {
                    var positions = new[] { (x, y), (x + 8, y), (x, y + 8), (x + 8, y + 8) };
                    var vectors = global.Concat(positions.Select(block =>
                        FindLocal(current, previous, width, height, block.Item1, block.Item2, default))).Distinct();
                    var choices = vectors.Select(vector => positions.Select(block =>
                        ScoreBlock(model, current, previous, vector, null, default, width, height,
                            block.Item1, block.Item2, quantizer, overheadBits: 0)).ToArray()).ToArray();
                    var split = Best(0) + Best(1) + Best(2) + Best(3);
                    var square = MinCost(AddBits(3, Best(0, 1, 2, 3)), AddBits(6, split));
                    var rows = AddBits(4, Best(0, 1) + Best(2, 3));
                    var columns = AddBits(4, Best(0, 2) + Best(1, 3));
                    var bestRectangle = MinCost(rows, columns);
                    var chosen = MinCost(square, bestRectangle);
                    if (chosen != square)
                    {
                        if (rows == bestRectangle) horizontal++;
                        else vertical++;
                    }
                    squares += square;
                    rectangles += chosen;
                    samples++;

                    BlockScore Best(params int[] blocks)
                    {
                        return choices.Select(scores =>
                        {
                            BlockScore total = default;
                            foreach (int block in blocks) total += scores[block];
                            return AddBits(16, total);
                        }).MinBy(score => score.Cost(lambda));
                    }
                }
        }
        if (samples == 0) throw new InvalidDataException("The streams have no complete sampled blocks.");
        Console.WriteLine("Partition,SampledBlocks,PredictionSSE,ReconstructionSSE,EstimatedBits,HorizontalBlocks,VerticalBlocks");
        Write("squares", squares, 0, 0);
        Write("squares-and-rectangles", rectangles, horizontal, vertical);

        static BlockScore AddBits(int bits, BlockScore score) => score with { Bits = score.Bits + bits };
        BlockScore MinCost(BlockScore a, BlockScore b) => a.Cost(lambda) <= b.Cost(lambda) ? a : b;
        void Write(string name, BlockScore score, long horizontalBlocks, long verticalBlocks) =>
            Console.WriteLine(FormattableString.Invariant(
                $"{name},{samples},{score.Prediction},{score.Reconstruction},{score.Bits:F3},{horizontalBlocks},{verticalBlocks}"));
    }

    private static BlockScore ScoreBlock(CoefficientWriter model, byte[] current, byte[] reference, VideoMotion motion,
        byte[]? second, VideoMotion secondMotion, int width, int height, int x, int y, int quantizer, int overheadBits)
    {
        double bits = overheadBits;
        long predictionSse = 0, reconstructionSse = 0;
        int offset = 0;
        for (int plane = 0; plane < 3; plane++)
        {
            int scale = plane == 0 ? 1 : 2;
            int blockSize = 8 / scale, stride = width / scale, rows = height / scale;
            var residual = new int[blockSize * blockSize];
            var prediction = new int[residual.Length];
            for (int i = 0; i < residual.Length; i++)
            {
                int px = x / scale + i % blockSize, py = y / scale + i / blockSize;
                int value = motion.Sample(reference, offset, stride, rows, px, py, scale);
                if (second is not null)
                    value = (value + secondMotion.Sample(second, offset, stride, rows, px, py, scale) + 1) >> 1;
                prediction[i] = value;
                residual[i] = current[offset + py * stride + px] - value;
                predictionSse += residual[i] * residual[i];
            }
            var levels = ResidualTransform.QuantizeVideo(residual, blockSize, quantizer);
            var restored = ResidualTransform.Reconstruct(levels, blockSize, quantizer);
            bits += model.Model(plane, 0, 0, blockSize).InterRate(levels, 1);
            for (int i = 0; i < residual.Length; i++)
            {
                int error = residual[i] + prediction[i] - Math.Clamp(prediction[i] + restored[i], 0, 255);
                reconstructionSse += error * error;
            }
            offset += stride * rows;
        }
        return new(predictionSse, reconstructionSse, bits);
    }

    private readonly record struct BlockScore(long Prediction, long Reconstruction, double Bits)
    {
        internal double Cost(double lambda) => Reconstruction + lambda * Bits;
        public static BlockScore operator +(BlockScore a, BlockScore b) =>
            new(a.Prediction + b.Prediction, a.Reconstruction + b.Reconstruction, a.Bits + b.Bits);
    }

    private static VideoMotion FindLocal(byte[] source, byte[] reference, int width, int height, int x, int y, VideoMotion start)
    {
        VideoMotion best = start;
        int bestError = Error(source, reference, width, height, x, y, best);
        for (int dy = -32; dy <= 32; dy += 8)
            for (int dx = -32; dx <= 32; dx += 8)
                Consider(new(dx, dy));
        VideoMotion centre = best;
        for (int dy = -4; dy <= 4; dy += 2)
            for (int dx = -4; dx <= 4; dx += 2)
                if (Math.Abs(centre.X + dx) <= 32 && Math.Abs(centre.Y + dy) <= 32)
                    Consider(new(centre.X + dx, centre.Y + dy));
        return best;

        void Consider(VideoMotion candidate)
        {
            int error = Error(source, reference, width, height, x, y, candidate);
            if (error >= bestError) return;
            best = candidate;
            bestError = error;
        }
    }

    private static int Error(byte[] source, byte[] reference, int width, int height, int x, int y, VideoMotion motion)
    {
        int error = 0, offset = 0;
        for (int plane = 0; plane < 3; plane++)
        {
            int scale = plane == 0 ? 1 : 2;
            int blockSize = 8 / scale, stride = width / scale, rows = height / scale;
            for (int py = y / scale; py < y / scale + blockSize; py++)
                for (int px = x / scale; px < x / scale + blockSize; px++)
                {
                    int diff = source[offset + py * stride + px] - motion.Sample(reference, offset, stride, rows, px, py, scale);
                    error += diff * diff;
                }
            offset += stride * rows;
        }
        return error;
    }
}
