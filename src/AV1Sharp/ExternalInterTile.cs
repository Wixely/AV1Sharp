using System.Buffers;
using System.Numerics;
using static AV1Sharp.AvifDecoder;

namespace AV1Sharp;

internal sealed partial class ResidualTile
{
    internal void DecodeExternalInter(ReadOnlySpan<byte> tile, Av1ExternalInterHeader header, byte[]?[] references, byte[] output,
        Av1FrameCdfs? loadCdfs, Av1FrameCdfs? saveCdfs, Av1MotionField? estimatedMotion, Av1MotionField? savedMotion,
        IntraFrameReconstruction? frame, int originX, int originY, byte[,]? previousSegments, byte[,]? savedSegments)
    {
        reconstructed = new int[header.Coding.Monochrome ? 1 : 3][];
        try
        {
            for (int plane = 0; plane < reconstructed.Length; plane++)
                reconstructed[plane] = ArrayPool<int>.Shared.Rent(strides[plane] * heights[plane]);
            ReadExternalInterTile(tile, header, references, loadCdfs, saveCdfs, estimatedMotion, savedMotion, frame, originX, originY,
                previousSegments, savedSegments);
            if (frame is null) WritePlanes(output, header.Coding.BitDepth);
        }
        finally
        {
            foreach (int[]? plane in reconstructed)
                if (plane is not null) ArrayPool<int>.Shared.Return(plane, clearArray: true);
            reconstructed = [];
        }
    }

    private void ReadExternalInterTile(ReadOnlySpan<byte> tile, Av1ExternalInterHeader header, byte[]?[] references,
        Av1FrameCdfs? loadCdfs, Av1FrameCdfs? saveCdfs, Av1MotionField? estimatedMotion, Av1MotionField? savedMotion,
        IntraFrameReconstruction? frame, int originX, int originY, byte[,]? previousSegments, byte[,]? savedSegments)
    {
        intraHeader = header.Coding;
        PrepareIntraCoding(0, originX, originY);
        int sampleMax = (1 << header.Coding.BitDepth) - 1;
        int chromaScaleX = subsampled ? 2 : 1, chromaScaleY = subsampledY ? 2 : 1;
        int miWidth = strides[0] / 4, miHeight = heights[0] / 4;
        var blocks = intraBlocks!;
        var transformSizes = new Av1TransformSize[miHeight, miWidth];
        var transformTypes = new byte[miHeight, miWidth];
        var transforms = new IntraDecodeBuffers?[19];
        var segmentation = savedSegments is not null ? new InterSegmentation(header.Coding, previousSegments, savedSegments,
            segmentCdfs, miWidth, miHeight, originX / 4, originY / 4) : null;
        var split = BinaryCdfs(VideoTransformTree.SplitCumulative);
        var motion = new ExternalInterMotion(header, blocks, estimatedMotion, originX, originY);
        var referenceSyntax = new ExternalInterReferences();
        coefficients.TrackTransformMagnitudes = true;
        var skip = intraSkipCdfs!;
        var skipModeCdf = BinaryCdfs(CompoundSkipCdf);
        var isInter = BinaryCdfs([806, 16662, 20186, 26538]);
        AdaptiveCdf[] intraModes =
        [
            new([22801, 23489, 24293, 24756, 25601, 26123, 26606, 27418, 27945, 29228, 29685, 30349, 32768]),
            new([18673, 19845, 22631, 23318, 23950, 24649, 25527, 27364, 28152, 29701, 29984, 30852, 32768]),
            new([19770, 20979, 23396, 23939, 24241, 24654, 25136, 27073, 27830, 29360, 29730, 30659, 32768]),
            new([20155, 21301, 22838, 23178, 23261, 23533, 23703, 24804, 25352, 26575, 27016, 28049, 32768])
        ];
        if (loadCdfs is not null) TransferCdfs(loadCdfs, save: false);
        var reader = new SymbolReader(tile, updateCdf: !header.DisableCdfUpdate);
        int unit = header.Coding.SuperblockSize / 4;
        Action<SymbolReader, int, int, int, int> readBlock = ReadPrediction;
        for (int y = 0; y < (height + 3) / 4; y += unit)
            for (int x = 0; x < (width + 3) / 4; x += unit)
            {
                StartDecodedSuperblock(x * 4, y * 4);
                readDeltas = deltaQuantizer is not null;
                restorationReader?.Read(reader, x * 4, y * 4, unit * 4);
                ReadPartition(reader, x, y, unit, readBlock);
            }
        reader.Finish();
        if (saveCdfs is not null) TransferCdfs(saveCdfs, save: true);
        if (savedMotion is not null) motion.Save(savedMotion);
        if (frame is null)
            LoopFilters.ApplyIntra(reconstructed, strides, heights, width, height, subsampled, blocks, header.Coding, cdefPresets, transformSizes);
        else
            frame.AddTile(originX, originY, reconstructed, strides, heights, blocks, cdefPresets, transformSizes);

        void TransferCdfs(Av1FrameCdfs state, bool save)
        {
            TransferIntraCdfs(state, save);
            state.Transfer(nameof(split), save, split);
            state.Transfer(nameof(isInter), save, isInter);
            state.Transfer(nameof(intraModes), save, intraModes);
            state.Transfer(nameof(skipModeCdf), save, skipModeCdf);
            segmentation?.TransferCdfs(state, save);
            referenceSyntax.TransferCdfs(state, save);
            motion.TransferCdfs(state, save);
        }

        void ReadPrediction(SymbolReader symbols, int x, int y, int blockWidth, int blockHeight)
        {
            if (x >= miWidth || y >= miHeight) return;
            var left = x > 0 ? motion.At(x - 1, y) : default;
            var above = y > 0 ? motion.At(x, y - 1) : default;
            int skipContext = (x > 0 && blocks[y, x - 1].Skipped ? 1 : 0) +
                (y > 0 && blocks[y - 1, x].Skipped ? 1 : 0);
            int skipModeContext = (left.SkipMode ? 1 : 0) + (above.SkipMode ? 1 : 0);
            bool segmentBeforeSkip = header.Coding.Segmentation.BeforeSkip;
            int segment = segmentBeforeSkip ? segmentation!.Read(symbols, x, y, blockWidth, blockHeight, skipped: false) : 0;
            var segmentMode = segmentBeforeSkip ? header.Coding.Segmentation.Modes[segment] : default;
            bool skipMode = !segmentMode.BeforeSkip && header.SkipReferences.HasValue && blockWidth >= 2 && blockHeight >= 2 &&
                symbols.Read(skipModeCdf[skipModeContext]) != 0;
            bool skipped = skipMode || segmentMode.Skip || symbols.Read(skip[skipContext]) != 0;
            if (!segmentBeforeSkip && segmentation is not null)
                segment = segmentation.Read(symbols, x, y, blockWidth, blockHeight, skipped);
            int segmentDelta = segmentation is null ? 0 : header.Coding.SegmentDeltas[segment];
            if (!skipped && cdefPresets is { } presets && presets[y / 16, x / 16] == 0)
            {
                byte preset = (byte)(symbols.Literal(header.Coding.CdefBits) + 1);
                for (int row = y / 16; row < Math.Min(presets.GetLength(0), y / 16 + Math.Max(1, blockHeight / 16)); row++)
                    for (int col = x / 16; col < Math.Min(presets.GetLength(1), x / 16 + Math.Max(1, blockWidth / 16)); col++)
                        presets[row, col] = preset;
            }
            if (readDeltas)
            {
                if (skipped && blockWidth == unit && blockHeight == unit) readDeltas = false;
                else ReadBlockDeltas(symbols);
            }
            quantizer = Math.Clamp(currentQuantizer + segmentDelta, 0, 255);
            bool lossless = header.Coding.IsLosslessSegment(segment);
            bool signalTransformType = header.Coding.SignalsTransformType(segment);
            bool leftIntra = x > 0 && left.References.IsIntra, aboveIntra = y > 0 && above.References.IsIntra;
            int intraNeighborCount = (leftIntra ? 1 : 0) + (aboveIntra ? 1 : 0);
            int interContext = x > 0 && y > 0 ? (intraNeighborCount == 2 ? 3 : intraNeighborCount) : 2 * intraNeighborCount;
            bool predicted = skipMode || (segmentMode.Reference is int reference ? reference != 0 :
                segmentMode.GlobalMotion || symbols.Read(isInter[interContext]) != 0);
            if (!predicted)
            {
                int group = InterFrameIntraGroup(blockWidth, blockHeight);
                ReadIntraBlock(symbols, x, y, blockWidth, blockHeight, symbols.Read(intraModes[group]), skipped, segmentDelta, segment);
                var intra = blocks[y, x];
                for (int row = y; row < Math.Min(y + blockHeight, miHeight); row++)
                    for (int col = x; col < Math.Min(x + blockWidth, miWidth); col++)
                        transformSizes[row, col] = new(intra.TransformWidth, intra.TransformHeight);
                return;
            }
            var pair = skipMode
                ? new ExternalInterReferences.Pair(header.SkipReferences!.Value.First, header.SkipReferences.Value.Second)
                : segmentMode.Reference is int forcedReference ? new(forcedReference)
                : segmentMode.ForcesGlobalInterMode ? new(1)
                : referenceSyntax.Read(symbols, header.ReferenceSelect && blockWidth >= 2 && blockHeight >= 2,
                    above.References, left.References, y > 0, x > 0);
            var prediction = motion.Read(symbols, x, y, blockWidth, blockHeight, pair, skipMode, referenceSyntax,
                forceGlobal: segmentMode.ForcesGlobalInterMode);
            bool wedgeIntra = prediction.IntraBlend is { Active: true, WedgeIndex: >= 0 };
            byte[]? blendMask = prediction.BlendMask.Active || wedgeIntra ? new byte[blockWidth * blockHeight * 16] : null;
            if (wedgeIntra) Av1WedgeMask.Write(blendMask!, blockWidth * 4, blockHeight * 4, prediction.IntraBlend.WedgeIndex, false);
            Predict(0, x * 4, y * 4, blockWidth * 4, blockHeight * 4, prediction);
            var luma = lossless ? new Av1TransformSize(4, 4)
                : new(Math.Min(blockWidth * 4, 64), Math.Min(blockHeight * 4, 64));
            bool hasChroma = !header.Coding.Monochrome && (chromaScaleX == 1 || blockWidth > 1 || (x & 1) != 0) &&
                (chromaScaleY == 1 || blockHeight > 1 || (y & 1) != 0);
            if (hasChroma)
            {
                int baseX = x & ~(chromaScaleX - 1), baseY = y & ~(chromaScaleY - 1);
                int across = blockWidth == 1 ? chromaScaleX : 1, down = blockHeight == 1 ? chromaScaleY : 1;
                int w = 4 * blockWidth / chromaScaleX, h = 4 * blockHeight / chromaScaleY;
                bool intra = false;
                for (int row = 0; row < down; row++)
                    for (int col = 0; col < across; col++)
                        if ((baseX + col < x || baseY + row < y) && blocks[baseY + row, baseX + col].Reference == 0)
                            intra = true;
                if (intra)
                    for (int plane = 1; plane < 3; plane++)
                        Predict(plane, baseX * 4 / chromaScaleX, baseY * 4 / chromaScaleY, Math.Max(4, w), Math.Max(4, h), prediction);
                else for (int row = 0; row < down; row++)
                    for (int col = 0; col < across; col++)
                    {
                        int mx = baseX + col, my = baseY + row;
                        bool current = mx >= x && my >= y;
                        var piece = current ? prediction : motion.At(mx, my);
                        for (int plane = 1; plane < 3; plane++)
                            Predict(plane, baseX * 4 / chromaScaleX + col * w, baseY * 4 / chromaScaleY + row * h, w, h, piece);
                    }
            }
            int endY = Math.Min(y + blockHeight, miHeight), endX = Math.Min(x + blockWidth, miWidth);
            for (int row = y; row < endY; row += luma.Height / 4)
                for (int col = x; col < endX; col += luma.Width / 4)
                    ReadTransformSize(col, row, luma, 0);
            for (int row = y; row < endY; row += 16)
                for (int col = x; col < endX; col += 16)
                    ReadResidualChunk(col, row);
            MarkDecoded(0, x * 4, y * 4, blockWidth * 4, blockHeight * 4);
            if (hasChroma)
            {
                int chromaX = x / chromaScaleX * 4, chromaY = y / chromaScaleY * 4;
                int chromaWidth = Math.Max(4, blockWidth * 4 / chromaScaleX);
                int chromaHeight = Math.Max(4, blockHeight * 4 / chromaScaleY);
                MarkDecoded(1, chromaX, chromaY, chromaWidth, chromaHeight);
                MarkDecoded(2, chromaX, chromaY, chromaWidth, chromaHeight);
            }
            var block = new IntraBlock((byte)blockWidth, (byte)blockHeight, (byte)(prediction.UsesGlobalMotion ? 0 : 1),
                0, (byte)segment, 0, 0, skipped, (byte)pair.First, currentDeblocking);
            for (int row = y; row < Math.Min(y + blockHeight, miHeight); row++)
                for (int col = x; col < Math.Min(x + blockWidth, miWidth); col++)
                    blocks[row, col] = block;

            void ReadTransformSize(int col, int row, Av1TransformSize size, int depth)
            {
                if (col >= miWidth || row >= miHeight) return;
                bool subdivide = false;
                if (!skipped && !lossless && header.Coding.SelectTransformSize && size.Area != 16 && depth < 2)
                {
                    int aboveWidth = row == 0 ? 64 : row == y && blocks[row - 1, col] is { Skipped: true, Reference: > 0 }
                        ? blocks[row - 1, col].Width * 4 : transformSizes[row - 1, col].Width;
                    int leftHeight = col == 0 ? 64 : col == x && blocks[row, col - 1] is { Skipped: true, Reference: > 0 }
                        ? blocks[row, col - 1].Height * 4 : transformSizes[row, col - 1].Height;
                    int context = (4 - luma.MaxLog) * 6 + (size.MaxLog == luma.MaxLog ? 0 : 3) +
                        (aboveWidth < size.Width ? 1 : 0) + (leftHeight < size.Height ? 1 : 0);
                    subdivide = symbols.Read(split[context]) != 0;
                }
                int nextRow = Math.Min(miHeight, row + size.Height / 4), nextCol = Math.Min(miWidth, col + size.Width / 4);
                var child = subdivide ? size.Split() : new(4, 4);
                for (int ty = row; ty < nextRow; ty += child.Height / 4)
                    for (int tx = col; tx < nextCol; tx += child.Width / 4)
                        if (subdivide) ReadTransformSize(tx, ty, child, depth + 1);
                        else transformSizes[ty, tx] = size;
            }

            void ReadResidualChunk(int col, int row)
            {
                int right = Math.Min(endX, col + 16), bottom = Math.Min(endY, row + 16);
                if (lossless)
                {
                    for (int ty = row; ty < bottom; ty++)
                        for (int tx = col; tx < right; tx++)
                        {
                            int transform = 1;
                            ReadResidual(0, tx * 4, ty * 4, new(4, 4), ref transform);
                            transformTypes[ty, tx] = 1;
                        }
                }
                else ReadLumaTree(col, row, Math.Min(blockWidth, 16), Math.Min(blockHeight, 16));
                if (hasChroma)
                {
                    var uv = lossless ? new Av1TransformSize(4, 4)
                        : new(Math.Clamp(blockWidth * 4 / chromaScaleX, 4, 32), Math.Clamp(blockHeight * 4 / chromaScaleY, 4, 32));
                    for (int plane = 1; plane < 3; plane++)
                        for (int ty = row & ~(chromaScaleY - 1); ty < bottom; ty += uv.Height * chromaScaleY / 4)
                            for (int tx = col & ~(chromaScaleX - 1); tx < right; tx += uv.Width * chromaScaleX / 4)
                            {
                                int transform = transformTypes[Math.Max(y, ty), Math.Max(x, tx)];
                                if (transform > 1 && (header.Coding.ReducedTransforms || uv.MaxLog >= 3 ||
                                    uv.MinLog == 2 && transform is >= ResidualTransform.VerticalAdst and <= ResidualTransform.HorizontalFlipAdst))
                                    transform = 1;
                                ReadResidual(plane, tx * 4 / chromaScaleX, ty * 4 / chromaScaleY, uv, ref transform);
                            }
                }

                void ReadLumaTree(int tx, int ty, int w, int h)
                {
                    if (tx >= right || ty >= bottom) return;
                    var size = transformSizes[ty, tx];
                    if (size.Width != w * 4 || size.Height != h * 4)
                    {
                        var child = new Av1TransformSize(w * 4, h * 4).Split();
                        int w4 = child.Width / 4, h4 = child.Height / 4;
                        for (int py = ty; py < ty + h; py += h4)
                            for (int px = tx; px < tx + w; px += w4)
                                ReadLumaTree(px, py, w4, h4);
                        return;
                    }
                    int transform = 1;
                    ReadResidual(0, tx * 4, ty * 4, size, ref transform);
                    for (int py = ty; py < Math.Min(bottom, ty + h); py++)
                        for (int px = tx; px < Math.Min(right, tx + w); px++)
                            transformTypes[py, px] = (byte)transform;
                }
            }

            void ReadResidual(int plane, int pixelX, int pixelY, Av1TransformSize size, ref int transform)
            {
                if (skipped)
                {
                    coefficients.ClearBlock(plane, pixelX, pixelY, size.Width, size.Height);
                    return;
                }
                var scratch = transforms[size.Index] ??= new(size);
                int scaleX = plane == 0 ? 1 : chromaScaleX, scaleY = plane == 0 ? 1 : chromaScaleY;
                bool smallerThanBlock = size.Width < blockWidth * 4 / scaleX || size.Height < blockHeight * 4 / scaleY;
                int end = coefficients.ReadInto(symbols, plane, pixelX, pixelY, size, 0, ref transform, true,
                    scratch.Levels, split: smallerThanBlock, lossless: lossless, reducedInterTransforms: header.Coding.ReducedTransforms,
                    signalTransformType: signalTransformType);
                if (end == 0)
                {
                    if (plane == 0) transform = 1;
                    return;
                }
                ReconstructResidual(scratch, plane, size, transform, end, header.Coding, lossless);
                int stride = strides[plane], rows = heights[plane];
                int[] pixels = reconstructed[plane];
                for (int py = 0; py < Math.Min(size.Height, rows - pixelY); py++)
                    for (int px = 0; px < Math.Min(size.Width, stride - pixelX); px++)
                    {
                        int i = (pixelY + py) * stride + pixelX + px;
                        pixels[i] = Math.Clamp(pixels[i] + scratch.Residual[py * size.Width + px], 0, sampleMax);
                    }
            }

            void Predict(int plane, int px, int py, int w, int h, ExternalInterMotion.Prediction piece)
            {
                var firstSize = header.ReferenceSizes[piece.References.First];
                var secondSize = header.ReferenceSizes[piece.References.Second];
                PredictInterPlane(ReferencePicture(piece.References.First), firstSize,
                    piece.References.IsCompound ? ReferencePicture(piece.References.Second) : null, secondSize,
                    plane, px, py, w, h, piece, blendMask, originX, originY);
                if (piece.IntraBlend.Active) BlendIntra(plane, px, py, w, h, piece.IntraBlend.Mode);
                if (piece.Overlap)
                {
                    if (y > 0 && w * h >= 64) BlendOverlap(plane, w, h, true);
                    if (x > 0) BlendOverlap(plane, w, h, false);
                }
            }

            void BlendIntra(int plane, int px, int py, int w, int h, int mode)
            {
                int scaleX = plane == 0 ? 1 : chromaScaleX, scaleY = plane == 0 ? 1 : chromaScaleY;
                int stride = strides[plane], rows = heights[plane];
                int[] pixels = reconstructed[plane];
                Span<int> intra = stackalloc int[w * h];
                IntraSpatialPrediction.Predict(pixels, stride, rows, px, py, w, h, mode == 3 ? 9 : mode, intra, header.Coding.BitDepth);
                int step = 128 / Math.Max(w, h);
                for (int dy = 0; dy < Math.Min(h, rows - py); dy++)
                    for (int dx = 0; dx < Math.Min(w, stride - px); dx++)
                    {
                        int weight = mode == 0 ? 32 : IntraBlendWeights[step * (mode == 1 ? dy : mode == 2 ? dx : Math.Min(dx, dy))];
                        if (wedgeIntra)
                        {
                            int rowStride = w * scaleX, sum = 0;
                            for (int dy2 = 0; dy2 < scaleY; dy2++)
                                for (int dx2 = 0; dx2 < scaleX; dx2++)
                                    sum += blendMask![(dy * scaleY + dy2) * rowStride + dx * scaleX + dx2];
                            int count = scaleX * scaleY;
                            weight = (sum + count / 2) / count;
                        }
                        int i = (py + dy) * stride + px + dx;
                        pixels[i] = (weight * intra[dy * w + dx] + (64 - weight) * pixels[i] + 32) >> 6;
                    }
            }

            void BlendOverlap(int plane, int w, int h, bool fromAbove)
            {
                int scale = plane == 0 ? 1 : chromaScaleX, scaleY = plane == 0 ? 1 : chromaScaleY;
                int limit = Math.Min(4, BitOperations.Log2((uint)(fromAbove ? blockWidth : blockHeight)));
                int extent = fromAbove ? Math.Min(blockWidth, miWidth - x) : Math.Min(blockHeight, miHeight - y);
                int depth = Math.Min((fromAbove ? h : w) / 2, 32 / (fromAbove ? scaleY : scale));
                var mask = VideoOverlap.Mask(depth);
                Span<int> overlap = stackalloc int[(fromAbove ? w : h) * depth];
                for (int i = 0, count = 0; i < extent && count < limit;)
                {
                    int col = fromAbove ? (x + i) | 1 : x - 1, row = fromAbove ? y - 1 : (y + i) | 1;
                    var block = blocks[row, col];
                    var neighbor = motion.At(col, row);
                    int step = Math.Clamp((int)(fromAbove ? block.Width : block.Height), 2, 16);
                    if (!neighbor.References.IsIntra)
                    {
                        count++;
                        int wide = fromAbove ? Math.Min(w, step * 4 / scale) : depth;
                        int tall = fromAbove ? depth : Math.Min(h, step * 4 / scaleY);
                        int px = (x + (fromAbove ? i : 0)) * 4 / scale, py = (y + (fromAbove ? 0 : i)) * 4 / scaleY;
                        byte[] picture = ReferencePicture(neighbor.References.First);
                        var referenceSize = header.ReferenceSizes[neighbor.References.First];
                        PredictReference(picture, referenceSize, plane, px + originX / scale, py + originY / scaleY,
                            wide, tall, neighbor.Vector, neighbor.Filter, neighbor.VerticalFilter, overlap, compound: false);
                        int[] current = reconstructed[plane];
                        int stride = strides[plane];
                        for (int dy = 0; dy < Math.Min(tall, heights[plane] - py); dy++)
                            for (int dx = 0; dx < Math.Min(wide, stride - px); dx++)
                            {
                                int at = (py + dy) * stride + px + dx;
                                int weight = mask[fromAbove ? dy : dx];
                                current[at] = (weight * current[at] + (64 - weight) * overlap[dy * wide + dx] + 32) >> 6;
                            }
                    }
                    i += step;
                }
            }

            byte[] ReferencePicture(int id)
            {
                Require(id is >= 1 and <= 7);
                return references[header.Slots[id - 1]] ?? throw new InvalidDataException("Missing AV1 reference picture.");
            }
        }
    }

    private static AdaptiveCdf[] BinaryCdfs(int[] cumulative) =>
        cumulative.Select(value => new AdaptiveCdf([value, 32768])).ToArray();

    private static ReadOnlySpan<byte> IntraBlendWeights =>
    [
        60, 58, 56, 54, 52, 50, 48, 47, 45, 44, 42, 41, 39, 38, 37, 35,
        34, 33, 32, 31, 30, 29, 28, 27, 26, 25, 24, 23, 22, 22, 21, 20,
        19, 19, 18, 18, 17, 16, 16, 15, 15, 14, 14, 13, 13, 12, 12, 12,
        11, 11, 10, 10, 10, 9, 9, 9, 8, 8, 8, 8, 7, 7, 7, 7,
        6, 6, 6, 6, 6, 5, 5, 5, 5, 5, 4, 4, 4, 4, 4, 4,
        4, 4, 3, 3, 3, 3, 3, 3, 3, 3, 3, 2, 2, 2, 2, 2,
        2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 1, 1, 1, 1, 1, 1,
        1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1
    ];

    private static int InterFrameIntraGroup(int width, int height) =>
        ((ReadOnlySpan<byte>)[0, 0, 0, 1, 1, 1, 2, 2, 2, 3, 3, 3, 3, 3, 3, 3, 0, 0, 1, 1, 2, 2])[IntraBlockIndex(width, height)];

    private void PredictInterPlane(byte[] source, Av1ReferenceSize firstSize, byte[]? second, Av1ReferenceSize secondSize,
        int plane, int x, int y, int w, int h,
        ExternalInterMotion.Prediction prediction, byte[]? blendMask, int originX, int originY)
    {
        bool warp = prediction.Warp.Valid && w >= 8 && h >= 8 && !IsScaled(firstSize);
        bool moving = prediction.Vector != default || second is not null || warp || IsScaled(firstSize);
        int bitDepth = intraHeader!.BitDepth, bytes = bitDepth == 8 ? 1 : 2;
        int max = (1 << bitDepth) - 1, postRound = bitDepth == 12 ? 2 : 4;
        int div = plane == 0 || !subsampled ? 1 : 2, divY = plane == 0 || !subsampledY ? 1 : 2;
        var (planeWidth, planeHeight, offset) = ReferencePlane(firstSize, plane, div, divY, bytes);
        int sourceX = x + originX / div, sourceY = y + originY / divY;
        int planeLength = planeWidth * planeHeight * bytes;
        int stride = strides[plane];
        int end = Math.Min(x + w, stride);
        int[] destination = reconstructed[plane];
        Span<int> samples = moving ? stackalloc int[w * h] : [];
        if (warp)
            prediction.Warp.Predict(source.AsSpan(offset, planeLength), planeWidth, planeHeight,
                sourceX, sourceY, w, h, div == 1 ? 0 : 1, samples, bitDepth, subsamplingY: divY == 1 ? 0 : 1,
                compound: second is not null);
        else if (moving)
            PredictReference(source, firstSize, plane, sourceX, sourceY, w, h, prediction.Vector, prediction.Filter,
                prediction.VerticalFilter, samples, compound: second is not null);
        if (second is not null)
        {
            Span<int> other = stackalloc int[w * h];
            if (prediction.SecondWarp.Valid && w >= 8 && h >= 8 && !IsScaled(secondSize))
            {
                var (secondWidth, secondHeight, secondOffset) = ReferencePlane(secondSize, plane, div, divY, bytes);
                prediction.SecondWarp.Predict(second.AsSpan(secondOffset, secondWidth * secondHeight * bytes), secondWidth,
                    secondHeight, sourceX, sourceY, w, h, div == 1 ? 0 : 1, other, bitDepth, subsamplingY: divY == 1 ? 0 : 1,
                    compound: true);
            }
            else
                PredictReference(second, secondSize, plane, sourceX, sourceY, w, h, prediction.SecondVector, prediction.Filter,
                    prediction.VerticalFilter, other, compound: true);
            if (blendMask is null)
            {
                int firstWeight = prediction.BlendMask.FirstWeight;
                if (firstWeight == 0) firstWeight = 8;
                for (int i = 0; i < samples.Length; i++)
                    samples[i] = Blend(samples[i], other[i], firstWeight * 4);
            }
            else if (plane == 0)
            {
                var mask = prediction.BlendMask;
                if (mask.WedgeIndex >= 0) Av1WedgeMask.Write(blendMask, w, h, mask.WedgeIndex, mask.Invert);
                else ExternalInterReferences.FillDifferenceMask(blendMask, samples, other, bitDepth - 8 + postRound, mask.Invert);
                for (int i = 0; i < samples.Length; i++) samples[i] = Blend(samples[i], other[i], blendMask[i]);
            }
            else
                for (int row = 0; row < h; row++)
                    for (int col = 0; col < w; col++)
                    {
                        int index = row * w + col, maskStride = w * div, maskAt = row * divY * maskStride + col * div;
                        int sum = 0;
                        for (int dy = 0; dy < divY; dy++)
                            for (int dx = 0; dx < div; dx++) sum += blendMask[maskAt + dy * maskStride + dx];
                        int count = div * divY;
                        int weight = (sum + count / 2) / count;
                        samples[index] = Blend(samples[index], other[index], weight);
                    }
        }
        for (int row = y; row < Math.Min(y + h, heights[plane]); row++)
        {
            int start = offset / bytes + Math.Min(row + originY / divY, planeHeight - 1) * planeWidth;
            for (int col = x; col < end; col++)
                destination[row * stride + col] = moving ? samples[(row - y) * w + col - x] :
                    ReadSample(source, start + Math.Min(col + originX / div, planeWidth - 1), bytes);
        }

        int Blend(int first, int second, int weight) =>
            Math.Clamp((weight * first + (64 - weight) * second + (1 << (5 + postRound))) >> (6 + postRound), 0, max);
    }

    private void PredictReference(byte[] samples, Av1ReferenceSize reference, int plane, int x, int y, int width, int height,
        VideoMotion motion, int filter, int verticalFilter, Span<int> prediction, bool compound)
    {
        int scaleX = plane == 0 || !subsampled ? 1 : 2, scaleY = plane == 0 || !subsampledY ? 1 : 2;
        int depth = intraHeader!.BitDepth, bytes = depth > 8 ? 2 : 1;
        var (stride, rows, offset) = ReferencePlane(reference, plane, scaleX, scaleY, bytes);
        var source = samples.AsSpan(offset, stride * rows * bytes);
        if (IsScaled(reference))
        {
            Require(2 * intraHeader.Width >= reference.Width && 2 * intraHeader.Height >= reference.Height &&
                intraHeader.Width <= 16 * reference.Width && intraHeader.Height <= 16 * reference.Height);
            VideoInterpolation.PredictScaled(source, stride, rows, x, y, width, height, motion, scaleX, scaleY, filter,
                verticalFilter, prediction, compound, depth, reference, intraHeader.Width, intraHeader.Height);
        }
        else
            VideoInterpolation.PredictRectangle(source, stride, rows, x, y, width, height, motion, scaleX, filter, prediction,
                compound, depth, scaleY, verticalFilter);
    }

    private bool IsScaled(Av1ReferenceSize reference) =>
        reference.Width != intraHeader!.Width || reference.Height != intraHeader.Height;

    private static (int Width, int Height, int Offset) ReferencePlane(Av1ReferenceSize reference, int plane, int scaleX, int scaleY, int bytes)
    {
        int width = (reference.Width + scaleX - 1) / scaleX, height = (reference.Height + scaleY - 1) / scaleY;
        int offset = plane == 0 ? 0 : (reference.Width * reference.Height + (plane - 1) * width * height) * bytes;
        return (width, height, offset);
    }
}
