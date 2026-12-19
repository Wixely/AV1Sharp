using System.Buffers;
using System.Numerics;
using static AV1Sharp.AvifDecoder;

namespace AV1Sharp;

internal sealed partial class ResidualTile
{
    private IntraDecodeBuffers?[]? intraDecodeBuffers;
    private AdaptiveCdf[]? intraSkipCdfs;
    private Av1IntraHeader? intraHeader;
    private IntraPaletteReader? palettes;
    private AdaptiveCdf[][]? intraTransformDepth;
    private AdaptiveCdf[]? filterIntra;
    private AdaptiveCdf? filterIntraMode;
    private AdaptiveCdf[]? chromaWithoutCfl;
    private ChromaLumaEdge? decodedLumaEdge;
    private uint[]? decodedSuperblock;
    private int decodedSuperblockX, decodedSuperblockY;
    private IntraBlock[,]? intraBlocks;
    private bool filterIntraPicture;
    private AdaptiveCdf? deltaQuantizer;
    private AdaptiveCdf[]? deltaDeblocking;
    private Av1BlockDeblocking currentDeblocking;
    private int currentQuantizer;
    private bool readDeltas;
    private byte[,]? cdefPresets;
    private Av1Restoration.TileReader? restorationReader;
    private AdaptiveCdf? blockCopyFlag;
    private ExternalInterMotion? blockCopyMotion;
    private Av1TransformSize[,]? blockCopySizes;
    private byte[,]? blockCopyTypes;
    private AdaptiveCdf[]? blockCopySplit;

    internal void DecodeVideoIntra(ReadOnlySpan<byte> tile, Span<byte> picture, int level, int primary, Av1IntraHeader? header = null,
        IntraFrameReconstruction? frame = null, int tileX = 0, int tileY = 0, Av1FrameCdfs? saveCdfs = null,
        byte[,]? savedSegments = null)
    {
        intraHeader = header;
        reconstructed = new int[header?.Monochrome == true ? 1 : 3][];
        try
        {
            for (int plane = 0; plane < reconstructed.Length; plane++)
                reconstructed[plane] = ArrayPool<int>.Shared.Rent(strides[plane] * heights[plane]);
            var reader = new SymbolReader(tile, updateCdf: header?.DisableCdfUpdate != true);
            ReadIntraTile(reader, level, tileX, tileY);
            reader.Finish();
            if (saveCdfs is not null) TransferIntraCdfs(saveCdfs, save: true);
            if (savedSegments is not null)
                for (int row = 0; row < intraBlocks!.GetLength(0); row++)
                    for (int col = 0; col < intraBlocks.GetLength(1); col++)
                        savedSegments[tileY / 4 + row, tileX / 4 + col] = intraBlocks[row, col].Segment;
            if (frame is not null)
            {
                frame.AddTile(tileX, tileY, reconstructed, strides, heights, intraBlocks!, cdefPresets);
                return;
            }
            if (header is not null)
                LoopFilters.ApplyIntra(reconstructed, strides, heights, width, height, subsampled, intraBlocks!, header, cdefPresets);
            else if (level != 0 || primary != 0)
            {
                int[,]? skips = null;
                if (primary != 0)
                {
                    skips = videoBuffers?.IntraSkips ?? new int[blockSizes.GetLength(0), blockSizes.GetLength(1)];
                    LoopFilters.MarkCdefSkips(intraBlocks!, skips);
                }
                LoopFilters.Apply(reconstructed[0], strides[0], width, height, blockSizes, level, primary, skips);
            }
            WritePlanes(picture, header?.BitDepth ?? 8);
        }
        finally
        {
            foreach (int[]? plane in reconstructed)
                if (plane is not null) ArrayPool<int>.Shared.Return(plane, clearArray: true);
            reconstructed = [];
        }
    }

    private void ReadIntraTile(SymbolReader reader, int level, int tileX, int tileY)
    {
        PrepareIntraCoding(level, tileX, tileY);
        int superblock = intraHeader?.SuperblockSize ?? 64;
        Action<SymbolReader, int, int, int, int> readBlock = ReadBlock;
        for (int y = 0; y < height; y += superblock)
            for (int x = 0; x < width; x += superblock)
            {
                if (intraHeader is not null) StartDecodedSuperblock(x, y);
                readDeltas = deltaQuantizer is not null;
                restorationReader?.Read(reader, x, y, superblock);
                ReadPartition(reader, x / 4, y / 4, superblock / 4, readBlock);
            }
    }

    private void StartDecodedSuperblock(int x, int y)
    {
        decodedSuperblockX = x;
        decodedSuperblockY = y;
        Array.Clear(decodedSuperblock ??= new uint[3 * 32]);
    }

    private void MarkDecoded(int plane, int x, int y, int width, int height)
    {
        if (decodedSuperblock is null) return;
        int subX = plane == 0 || !subsampled ? 0 : 1, subY = plane == 0 || !subsampledY ? 0 : 1;
        int row = (y - (decodedSuperblockY >> subY)) / 4, column = (x - (decodedSuperblockX >> subX)) / 4;
        uint mask = (uint.MaxValue >> (32 - width / 4)) << column;
        for (int i = 0; i < height / 4; i++) decodedSuperblock[plane * 32 + row + i] |= mask;
    }

    private bool DecodedNeighbour(int plane, int x, int y, int scale, int scaleY)
    {
        if ((uint)x >= (uint)strides[plane] || (uint)y >= (uint)heights[plane]) return false;
        int localX = x - decodedSuperblockX / scale, localY = y - decodedSuperblockY / scaleY;
        int size = intraHeader!.SuperblockSize;
        if (localY < 0) return true;
        if (localY >= size / scaleY) return false;
        if (localX < 0) return true;
        return localX < size / scale &&
            (decodedSuperblock![plane * 32 + localY / 4] & (1u << (localX / 4))) != 0;
    }

    private void PrepareIntraCoding(int level, int tileX, int tileY)
    {
        decodedLumaEdge = null;
        intraSkipCdfs = ProbabilityTables.Skip.Select(value => new AdaptiveCdf([value, 32768])).ToArray();
        intraBlocks = videoBuffers?.IntraBlocks ?? new IntraBlock[heights[0] / 4, strides[0] / 4];
        if (intraHeader?.AllowBlockCopy == true)
        {
            blockCopyFlag = new([30531, 32768]);
            blockCopyMotion = new(new Av1ExternalInterHeader { Coding = intraHeader }, intraBlocks, null, tileX, tileY);
            if (!intraHeader.Lossless)
            {
                blockCopySizes = new Av1TransformSize[intraBlocks.GetLength(0), intraBlocks.GetLength(1)];
                blockCopyTypes = new byte[intraBlocks.GetLength(0), intraBlocks.GetLength(1)];
                blockCopySplit = VideoTransformTree.SplitCumulative.Select(value => new AdaptiveCdf([value, 32768])).ToArray();
            }
        }
        filterIntraPicture = intraHeader is null && level != 0;
        if (intraHeader is { Cdef.Length: > 0 })
            cdefPresets = new byte[(height + 63) / 64, (width + 63) / 64];
        if (intraHeader?.ScreenContentTools == true)
            palettes = new(heights[0] / 4, strides[0] / 4, intraHeader.BitDepth);
        if (intraHeader?.SelectTransformSize == true)
        {
            coefficients.TrackTransformMagnitudes = true;
            intraTransformDepth = ProbabilityTables.IntraTransformDepth
                .Select(table => table.Select(cdf => new AdaptiveCdf(cdf)).ToArray()).ToArray();
        }
        // A 128-pixel block can span several transforms with the largest transform mode.
        if (intraHeader is { LosslessSegments: > 0 } or { SuperblockSize: 128 }) coefficients.TrackTransformMagnitudes = true;
        if (intraHeader?.FilterIntra == true)
        {
            filterIntra = ProbabilityTables.FilterIntra.Select(value => new AdaptiveCdf([value, 32768])).ToArray();
            filterIntraMode = new(ProbabilityTables.FilterIntraMode);
        }
        currentQuantizer = baseQuantizer;
        currentDeblocking = default;
        if (intraHeader?.DeltaQuantizerShift.HasValue == true) deltaQuantizer = new(ProbabilityTables.DeltaQuantizer);
        if (intraHeader?.DeltaDeblockingShift.HasValue == true)
        {
            int count = intraHeader.SeparateDeblockingDeltas ? (intraHeader.Monochrome ? 2 : 4) : 1;
            deltaDeblocking = Enumerable.Range(0, count).Select(_ => new AdaptiveCdf(ProbabilityTables.DeltaQuantizer)).ToArray();
        }
        if (intraHeader?.Restoration is { } restoration) restorationReader = new(restoration, tileX, tileY);
    }

    private void TransferIntraCdfs(Av1FrameCdfs state, bool save)
    {
        state.Transfer(nameof(partitions), save, partitions);
        state.Transfer(nameof(intraSkipCdfs), save, intraSkipCdfs!);
        state.Transfer(nameof(lumaModes), save, lumaModes);
        state.Transfer(nameof(chromaModes), save, chromaModes);
        state.Transfer(nameof(angleDeltas), save, angleDeltas);
        state.Transfer(nameof(cflSigns), save, cflSigns);
        state.Transfer(nameof(cflAlpha), save, cflAlpha);
        state.Transfer(nameof(segmentCdfs), save, segmentCdfs);
        if (deltaQuantizer is not null) state.Transfer(nameof(deltaQuantizer), save, deltaQuantizer);
        if (deltaDeblocking is not null)
            state.Transfer(intraHeader!.SeparateDeblockingDeltas ? "deltaDeblockingMulti" : nameof(deltaDeblocking), save, deltaDeblocking);
        if (intraTransformDepth is not null) state.Transfer(nameof(intraTransformDepth), save, intraTransformDepth);
        if (filterIntra is not null) state.Transfer(nameof(filterIntra), save, filterIntra);
        if (filterIntraMode is not null) state.Transfer(nameof(filterIntraMode), save, filterIntraMode);
        restorationReader?.TransferCdfs(state, save);
        if (!save)
            chromaWithoutCfl ??= Enumerable.Range(0, 13).Select(i =>
                new AdaptiveCdf(RectangularTransformTables.ChromaWithoutCfl.AsSpan(i * 14, 13).ToArray())).ToArray();
        if (chromaWithoutCfl is not null) state.Transfer(nameof(chromaWithoutCfl), save, chromaWithoutCfl);
        palettes?.TransferCdfs(state, save);
        if (save) coefficients.SaveFrameCdfs(state);
        else coefficients.SetFrameCdfs(state);
    }

    private void ReadPartition(SymbolReader reader, int x, int y, int size, Action<SymbolReader, int, int, int, int> readBlock)
    {
        var blocks = intraBlocks!;
        int columns = blocks.GetLength(1), rows = blocks.GetLength(0);
        if (x >= columns || y >= rows) return;
        if (size == 1)
        {
            readBlock(reader, x, y, 1, 1);
            return;
        }
        int half = size / 2, quarter = size / 4;
        bool hasRows = y + half < rows, hasColumns = x + half < columns;
        int table = BitOperations.Log2((uint)size) - 1;
        int context = (x > 0 && blocks[y, x - 1].Height < size ? 2 : 0) + (y > 0 && blocks[y - 1, x].Width < size ? 1 : 0);
        AdaptiveCdf cdf = partitions[table][context];
        int symbol = 3;
        if (hasRows && hasColumns) symbol = reader.Read(cdf);
        else if (hasRows || hasColumns)
        {
            int[] symbols = hasColumns ? [2, 3, 4, 6, 7, 9] : [1, 3, 4, 5, 6, 8];
            int weight = symbols.Where(symbol => symbol < cdf.Values.Length)
                .Sum(symbol => cdf.Values[symbol] - cdf.Values[symbol - 1]);
            if (reader.Read([32768 - weight, 32768]) == 0) symbol = hasColumns ? 1 : 2;
        }
        switch (symbol)
        {
            case 0:
                readBlock(reader, x, y, size, size);
                break;
            case 1:
                readBlock(reader, x, y, size, half);
                readBlock(reader, x, y + half, size, half);
                break;
            case 2:
                readBlock(reader, x, y, half, size);
                readBlock(reader, x + half, y, half, size);
                break;
            case 3:
                ReadPartition(reader, x, y, half, readBlock);
                ReadPartition(reader, x + half, y, half, readBlock);
                ReadPartition(reader, x, y + half, half, readBlock);
                ReadPartition(reader, x + half, y + half, half, readBlock);
                break;
            case 4:
                readBlock(reader, x, y, half, half);
                readBlock(reader, x + half, y, half, half);
                readBlock(reader, x, y + half, size, half);
                break;
            case 5:
                readBlock(reader, x, y, size, half);
                readBlock(reader, x, y + half, half, half);
                readBlock(reader, x + half, y + half, half, half);
                break;
            case 6:
                readBlock(reader, x, y, half, half);
                readBlock(reader, x, y + half, half, half);
                readBlock(reader, x + half, y, half, size);
                break;
            case 7:
                readBlock(reader, x, y, half, size);
                readBlock(reader, x + half, y, half, half);
                readBlock(reader, x + half, y + half, half, half);
                break;
            case 8:
                for (int i = 0; i < 4; i++) readBlock(reader, x, y + i * quarter, size, quarter);
                break;
            case 9:
                for (int i = 0; i < 4; i++) readBlock(reader, x + i * quarter, y, quarter, size);
                break;
        }
    }

    private int Alpha(SymbolReader reader, int sign, int other) => sign == 0 ? 0 :
        (sign == 1 ? -1 : 1) * (1 + reader.Read(cflAlpha[(sign - 1) * 3 + other]));

    private void ReadBlock(SymbolReader reader, int x, int y, int unitsX, int unitsY) =>
        ReadIntraBlock(reader, x, y, unitsX, unitsY);

    private void ReadIntraBlock(SymbolReader reader, int x, int y, int unitsX, int unitsY, int? interFrameYMode = null,
        bool externallySkipped = false, int externalSegmentDelta = 0, int externalSegment = 0)
    {
        var blocks = intraBlocks!;
        int columns = blocks.GetLength(1), rows = blocks.GetLength(0);
        if (x >= columns || y >= rows) return;
        Require(!filterIntraPicture || (unitsX == unitsY && unitsX is > 1 and <= 8));
        int blockIndex = IntraBlockIndex(unitsX, unitsY);
        var left = x > 0 ? blocks[y, x - 1] : default;
        var top = y > 0 ? blocks[y - 1, x] : default;
        int skipContext = (left.Skipped ? 1 : 0) + (top.Skipped ? 1 : 0);
        var segmentation = interFrameYMode.HasValue ? null : intraHeader?.Segmentation;
        bool segmentBeforeSkip = segmentation?.BeforeSkip == true;
        int segment = segmentBeforeSkip ? ReadSegment(skipped: false, segmentation!) : externalSegment;
        bool skipped = interFrameYMode.HasValue ? externallySkipped :
            (segmentBeforeSkip && segmentation!.Modes[segment].Skip) || reader.Read(intraSkipCdfs![skipContext]) != 0;
        int segmentDelta = externalSegmentDelta;
        if (segmentation is { QuantizerDeltas.Length: > 0 })
        {
            if (!segmentBeforeSkip) segment = ReadSegment(skipped, segmentation);
            segmentDelta = segmentation.QuantizerDeltas[segment];
        }

        int ReadSegment(bool skipped, Av1Segmentation syntax)
        {
            int corner = x > 0 && y > 0 ? blocks[y - 1, x - 1].Segment : -1;
            var (prediction, ctx) = SegmentContext(x > 0 ? left.Segment : -1, y > 0 ? top.Segment : -1, corner);
            if (skipped) return prediction;
            int symbol = reader.Read(segmentCdfs[ctx]);
            Require(symbol < syntax.ActiveSegments);
            return Deinterleave(symbol, prediction, syntax.ActiveSegments);
        }
        if (!skipped && !interFrameYMode.HasValue && cdefPresets is { } presets && presets[y / 16, x / 16] == 0)
        {
            byte preset = (byte)(1 + reader.Literal(intraHeader!.CdefBits));
            int row = y / 16, col = x / 16;
            for (int i = row; i < Math.Min(presets.GetLength(0), row + Math.Max(1, unitsY / 16)); i++)
                for (int j = col; j < Math.Min(presets.GetLength(1), col + Math.Max(1, unitsX / 16)); j++)
                    presets[i, j] = preset;
        }
        if (readDeltas && !interFrameYMode.HasValue)
        {
            if (skipped && unitsX * 4 == intraHeader!.SuperblockSize && unitsX == unitsY) readDeltas = false;
            else ReadBlockDeltas(reader);
        }
        quantizer = Math.Clamp(currentQuantizer + segmentDelta, 0, 255);
        bool lossless = intraHeader?.IsLosslessSegment(segment) == true;
        bool signalTransformType = intraHeader?.SignalsTransformType(segment) != false;
        if (blockCopyFlag is not null && reader.Read(blockCopyFlag) != 0)
        {
            var motion = blockCopyMotion!.Read(reader, x, y, unitsX, unitsY, new(1), skipMode: false, null, blockCopy: true);
            ReadBlockCopy(reader, x, y, unitsX, unitsY, skipped, segment, motion.Vector, lossless);
            return;
        }
        int mode = interFrameYMode ?? reader.Read(lumaModes[ModeContext(top.Mode) * 5 + ModeContext(left.Mode)]);
        int angle = blockIndex >= 3 && mode is >= 1 and <= 8 ? reader.Read(angleDeltas[mode - 1]) - 3 : 0;
        int chromaScale = subsampled ? 2 : 1, chromaScaleY = subsampledY ? 2 : 1;
        bool hasChroma = intraHeader?.Monochrome != true &&
            (chromaScale == 1 || unitsX > 1 || (x & 1) != 0) && (chromaScaleY == 1 || unitsY > 1 || (y & 1) != 0);
        int uv = 0;
        if (hasChroma)
        {
            bool allowCfl = lossless ? unitsX <= chromaScale && unitsY <= chromaScaleY : unitsX <= 8 && unitsY <= 8;
            if (!allowCfl)
                chromaWithoutCfl ??= Enumerable.Range(0, 13).Select(i =>
                    new AdaptiveCdf(RectangularTransformTables.ChromaWithoutCfl.AsSpan(i * 14, 13).ToArray())).ToArray();
            uv = reader.Read(allowCfl ? chromaModes[mode] : chromaWithoutCfl![mode]);
        }
        int uvAngle = blockIndex >= 3 && uv is >= 1 and <= 8 ? reader.Read(angleDeltas[uv - 1]) - 3 : 0;
        bool chromaDc = uv == 0;
        int alphaU = 0, alphaV = 0;
        int[] ac = [];
        if (uv == 13)
        {
            int signs = reader.Read(cflSigns) + 1;
            alphaU = Alpha(reader, signs / 3, signs % 3);
            alphaV = Alpha(reader, signs % 3, signs / 3);
            uv = 0;
        }
        var colors = palettes is not null && blockIndex >= 3 && unitsX <= 16 && unitsY <= 16
            ? palettes.ReadColors(reader, x, y, unitsX, unitsY, mode == 0, hasChroma && chromaDc) : default;
        int filterMode = -1;
        if (mode == 0 && colors.Y is null && unitsX <= 8 && unitsY <= 8 && filterIntra is not null &&
            reader.Read(filterIntra[blockIndex]) != 0)
            filterMode = reader.Read(filterIntraMode!);
        int transformMode = filterMode switch { 1 => 1, 2 => 2, 3 => 6, _ => mode };
        int lumaWidth = unitsX * 4, lumaHeight = unitsY * 4;
        int lumaX = x * 4, lumaY = y * 4;
        int chromaWidth = Math.Max(4, lumaWidth / chromaScale), chromaHeight = Math.Max(4, lumaHeight / chromaScaleY);
        var chromaSize = lossless ? new Av1TransformSize(4, 4) : new(Math.Min(chromaWidth, 32), Math.Min(chromaHeight, 32));
        int chromaX = x / chromaScale * 4, chromaY = y / chromaScaleY * 4;
        var lumaMap = palettes?.ReadMap(reader, colors.Y, lumaWidth, lumaHeight, Math.Min(lumaWidth, strides[0] - lumaX),
            Math.Min(lumaHeight, heights[0] - lumaY), chroma: false);
        var chromaMap = palettes?.ReadMap(reader, colors.U, chromaWidth, chromaHeight, Math.Min(chromaWidth, strides[1] - chromaX),
            Math.Min(chromaHeight, heights[1] - chromaY), chroma: true);
        var lumaTransform = lossless ? new Av1TransformSize(4, 4) : new(Math.Min(lumaWidth, 64), Math.Min(lumaHeight, 64));
        if (!lossless && intraTransformDepth is not null && blockIndex != 0)
        {
            bool leftInter = interFrameYMode.HasValue && left.Reference != 0 ||
                x > 0 && blockCopyMotion is not null && blockCopyMotion.At(x - 1, y).References.First != 0;
            bool topInter = interFrameYMode.HasValue && top.Reference != 0 ||
                y > 0 && blockCopyMotion is not null && blockCopyMotion.At(x, y - 1).References.First != 0;
            int leftHeight = leftInter ? left.Height * 4 : left.TransformHeight;
            int topWidth = topInter ? top.Width * 4 : top.TransformWidth;
            int context = (leftHeight >= lumaTransform.Height ? 1 : 0) + (topWidth >= lumaTransform.Width ? 1 : 0);
            int depth = reader.Read(intraTransformDepth[lumaTransform.MaxLog - 1][context]);
            for (int i = 0; i < depth; i++) lumaTransform = lumaTransform.Split();
        }
        var lumaPalette = new IntraPaletteReader.Palette(colors.Y, lumaMap, lumaX, lumaY, lumaWidth);
        bool smoothLumaNeighbor = IsSmooth(top.Mode) || IsSmooth(left.Mode);
        for (int chunkY = 0; chunkY < lumaHeight; chunkY += 64)
            for (int chunkX = 0; chunkX < lumaWidth; chunkX += 64)
            {
                int lumaEndY = Math.Min(lumaY + Math.Min(chunkY + 64, lumaHeight), heights[0]);
                int lumaEndX = Math.Min(lumaX + Math.Min(chunkX + 64, lumaWidth), strides[0]);
                for (int py = lumaY + chunkY; py < lumaEndY; py += lumaTransform.Height)
                    for (int px = lumaX + chunkX; px < lumaEndX; px += lumaTransform.Width)
                        ReadIntraTransform(reader, 0, px, py, lumaTransform, mode, angle, transformMode, skipped, lossless,
                            predictorBounds: (lumaX, lumaY, lumaWidth, lumaHeight), filterMode: filterMode, smoothNeighbor: smoothLumaNeighbor,
                            palette: lumaPalette, signalTransformType: signalTransformType);

                if (!hasChroma) continue;
                int miX = x / chromaScale * chromaScale, miY = y / chromaScaleY * chromaScaleY;
                bool smoothChromaNeighbor = chromaY > 0 && IsSmooth(blocks[miY - 1, miX + chromaScale - 1].ChromaMode);
                smoothChromaNeighbor |= chromaX > 0 && IsSmooth(blocks[miY + chromaScaleY - 1, miX - 1].ChromaMode);
                if (alphaU != 0 || alphaV != 0)
                {
                    int decodedWidth = Math.Min(lumaWidth, strides[0] - lumaX);
                    int decodedHeight = Math.Min(lumaHeight, heights[0] - lumaY);
                    int right = lumaX + (decodedWidth + lumaTransform.Width - 1) / lumaTransform.Width * lumaTransform.Width;
                    int bottom = lumaY + (decodedHeight + lumaTransform.Height - 1) / lumaTransform.Height * lumaTransform.Height;
                    ac = LumaAc(chromaX * chromaScale, chromaY * chromaScaleY, chromaWidth, chromaHeight,
                        chromaScale, chromaScaleY, (right, bottom));
                }
                int chromaEndY = Math.Min(chromaY + Math.Min((chunkY + 64) / chromaScaleY, chromaHeight), heights[1]);
                int chromaEndX = Math.Min(chromaX + Math.Min((chunkX + 64) / chromaScale, chromaWidth), strides[1]);
                for (int plane = 1; plane < 3; plane++)
                {
                    var planePalette = new IntraPaletteReader.Palette(plane == 1 ? colors.U : colors.V, chromaMap, chromaX, chromaY, chromaWidth);
                    for (int py = chromaY + chunkY / chromaScaleY; py < chromaEndY; py += chromaSize.Height)
                        for (int px = chromaX + chunkX / chromaScale; px < chromaEndX; px += chromaSize.Width)
                            ReadIntraTransform(reader, plane, px, py, chromaSize, uv, uvAngle, mode, skipped, lossless,
                                plane == 1 ? alphaU : alphaV, ac, (chromaX, chromaY, chromaWidth, chromaHeight),
                                smoothNeighbor: smoothChromaNeighbor, palette: planePalette);
                }
            }
        var block = new IntraBlock((byte)unitsX, (byte)unitsY, (byte)mode, (byte)uv, (byte)segment,
            (byte)lumaTransform.Width, (byte)lumaTransform.Height, skipped, Deblocking: currentDeblocking);
        for (int row = y; row < Math.Min(y + unitsY, rows); row++)
            for (int col = x; col < Math.Min(x + unitsX, columns); col++)
            {
                blocks[row, col] = block;
                if (blockCopySizes is { } sizes) sizes[row, col] = lumaTransform;
            }
        if (filterIntraPicture)
            for (int row = y / 2; row < Math.Min(y + unitsY, rows) / 2; row++)
                for (int col = x / 2; col < Math.Min(x + unitsX, columns) / 2; col++)
                    blockSizes[row, col] = unitsX / 2;
    }

    internal static int IntraBlockIndex(int width, int height) => (width, height) switch
    {
        (1, 1) => 0, (1, 2) => 1, (2, 1) => 2, (2, 2) => 3,
        (2, 4) => 4, (4, 2) => 5, (4, 4) => 6, (4, 8) => 7, (8, 4) => 8, (8, 8) => 9,
        (8, 16) => 10, (16, 8) => 11, (16, 16) => 12,
        (16, 32) => 13, (32, 16) => 14, (32, 32) => 15,
        (1, 4) => 16, (4, 1) => 17, (2, 8) => 18, (8, 2) => 19, (4, 16) => 20, (16, 4) => 21,
        _ => throw new InvalidDataException("Unsupported AV1 intra block dimensions.")
    };

    private static bool IsSmooth(int mode) => mode is >= 9 and <= 11;

    private void ReadBlockDeltas(SymbolReader reader)
    {
        int quantizerDelta = ReadSignedDelta(reader, deltaQuantizer!);
        currentQuantizer = Math.Clamp(currentQuantizer + (quantizerDelta << intraHeader!.DeltaQuantizerShift!.Value), 1, 255);
        if (deltaDeblocking is not null)
        {
            int shift = intraHeader.DeltaDeblockingShift!.Value;
            sbyte vertical = ReadDeblockingDelta(0, currentDeblocking.Vertical);
            if (deltaDeblocking.Length == 1) currentDeblocking = new(vertical, vertical, vertical, vertical);
            else currentDeblocking = new(vertical, ReadDeblockingDelta(1, currentDeblocking.Horizontal),
                deltaDeblocking.Length > 2 ? ReadDeblockingDelta(2, currentDeblocking.U) : (sbyte)0,
                deltaDeblocking.Length > 2 ? ReadDeblockingDelta(3, currentDeblocking.V) : (sbyte)0);

            sbyte ReadDeblockingDelta(int component, int previous) =>
                (sbyte)Math.Clamp(previous + (ReadSignedDelta(reader, deltaDeblocking[component]) << shift), -63, 63);
        }
        readDeltas = false;
    }

    private static int ReadSignedDelta(SymbolReader reader, AdaptiveCdf cdf)
    {
        int magnitude = reader.Read(cdf);
        if (magnitude == 3)
        {
            int bits = reader.Literal(3) + 1;
            magnitude = reader.Literal(bits) + (1 << bits) + 1;
        }
        return magnitude != 0 && reader.ReadBit() != 0 ? -magnitude : magnitude;
    }

    private int ReadIntraTransform(SymbolReader reader, int plane, int x, int y, Av1TransformSize size, int mode, int angle, int lumaMode,
        bool skipped, bool lossless, int alpha = 0, int[]? ac = null, (int X, int Y, int Width, int Height) predictorBounds = default, int filterMode = -1,
        bool smoothNeighbor = false, IntraPaletteReader.Palette palette = default, (int X, int Y, int StepX, int StepY)? copyFrom = null,
        int? inheritedTransform = null, bool signalTransformType = true)
    {
        int bitDepth = intraHeader?.BitDepth ?? 8;
        int sampleMax = (1 << bitDepth) - 1;
        int transform = inheritedTransform ?? (plane == 0 || size.MaxLog >= 3 || lossless ? 1 : mode switch
        {
            1 or 5 or 8 or 10 => 3,
            2 or 6 or 7 or 11 => 4,
            4 or 9 or 12 => 2,
            _ => 1
        });
        var buffers = intraDecodeBuffers ??= new IntraDecodeBuffers?[19];
        var block = buffers[size.Index] ??= new(size);
        int end = 0;
        if (skipped) coefficients.ClearBlock(plane, x, y, size.Width, size.Height);
        else end = coefficients.ReadInto(reader, plane, x, y, size, lumaMode, ref transform, inter: copyFrom.HasValue, block.Levels,
            split: predictorBounds.Width > size.Width || predictorBounds.Height > size.Height,
            extendedIntraTransforms: intraHeader?.ReducedTransforms == false, lossless: lossless,
            reducedInterTransforms: copyFrom.HasValue ? intraHeader!.ReducedTransforms : null,
            signalTransformType: signalTransformType);
        if (end != 0) ReconstructResidual(block, plane, size, transform, end, intraHeader, lossless);
        var predicted = block.Prediction;
        if (copyFrom is { } source)
        {
            int stride = strides[plane], down = source.StepY * stride;
            var planeSamples = reconstructed[plane];
            for (int row = 0; row < size.Height; row++)
                for (int col = 0; col < size.Width; col++)
                {
                    int from = (source.Y + row) * stride + source.X + col;
                    predicted[row * size.Width + col] = (planeSamples[from] + planeSamples[from + source.StepX] +
                        planeSamples[from + down] + planeSamples[from + down + source.StepX] + 2) >> 2;
                }
        }
        else if (palette.Available) palette.Predict(x, y, size, predicted);
        else if (filterMode >= 0)
            IntraFilterPrediction.Predict(reconstructed[0], strides[0], heights[0], x, y, size.Width, size.Height, filterMode, predicted, bitDepth);
        else if (intraHeader is not null && mode is >= 1 and <= 8)
        {
            int scale = plane == 0 || !subsampled ? 1 : 2;
            int scaleY = plane == 0 || !subsampledY ? 1 : 2;
            var (aboveRight, belowLeft) = IntraExtensionEdges(plane, x, y, size.Width, size.Height, scale, scaleY, predictorBounds);
            IntraDirectionalPrediction.Predict(reconstructed[plane], strides[plane], heights[plane], x, y, size.Width, size.Height,
                CoefficientTables.ModeAngles[mode] + angle * 3, smoothNeighbor, aboveRight, belowLeft, intraHeader.FilterIntraEdges, predicted, bitDepth);
        }
        else if (intraHeader is not null)
            IntraSpatialPrediction.Predict(reconstructed[plane], strides[plane], heights[plane], x, y, size.Width, size.Height, mode, predicted, bitDepth);
        else Predict(plane, x, y, size.Width, mode, angle, predicted, (predictorBounds.X, predictorBounds.Y, predictorBounds.Width));
        if (alpha != 0)
        {
            for (int i = 0; i < predicted.Length; i++)
            {
                int product = alpha * ac![i];
                predicted[i] = Math.Clamp(predicted[i] + Math.Sign(product) * ((Math.Abs(product) + 32) >> 6), 0, sampleMax);
            }
        }
        int copyRows = Math.Min(size.Height, heights[plane] - y), copyColumns = Math.Min(size.Width, strides[plane] - x);
        if (plane == 0 && (copyRows < size.Height || copyColumns < size.Width))
        {
            var edge = decodedLumaEdge ??= new(strides[0], heights[0]);
            for (int row = 0; row < size.Height; row++)
                for (int col = row < copyRows ? copyColumns : 0; col < size.Width; col++)
                {
                    int i = row * size.Width + col;
                    edge.Set(x + col, y + row, end == 0 ? predicted[i] : Math.Clamp(predicted[i] + block.Residual[i], 0, sampleMax));
                }
        }
        for (int row = 0; row < copyRows; row++)
            for (int col = 0; col < copyColumns; col++)
            {
                int i = row * size.Width + col;
                reconstructed[plane][(y + row) * strides[plane] + x + col] =
                    end == 0 ? predicted[i] : Math.Clamp(predicted[i] + block.Residual[i], 0, sampleMax);
            }
        MarkDecoded(plane, x, y, size.Width, size.Height);
        return end == 0 && plane == 0 ? 1 : transform;
    }

    // Chroma-from-luma prediction can use the full final luma transform at a partial edge.
    private sealed class ChromaLumaEdge(int width, int height)
    {
        private const int Padding = 63;
        private int[]? right;
        private int[]? bottom;

        internal void Set(int x, int y, int value)
        {
            if (y >= height)
                (bottom ??= new int[Padding * (width + Padding)])[(y - height) * (width + Padding) + x] = value;
            else
                (right ??= new int[Padding * height])[y * Padding + x - width] = value;
        }

        internal int Get(int x, int y) => y >= height ?
            bottom![(y - height) * (width + Padding) + x] : right![y * Padding + x - width];
    }

    private void ReconstructResidual(IntraDecodeBuffers block, int plane, Av1TransformSize size, int transform, int end,
        Av1IntraHeader? coding, bool lossless)
    {
        int delta = plane == 0 ? 0 : plane == 1 ? chromaQuantizerDelta : vChromaQuantizerDelta;
        int planeQuantizer = Math.Clamp(quantizer + delta, 0, 255);
        int dcDelta = plane == 0 ? lumaDcQuantizerDelta : coding is not null
            ? Math.Clamp(quantizer + (plane == 1 ? coding.UDc : coding.VDc), 0, 255) - planeQuantizer : 0;
        int bitDepth = coding?.BitDepth ?? 8;
        if (lossless)
        {
            ResidualTransform.ReconstructLossless(block.Levels, planeQuantizer, dcDelta, bitDepth);
            return;
        }
        int matrixLevel = coding is null ? 15 : plane == 0 ? coding.YMatrix : plane == 1 ? coding.UMatrix : coding.VMatrix;
        var weights = matrixLevel < 15 && transform != 0 && ResidualTransform.TransformClass(transform) == 0
            ? QuantizerMatrices.Get(matrixLevel, plane != 0, size) : default;
        if (bitDepth == 8 && dcDelta == 0 && weights.IsEmpty && size.Width == size.Height && size.MaxLog < 4)
            ResidualTransform.ReconstructVideo(block.Levels, size.Width, planeQuantizer, transform, end);
        else ResidualTransform.ReconstructInto(block.Levels, block.Residual, size, planeQuantizer, transform, dcDelta, weights, bitDepth);
    }

    private sealed class IntraDecodeBuffers(Av1TransformSize size)
    {
        internal readonly int[] Levels = new int[size.CoefficientArea];
        internal readonly int[] Prediction = new int[size.Area];
        private int[]? residual;
        internal int[] Residual => size.Area == size.CoefficientArea ? Levels : residual ??= new int[size.Area];
    }
}
