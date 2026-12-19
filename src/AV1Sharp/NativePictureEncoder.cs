using System.Numerics;

namespace AV1Sharp;

internal sealed class NativePictureEncoder(byte[] pixels, int width, int height, Av1ColorConfiguration color, int quantizer = 0,
    int[][]? previous = null, NativePictureEncoder.LayerReference? lowerLayer = null)
{
    internal readonly record struct Layer(int Index, int MaxWidth, int MaxHeight);
    internal sealed record LayerReference(int Width, int Height, Av1ColorConfiguration Color, byte[] Planes)
    {
        internal static LayerReference Pack(int[][] reconstructed, int width, int height, Av1ColorConfiguration color)
        {
            int sx = color.SubsamplingX ? 2 : 1, sy = color.SubsamplingY ? 2 : 1;
            int bytes = color.BitDepth == 8 ? 1 : 2;
            var packed = new byte[bytes * Av1IntraPicture.SampleCount(width, height, sx, color.Monochrome, sy)];
            int offset = 0;
            for (int plane = 0; plane < (color.Monochrome ? 1 : 3); plane++)
            {
                int scaleX = plane == 0 ? 1 : sx, scaleY = plane == 0 ? 1 : sy;
                int stride = (width + scaleX - 1) / scaleX, rows = (height + scaleY - 1) / scaleY;
                int paddedStride = ((width + 7) & ~7) / scaleX;
                for (int y = 0; y < rows; y++)
                    for (int x = 0; x < stride; x++)
                    {
                        int value = reconstructed[plane][y * paddedStride + x];
                        packed[offset++] = (byte)value;
                        if (bytes == 2) packed[offset++] = (byte)(value >> 8);
                    }
            }
            return new(width, height, color, packed);
        }
    }
    private readonly SymbolWriter writer = new();
    private readonly AdaptiveCdf skip = new([31671, 32768]);
    private readonly AdaptiveCdf dcMode = new(ProbabilityTables.LumaMode);
    private readonly AdaptiveCdf chromaDc = new(quantizer != 0 || color.SubsamplingX && color.SubsamplingY
        ? CoefficientTables.ChromaModes.AsSpan(0, 14).ToArray()
        : RectangularTransformTables.ChromaWithoutCfl.AsSpan(0, 13).ToArray());
    private readonly AdaptiveCdf[][] partitions = ProbabilityTables.Partition
        .Select(table => table.Select(cdf => new AdaptiveCdf(cdf)).ToArray()).ToArray();
    private readonly int columns = (width + 7) / 8;
    private readonly int rows = (height + 7) / 8;
    private int[][]? lossyReconstruction;
    internal int[][] Reconstruction => lossyReconstruction ?? throw new InvalidOperationException("The tile has no lossy reconstruction.");
    private readonly AdaptiveCdf[]? segments = previous is null && lowerLayer is null ? null : Enumerable.Range(0, 3)
        .Select(index => new AdaptiveCdf(CoefficientTables.SegmentId.AsSpan(index * 9, 8).ToArray())).ToArray();
    private readonly AdaptiveCdf[]? interSkip = previous is null && lowerLayer is null ? null : ProbabilityTables.Skip
        .Select(probability => new AdaptiveCdf([probability, 32768])).ToArray();
    private readonly bool[,]? skipped = previous is null && lowerLayer is null ? null : new bool[(height + 7) / 8, (width + 7) / 8];
    private VideoMotion motion;
    private (int X, int Y, int Width, int Height)? tileGeometry;
    private readonly record struct Transform(Av1TransformSize Size, int X, int Y, int Stride, int[] Prediction, int[] Levels);

    internal byte[] EncodeInter(Av1TileLayout? layout = null, int columnLog2 = 0, int rowLog2 = 0, Layer? layer = null)
    {
        if (previous is not null) motion = FindTranslation();
        int sizeBytes = 0;
        byte[] group = layout is { Count: > 1 } ? EncodeGroup(layout, true, out sizeBytes) : EncodeTile();
        byte[] header = Av1Syntax.Header(width, height, quantizer, false, [motion, default, default, default, default, default, default], 0, 0,
            monochrome: color.Monochrome, tiles: layout, columnLog2: columnLog2, rowLog2: rowLog2, tileSizeBytes: sizeBytes,
            sequenceSize: layer is { } geometry ? (geometry.MaxWidth, geometry.MaxHeight) : null);
        return AvifEncoder.Obu(6, [.. header, .. group], spatialId: layer?.Index);
    }

    internal byte[] Encode(bool sequenceSample = false, int level = 4, bool highTier = false, Layer? layer = null,
        Av1TileLayout? layout = null, int columnLog2 = 0, int rowLog2 = 0, bool selectStillLevel = false,
        bool retainReconstruction = false)
    {
        int sizeBytes = 0;
        byte[] group = layout is { Count: > 1 } ? EncodeGroup(layout, retainReconstruction, out sizeBytes) : EncodeTile();
        var header = new BitWriter();
        if (sequenceSample)
        {
            header.Write(1, 4); // Shown keyframe.
            header.Write(0, 1);
            bool overrideSize = layer is { } geometry && (width != geometry.MaxWidth || height != geometry.MaxHeight);
            header.Write(overrideSize ? 1u : 0u, 1);
            if (overrideSize)
            {
                header.Write((uint)(width - 1), AvifEncoder.FrameDimensionBits(layer!.Value.MaxWidth));
                header.Write((uint)(height - 1), AvifEncoder.FrameDimensionBits(layer.Value.MaxHeight));
            }
            header.Write(0, 1);
            header.Write(1, 1); // No frame-end CDF update.
        }
        else header.Write(0, 3);
        if (layout is { ExplicitSpacing: true }) layout.WriteExplicit(header, sizeBytes);
        else Av1TileLayout.WriteUniform(header, width, height, columnLog2, rowLog2, sizeBytes);
        header.Write((uint)quantizer, 8);
        header.Write(0, 3);
        if (!color.Monochrome) header.Write(0, 2);
        if (quantizer > 0) header.Write(0, 18);
        header.Write(1, 1);
        byte[] frame = [.. header.Finish(trailingOne: false), .. group];
        byte[] obu = AvifEncoder.Obu(6, frame, spatialId: layer?.Index);
        if (layer is { Index: > 0 }) return obu;
        if (selectStillLevel) level = Av1LosslessLevel.SelectStill(width, height, color.Profile, obu.Length, layout);
        byte[] sequence = AvifEncoder.Sequence(layer?.MaxWidth ?? width, layer?.MaxHeight ?? height, color,
            stillPicture: !sequenceSample, level: level, highTier: highTier);
        return [.. AvifEncoder.Obu(1, sequence), .. obu];
    }

    private byte[] EncodeTile()
    {
        int stride = columns * 8, paddedHeight = rows * 8;
        int chromaStride = stride / (color.SubsamplingX ? 2 : 1);
        int chromaHeight = paddedHeight / (color.SubsamplingY ? 2 : 1);
        if (quantizer > 0) AllocateReconstruction();
        var coefficients = new CoefficientWriter(writer, quantizer, [stride, chromaStride, chromaStride], [paddedHeight, chromaHeight, chromaHeight])
        {
            TrackTransformMagnitudes = true
        };
        for (int y = 0; y < rows; y += 8)
            for (int x = 0; x < columns; x += 8)
                Partition(x, y, 8, coefficients);
        return writer.Finish();
    }

    private byte[] EncodeGroup(Av1TileLayout layout, bool retainReconstruction, out int sizeBytes)
    {
        if (retainReconstruction) AllocateReconstruction();
        var tiles = new byte[layout.Count][];
        int longest = 1;
        for (int i = 0; i < tiles.Length; i++)
        {
            var (x, y, w, h) = layout.Bounds(i);
            var encoder = new NativePictureEncoder(CropTile(x, y, w, h), w, h, color, quantizer, previous)
            {
                tileGeometry = (x, y, width, height), motion = motion
            };
            tiles[i] = encoder.EncodeTile();
            if (retainReconstruction) CopyReconstruction(encoder, x, y);
            longest = Math.Max(longest, tiles[i].Length);
        }
        sizeBytes = (BitOperations.Log2((uint)Math.Max(1, longest - 1)) + 8) / 8;
        using var group = new MemoryStream();
        group.WriteByte(0); // One tile group containing the entire grid.
        for (int i = 0; i < tiles.Length; i++)
        {
            byte[] tile = tiles[i];
            if (i < tiles.Length - 1)
                for (int shift = 0; shift < sizeBytes * 8; shift += 8)
                    group.WriteByte((byte)((tile.Length - 1) >> shift));
            group.Write(tile);
        }
        return group.ToArray();
    }

    private void AllocateReconstruction()
    {
        int area = columns * rows * 64;
        int chroma = area / (color.SubsamplingX ? 2 : 1) / (color.SubsamplingY ? 2 : 1);
        lossyReconstruction = [new int[area], new int[chroma], new int[chroma]];
    }

    private void CopyReconstruction(NativePictureEncoder tile, int x, int y)
    {
        for (int plane = 0; plane < (color.Monochrome ? 1 : 3); plane++)
        {
            int scaleX = plane == 0 || !color.SubsamplingX ? 1 : 2;
            int scaleY = plane == 0 || !color.SubsamplingY ? 1 : 2;
            int stride = columns * 8 / scaleX, tileStride = tile.columns * 8 / scaleX;
            int first = y / scaleY * stride + x / scaleX;
            for (int row = 0; row < tile.rows * 8 / scaleY; row++)
                tile.Reconstruction[plane].AsSpan(row * tileStride, tileStride)
                    .CopyTo(Reconstruction[plane].AsSpan(first + row * stride, tileStride));
        }
    }

    private byte[] CropTile(int x, int y, int tileWidth, int tileHeight)
    {
        int sx = color.SubsamplingX ? 2 : 1, sy = color.SubsamplingY ? 2 : 1;
        int bytes = color.BitDepth == 8 ? 1 : 2;
        var cropped = new byte[Av1IntraPicture.SampleCount(tileWidth, tileHeight, sx, color.Monochrome, sy) * bytes];
        int sourceOffset = 0, tileOffset = 0;
        for (int plane = 0; plane < (color.Monochrome ? 1 : 3); plane++)
        {
            int scaleX = plane == 0 ? 1 : sx, scaleY = plane == 0 ? 1 : sy;
            int stride = ((width + scaleX - 1) / scaleX) * bytes;
            int tileStride = ((tileWidth + scaleX - 1) / scaleX) * bytes;
            int tileRows = (tileHeight + scaleY - 1) / scaleY;
            int first = sourceOffset + (y / scaleY) * stride + (x / scaleX) * bytes;
            for (int row = 0; row < tileRows; row++)
                pixels.AsSpan(first + row * stride, tileStride).CopyTo(cropped.AsSpan(tileOffset + row * tileStride));
            sourceOffset += stride * ((height + scaleY - 1) / scaleY);
            tileOffset += tileStride * tileRows;
        }
        return cropped;
    }

    private void Partition(int x, int y, int size, CoefficientWriter coefficients)
    {
        if (x >= columns || y >= rows) return;
        int half = size / 2;
        bool hasRows = y * 2 + size < rows * 2, hasColumns = x * 2 + size < columns * 2;
        int context = size == 1 ? 0 : (x > 0 ? 2 : 0) + (y > 0 ? 1 : 0);
        var cdf = partitions[BitOperations.Log2((uint)size)][context];
        if (hasRows && hasColumns) writer.Write(size == 1 ? 0 : 3, cdf);
        else if (hasRows || hasColumns)
        {
            ReadOnlySpan<int> split = hasColumns ? [2, 3, 4, 6, 7, 9] : [1, 3, 4, 5, 6, 8];
            int weight = 0;
            foreach (int i in split) weight += cdf.Values[i] - cdf.Values[i - 1];
            writer.Write(1, [32768 - weight, 32768]);
        }
        if (size == 1)
        {
            Block(x * 8, y * 8, coefficients);
            return;
        }
        Partition(x, y, half, coefficients);
        Partition(x + half, y, half, coefficients);
        Partition(x, y + half, half, coefficients);
        Partition(x + half, y + half, half, coefficients);
    }

    private void Block(int x, int y, CoefficientWriter coefficients)
    {
        if (segments is not null)
        {
            writer.Write(0, segments[x > 0 && y > 0 ? 2 : 0]);
            EncodeLossyBlock(x, y, coefficients);
            return;
        }
        writer.Write(0, skip);
        writer.Write(0, dcMode);
        if (!color.Monochrome) writer.Write(0, chromaDc);
        if (lossyReconstruction is not null)
        {
            EncodeLossyBlock(x, y, coefficients);
            return;
        }
        var residual = new int[16];
        for (int plane = 0; plane < (color.Monochrome ? 1 : 3); plane++)
        {
            int scaleX = plane == 0 || !color.SubsamplingX ? 1 : 2;
            int scaleY = plane == 0 || !color.SubsamplingY ? 1 : 2;
            int w = 8 / scaleX, h = 8 / scaleY;
            int stride = (width + scaleX - 1) / scaleX, rows = (height + scaleY - 1) / scaleY;
            int offset = plane == 0 ? 0 : width * height + (plane - 1) * stride * rows;
            for (int dy = 0; dy < h; dy += 4)
                for (int dx = 0; dx < w; dx += 4)
                    WriteTransform(plane, x / scaleX + dx, y / scaleY + dy, stride, rows, offset, w * h > 16);
        }

        void WriteTransform(int plane, int left, int top, int stride, int rows, int offset, bool split)
        {
            int sum = 0, count = 0;
            for (int i = 0; i < 4; i++)
            {
                if (left > 0) { sum += Sample(left - 1, top + i, stride, rows, offset); count++; }
                if (top > 0) { sum += Sample(left + i, top - 1, stride, rows, offset); count++; }
            }
            int prediction = count == 0 ? 1 << (color.BitDepth - 1) : (sum + count / 2) / count;
            for (int i = 0; i < residual.Length; i++)
                residual[i] = Sample(left + i % 4, top + i / 4, stride, rows, offset) - prediction;
            for (int col = 0; col < 4; col++)
                ForwardWalshHadamard(ref residual[col], ref residual[col + 4], ref residual[col + 8], ref residual[col + 12]);
            for (int row = 0; row < 4; row++)
                ForwardWalshHadamard(ref residual[row * 4], ref residual[row * 4 + 1], ref residual[row * 4 + 2], ref residual[row * 4 + 3]);
            coefficients.Write(residual, plane, left, top, 4, splitLuma: split, lossless: true);
        }
    }

    private void EncodeLossyBlock(int x, int y, CoefficientWriter coefficients)
    {
        var transforms = new Transform[color.Monochrome ? 1 : 3];
        bool inter = skipped is not null;
        bool skipBlock = inter;
        for (int plane = 0; plane < transforms.Length; plane++)
        {
            int scaleX = plane == 0 || !color.SubsamplingX ? 1 : 2;
            int scaleY = plane == 0 || !color.SubsamplingY ? 1 : 2;
            var size = new Av1TransformSize(8 / scaleX, 8 / scaleY);
            int stride = (width + scaleX - 1) / scaleX, planeRows = (height + scaleY - 1) / scaleY;
            int offset = plane == 0 ? 0 : width * height + (plane - 1) * stride * planeRows;
            int px = x / scaleX, py = y / scaleY;
            int paddedWidth = columns * 8 / scaleX, paddedHeight = rows * 8 / scaleY;
            var reconstructed = lossyReconstruction![plane];
            var predictor = new int[size.Area];
            if (lowerLayer is { } reference)
            {
                int referenceStride = (reference.Width + scaleX - 1) / scaleX;
                int referenceRows = (reference.Height + scaleY - 1) / scaleY;
                int referenceOffset = plane == 0 ? 0 : reference.Width * reference.Height + (plane - 1) * referenceStride * referenceRows;
                int bytes = color.BitDepth == 8 ? 1 : 2;
                VideoInterpolation.PredictScaled(reference.Planes.AsSpan(bytes * referenceOffset), referenceStride, referenceRows,
                    px, py, size.Width, size.Height, default, scaleX, scaleY, 0, 0, predictor, false, color.BitDepth,
                    new(reference.Width, reference.Height, reference.Width, reference.Height), width, height);
            }
            else if (previous is null)
                IntraSpatialPrediction.Predict(reconstructed, paddedWidth, paddedHeight, px, py, size.Width, size.Height,
                    0, predictor, color.BitDepth);
            else
            {
                var (originX, originY, referenceWidth, referenceHeight) = tileGeometry ?? (0, 0, width, height);
                int referenceStride = ((referenceWidth + 7) & ~7) / scaleX;
                int referenceColumns = (referenceWidth + scaleX - 1) / scaleX;
                int referenceRows = (referenceHeight + scaleY - 1) / scaleY;
                int shiftedX = px + originX / scaleX + motion.X / (4 * scaleX);
                int shiftedY = py + originY / scaleY + motion.Y / (4 * scaleY);
                for (int j = 0; j < size.Height; j++)
                    for (int i = 0; i < size.Width; i++)
                        predictor[j * size.Width + i] = previous[plane][
                            Math.Clamp(shiftedY + j, 0, referenceRows - 1) * referenceStride +
                            Math.Clamp(shiftedX + i, 0, referenceColumns - 1)];
            }
            var residual = new int[size.Area];
            for (int i = 0; i < residual.Length; i++)
                residual[i] = Sample(px + i % size.Width, py + i / size.Width, stride, planeRows, offset) - predictor[i];
            int[] levels = ResidualTransform.QuantizeNativeDct(residual, size, quantizer, color.BitDepth);
            transforms[plane] = new(size, px, py, paddedWidth, predictor, levels);
            skipBlock &= !levels.AsSpan().ContainsAnyExcept(0);
        }
        if (skipped is not null)
        {
            int sx = x / 8, sy = y / 8;
            int context = (sx > 0 && skipped[sy, sx - 1] ? 1 : 0) + (sy > 0 && skipped[sy - 1, sx] ? 1 : 0);
            writer.Write(skipBlock ? 1 : 0, interSkip![context]);
            skipped[sy, sx] = skipBlock;
        }
        int max = (1 << color.BitDepth) - 1;
        Span<int> reconstructionResidual = stackalloc int[64];
        for (int plane = 0; plane < transforms.Length; plane++)
        {
            var (size, px, py, paddedWidth, predictor, levels) = transforms[plane];
            if (skipBlock) coefficients.ClearBlock(plane, px, py, size.Width, size.Height);
            else coefficients.Write(levels, plane, px, py, size, inter: inter);
            Span<int> residual = reconstructionResidual[..size.Area];
            if (levels.AsSpan().ContainsAnyExcept(0))
                ResidualTransform.ReconstructInto(levels, residual, size, quantizer, 1, 0, [], color.BitDepth);
            else residual.Clear();
            var reconstructed = lossyReconstruction![plane];
            for (int j = 0; j < size.Height; j++)
                for (int i = 0; i < size.Width; i++)
                {
                    int at = j * size.Width + i;
                    reconstructed[(py + j) * paddedWidth + px + i] = Math.Clamp(predictor[at] + residual[at], 0, max);
                }
        }
    }

    private VideoMotion FindTranslation()
    {
        int stride = columns * 8;
        var best = default(VideoMotion);
        long bestError = Error(0, 0);
        for (int dy = -4; dy <= 4; dy += 2)
            for (int dx = -4; dx <= 4; dx += 2)
            {
                if (dx == 0 && dy == 0) continue;
                long error = Error(dx, dy);
                if (error < bestError)
                {
                    bestError = error;
                    best = new(dx * 4, dy * 4);
                }
            }
        return best;

        long Error(int dx, int dy)
        {
            long error = 0;
            var reference = previous![0];
            for (int y = 0; y < height; y += 4)
                for (int x = 0; x < width; x += 4)
                {
                    int predicted = reference[Math.Clamp(y + dy, 0, height - 1) * stride + Math.Clamp(x + dx, 0, width - 1)];
                    error += Math.Abs(Sample(x, y, width, height, 0) - predicted);
                }
            return error;
        }
    }

    private int Sample(int x, int y, int stride, int rows, int offset)
    {
        int index = offset + Math.Min(y, rows - 1) * stride + Math.Min(x, stride - 1);
        return color.BitDepth == 8 ? pixels[index] : pixels[index * 2] | (pixels[index * 2 + 1] << 8);
    }

    private static void ForwardWalshHadamard(ref int x0, ref int x1, ref int x2, ref int x3)
    {
        int a = x0 + x1, d = x3 - x2;
        int half = (a - d) >> 1;
        int b = half - x1, c = half - x2;
        x0 = a - c;
        x1 = c;
        x2 = d + b;
        x3 = b;
    }
}
