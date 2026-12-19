using System.Buffers;
using System.Numerics;
using System.Runtime.Intrinsics.X86;

namespace AV1Sharp;

internal sealed partial class ResidualTile
{
    private static readonly int[] CompoundSkipCdf = [32621, 20708, 8127];
    private AdaptiveCdf[]? videoSkip;
    private AdaptiveCdf[]? videoCompoundSkip;
    private CompoundVideoMode? explicitCompoundMode;
    private bool mixedCompound;
    internal bool OppositeSingleReferences { get; set; }
    private SingleVideoMode? singleVideoMode;
    private LocalWarpMode? localWarpMode;
    private VideoOverlap? videoOverlap;
    private VideoSwitchableFilter? switchableInterpolation;
    private VideoCdef? videoCdef;
    private Av1Restoration.WienerEncoder? wienerEncoder;
    internal const int VideoQuantizerShift = 2;
    private AdaptiveCdf? videoDeltaQuantizer;
    private int videoQuantizerShift;
    private int previousVideoQuantizer;
    private bool videoQuantizerPending;
    private bool encodeCompoundResidual;
    private bool compareCompoundRate;
    private bool encodeCompoundTranslation;
    private bool encodeLocalMotion;
    internal bool SearchBothPartitionReferences { get; init; }
    internal bool UseFullResolutionMotionCost { get; init; }
    internal bool WiderFineMotionSearch { get; init; }
    internal bool AdaptInterCoefficientRates { get; init; }
    internal double InterAcQuantizationBias { get; init; } = .3;
    private int localPartitionUnits;
    private bool bilinearCompound;
    private bool regularFilter;
    private bool optimizeInter;
    private VideoTransformTree? transformTree;
    private bool[,]? compoundBlocks;
    private CompoundMvStack.Prediction[,]? compoundReferences;
    private byte[][] videoReferences = [];
    private byte[][]? narrowVideoReferences;
    private byte[]? olderReference;
    private byte[] decodedVideo = [];
    private int[][] videoLevels = [];
    private int[]? largeVideoLevels;
    private VideoTrialBuffers?[]? trialBuffers;
    private VideoEncodingStatistics? videoStatistics;
    internal int CompoundSkipBlockCount { get; private set; }
    internal int CompoundResidualBlockCount { get; private set; }
    internal int CompoundTranslatedBlockCount { get; private set; }
    internal int CompoundLocalBlockCount { get; private set; }
    internal int SingleLocalBlockCount { get; private set; }
    internal int DeblockingLevel { get; private set; }
    internal int ChromaDeblockingStrength { get; init; }
    internal int ChromaDeblockingLevel => DeblockingLevel == 0 ? 0 : ChromaDeblockingStrength;
    internal int CdefLevel { get; private set; }
    internal int ChromaCdefStrength { get; init; }
    internal bool EnableWienerRestoration { get; init; }
    internal int[]? CdefPresets => videoCdef is null ? null : VideoCdef.EncoderStrengths;
    internal bool WideLocalMotion { get; init; }
    internal bool ExtendedLocalMotion { get; init; }
    internal bool FarLocalMotion { get; init; }
    internal bool RateDistortionSkip { get; init; }
    internal bool IntraBlockRefresh { get; init; }
    internal NativePictureEncoder.LayerReference? ScaledVideoReference { get; init; }
    internal NativePictureEncoder.LayerReference? ScaledOlderVideoReference { get; init; }
    private byte[]? scaledSearchReference;
    private byte[]? scaledOlderSearchReference;
    internal bool RefineRegularMotion { get; init; }
    internal bool HighPrecision { get; init; }
    internal bool RefineLargeMotion { get; init; }
    internal bool OverlapMotion { get; init; }
    internal bool OptimizeInterTails { get; init; }
    internal bool OptimizeInterChroma { get; init; }
    internal bool SplitMediumTransforms { get; init; }
    internal int InterAdaptiveQuantization { get; init; }
    internal (int First, int Second) CompoundDistances { get; init; }
    internal WarpedPrediction GlobalWarp { get; set; }
    internal VideoMotion[,]? PreviousVectors { get; init; }
    internal VideoMotion[,]? OutputVectors { get; init; }
    internal VideoFrameEntropy? LoadVideoEntropy { get; init; }
    internal VideoFrameEntropy? SaveVideoEntropy { get; init; }
    private int[,] LumaTransformSizes => transformTree?.Sizes ?? blockSizes;
    internal double LocalVectorBits => (mixedCompound ? 0 : explicitCompoundMode?.LocalVectorBits ?? 0) +
        (singleVideoMode?.LocalVectorBits ?? 0);

    internal byte[] EncodeVideoIntra(ReadOnlySpan<byte> pixels, out byte[] picture, int deblockingStrength, int cdefStrength)
    {
        EncodeIntraTile();
        FilterVideoReconstruction(pixels, deblockingStrength, cdefStrength, skippedBlocks: null);
        picture = Planes();
        return writer.Finish();
    }

    internal byte[] EncodeVideo(ReadOnlySpan<byte> pixels, byte[]? reference, VideoMotion[] motions,
        out byte[] picture, byte[]? older, VideoEncodingStatistics? statistics = null, CompoundEncodingMode compoundMode = default,
        bool singleLocal = false, int localPartitionUnits = 1, bool regularFilter = false, bool optimizeInter = false,
        bool expandedTransforms = false, int deblockingStrength = 0, int cdefStrength = 0, bool allowTransformSplit = false,
        bool localWarp = false, bool switchableFilter = false)
    {
        videoStatistics = statistics;
        if (ScaledVideoReference is not null) scaledSearchReference = reference;
        if (ScaledOlderVideoReference is not null) scaledOlderSearchReference = older;
        olderReference = older;
        encodeCompoundResidual = compoundMode >= CompoundEncodingMode.Residual;
        compareCompoundRate = compoundMode >= CompoundEncodingMode.RateDistortion;
        encodeCompoundTranslation = compoundMode >= CompoundEncodingMode.FractionalRateDistortion;
        encodeLocalMotion = compoundMode >= CompoundEncodingMode.LocalRateDistortion;
        mixedCompound = singleLocal && compoundMode == CompoundEncodingMode.DifferenceWeighted;
        if (CompoundDistances != default || compoundMode == CompoundEncodingMode.DifferenceWeighted)
            explicitCompoundMode = new(CompoundDistances, compoundMode == CompoundEncodingMode.DifferenceWeighted,
                mixedCompound, HighPrecision);
        this.localPartitionUnits = localPartitionUnits;
        this.regularFilter = regularFilter;
        this.optimizeInter = optimizeInter;
        coefficients.ExpandedInterTransforms = expandedTransforms;
        if (reference is not null && InterAdaptiveQuantization != 0) PrepareVideoQuantizer(VideoQuantizerShift);
        PrepareTransformTree(allowTransformSplit);
        bilinearCompound = encodeLocalMotion || singleLocal || motions.Any(motion => motion.NeedsInterpolation);
        if (compoundMode != CompoundEncodingMode.None) PrepareCompoundSkip(older!);
        if (singleLocal)
        {
            if (IntraBlockRefresh && reference is not null && compoundMode == CompoundEncodingMode.None)
            {
                explicitIntraBlocks = new bool[height / 8, width / 8];
                PrepareInterPictureIntraCdfs();
            }
            PrepareSingleLocal();
        }
        if (localWarp) localWarpMode = new(explicitIntraBlocks);
        if (switchableFilter) switchableInterpolation = new(width, height);
        if (reference is not null && cdefStrength == -2)
            videoCdef = new(width, height, VideoCdef.EncoderStrengths);
        if (reference is not null && EnableWienerRestoration)
            wienerEncoder = new(width, height, LoadVideoEntropy, SaveVideoEntropy);
        if (videoCdef is not null || wienerEncoder is not null) writer.RecordSymbols();
        try
        {
            videoReferences = new byte[motions.Length][];
            if (regularFilter || GlobalWarp.Valid || ScaledVideoReference is not null)
                narrowVideoReferences = new byte[motions.Length][];
            for (int i = 0; i < motions.Length; i++)
            {
                byte[] source = (motions[i].Older ? older : reference)!;
                if ((motions[i].Older ? ScaledOlderVideoReference : ScaledVideoReference) is { } scaled)
                {
                    videoReferences[i] = ArrayPool<byte>.Shared.Rent(pixels.Length);
                    bool stationary = motions[i].EighthX == 0 && motions[i].EighthY == 0;
                    byte[] narrow = stationary ? source : ArrayPool<byte>.Shared.Rent(pixels.Length);
                    narrowVideoReferences![i] = narrow;
                    if (!stationary)
                        VideoInterpolation.ShiftScaled420(scaled.Planes, scaled.Width, width, height, motions[i],
                            narrow, narrowChroma: true);
                    VideoInterpolation.ShiftScaled420(scaled.Planes, scaled.Width, width, height, motions[i],
                        videoReferences[i], narrowChroma: false, sharedLuma: narrow);
                }
                else if (i == VideoGlobalMotion.Segment && GlobalWarp.Valid)
                {
                    videoReferences[i] = ArrayPool<byte>.Shared.Rent(pixels.Length);
                    narrowVideoReferences![i] = ArrayPool<byte>.Shared.Rent(pixels.Length);
                    VideoGlobalMotion.Shift(source, videoReferences[i], narrowVideoReferences[i], width, height,
                        GlobalWarp, regularFilter, HighPrecision);
                }
                else if (!motions[i].NeedsInterpolation)
                {
                    videoReferences[i] = source;
                    if (narrowVideoReferences != null) narrowVideoReferences[i] = source;
                }
                else
                {
                    videoReferences[i] = ArrayPool<byte>.Shared.Rent(pixels.Length);
                    if (regularFilter)
                    {
                        VideoInterpolation.Shift(source, videoReferences[i], width, height, motions[i]);
                        narrowVideoReferences![i] = ArrayPool<byte>.Shared.Rent(pixels.Length);
                        VideoInterpolation.Shift(source, narrowVideoReferences[i], width, height, motions[i], videoReferences[i]);
                    }
                    else
                    {
                        motions[i].Shift(source, videoReferences[i], width, height);
                        if (narrowVideoReferences is not null) narrowVideoReferences[i] = videoReferences[i];
                    }
                }
            }
            VideoPicture(pixels, reference, motions, null);
            FilterVideoReconstruction(pixels, deblockingStrength, cdefStrength, modes);
            picture = Planes();
            Action<SymbolWriter, int>? restoration = wienerEncoder is null ? null : wienerEncoder.Write;
            if (videoCdef is not null) return videoCdef.Finish(writer, restoration);
            return restoration is null ? writer.Finish() : writer.FinishRecorded([], 0, restoration);
        }
        finally
        {
            foreach (var buffer in videoReferences)
                if (buffer != null && buffer != reference && buffer != older) ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
            if (narrowVideoReferences != null)
                for (int i = 0; i < narrowVideoReferences.Length; i++)
                {
                    var buffer = narrowVideoReferences[i];
                    if (buffer != null && buffer != videoReferences[i] && buffer != reference && buffer != older)
                        ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
                }
            videoReferences = [];
            narrowVideoReferences = null;
            videoStatistics = null;
        }
    }

    internal void DecodeVideo(ReadOnlySpan<byte> tile, byte[]? reference, VideoMotion[] motions, byte[]? older, byte[] picture,
        bool compoundSkip = false, bool bilinear = false, bool singleLocal = false, bool expandedTransforms = false,
        int deblockingStrength = 0, int cdefStrength = 0, bool allowTransformSplit = false, bool localWarp = false,
        bool switchableFilter = false, int[]? cdefPresets = null, (int U, int V) chromaDeblocking = default,
        int chromaCdef = 0, int? deltaQuantizerShift = null)
    {
        olderReference = older;
        coefficients.ExpandedInterTransforms = expandedTransforms;
        if (deltaQuantizerShift is { } shift) PrepareVideoQuantizer(shift);
        PrepareTransformTree(allowTransformSplit);
        bilinearCompound = bilinear;
        regularFilter = !bilinear;
        if (compoundSkip) PrepareCompoundSkip(older!);
        if (singleLocal) PrepareSingleLocal();
        if (localWarp) localWarpMode = new();
        if (switchableFilter) switchableInterpolation = new(width, height);
        if (cdefPresets is not null) videoCdef = new(width, height, cdefPresets);
        decodedVideo = picture;
        videoLevels = videoBuffers?.Levels ?? [new int[16], new int[64], new int[256]];
        var reader = new SymbolReader(tile);
        VideoPicture([], reference, motions, reader);
        reader.Finish();
        if (deblockingStrength != 0 || cdefStrength != 0 || videoCdef is not null || chromaCdef != 0)
        {
            int samples = width * height;
            int[] luma = ArrayPool<int>.Shared.Rent(samples);
            try
            {
                for (int i = 0; i < samples; i++) luma[i] = picture[i];
                if (chromaCdef != 0)
                    LoopFilters.Apply(luma, width, width, height, LumaTransformSizes, deblockingStrength, 0);
                if (chromaDeblocking.U != 0 || chromaDeblocking.V != 0 || chromaCdef != 0)
                    FilterDecodedChroma(picture, luma, chromaDeblocking, chromaCdef);
                int lumaDeblocking = chromaCdef == 0 ? deblockingStrength : 0;
                LoopFilters.Apply(luma, width, width, height, LumaTransformSizes, lumaDeblocking, cdefStrength, modes,
                    videoCdef?.StrengthMap());
                for (int i = 0; i < samples; i++) picture[i] = (byte)luma[i];
            }
            finally
            {
                ArrayPool<int>.Shared.Return(luma, clearArray: true);
            }
        }
    }

    private void FilterDecodedChroma(byte[] picture, int[] luma, (int U, int V) deblocking, int cdefStrength)
    {
        int samples = width * height, chromaCount = samples / 4;
        int[] chroma = ArrayPool<int>.Shared.Rent(chromaCount);
        try
        {
            for (int plane = 0; plane < 2; plane++)
            {
                int level = plane == 0 ? deblocking.U : deblocking.V;
                if (level == 0 && cdefStrength == 0) continue;
                int offset = samples + plane * chromaCount;
                for (int i = 0; i < chromaCount; i++) chroma[i] = picture[offset + i];
                if (level != 0)
                    LoopFilters.DeblockChroma(chroma.AsSpan(0, chromaCount), width / 2, height / 2, blockSizes, level);
                if (cdefStrength != 0)
                    LoopFilters.CdefChroma(chroma, luma, width / 2, height / 2, modes, cdefStrength);
                for (int i = 0; i < chromaCount; i++) picture[offset + i] = (byte)chroma[i];
            }
        }
        finally
        {
            ArrayPool<int>.Shared.Return(chroma, clearArray: true);
        }
    }

    private void FilterVideoReconstruction(ReadOnlySpan<byte> pixels, int deblockingStrength, int cdefStrength,
        int[,]? skippedBlocks)
    {
        DeblockingLevel = deblockingStrength < 0 ? SelectDeblockingLevel(pixels) : deblockingStrength;
        // AV1 carries the chroma levels only when at least one luma level is nonzero.
        if (ChromaDeblockingStrength != 0 && DeblockingLevel == 0) DeblockingLevel = 1;
        if (DeblockingLevel != 0)
            LoopFilters.Apply(reconstructed[0], width, width, height, LumaTransformSizes, DeblockingLevel, 0);
        if (ChromaDeblockingLevel != 0)
            for (int plane = 1; plane <= 2; plane++)
                LoopFilters.DeblockChroma(reconstructed[plane], width / 2, height / 2, blockSizes, ChromaDeblockingLevel);
        int[][]? deblocked = wienerEncoder is null ? null :
            [(int[])reconstructed[0].Clone(), (int[])reconstructed[1].Clone(), (int[])reconstructed[2].Clone()];
        if (ChromaCdefStrength != 0)
            for (int plane = 1; plane <= 2; plane++)
                LoopFilters.CdefChroma(reconstructed[plane], reconstructed[0], width / 2, height / 2, modes, ChromaCdefStrength);
        if (videoCdef is not null)
        {
            videoCdef.Select(pixels, reconstructed[0], width, height, modes);
            LoopFilters.Apply(reconstructed[0], width, width, height, blockSizes, 0, 0, modes, videoCdef.StrengthMap());
            CdefLevel = -2;
        }
        else
        {
            CdefLevel = cdefStrength < 0 ?
                LoopFilters.ChooseCdefStrength(pixels, reconstructed[0], width, height, skippedBlocks) : cdefStrength;
            if (CdefLevel != 0)
                LoopFilters.Apply(reconstructed[0], width, width, height, blockSizes, 0, CdefLevel, skippedBlocks);
        }
        if (wienerEncoder is not null)
        {
            int lumaSamples = width * height, chromaSamples = lumaSamples / 4;
            wienerEncoder.Filter(pixels, reconstructed[0], deblocked![0], CoefficientTables.AcQuant[quantizer], 0);
            for (int plane = 1; plane <= 2; plane++)
                wienerEncoder.Filter(pixels[(lumaSamples + (plane - 1) * chromaSamples)..], reconstructed[plane],
                    deblocked[plane], CoefficientTables.AcQuant[chromaQuantizer], plane);
        }
    }

    private void PrepareTransformTree(bool enabled)
    {
        if (!enabled) return;
        transformTree = new(width, height, videoBuffers?.TransformSizes);
        coefficients.TrackTransformMagnitudes = true;
    }

    private int SelectDeblockingLevel(ReadOnlySpan<byte> pixels)
    {
        int[] luma = reconstructed[0];
        long best = SquaredError(pixels, luma);
        int chosen = 0;
        int step = CoefficientTables.AcQuant[quantizer];
        int headerCost = 12 * step * step / 64;
        int[] scratch = ArrayPool<int>.Shared.Rent(luma.Length);
        try
        {
            foreach (int candidate in (ReadOnlySpan<int>)[4, 8, 16, 24, 32])
            {
                luma.CopyTo(scratch, 0);
                LoopFilters.Apply(scratch, width, width, height, LumaTransformSizes, candidate, 0);
                long cost = SquaredError(pixels, scratch.AsSpan(0, luma.Length)) + headerCost;
                if (cost >= best) continue;
                best = cost;
                chosen = candidate;
            }
        }
        finally
        {
            ArrayPool<int>.Shared.Return(scratch, clearArray: true);
        }
        return chosen;
    }

    private static long SquaredError(ReadOnlySpan<byte> source, ReadOnlySpan<int> luma)
    {
        long error = 0;
        for (int i = 0; i < luma.Length; i++)
        {
            int difference = source[i] - luma[i];
            error += difference * difference;
        }
        return error;
    }

    private void PrepareCompoundSkip(byte[] alternate)
    {
        olderReference = alternate;
        compoundBlocks = videoBuffers?.Compound ?? new bool[height / 8, width / 8];
        compoundReferences = videoBuffers?.Motion ?? new CompoundMvStack.Prediction[height / 8, width / 8];
        videoCompoundSkip = CompoundSkipCdf.Select(value => new AdaptiveCdf([value, 32768])).ToArray();
    }

    private void PrepareSingleLocal()
    {
        compoundReferences = videoBuffers?.Motion ?? new CompoundMvStack.Prediction[height / 8, width / 8];
        singleVideoMode = new(HighPrecision, mixedCompound, OppositeSingleReferences, mixedCompound ? explicitCompoundMode : null, explicitIntra: explicitIntraBlocks is not null);
    }

    private byte[][] ReferencesFor(int units) => units == 1 && narrowVideoReferences != null ? narrowVideoReferences : videoReferences;

    internal bool PreferRegularFilter(ReadOnlySpan<byte> pixels, byte[] reference, VideoMotion[] motions, int maximumUnits)
    {
        int units = Math.Min(Math.Min(4, maximumUnits), 1 << BitOperations.Log2((uint)Math.Min(width, height) / 8));
        int extent = 8 * units, spacing = 3 * extent;
        int step = CoefficientTables.AcQuant[quantizer];
        double lambda = .15 * step * step / 64;
        double difference = 0;
        for (int y = 0; y + extent <= height; y += spacing)
            for (int x = 0; x + extent <= width; x += spacing)
            {
                var seed = default(VideoMotion);
                int best = SampledSingleError(pixels, reference, x, y, extent, seed);
                foreach (var motion in motions)
                {
                    if (motion == default || motion.Older || best == 0) continue;
                    int error = SampledSingleError(pixels, reference, x, y, extent, motion, best);
                    if (error >= best) continue;
                    best = error;
                    seed = motion;
                }
                if (best == 0) continue;
                var candidate = SearchSingleVector(pixels, reference, x / 8, y / 8, units, step, seed, seed);
                if (!candidate.NeedsInterpolation) continue;
                double bilinear = TrialResidualCost(pixels, reference, null, candidate, default, x / 8, y / 8, units, lambda,
                    useRegularFilter: false);
                double regular = TrialResidualCost(pixels, reference, null, candidate, default, x / 8, y / 8, units, lambda,
                    useRegularFilter: true);
                difference += regular - bilinear;
            }
        return difference < 0;
    }

    private void VideoPicture(ReadOnlySpan<byte> pixels, byte[]? reference, VideoMotion[] motions, SymbolReader? reader)
    {
        if (reference != null)
        {
            videoSkip = ProbabilityTables.Skip.Select(value => new AdaptiveCdf([value, 32768])).ToArray();
            if (localWarpMode is not null && (reader is not null || OverlapMotion))
                videoOverlap = new(width, height, reference, olderReference, motions, segmentIds, blockSizes,
                    compoundReferences!, regularFilter, switchableInterpolation, GlobalWarp.Valid, explicitIntraBlocks);
        }
        if (LoadVideoEntropy is { } initial)
        {
            coefficients.SetFrameCdfs(initial.Cdfs);
            TransferVideoCdfs(initial.Cdfs, save: false);
        }
        int[]? quantizers = reader is null && videoDeltaQuantizer is not null ? VideoQuantizers(pixels) : null;
        int block = 0;
        for (int y = 0; y < height; y += 64)
            for (int x = 0; x < width; x += 64)
            {
                videoQuantizerPending = videoDeltaQuantizer is not null;
                wienerEncoder?.Record(writer, x, y);
                if (quantizers is not null) SetVideoQuantizer(quantizers[block++]);
                VideoPartition(x / 8, y / 8, 8, pixels, reference, motions, reader);
            }
        if (videoDeltaQuantizer is not null) SetVideoQuantizer(baseQuantizer);
        if (SaveVideoEntropy is { } saved)
        {
            coefficients.SaveFrameCdfs(saved.Cdfs);
            TransferVideoCdfs(saved.Cdfs, save: true);
            saved.Motions = motions;
            saved.GlobalWarp = GlobalWarp;
        }
    }

    private void TransferVideoCdfs(Av1FrameCdfs state, bool save)
    {
        state.Transfer(nameof(partitions), save, partitions);
        state.Transfer(nameof(segmentCdfs), save, segmentCdfs);
        if (videoSkip is not null) state.Transfer(nameof(videoSkip), save, videoSkip);
        if (explicitIntraBlocks is not null) TransferExplicitIntraCdfs(state, save);
        singleVideoMode?.TransferCdfs(state, save);
        localWarpMode?.TransferCdfs(state, save);
        switchableInterpolation?.TransferCdfs(state, save);
        transformTree?.TransferCdfs(state, save);
        if (videoDeltaQuantizer is not null) state.Transfer(nameof(videoDeltaQuantizer), save, videoDeltaQuantizer);
    }

    private void VideoPartition(int x, int y, int units, ReadOnlySpan<byte> pixels, byte[]? reference, VideoMotion[] motions, SymbolReader? reader)
    {
        int cols = width / 8, rows = height / 8;
        if (x >= cols || y >= rows) return;
        bool across = 2 * x + units < 2 * cols, down = 2 * y + units < 2 * rows;
        int context = (x > 0 && blockSizes[y, x - 1] < units ? 2 : 0) + (y > 0 && blockSizes[y - 1, x] < units ? 1 : 0);
        var cdf = partitions[BitOperations.Log2((uint)units)][context];
        // Encode DC-only intra prediction on 8x8 blocks. Older streams also use 16x16.
        bool leaf = units <= (reference == null ? 1 : 2) && across && down;
        int selected = 0;
        bool skipped = false;
        bool compound = false;
        bool singleLocal = false;
        bool usesNewVector = false;
        int localReference = 0;
        VideoMotion localVector = default;
        CompoundMvStack.Prediction compoundPrediction = default;
        if (leaf && reader == null && reference != null)
        {
            int step = CoefficientTables.AcQuant[quantizer];
            var references = ReferencesFor(units);
            selected = VideoMotion.Select(motions, references, pixels, width, height, x * 8, y * 8,
                units * 8, SegmentContext(x, y).Prediction, step, prefiltered: ScaledVideoReference is not null);
            // Scale the squared error budget with quantizer spacing and the number of 8x8 units.
            int budget = step * step * units * units;
            leaf = selected >= 0;
            int error = budget / 4 + 1;
            if (leaf)
            {
                var shift = ScaledVideoReference is not null || motions[selected].NeedsInterpolation ? default : motions[selected];
                error = PredictionError(pixels, references[selected], shift, x * 8, y * 8, units * 8, budget / 4);
                skipped = error <= budget / 10;
                leaf = units == 1 || error <= budget / 4;
            }
            if (compoundBlocks != null && !mixedCompound && HasZeroCompoundNeighbours(x, y, units, motions))
            {
                int limit = Math.Min(budget / 10, error / 2);
                if (limit > 0 && CompoundError(pixels, reference, olderReference!, x * 8, y * 8, units * 8, limit) <= limit)
                {
                    selected = 7;
                    compound = skipped = leaf = true;
                }
            }
            if (!compound && !mixedCompound && encodeCompoundResidual && leaf && !skipped)
            {
                int limit = compareCompoundRate ? Math.Max(budget / 2, error) : error / 2;
                if (limit > 0 && SelectCompoundResidual(pixels, reference, motions, x, y, units, selected, step, limit,
                    out compoundPrediction, out _))
                {
                    selected = 7;
                    compound = true;
                }
            }
            if (singleVideoMode != null && leaf && !skipped &&
                SelectSingleLocal(pixels, reference, motions, x, y, units, selected, step, out localVector, out localReference))
            {
                singleLocal = true;
            }
            if (mixedCompound && leaf && !skipped)
            {
                int limit = Math.Max(budget / 2, error);
                compound = SelectMixedCompound(pixels, reference, motions, x, y, units, selected, step, limit,
                    singleLocal, localVector, localReference, out compoundPrediction);
                if (compound) singleLocal = false;
            }
            if (singleLocal || compound) selected = 7;
            if (localPartitionUnits >= 2 && singleVideoMode != null && units == 2 && !leaf &&
                KeepLocalPartition(pixels, reference, motions, x, y, step, cdf, out localVector, out localReference, out _))
            {
                selected = 7;
                singleLocal = leaf = true;
            }
        }
        bool complete = x + units <= cols && y + units <= rows;
        if (reader is null && localPartitionUnits >= 8 && units >= 4 && complete && reference != null)
        {
            int step = CoefficientTables.AcQuant[quantizer];
            int budget = step * step * units * units / 80;
            skipped = leaf = PredictionError(pixels, reference, default, x * 8, y * 8, units * 8, budget) <= budget;
        }
        if (reader is null && localPartitionUnits >= 4 && singleVideoMode != null && units == 4 && complete && !skipped &&
            KeepLargeLocalPartition(pixels, reference!, motions, x, y, CoefficientTables.AcQuant[quantizer], cdf,
                out localVector, out localReference))
        {
            selected = 7;
            singleLocal = leaf = true;
            if (mixedCompound)
            {
                int step = CoefficientTables.AcQuant[quantizer];
                int globalError = PredictionError(pixels, videoReferences[localReference], default,
                    x * 8, y * 8, units * 8, int.MaxValue);
                int limit = Math.Max(step * step * units * units / 2, globalError);
                compound = SelectMixedCompound(pixels, reference!, motions, x, y, units, localReference, step, limit,
                    true, localVector, localReference, out compoundPrediction);
                if (compound) singleLocal = false;
            }
        }
        if (RateDistortionSkip && reader is null && leaf && !skipped && !compound && reference is not null &&
            (singleLocal || selected >= 0 && !motions[selected].NeedsInterpolation &&
                !(selected == VideoGlobalMotion.Segment && GlobalWarp.Valid)))
        {
            double step = CoefficientTables.AcQuant[quantizer];
            double lambda = .12 * step * step / 64;
            byte[] selectedReference = singleLocal
                ? (motions[localReference].Older ? olderReference! : reference)
                : ReferencesFor(units)[selected];
            var motionForSkip = singleLocal ? localVector : motions[selected];
            var skipCdf = videoSkip![SkipContext(x, y)];
            double residualAdvantage = TrialResidualCost(pixels, selectedReference, null, motionForSkip, default,
                x, y, units, lambda, compareSkip: true);
            skipped = residualAdvantage > lambda * (ProbabilityCost(skipCdf, 1) - ProbabilityCost(skipCdf, 0));
        }
        double startBits = videoStatistics is null ? 0 : writer.EstimatedBitCount;
        if (across && down && reader != null)
        {
            int symbol = reader.Read(cdf);
            bool largeLocal = units >= 4 && singleVideoMode != null && complete;
            AvifDecoder.Require((symbol == 0 && (units <= 2 || largeLocal)) ||
                (symbol == 3 && units > 1));
            leaf = symbol == 0;
        }
        else if (across && down) writer.Write(leaf ? 0 : 3, cdf);
        else if (across || down)
        {
            ReadOnlySpan<int> symbols = across ? [2, 3, 4, 6, 7, 9] : [1, 3, 4, 5, 6, 8];
            int weight = 0;
            foreach (int s in symbols) weight += cdf.Values[s] - cdf.Values[s - 1];
            if (reader is null) writer.Write(1, [32768 - weight, 32768]);
            else AvifDecoder.Require(reader.Read([32768 - weight, 32768]) == 1);
        }
        if (videoStatistics is { } partitionStats)
            partitionStats.PartitionBits += writer.EstimatedBitCount - startBits;
        if (!leaf)
        {
            int half = units / 2;
            for (int j = 0; j < 2; j++)
                for (int i = 0; i < 2; i++)
                    VideoPartition(x + i * half, y + j * half, half, pixels, reference, motions, reader);
            return;
        }

        if (videoStatistics is { } blockStats && units <= 2) blockStats.BlocksBySize[units - 1]++;
        LocalIntraBlock? intraBlock = null;
        if (explicitIntraBlocks is not null && reference is not null && !skipped && units <= 4)
        {
            int chosenReference = singleLocal ? localReference : selected;
            var seed = singleLocal ? localVector : motions[selected];
            var comparison = singleLocal ? (motions[chosenReference].Older ? olderReference! : reference) : ReferencesFor(units)[selected];
            if (!singleLocal && (ScaledVideoReference is not null || seed.NeedsInterpolation || (selected == VideoGlobalMotion.Segment && GlobalWarp.Valid)))
                seed = default;
            intraBlock = ChooseInterPictureIntraBlock(pixels, comparison, seed, x, y, units, singleLocal);
            if (intraBlock is not null) selected = 7;
        }
        VideoMotion motion = default;
        VideoMotion futureMotion = default;
        WarpedPrediction warp = default;
        bool overlapping = false;
        bool globalAffine = false;
        VideoMotion affineVector = default;
        VideoMotion outputVector = default;
        int interpolation = 0;
        bool compoundGlobal = false;
        if (reference != null)
        {
            var (predicted, ctx) = SegmentContext(x, y);
            int segment;
            if (reader == null)
            {
                segment = selected;
                int symbol = 0;
                while (Deinterleave(symbol, predicted) != segment) symbol++;
                double before = videoStatistics is null ? 0 : writer.EstimatedBitCount;
                writer.Write(symbol, segmentCdfs[ctx]);
                if (videoStatistics is { } motionStats)
                {
                    motionStats.MotionBits += writer.EstimatedBitCount - before;
                    motionStats.MotionBlocks[segment]++;
                }
            }
            else
            {
                segment = Deinterleave(reader.Read(segmentCdfs[ctx]), predicted);
                AvifDecoder.Require((uint)segment < motions.Length ||
                    (segment == 7 && (compoundBlocks != null || singleVideoMode != null)));
            }
            if (segment == 7 && singleVideoMode != null && !compound)
            {
                if (mixedCompound) writer.Write(0, videoCompoundSkip![0]);
                var skipCdf = videoSkip![SkipContext(x, y)];
                double before = videoStatistics is null ? 0 : writer.EstimatedBitCount;
                if (reader is null) writer.Write(skipped ? 1 : 0, skipCdf);
                else skipped = reader.Read(skipCdf) == 1;
                if (videoStatistics is { } skipStats)
                {
                    skipStats.SkipBits += writer.EstimatedBitCount - before;
                    if (skipped) skipStats.SkippedBlocks++;
                    before = writer.EstimatedBitCount;
                }
                videoCdef?.Transfer(reader, writer, x, y, skipped);
                TransferVideoQuantizer(reader, units, skipped);
                if (mixedCompound) explicitCompoundMode!.TransferSelection(writer, segmentIds, compoundReferences!, x, y, false);
                if (explicitIntraBlocks is not null)
                {
                    writer.Write(intraBlock is null ? 1 : 0, interPictureFlag![InterPictureContext(x, y)]);
                    if (intraBlock is not null)
                    {
                        if (videoStatistics is { } flagStats)
                            flagStats.IntraModeBits += writer.EstimatedBitCount - before;
                        WriteInterPictureIntraBlock(intraBlock, x, y, units);
                        return;
                    }
                }
                singleVideoMode.Transfer(reader, writer, segmentIds, blockSizes, compoundReferences!, motions, x, y, units,
                    ref localVector, out usesNewVector, ref localReference);
                if (motions[localReference].Older)
                {
                    AvifDecoder.Require(olderReference is not null);
                    reference = olderReference;
                }
                if (videoStatistics is { } motionStats)
                {
                    motionStats.MotionBits += writer.EstimatedBitCount - before;
                    if (units == 2) motionStats.Local16Blocks++;
                    if (units == 4) motionStats.Local32Blocks++;
                    if (motions[localReference].Older) motionStats.OlderLocalBlocks++;
                    if (localVector.HasFinePhase) motionStats.EighthPelBlocks++;
                    if (skipped && localVector.NeedsInterpolation) motionStats.FractionalSkippedBlocks++;
                    if (Math.Abs(localVector.X) > VideoMotion.MaximumLocalTranslation ||
                        Math.Abs(localVector.Y) > VideoMotion.MaximumLocalTranslation) motionStats.WideLocalBlocks++;
                    if (Math.Abs(localVector.EighthX) > 2 * VideoMotion.MaximumWideLocalTranslation ||
                        Math.Abs(localVector.EighthY) > 2 * VideoMotion.MaximumWideLocalTranslation)
                        motionStats.ExtendedLocalBlocks++;
                    if (Math.Abs(localVector.EighthX) > 2 * VideoMotion.MaximumExtendedLocalTranslation ||
                        Math.Abs(localVector.EighthY) > 2 * VideoMotion.MaximumExtendedLocalTranslation)
                        motionStats.FarLocalBlocks++;
                }
                motion = localVector;
                singleLocal = true;
                SingleLocalBlockCount++;
            }
            else if (segment == 7)
            {
                int skipModeContext = (x > 0 && compoundBlocks![y, x - 1] ? 1 : 0) +
                    (y > 0 && compoundBlocks![y - 1, x] ? 1 : 0);
                var modeCdf = videoCompoundSkip![skipModeContext];
                if (reader is null) writer.Write(skipped ? 1 : 0, modeCdf);
                else skipped = reader.Read(modeCdf) == 1;
                compound = true;
                if (skipped)
                {
                    AvifDecoder.Require(HasZeroCompoundNeighbours(x, y, units, motions));
                    compoundPrediction = new(new(0, Array.FindIndex(motions, motion => motion.Older)), default, new(0, 0, true));
                    CompoundSkipBlockCount++;
                }
                else
                {
                    AvifDecoder.Require(Array.FindIndex(motions, motion => motion.Older) == 4);
                    VideoSymbol(reader, videoSkip![SkipContext(x, y)], 0);
                    if (mixedCompound)
                    {
                        videoCdef?.Transfer(reader, writer, x, y, skipped);
                        TransferVideoQuantizer(reader, units, skipped);
                        explicitCompoundMode!.TransferSelection(writer, segmentIds, compoundReferences!, x, y, true);
                    }
                    (explicitCompoundMode ??= new()).Transfer(reader, writer, segmentIds, blockSizes,
                        compoundReferences!, motions, x, y, units, ref compoundPrediction, out compoundGlobal);
                    motion = compoundPrediction.Past;
                    futureMotion = compoundPrediction.Future;
                    AvifDecoder.Require(!motion.Older && futureMotion.Older &&
                        (regularFilter || bilinearCompound || (!motion.NeedsInterpolation && !futureMotion.NeedsInterpolation)));
                    CompoundResidualBlockCount++;
                    if (compoundPrediction.Pair == CompoundVideoMode.ReferencePair.Translated) CompoundTranslatedBlockCount++;
                    if (compoundPrediction.Local) CompoundLocalBlockCount++;
                }
            }
            else
            {
                motion = motions[segment];
                globalAffine = segment == VideoGlobalMotion.Segment && GlobalWarp.Valid;
                if (globalAffine && videoStatistics is { } globalStats) globalStats.GlobalWarpBlocks++;
                if (globalAffine) affineVector = GlobalWarp.CenterMotion(x * 8, y * 8, units * 8, HighPrecision) with { Older = motion.Older };
                if (reader == null)
                {
                    reference = ReferencesFor(units)[segment];
                    if (ScaledVideoReference is not null || motion.NeedsInterpolation) motion = default;
                }
                else
                {
                    if (motion.Older) reference = olderReference!;
                    if (globalAffine)
                    {
                        motion = affineVector;
                        warp = GlobalWarp;
                    }
                }
            }
            for (int j = y; j < y + units; j++)
                for (int i = x; i < x + units; i++)
                    segmentIds[j, i] = segment;
            // Video inter blocks reuse the intra mode grid to track neighbouring skip flags.
            int skipContext = SkipContext(x, y);
            var distribution = videoSkip![skipContext];
            if (!compound && !singleLocal && reader == null)
            {
                double before = videoStatistics is null ? 0 : writer.EstimatedBitCount;
                writer.Write(skipped ? 1 : 0, distribution);
                if (videoStatistics is { } skipStats)
                {
                    skipStats.SkipBits += writer.EstimatedBitCount - before;
                    if (skipped) skipStats.SkippedBlocks++;
                }
            }
            else if (!compound && !singleLocal) skipped = reader!.Read(distribution) == 1;
            if (!singleLocal && !(mixedCompound && compound))
            {
                videoCdef?.Transfer(reader, writer, x, y, skipped);
                TransferVideoQuantizer(reader, units, skipped);
            }
            bool useWarpMode = false;
            if (localWarpMode is not null && !globalAffine && !compound)
            {
                double before = videoStatistics is null ? 0 : writer.EstimatedBitCount;
                warp = localWarpMode.Transfer(reader, writer, segmentIds, blockSizes, compoundReferences!, motions,
                    x, y, units, singleLocal ? localReference : segment, singleLocal ? motion : motions[segment],
                    singleLocal && !skipped, pixels, reference!, regularFilter, quantizer, videoOverlap,
                    out useWarpMode, out overlapping);
                if (videoStatistics is { } warpStats)
                {
                    warpStats.MotionBits += writer.EstimatedBitCount - before;
                    if (warp.Valid) warpStats.WarpedBlocks++;
                    if (overlapping) warpStats.OverlappedBlocks++;
                }
            }
            if (switchableInterpolation is not null)
            {
                int referenceIndex = compound ? compoundPrediction.Pair.Past : singleLocal ? localReference : segment;
                bool translated = (motion.EighthX | motion.EighthY | futureMotion.EighthX | futureMotion.EighthY) != 0;
                bool hasFilter = compound ? !skipped && (!compoundGlobal || translated) :
                    !useWarpMode && !globalAffine && (singleLocal || (motions[segment].EighthX | motions[segment].EighthY) != 0);
                if (hasFilter)
                {
                    var filterCdf = switchableInterpolation.Context(x, y, referenceIndex, compound);
                    double before = videoStatistics is null ? 0 : writer.EstimatedBitCount;
                    if (reader is null)
                    {
                        if (compound && (motion.NeedsInterpolation || futureMotion.NeedsInterpolation))
                            interpolation = ChooseCompoundInterpolation(pixels, reference!, olderReference!, x * 8, y * 8,
                                units * 8, compoundPrediction, filterCdf);
                        else if (singleLocal && motion.NeedsInterpolation && !skipped)
                            interpolation = VideoSwitchableFilter.Choose(pixels, reference!, width, height,
                                x * 8, y * 8, units * 8, motion, quantizer, filterCdf);
                        writer.Write(interpolation, filterCdf);
                    }
                    else interpolation = reader.Read(filterCdf);
                    if (videoStatistics is { } filterStats)
                    {
                        filterStats.MotionBits += writer.EstimatedBitCount - before;
                        if (interpolation != 0) filterStats.AlternateInterpolationBlocks++;
                    }
                }
                switchableInterpolation.Remember(x, y, units, referenceIndex, interpolation,
                    compound ? compoundPrediction.Pair.Future : -1);
            }
            if (OutputVectors is not null && !compound)
                outputVector = singleLocal ? localVector : globalAffine ? affineVector : motions[segment];
        }
        else
        {
            double before = videoStatistics is null ? 0 : writer.EstimatedBitCount;
            VideoSymbol(reader, skip, 0);
            VideoSymbol(reader, lumaModes[0], 0);
            VideoSymbol(reader, chromaModes[0], 0);
            if (videoStatistics is { } intraStats)
                intraStats.IntraModeBits += writer.EstimatedBitCount - before;
        }

        AvifDecoder.Require(units != 8 || (reference is not null && skipped));
        if (units >= 4 && skipped && videoStatistics is { } largeStats) largeStats.LargeSkippedBlocks++;
        bool splitTransform = transformTree != null && (reader != null || skipped) &&
            TransferTransformTree(reader, x, y, units, skipped);
        // Inter chroma inherits the transform signalled by nonzero luma coefficients.
        int transform = 1;
        bool zeroResidual = true;
        int offset = 0;
        bool optimizeLuma = optimizeInter && reference != null && !skipped && reader == null;
        int lumaSize = units * 8;
        Span<double> interTargets = optimizeLuma ? stackalloc double[lumaSize * lumaSize] : [];
        Span<int> overlapBuffer = overlapping ? stackalloc int[lumaSize * lumaSize] : [];
        Span<byte> compoundMask = compoundPrediction.DifferenceMask != 0 ? stackalloc byte[lumaSize * lumaSize] : [];
        for (int plane = 0; plane < 3; plane++)
        {
            int scale = plane == 0 ? 1 : 2;
            int size = units * 8 / scale, px = x * 8 / scale, py = y * 8 / scale;
            int stride = strides[plane];
            if (compound && skipped)
            {
                coefficients.ClearBlock(plane, px, py, size);
                for (int row = 0; row < size; row++)
                    for (int col = 0; col < size; col++)
                    {
                        int index = offset + (py + row) * stride + px + col;
                        int value = AverageReference(reference![index], olderReference![index]);
                        if (reader != null) decodedVideo[index] = (byte)value;
                        else reconstructed[plane][index - offset] = value;
                    }
                offset += stride * heights[plane];
                continue;
            }
            Span<int> blended = overlapping ? overlapBuffer[..(size * size)] : [];
            if (overlapping)
            {
                videoOverlap!.Predict(reference!, plane, x, y, units, motion, interpolation, blended);
                videoOverlap.Blend(blended, plane, x, y, units);
            }
            if (reader != null)
            {
                if (splitTransform && plane == 0)
                {
                    int child = size / 2;
                    for (int row = py; row < py + size; row += child)
                        for (int column = px; column < px + size; column += child)
                            DecodeVideoBlock(reader, reference, motion, false, 0, column, row, child, offset, ref transform,
                                splitLuma: true, warp: warp, interpolation: interpolation, blended: blended,
                                blendStride: size, blendOffset: (row - py) * size + column - px);
                }
                else DecodeVideoBlock(reader, reference, motion, skipped, plane, px, py, size, offset, ref transform,
                    compound, futureMotion, warp: warp, interpolation: interpolation, blended: blended, blendStride: size);
                offset += stride * heights[plane];
                continue;
            }
            bool filteredSkip = skipped && singleLocal && regularFilter && motion.NeedsInterpolation;
            var scaledLocal = singleLocal ? ScaledReferenceFor(reference) : null;
            var prediction = reference == null ? Predict(plane, px, py, size, 0)
                : skipped && !filteredSkip && scaledLocal is null ? [] : new int[size * size];
            if (overlapping) blended.CopyTo(prediction);
            else if (warp.Valid && size >= 8)
                warp.Predict(reference.AsSpan(offset), stride, heights[plane], px, py, size, plane == 0 ? 0 : 1, prediction);
            else if (regularFilter && compound && !skipped)
                PredictRegularCompound(reference!, olderReference!, motion, futureMotion, offset, stride, heights[plane],
                    px, py, size, scale, prediction, compoundPrediction.FirstWeight, compoundMask,
                    invertMask: compoundPrediction.DifferenceMask < 0, interpolation: interpolation);
            else if (scaledLocal is not null)
                PredictScaledBlock(scaledLocal, plane, px, py, size, motion, prediction);
            else if (regularFilter && reference != null && motion.NeedsInterpolation && (!skipped || filteredSkip))
                VideoInterpolation.Predict(reference.AsSpan(offset), stride, heights[plane], px, py, size, size,
                    motion, scale, size == 4, prediction, interpolation);
            else if (reference != null)
                for (int row = 0; row < size; row++)
                {
                    for (int col = 0; col < size; col++)
                    {
                        int index = offset + (py + row) * stride + px + col;
                        int value = compound ? CompoundSample(reference, olderReference!, motion, futureMotion,
                            offset, stride, heights[plane], px + col, py + row, scale, compoundPrediction.FirstWeight)
                            : motion == default ? reference[index]
                            : motion.Sample(reference, offset, stride, heights[plane], px + col, py + row, scale);
                        if (skipped) reconstructed[plane][(py + row) * stride + px + col] = value;
                        else prediction[row * size + col] = value;
                    }
                }
            if (skipped)
            {
                if (filteredSkip || scaledLocal is not null)
                    for (int row = 0; row < size; row++)
                        prediction.AsSpan(row * size, size).CopyTo(reconstructed[plane].AsSpan((py + row) * stride + px, size));
                coefficients.ClearBlock(plane, px, py, size);
                offset += stride * heights[plane];
                continue;
            }
            int[] levels;
            int[]? reconstruction = null;
            int planeQuantizer = plane == 0 ? quantizer : chromaQuantizer;
            var differences = new int[size * size];
            bool changed = false;
            for (int i = 0; i < differences.Length; i++)
            {
                differences[i] = pixels[offset + (py + i / size) * stride + px + i % size] - prediction[i];
                changed |= differences[i] != 0;
            }
            if (!changed) levels = differences;
            else if (transform == 0) levels = IdentityLevels(differences, planeQuantizer);
            else if (transform > 1) levels = ResidualTransform.Quantize(differences, size, planeQuantizer, transform);
            else if (reference == null) levels = ResidualTransform.Quantize(differences, size, planeQuantizer);
            else if (optimizeLuma && (plane == 0 || OptimizeInterChroma))
            {
                levels = ResidualTransform.QuantizeVideoDct(differences, size, planeQuantizer, interTargets, acBias: InterAcQuantizationBias);
                int step = CoefficientTables.AcQuant[planeQuantizer];
                coefficients.Model(plane, px, py, size, adaptRates: AdaptInterCoefficientRates).Optimize(levels, interTargets,
                    planeQuantizer, .18 * step * step / 64, interTransform: 1);
            }
            else levels = ResidualTransform.QuantizeVideo(differences, size, planeQuantizer, acBias: InterAcQuantizationBias);
            if (transformTree != null && plane == 0)
            {
                if ((size == 32 || (size == 16 && SplitMediumTransforms)) && changed &&
                    TryWriteSplitLuma(differences, prediction, px, py, size, levels, ref zeroResidual))
                {
                    offset += stride * heights[plane];
                    continue;
                }
                TransferTransformTree(null, x, y, units, skipped: false);
            }
            int dctCost = reference != null && plane == 0 && changed && size < 32 ? LevelCost(levels) : 0;
            if (coefficients.ExpandedInterTransforms && reference != null && plane == 0 && changed && size < 32)
                ChooseInterTransform(differences, prediction, px, py, size, ref transform, ref levels, out reconstruction);
            else if (dctCost > 24)
            {
                int[] identity = IdentityLevels(differences, quantizer);
                int cost = LevelCost(identity);
                bool useIdentity = cost > 0 && cost + 10 < dctCost;
                // Resolve close calls on busy inter blocks with the tile's current
                // probabilities. The winning reconstruction becomes the reference.
                if (size == 8 && cost > 70 && Math.Abs(cost + 10 - dctCost) <= dctCost / 10)
                {
                    var model = coefficients.Model(0, px, py, size);
                    int[] dctPixels = ResidualTransform.Reconstruct(levels, size, quantizer);
                    int[] identityPixels = ResidualTransform.Reconstruct(identity, size, quantizer, 0);
                    int step = CoefficientTables.AcQuant[quantizer];
                    double lambda = .6 * step * step / 64;
                    useIdentity = VideoError(differences, prediction, identityPixels) + lambda * model.InterRate(identity, 0)
                        < VideoError(differences, prediction, dctPixels) + lambda * model.InterRate(levels, 1);
                    reconstruction = useIdentity ? identityPixels : dctPixels;
                }
                if (useIdentity)
                {
                    transform = 0;
                    levels = identity;
                }
            }
            if (dctCost > 0 && size == 8 && (!optimizeLuma || transform != 1))
                TrimTail(levels, differences, prediction, px, py, transform, ref reconstruction);
            else if (OptimizeInterTails && optimizeLuma && plane == 0 && changed && transform == 1)
                TrimTail(levels, differences, prediction, px, py, transform, ref reconstruction, size, maximumLevels: 6);
            double before = videoStatistics is null ? 0 : writer.EstimatedBitCount;
            coefficients.Write(levels, plane, px, py, size, transform: transform, inter: reference != null);
            if (videoStatistics is { } residualStats)
            {
                residualStats.ResidualBits[plane] += writer.EstimatedBitCount - before;
                if (optimizeLuma && plane == 0 && transform == 1 && changed)
                    residualStats.OptimizedDctBlocks[BitOperations.Log2((uint)size) - 3]++;
                foreach (int level in levels)
                    if (level != 0)
                    {
                        residualStats.NonzeroLevels[plane]++;
                        zeroResidual = false;
                    }
            }
            int[] delta = reconstruction ?? (levels.AsSpan().ContainsAnyExcept(0) ?
                ResidualTransform.Reconstruct(levels, size, planeQuantizer, transform) : levels);
            for (int i = 0; i < delta.Length; i++)
                reconstructed[plane][(py + i / size) * stride + px + i % size] = Math.Clamp(prediction[i] + delta[i], 0, 255);
            offset += stride * heights[plane];
        }
        if (videoStatistics is { } transformStats && !skipped)
        {
            if (zeroResidual) transformStats.ZeroResidualBlocks++;
            if (transform == 0) transformStats.IdentityBlocks++;
            if (transform > 1) transformStats.DirectionalTransformBlocks++;
        }
        for (int j = y; j < y + units; j++)
            for (int i = x; i < x + units; i++)
            {
                blockSizes[j, i] = units;
                modes[j, i] = skipped ? 1 : 0;
                if (compoundBlocks != null) compoundBlocks[j, i] = compound && skipped;
                if (compound) compoundReferences![j, i] = compoundPrediction;
                if (singleLocal) compoundReferences![j, i] = new(new(localReference, -1), localVector, default, Local: usesNewVector);
                if (globalAffine && compoundReferences is not null)
                    compoundReferences[j, i] = new(new(VideoGlobalMotion.Segment, -1), affineVector, default);
                if (OutputVectors is not null) OutputVectors[j, i] = outputVector;
            }
    }

    private static int AverageReference(byte a, byte b) => (a + b + 1) >> 1;

    private int SkipContext(int x, int y) => (x > 0 ? modes[y, x - 1] : 0) + (y > 0 ? modes[y - 1, x] : 0);

    private bool SelectSingleLocal(ReadOnlySpan<byte> pixels, byte[] reference, VideoMotion[] motions, int x, int y,
        int units, int selected, int step, out VideoMotion vector, out int localReference)
    {
        var mode = singleVideoMode!;
        localReference = 0;
        vector = default;
        var (predicted, context) = SegmentContext(x, y);
        var cdf = segmentCdfs[context];
        double lambda = .6 * step * step / 64;
        var global = ScaledVideoReference is not null || motions[selected].NeedsInterpolation ? default : motions[selected];
        double bestCost = double.PositiveInfinity;
        bool found = false;
        int alternateReference = mixedCompound ? 4 : 1;
        int referenceCount = motions[alternateReference].Older ? 2 : 1;
        for (int candidateIndex = 0; candidateIndex < referenceCount; candidateIndex++)
        {
            int candidate = candidateIndex == 0 ? 0 : alternateReference;
            byte[] source = candidate == 0 ? reference : olderReference!;
            var seed = motions[selected].Older == (candidate != 0) ? motions[selected] : motions[candidate];
            if (GlobalWarp.Valid && selected == VideoGlobalMotion.Segment && motions[selected].Older == (candidate != 0))
                seed = GlobalWarp.CenterMotion(x * 8, y * 8, units * 8, HighPrecision) with { Older = candidate != 0 };
            var predictor = mode.FindPredictor(segmentIds, blockSizes, compoundReferences!, motions, x, y, units, candidate).Past;
            var trial = SearchSingleVector(pixels, source, x, y, units, step, seed, predictor);
            if (trial == motions[selected]) continue;
            if (!found)
                bestCost = TrialResidualCost(pixels, ReferencesFor(units)[selected], null, global, default, x, y, units, lambda);
            double localCost = TrialResidualCost(pixels, source, null, trial, default, x, y, units, lambda);
            int referenceIndex = candidate;
            double additionalBits = mode.Transfer(null, null, segmentIds, blockSizes, compoundReferences!, motions, x, y, units,
                ref trial, out _, ref referenceIndex) + ProbabilityCost(cdf, SegmentSymbol(7, predicted)) -
                ProbabilityCost(cdf, SegmentSymbol(selected, predicted));
            double cost = localCost + lambda * additionalBits;
            if (cost >= bestCost) continue;
            bestCost = cost;
            localReference = candidate;
            vector = trial;
            found = true;
        }
        return found;
    }

    private bool KeepLocalPartition(ReadOnlySpan<byte> pixels, byte[] reference, VideoMotion[] motions, int x, int y,
        int step, AdaptiveCdf partition, out VideoMotion vector, out int localReference, out double bestCost, bool fullComparison = false)
    {
        var mode = singleVideoMode!;
        double lambda = .25 * step * step / 64;
        var (predicted, context) = SegmentContext(x, y);
        var nearest = mode.FindPredictor(segmentIds, blockSizes, compoundReferences!, motions, x, y, 2).Past;
        vector = SearchSingleVector(pixels, reference, x, y, 2, step, motions[0], nearest);
        double parentBits = ProbabilityCost(partition, 0) + ProbabilityCost(segmentCdfs[context], SegmentSymbol(7, predicted)) +
            ProbabilityCost(videoSkip![SkipContext(x, y)], 0) +
            mode.EstimateLast(segmentIds, blockSizes, compoundReferences!, motions, x, y, 2, ref vector, out _);
        double parent = TrialResidualCost(pixels, reference, null, vector, default, x, y, 2, lambda) + lambda * parentBits;
        localReference = PreferSecondPartitionReference(pixels, motions, x, y, 2, step, partition, lambda, ref vector, ref parent)
            ? mixedCompound ? 4 : 1 : 0;
        double split = lambda * (ProbabilityCost(partition, 3) + 4 * ProbabilityCost(partitions[0][0], 0));
        Span<int> choices = stackalloc int[4];
        Span<double> residualCosts = stackalloc double[4];
        var childReferences = ReferencesFor(1);
        // Price the children against the current tile probabilities and neighbours.
        // Contexts inside the 16x16 region will adapt as the children are actually written.
        for (int child = 0; child < 4; child++)
        {
            int col = x + (child & 1), row = y + (child >> 1);
            var (childPrediction, childContext) = SegmentContext(col, row);
            var segment = segmentCdfs[childContext];
            var skip = videoSkip[SkipContext(col, row)];
            int chosen = VideoMotion.Select(motions, childReferences, pixels, width, height, col * 8, row * 8,
                8, childPrediction, step, prefiltered: ScaledVideoReference is not null);
            var global = ScaledVideoReference is not null || motions[chosen].NeedsInterpolation ? default : motions[chosen];
            int budget = step * step / 10;
            int error = PredictionError(pixels, childReferences[chosen], global, col * 8, row * 8, 8, budget);
            double globalBits = ProbabilityCost(segment, SegmentSymbol(chosen, childPrediction));
            if (error <= budget)
            {
                choices[child] = -1;
                split += error + lambda * (globalBits + ProbabilityCost(skip, 1));
                continue;
            }
            choices[child] = chosen;
            residualCosts[child] = TrialResidualCost(pixels, childReferences[chosen], null, global, default, col, row, 1, lambda) +
                lambda * globalBits;
            split += residualCosts[child] + lambda * ProbabilityCost(skip, 0);
        }
        // A shared-vector split is an upper bound on the best split cost.
        for (int child = 0; child < 4 && (parent < split || fullComparison); child++)
        {
            int chosen = choices[child];
            if (chosen < 0) continue;
            int col = x + (child & 1), row = y + (child >> 1);
            var childNearest = mode.FindPredictor(segmentIds, blockSizes, compoundReferences!, motions, col, row, 1).Past;
            var local = SearchSingleVector(pixels, reference, col, row, 1, step, motions[chosen] with { Older = false }, childNearest);
            if (local == motions[chosen]) continue;
            var (childPrediction, childContext) = SegmentContext(col, row);
            double bits = ProbabilityCost(segmentCdfs[childContext], SegmentSymbol(7, childPrediction)) +
                mode.EstimateLast(segmentIds, blockSizes, compoundReferences!, motions, col, row, 1, ref local, out _);
            double cost = TrialResidualCost(pixels, reference, null, local, default, col, row, 1, lambda) + lambda * bits;
            split -= Math.Max(0, residualCosts[child] - cost);
        }
        bestCost = Math.Min(parent, split);
        return parent < split;
    }

    private bool KeepLargeLocalPartition(ReadOnlySpan<byte> pixels, byte[] reference, VideoMotion[] motions, int x, int y,
        int step, AdaptiveCdf partition, out VideoMotion vector, out int localReference)
    {
        const int units = 4;
        var (predicted, _) = SegmentContext(x, y);
        var seed = GlobalWarp.Valid && predicted == VideoGlobalMotion.Segment && !motions[predicted].Older ?
            GlobalWarp.CenterMotion(x * 8, y * 8, units * 8, HighPrecision) : motions[Math.Min(predicted, motions.Length - 1)];
        var nearest = singleVideoMode!.FindPredictor(segmentIds, blockSizes, compoundReferences!, motions, x, y, units).Past;
        vector = SearchSingleVector(pixels, reference, x, y, units, step, seed, nearest);
        double lambda = .25 * step * step / 64;
        double parent = LocalPartitionCost(pixels, reference, motions, x, y, units, partition, lambda, vector);
        localReference = PreferSecondPartitionReference(pixels, motions, x, y, units, step, partition, lambda, ref vector, ref parent)
            ? mixedCompound ? 4 : 1 : 0;
        double split = lambda * ProbabilityCost(partition, 3);
        for (int child = 0; child < 4 && split <= parent; child++)
        {
            int col = x + (child & 1) * 2, row = y + (child >> 1) * 2;
            int context = (col > 0 && blockSizes[row, col - 1] < 2 ? 2 : 0) +
                (row > 0 && blockSizes[row - 1, col] < 2 ? 1 : 0);
            var childPartition = partitions[1][context];
            var (predictor, segmentContext) = SegmentContext(col, row);
            int global = VideoMotion.Select(motions, videoReferences, pixels, width, height, col * 8, row * 8, 16, predictor, step,
                prefiltered: ScaledVideoReference is not null);
            if (global >= 0)
            {
                var motion = ScaledVideoReference is not null || motions[global].NeedsInterpolation ? default : motions[global];
                int budget = step * step;
                int error = PredictionError(pixels, videoReferences[global], motion, col * 8, row * 8, 16, budget);
                double bits = ProbabilityCost(childPartition, 0) +
                    ProbabilityCost(segmentCdfs[segmentContext], SegmentSymbol(global, predictor));
                var skip = videoSkip![SkipContext(col, row)];
                if (error <= 4 * step * step / 10)
                {
                    split += error + lambda * (bits + ProbabilityCost(skip, 1));
                    continue;
                }
                if (error <= budget)
                {
                    double coded = TrialResidualCost(pixels, videoReferences[global], null, motion, default, col, row, 2, lambda) +
                        lambda * (bits + ProbabilityCost(skip, 0));
                    var inherited = singleVideoMode.FindPredictor(segmentIds, blockSizes, compoundReferences!, motions, col, row, 2).Past;
                    var local = SearchSingleVector(pixels, reference, col, row, 2, step, motions[global] with { Older = false }, inherited);
                    split += local == motions[global] ? coded :
                        Math.Min(coded, LocalPartitionCost(pixels, reference, motions, col, row, 2, childPartition, lambda, local));
                    continue;
                }
            }
            KeepLocalPartition(pixels, reference, motions, col, row, step, childPartition, out _, out _, out double childCost, fullComparison: true);
            split += childCost;
        }
        return parent < split;
    }

    private bool PreferSecondPartitionReference(ReadOnlySpan<byte> pixels, VideoMotion[] motions, int x, int y, int units,
        int step, AdaptiveCdf partition, double lambda, ref VideoMotion motion, ref double cost)
    {
        int alternateReference = mixedCompound ? 4 : 1;
        if (!SearchBothPartitionReferences || olderReference is null || !motions[alternateReference].Older) return false;
        int localReference = alternateReference;
        var mode = singleVideoMode!;
        var (predicted, context) = SegmentContext(x, y);
        var seed = GlobalWarp.Valid && predicted == VideoGlobalMotion.Segment && motions[predicted].Older ?
            GlobalWarp.CenterMotion(x * 8, y * 8, units * 8, HighPrecision) with { Older = true } :
            predicted < motions.Length && motions[predicted].Older ? motions[predicted] : motions[alternateReference];
        var nearest = mode.FindPredictor(segmentIds, blockSizes, compoundReferences!, motions, x, y, units, alternateReference).Past;
        var trial = SearchSingleVector(pixels, olderReference, x, y, units, step, seed, nearest);
        double bits = ProbabilityCost(partition, 0) + ProbabilityCost(segmentCdfs[context], SegmentSymbol(7, predicted)) +
            ProbabilityCost(videoSkip![SkipContext(x, y)], 0) +
            mode.Transfer(null, null, segmentIds, blockSizes, compoundReferences!, motions, x, y, units, ref trial,
                out _, ref localReference);
        double test = TrialResidualCost(pixels, olderReference, null, trial, default, x, y, units, lambda) + lambda * bits;
        if (test >= cost) return false;
        cost = test;
        motion = trial;
        return true;
    }

    private double LocalPartitionCost(ReadOnlySpan<byte> pixels, byte[] reference, VideoMotion[] motions, int x, int y,
        int units, AdaptiveCdf partition, double lambda, VideoMotion motion)
    {
        var (predicted, context) = SegmentContext(x, y);
        double bits = ProbabilityCost(partition, 0) + ProbabilityCost(segmentCdfs[context], SegmentSymbol(7, predicted)) +
            ProbabilityCost(videoSkip![SkipContext(x, y)], 0) +
            singleVideoMode!.EstimateLast(segmentIds, blockSizes, compoundReferences!, motions, x, y, units, ref motion, out _);
        return TrialResidualCost(pixels, reference, null, motion, default, x, y, units, lambda) + lambda * bits;
    }

    private VideoMotion SearchSingleVector(ReadOnlySpan<byte> pixels, byte[] reference, int x, int y,
        int units, int step, VideoMotion seed, VideoMotion predictor)
    {
        int left = x * 8, top = y * 8, extent = units * 8;
        var vector = seed;
        int costScale = Math.Max(1, step * step / 512);
        int limit = WideLocalMotion ? VideoMotion.MaximumWideLocalTranslation : VideoMotion.MaximumLocalTranslation;
        if (GlobalWarp.Valid)
            vector = new(Math.Clamp(vector.X, -limit, limit), Math.Clamp(vector.Y, -limit, limit), seed.Older);
        int best = SampledSingleError(pixels, reference, left, top, extent, vector) + MotionPenalty(vector);
        int seeded = SampledSingleError(pixels, reference, left, top, extent, predictor);
        if (seeded < best && (!GlobalWarp.Valid || (Math.Abs(predictor.X) <= limit && Math.Abs(predictor.Y) <= limit)))
        {
            vector = predictor;
            best = seeded;
        }
        if (PreviousVectors is not null)
        {
            int previousX = Math.Clamp(x + predictor.X / 32, 0, width / 8 - 1);
            int previousY = Math.Clamp(y + predictor.Y / 32, 0, height / 8 - 1);
            TryPrevious(pixels, PreviousVectors[y, x]);
            if (previousX != x || previousY != y) TryPrevious(pixels, PreviousVectors[previousY, previousX]);
        }
        for (int delta = 16; delta >= 1 && best > 0; delta >>= 1)
        {
            VideoMotion centre = vector;
            for (int dy = -delta; dy <= delta; dy += delta)
                for (int dx = -delta; dx <= delta; dx += delta)
                {
                    if (dx == 0 && dy == 0) continue;
                    var candidate = new VideoMotion(centre.X + dx, centre.Y + dy, seed.Older);
                    if (Math.Abs(candidate.X) > limit || Math.Abs(candidate.Y) > limit) continue;
                    Consider(pixels, candidate);
                }
        }
        int widerSearchExtent = RefineLargeMotion && ExtendedLocalMotion ? 32 : 16;
        if (WideLocalMotion && extent <= widerSearchExtent && best > step * step * units * units / 8)
        {
            const int near = VideoMotion.MaximumLocalTranslation;
            for (int dy = -limit; dy <= limit; dy += 8)
                for (int dx = -limit; dx <= limit; dx += 8)
                    if (Math.Abs(dx) > near || Math.Abs(dy) > near)
                        Consider(pixels, new(dx, dy, seed.Older));

            if (Math.Abs(vector.X) > near || Math.Abs(vector.Y) > near)
            {
                var centre = vector;
                for (int dy = -4; dy <= 4; dy++)
                    for (int dx = -4; dx <= 4; dx++)
                    {
                        var candidate = new VideoMotion(centre.X + dx, centre.Y + dy, seed.Older);
                        if (Math.Abs(candidate.X) <= limit && Math.Abs(candidate.Y) <= limit)
                            Consider(pixels, candidate);
                    }
            }
        }
        if (ExtendedLocalMotion && extent <= widerSearchExtent && best > step * step * units * units / 4)
        {
            const int extendedLimit = VideoMotion.MaximumExtendedLocalTranslation;
            for (int dy = -extendedLimit; dy <= extendedLimit; dy += 16)
                for (int dx = -extendedLimit; dx <= extendedLimit; dx += 16)
                    if (Math.Abs(dx) > limit || Math.Abs(dy) > limit)
                        Consider(pixels, new(dx, dy, seed.Older));

            int searchLimit = extendedLimit;
            if (FarLocalMotion)
            {
                searchLimit = VideoMotion.MaximumFarLocalTranslation;
                for (int dy = -searchLimit; dy <= searchLimit; dy += 32)
                    for (int dx = -searchLimit; dx <= searchLimit; dx += 32)
                        if (Math.Abs(dx) > extendedLimit || Math.Abs(dy) > extendedLimit)
                            Consider(pixels, new(dx, dy, seed.Older));
            }

            if (Math.Abs(vector.X) > limit || Math.Abs(vector.Y) > limit)
            {
                limit = searchLimit;
                for (int delta = 8; delta > 0; delta >>= 1)
                {
                    var center = vector;
                    for (int dy = -delta; dy <= delta; dy += delta)
                        for (int dx = -delta; dx <= delta; dx += delta)
                        {
                            if ((dx | dy) == 0) continue;
                            var candidate = new VideoMotion(center.X + dx, center.Y + dy, seed.Older);
                            if (Math.Abs(candidate.X) <= limit && Math.Abs(candidate.Y) <= limit)
                                Consider(pixels, candidate);
                        }
                }
            }
        }
        int refineExtent = RefineLargeMotion ? 32 : 16;
        if (RefineRegularMotion && regularFilter && extent <= refineExtent)
        {
            var center = vector;
            Span<int> prediction = stackalloc int[extent * extent];
            best = FilteredSampleError(pixels, reference, left, top, extent, vector, prediction) + MotionPenalty(vector);
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    var candidate = new VideoMotion(center.X + dx, center.Y + dy, seed.Older);
                    if (Math.Abs(candidate.X) > limit || Math.Abs(candidate.Y) > limit) continue;
                    int penalty = MotionPenalty(candidate);
                    if (penalty >= best) continue;
                    int cost = FilteredSampleError(pixels, reference, left, top, extent, candidate, prediction) + penalty;
                    if (cost >= best) continue;
                    vector = candidate;
                    best = cost;
                }
        }
        if (HighPrecision && extent <= refineExtent)
        {
            var center = vector;
            Span<int> prediction = stackalloc int[extent * extent];
            best = FineSearchError(pixels, reference, left, top, extent, vector, prediction) + MotionPenalty(vector);
            int radius = WiderFineMotionSearch ? 2 : 1;
            for (int dy = -radius; dy <= radius; dy++)
                for (int dx = -radius; dx <= radius; dx++)
                {
                    if ((dx | dy) == 0) continue;
                    int mx = center.EighthX + dx, my = center.EighthY + dy;
                    if (Math.Abs(mx) > 2 * limit || Math.Abs(my) > 2 * limit) continue;
                    var candidate = VideoMotion.FromEighths(mx, my, seed.Older);
                    int error = FineSearchError(pixels, reference, left, top, extent, candidate, prediction);
                    int cost = error + MotionPenalty(candidate);
                    if (cost >= best) continue;
                    best = cost;
                    vector = candidate;
                }
        }
        return vector;

        void Consider(ReadOnlySpan<byte> source, VideoMotion candidate)
        {
            int penalty = MotionPenalty(candidate);
            if (penalty >= best) return;
            int error = SampledSingleError(source, reference, left, top, extent, candidate, best - penalty) + penalty;
            if (error >= best) return;
            vector = candidate;
            best = error;
        }

        void TryPrevious(ReadOnlySpan<byte> source, VideoMotion previous)
        {
            int numerator = seed.Older ? 2 : 1, denominator = previous.Older ? 2 : 1;
            var candidate = HighPrecision ? VideoMotion.FromEighths(previous.EighthX * numerator / denominator,
                previous.EighthY * numerator / denominator, seed.Older) :
                new VideoMotion(previous.X * numerator / denominator, previous.Y * numerator / denominator, seed.Older);
            if (Math.Abs(candidate.X) <= limit && Math.Abs(candidate.Y) <= limit)
                Consider(source, candidate);
        }

        int MotionPenalty(VideoMotion candidate) => costScale * (HighPrecision ?
            ComponentBits(candidate.EighthX - predictor.EighthX) + ComponentBits(candidate.EighthY - predictor.EighthY) :
            ComponentBits(candidate.X - predictor.X) + ComponentBits(candidate.Y - predictor.Y));
    }

    private int FineSearchError(ReadOnlySpan<byte> pixels, byte[] reference, int x, int y, int extent,
        VideoMotion motion, Span<int> prediction)
    {
        if (!UseFullResolutionMotionCost)
            return regularFilter ? FilteredSampleError(pixels, reference, x, y, extent, motion, prediction) :
                SampledSingleError(pixels, reference, x, y, extent, motion);
        if (ScaledReferenceFor(reference) is { } scaled)
            PredictScaledBlock(scaled, 0, x, y, extent, motion, prediction);
        else if (regularFilter)
            VideoInterpolation.Predict(reference, width, height, x, y, extent, extent, motion, 1, false, prediction);
        int error = 0;
        for (int row = 0; row < extent; row++)
            for (int col = 0; col < extent; col++)
            {
                int value = regularFilter ? prediction[row * extent + col] :
                    motion.Sample(reference, 0, width, height, x + col, y + row, 1);
                int difference = pixels[(y + row) * width + x + col] - value;
                error += difference * difference;
            }
        return (error + 2) / 4;
    }

    private int FilteredSampleError(ReadOnlySpan<byte> pixels, byte[] reference, int x, int y, int extent,
        VideoMotion motion, Span<int> prediction)
    {
        VideoInterpolation.Predict(reference, width, height, x, y, extent, extent, motion, 1, false, prediction);
        int error = 0;
        for (int row = 1; row < extent; row += 2)
            for (int col = 1; col < extent; col += 2)
            {
                int difference = pixels[(y + row) * width + x + col] - prediction[row * extent + col];
                error += difference * difference;
            }
        return error;
    }

    private int SampledSingleError(ReadOnlySpan<byte> pixels, byte[] reference, int left, int top, int extent, VideoMotion motion,
        int limit = int.MaxValue)
    {
        int ix = motion.X >> 2, iy = motion.Y >> 2, fx = motion.X & 3, fy = motion.Y & 3;
        int tl = (4 - fx) * (4 - fy), tr = fx * (4 - fy), bl = (4 - fx) * fy, br = fx * fy;
        bool interior = !motion.HasFinePhase && left + 1 + ix >= 0 && left + extent + ix < width &&
            top + 1 + iy >= 0 && top + extent + iy < height;
        int error = 0;
        for (int y = top + 1; y < top + extent; y += 2)
        {
            int currentRow = y * width;
            if (interior)
            {
                int referenceRow = (y + iy) * width + ix;
                for (int x = left + 1; x < left + extent; x += 2)
                {
                    int p = referenceRow + x;
                    int prediction = (tl * reference[p] + tr * reference[p + 1] + bl * reference[p + width] +
                        br * reference[p + width + 1] + 8) >> 4;
                    int diff = pixels[currentRow + x] - prediction;
                    error += diff * diff;
                }
            }
            else
                for (int x = left + 1; x < left + extent; x += 2)
                {
                    int diff = pixels[currentRow + x] - motion.Sample(reference, 0, width, height, x, y, 1);
                    error += diff * diff;
                }
            if (error >= limit) break;
        }
        return error;
    }

    private bool SelectMixedCompound(ReadOnlySpan<byte> pixels, byte[] past, VideoMotion[] motions, int x, int y, int units,
        int selected, int step, int limit, bool hasLocal, VideoMotion localVector, int localReference,
        out CompoundMvStack.Prediction prediction)
    {
        if (!SelectCompoundResidual(pixels, past, motions, x, y, units, selected, step, limit, out prediction,
            out double compound)) return false;
        if (!hasLocal) return true;

        double lambda = .6 * step * step / 64;
        byte[] reference = motions[localReference].Older ? olderReference! : past;
        double singleBits = singleVideoMode!.Transfer(null, null, segmentIds, blockSizes, compoundReferences!, motions,
            x, y, units, ref localVector, out _, ref localReference) +
            explicitCompoundMode!.TransferSelection(null, segmentIds, compoundReferences!, x, y, false);
        double single = lambda * singleBits + TrialResidualCost(pixels, reference, null, localVector, default, x, y, units, lambda);
        return compound < single;
    }

    private bool SelectCompoundResidual(ReadOnlySpan<byte> pixels, byte[] past, VideoMotion[] motions, int x, int y,
        int units, int selected, int step, int limit, out CompoundMvStack.Prediction prediction, out double bestCost)
    {
        var stationary = new CompoundMvStack.Prediction(CompoundVideoMode.ReferencePair.Stationary, motions[0], motions[4]);
        var translated = new CompoundMvStack.Prediction(CompoundVideoMode.ReferencePair.Translated, motions[1], motions[6]);
        prediction = stationary;
        bestCost = double.PositiveInfinity;
        int stationaryError = CompoundCandidateError(pixels, past, x, y, units, limit, stationary);
        bool haveTranslation = encodeCompoundTranslation && motions[6].Older && !motions[1].Older &&
            (motions[1] != default || motions[6].X != 0 || motions[6].Y != 0);
        int translatedError = haveTranslation ? CompoundCandidateError(pixels, past, x, y, units, limit, translated) : int.MaxValue;
        var local = translated;
        var inherited = translated;
        int localError = int.MaxValue;
        int inheritedError = int.MaxValue;
        if (encodeLocalMotion)
        {
            var predictors = (explicitCompoundMode ??= new()).FindMotionPredictor(segmentIds, blockSizes,
                compoundReferences!, motions, translated.Pair, x, y, units);
            inherited = new(translated.Pair, predictors.Past, predictors.Future, Local: true);
            inheritedError = CompoundCandidateError(pixels, past, x, y, units, limit, inherited);
            local = FindLocalCompound(pixels, past, olderReference!, x * 8, y * 8, units * 8, translated, inherited, step);
            if (local.Local)
                localError = CompoundCandidateError(pixels, past, x, y, units, limit, local);
        }
        if (stationaryError > limit && translatedError > limit && inheritedError > limit && localError > limit) return false;
        if (!compareCompoundRate)
        {
            if (translatedError < stationaryError) prediction = translated;
            return true;
        }
        var (predicted, context) = SegmentContext(x, y);
        var cdf = segmentCdfs[context];
        int skipModeContext = (x > 0 && compoundBlocks![y, x - 1] ? 1 : 0) +
            (y > 0 && compoundBlocks![y - 1, x] ? 1 : 0);
        // The ordinary skip flag is zero for both candidates, so its cost cancels.
        double singleBits = ProbabilityCost(cdf, SegmentSymbol(selected, predicted));
        double compoundBits = ProbabilityCost(cdf, SegmentSymbol(7, predicted)) +
            ProbabilityCost(videoCompoundSkip![skipModeContext], 0);
        double lambda = .6 * step * step / 64;
        var motion = motions[selected].NeedsInterpolation ? default : motions[selected];
        double singleCost = TrialResidualCost(pixels, videoReferences[selected], null, motion, default, x, y, units, lambda);
        double stationaryCost = stationaryError <= limit ? CompoundTrialCost(pixels, past, motions, x, y, units,
            lambda, ref stationary) : double.PositiveInfinity;
        double translatedCost = translatedError <= limit ? CompoundTrialCost(pixels, past, motions, x, y, units,
            lambda, ref translated) : double.PositiveInfinity;
        double localCost = localError <= limit ? CompoundTrialCost(pixels, past, motions, x, y, units,
            lambda, ref local) : double.PositiveInfinity;
        double inheritedCost = inheritedError <= limit ? CompoundTrialCost(pixels, past, motions, x, y, units,
            lambda, ref inherited) : double.PositiveInfinity;
        prediction = translatedCost < stationaryCost ? translated : stationary;
        bestCost = Math.Min(stationaryCost, translatedCost);
        if (localCost < bestCost) { bestCost = localCost; prediction = local; }
        if (inheritedCost < bestCost) { bestCost = inheritedCost; prediction = inherited; }
        return bestCost < singleCost + lambda * (singleBits - compoundBits);
    }

    private CompoundMvStack.Prediction FindLocalCompound(ReadOnlySpan<byte> pixels, byte[] past, byte[] future,
        int left, int top, int size, CompoundMvStack.Prediction initial, CompoundMvStack.Prediction inherited, int quantStep)
    {
        int width = strides[0], height = heights[0];
        var best = initial;
        // The sampled search prefers inexpensive vectors. The final choice uses actual symbol probabilities.
        int scale = Math.Max(1, quantStep * quantStep / 512);
        int bestCost = SampledLumaError(pixels, past, future, left, top, size, width, height, best) +
            scale * ApproximateMotionBits(best, inherited);
        int inheritedCost = SampledLumaError(pixels, past, future, left, top, size, width, height, inherited);
        if (inheritedCost < bestCost) { best = inherited; bestCost = inheritedCost; }
        Span<short> fixedSamples = stackalloc short[size * size / 4];
        for (int step = 16; step >= 2 && bestCost > 0; step /= 2)
            for (int reference = 0; reference < 2; reference++)
            {
                var centre = reference == 0 ? best.Past : best.Future;
                var fixedMotion = reference == 0 ? best.Future : best.Past;
                byte[] fixedReference = reference == 0 ? future : past;
                byte[] searchedReference = reference == 0 ? past : future;
                int sample = 0;
                for (int y = top + 1; y < top + size; y += 2)
                    for (int x = left + 1; x < left + size; x += 2)
                        fixedSamples[sample++] = (short)fixedMotion.SampleCompound(fixedReference, 0, width, height, x, y, 1);
                for (int dy = -step; dy <= step; dy += step)
                    for (int dx = -step; dx <= step; dx += step)
                    {
                        if (dx == 0 && dy == 0) continue;
                        var vector = centre with { X = centre.X + dx, Y = centre.Y + dy };
                        if (Math.Abs(vector.X) > VideoMotion.MaximumLocalTranslation ||
                            Math.Abs(vector.Y) > VideoMotion.MaximumLocalTranslation) continue;
                        var candidate = reference == 0 ? best with { Past = vector } : best with { Future = vector };
                        int vectorCost = scale * ApproximateMotionBits(candidate, inherited);
                        int cost = vectorCost + vector.CompoundSearchError(pixels, searchedReference, fixedSamples,
                            width, height, left, top, size, bestCost - vectorCost);
                        if (cost >= bestCost) continue;
                        best = candidate;
                        bestCost = cost;
                    }
            }
        return best with { Local = best != initial };
    }

    private static int ApproximateMotionBits(CompoundMvStack.Prediction candidate, CompoundMvStack.Prediction inherited) =>
        ComponentBits(candidate.Past.X - inherited.Past.X) + ComponentBits(candidate.Past.Y - inherited.Past.Y) +
        ComponentBits(candidate.Future.X - inherited.Future.X) + ComponentBits(candidate.Future.Y - inherited.Future.Y);

    private static int ComponentBits(int delta) =>
        delta == 0 ? 0 : 2 + BitOperations.Log2((uint)Math.Abs(delta));

    private static int SampledLumaError(ReadOnlySpan<byte> pixels, byte[] past, byte[] future, int left, int top,
        int size, int width, int height, CompoundMvStack.Prediction candidate)
    {
        int error = 0;
        for (int y = top + 1; y < top + size; y += 2)
            for (int x = left + 1; x < left + size; x += 2)
            {
                int diff = pixels[y * width + x] -
                    CompoundSample(past, future, candidate.Past, candidate.Future, 0, width, height, x, y, 1);
                error += diff * diff;
            }
        return error;
    }

    private double CompoundTrialCost(ReadOnlySpan<byte> pixels, byte[] past, VideoMotion[] motions, int x, int y,
        int units, double lambda, ref CompoundMvStack.Prediction candidate)
    {
        var mode = explicitCompoundMode ??= new();
        double average = Score(pixels, candidate);
        if (mode.UsesDifferenceWeights)
        {
            double best = average;
            var normal = candidate with { DifferenceMask = 1 };
            double normalCost = Score(pixels, normal);
            var inverted = candidate with { DifferenceMask = -1 };
            double invertedCost = Score(pixels, inverted);
            if (normalCost < best) { best = normalCost; candidate = normal; }
            if (invertedCost < best) { best = invertedCost; candidate = inverted; }
            return best;
        }
        int weight = mode.DistanceWeight;
        if (weight == 0) return average;
        var weightedCandidate = candidate with { FirstWeight = weight };
        double weighted = Score(pixels, weightedCandidate);
        if (weighted >= average) return average;
        candidate = weightedCandidate;
        return weighted;

        double Score(ReadOnlySpan<byte> source, CompoundMvStack.Prediction prediction)
        {
            double bits = mode.Transfer(null, null, segmentIds, blockSizes, compoundReferences!, motions, x, y, units,
                ref prediction, out _);
            if (mixedCompound) bits += mode.TransferSelection(null, segmentIds, compoundReferences!, x, y, true);
            return lambda * bits + TrialResidualCost(source, past, olderReference!, prediction.Past,
                prediction.Future, x, y, units, lambda, firstWeight: prediction.FirstWeight,
                differenceMask: prediction.DifferenceMask);
        }
    }

    private static int SegmentSymbol(int segment, int predicted)
    {
        int symbol = 0;
        while (Deinterleave(symbol, predicted) != segment) symbol++;
        return symbol;
    }

    private NativePictureEncoder.LayerReference? ScaledReferenceFor(byte[]? reference)
    {
        if (reference is null) return null;
        if (ReferenceEquals(reference, scaledSearchReference)) return ScaledVideoReference;
        return ReferenceEquals(reference, scaledOlderSearchReference) ? ScaledOlderVideoReference : null;
    }

    private void PredictScaledBlock(NativePictureEncoder.LayerReference scaled, int plane, int x, int y, int size,
        VideoMotion motion, Span<int> prediction)
    {
        int scale = plane == 0 ? 1 : 2;
        int stride = scaled.Width / scale, rows = scaled.Height / scale;
        int offset = plane == 0 ? 0 : scaled.Width * scaled.Height + (plane - 1) * stride * rows;
        VideoInterpolation.PredictScaled(scaled.Planes.AsSpan(offset, stride * rows), stride, rows, x, y,
            size, size, motion, scale, scale, 0, 0, prediction, false, 8,
            new(scaled.Width, scaled.Height, scaled.Width, scaled.Height), width, height);
    }

    private double TrialResidualCost(ReadOnlySpan<byte> pixels, byte[] reference, byte[]? alternate,
        VideoMotion motion, VideoMotion futureMotion, int x, int y, int units, double lambda, bool? useRegularFilter = null, int firstWeight = 0,
        int differenceMask = 0, bool compareSkip = false)
    {
        double cost = 0;
        int skipError = 0;
        var scaledLocal = ScaledReferenceFor(reference);
        int offset = 0;
        Span<byte> mask = differenceMask != 0 ? stackalloc byte[units * units * 64] : [];
        var buffers = trialBuffers ??= new VideoTrialBuffers?[4];
        for (int plane = 0; plane < 3; plane++)
        {
            int scale = plane == 0 ? 1 : 2;
            int size = units * 8 / scale, px = x * 8 / scale, py = y * 8 / scale;
            int stride = strides[plane], rows = heights[plane];
            int planeQuantizer = plane == 0 ? quantizer : chromaQuantizer;
            int indexBySize = BitOperations.Log2((uint)size) - 2;
            var trial = buffers[indexBySize] ??= new VideoTrialBuffers(size);
            var prediction = trial.Prediction;
            var residual = trial.Residual;
            bool filtered = scaledLocal is not null || (useRegularFilter ?? regularFilter) && (alternate is not null || motion.NeedsInterpolation);
            if (scaledLocal is not null)
                PredictScaledBlock(scaledLocal, plane, px, py, size, motion, prediction);
            else if (filtered && alternate is not null)
                PredictRegularCompound(reference, alternate, motion, futureMotion, offset, stride, rows, px, py, size, scale,
                    prediction, firstWeight, mask, invertMask: differenceMask < 0);
            else if (filtered)
                VideoInterpolation.Predict(reference.AsSpan(offset), stride, rows, px, py, size, size, motion, scale, size == 4, prediction);
            for (int i = 0; i < residual.Length; i++)
            {
                int sx = px + i % size, sy = py + i / size;
                int index = offset + sy * stride + sx;
                if (!filtered)
                    prediction[i] = alternate is not null ? CompoundSample(reference, alternate, motion, futureMotion,
                        offset, stride, rows, sx, sy, scale, firstWeight) :
                        motion == default ? reference[index] : motion.Sample(reference, offset, stride, rows, sx, sy, scale);
                residual[i] = pixels[index] - prediction[i];
                if (compareSkip) skipError += residual[i] * residual[i];
            }
            if (residual.AsSpan().ContainsAnyExcept(0))
                ResidualTransform.QuantizeVideo(residual, size, planeQuantizer, trial.Levels, InterAcQuantizationBias);
            else Array.Clear(trial.Levels);
            int[] reconstruction = trial.Levels;
            if (trial.Levels.AsSpan(1).ContainsAnyExcept(0))
            {
                ResidualTransform.ReconstructInto(trial.Levels, trial.Reconstruction, size, planeQuantizer, 1);
                reconstruction = trial.Reconstruction;
            }
            else if (trial.Levels[0] != 0)
            {
                trial.Reconstruction[0] = trial.Levels[0];
                ResidualTransform.ReconstructVideo(trial.Reconstruction, size, planeQuantizer, 1, 1);
                reconstruction = trial.Reconstruction;
            }
            cost += VideoError(residual, prediction, reconstruction) +
                lambda * coefficients.Model(plane, px, py, size).InterRate(trial.Levels, 1);
            offset += stride * rows;
        }
        return cost - skipError;
    }

    private sealed class VideoTrialBuffers(int size)
    {
        internal readonly int[] Prediction = new int[size * size];
        internal readonly int[] Residual = new int[size * size];
        internal readonly int[] Levels = new int[size * size];
        internal readonly int[] Reconstruction = new int[size * size];
    }

    private bool HasZeroCompoundNeighbours(int x, int y, int units, VideoMotion[] motions)
    {
        // Partial matches can supply motion from the adjacent top row or left column.
        // Full matches to the pair used by skip mode have zero vectors in this subset.
        for (int i = 0; i < units; i++)
        {
            if (x != 0 && !IsZeroAt(y + i, x - 1)) return false;
            if (y != 0 && !IsZeroAt(y - 1, x + i)) return false;
        }
        return true;

        bool IsZeroAt(int row, int col)
        {
            int segment = segmentIds[row, col];
            if (segment != 7) return IsZero(motions[segment]);
            var prediction = compoundReferences![row, col];
            return IsZero(prediction.Past) && IsZero(prediction.Future);
        }

        static bool IsZero(VideoMotion motion) => motion.X == 0 && motion.Y == 0;
    }

    private int CompoundCandidateError(ReadOnlySpan<byte> pixels, byte[] past, int x, int y, int units, int limit,
        CompoundMvStack.Prediction candidate)
    {
        int error = CompoundError(pixels, past, olderReference!, x * 8, y * 8, units * 8, limit, candidate.Past, candidate.Future);
        if (error <= limit) return error;
        if (explicitCompoundMode?.UsesDifferenceWeights == true)
        {
            int normal = CompoundError(pixels, past, olderReference!, x * 8, y * 8, units * 8, limit, candidate.Past, candidate.Future,
                differenceMask: 1);
            if (normal <= limit) return normal;
            return CompoundError(pixels, past, olderReference!, x * 8, y * 8, units * 8, limit, candidate.Past, candidate.Future,
                differenceMask: -1);
        }
        if (explicitCompoundMode is not { DistanceWeight: > 0 } weighted) return error;
        return CompoundError(pixels, past, olderReference!, x * 8, y * 8, units * 8, limit, candidate.Past, candidate.Future,
            weighted.DistanceWeight);
    }

    private int CompoundError(ReadOnlySpan<byte> pixels, byte[] past, byte[] future, int px, int py, int size, int limit,
        VideoMotion pastMotion = default, VideoMotion futureMotion = default, int firstWeight = 0, int differenceMask = 0)
    {
        int error = 0, offset = 0;
        bool filtered = regularFilter && (differenceMask != 0 || pastMotion.NeedsInterpolation || futureMotion.NeedsInterpolation);
        Span<int> prediction = filtered ? stackalloc int[size * size] : [];
        Span<byte> mask = differenceMask != 0 ? stackalloc byte[size * size] : [];
        for (int plane = 0; plane < 3; plane++)
        {
            int scale = plane == 0 ? 1 : 2;
            int stride = strides[plane], extent = size / scale, rows = heights[plane];
            if (filtered)
                PredictRegularCompound(past, future, pastMotion, futureMotion, offset, stride, rows, px / scale,
                    py / scale, extent, scale, prediction, firstWeight, mask, invertMask: differenceMask < 0);
            for (int y = py / scale; y < py / scale + extent; y++)
                for (int x = px / scale; x < px / scale + extent; x++)
                {
                    int i = offset + y * stride + x;
                    int predicted = filtered ? prediction[(y - py / scale) * extent + x - px / scale] :
                        CompoundSample(past, future, pastMotion, futureMotion, offset, stride, rows, x, y, scale, firstWeight);
                    int diff = pixels[i] - predicted;
                    error += diff * diff;
                    if (error > limit) return error;
                }
            offset += stride * heights[plane];
        }
        return error;
    }

    private static int CompoundSample(byte[] past, byte[] future, VideoMotion pastMotion, VideoMotion futureMotion,
        int offset, int stride, int rows, int x, int y, int scale, int firstWeight = 0)
    {
        int index = offset + y * stride + x;
        // Compound prediction retains four fractional bits until the final average.
        int a = pastMotion == default ? past[index] << 4 : pastMotion.SampleCompound(past, offset, stride, rows, x, y, scale);
        int b = futureMotion.X == 0 && futureMotion.Y == 0 ? future[index] << 4 :
            futureMotion.SampleCompound(future, offset, stride, rows, x, y, scale);
        return BlendCompound(a, b, firstWeight);
    }

    private int ChooseCompoundInterpolation(ReadOnlySpan<byte> original, byte[] past, byte[] future, int x, int y, int size,
        CompoundMvStack.Prediction compound, AdaptiveCdf distribution)
    {
        int step = CoefficientTables.AcQuant[quantizer];
        double lambda = .6 * step * step / 64;
        Span<int> prediction = stackalloc int[size * size];
        Span<byte> mask = compound.DifferenceMask != 0 ? stackalloc byte[size * size] : [];
        double bestCost = double.PositiveInfinity;
        int bestFilter = 0;
        for (int filter = 0; filter < 3; filter++)
        {
            PredictRegularCompound(past, future, compound.Past, compound.Future, 0, width, height, x, y, size, 1, prediction,
                compound.FirstWeight, mask, compound.DifferenceMask < 0, filter);
            int error = 0;
            for (int row = 0; row < size; row++)
                for (int col = 0; col < size; col++)
                {
                    int delta = original[(y + row) * width + x + col] - prediction[row * size + col];
                    error += delta * delta;
                }
            double cost = error + lambda * ProbabilityCost(distribution, filter);
            if (cost >= bestCost) continue;
            bestCost = cost;
            bestFilter = filter;
        }
        return bestFilter;
    }

    private static void PredictRegularCompound(byte[] past, byte[] future, VideoMotion pastMotion, VideoMotion futureMotion,
        int offset, int stride, int rows, int x, int y, int size, int scale, Span<int> prediction, int firstWeight = 0,
        Span<byte> mask = default, bool invertMask = false, int interpolation = 0)
    {
        int count = size * size;
        Span<int> alternate = stackalloc int[count];
        VideoInterpolation.PredictRectangle(past.AsSpan(offset), stride, rows, x, y, size, size, pastMotion, scale, interpolation,
            prediction, compound: true);
        VideoInterpolation.PredictRectangle(future.AsSpan(offset), stride, rows, x, y, size, size, futureMotion, scale, interpolation,
            alternate, compound: true);
        if (mask.IsEmpty)
        {
            for (int i = 0; i < count; i++) prediction[i] = Math.Clamp(BlendCompound(prediction[i], alternate[i], firstWeight), 0, 255);
            return;
        }
        if (scale == 1) ExternalInterReferences.FillDifferenceMask(mask, prediction, alternate, 4, invertMask);
        for (int i = 0; i < count; i++)
        {
            int weight = mask[i];
            if (scale == 2)
            {
                int strideMask = 2 * size, at = 2 * (i / size * strideMask + i % size);
                weight = (mask[at] + mask[at + 1] + mask[at + strideMask] + mask[at + strideMask + 1] + 2) >> 2;
            }
            prediction[i] = Math.Clamp((weight * prediction[i] + (64 - weight) * alternate[i] + 512) >> 10, 0, 255);
        }
    }

    private static int BlendCompound(int first, int second, int firstWeight) => firstWeight == 0
        ? (first + second + 16) >> 5
        : (firstWeight * first + (16 - firstWeight) * second + 128) >> 8;

    private void DecodeVideoBlock(SymbolReader reader, byte[]? reference, VideoMotion motion, bool skipped,
        int plane, int x, int y, int size, int offset, ref int transform, bool compound = false,
        VideoMotion futureMotion = default, bool splitLuma = false, WarpedPrediction warp = default, int interpolation = 0,
        scoped ReadOnlySpan<int> blended = default, int blendStride = 0, int blendOffset = 0)
    {
        int stride = strides[plane], rows = heights[plane];
        int start = offset + y * stride + x;
        int[] delta = skipped ? [] : size == 32 ? largeVideoLevels ??= videoBuffers?.LargeLevels ?? new int[1024] :
            videoLevels[BitOperations.Log2((uint)size) - 2];
        int end = 0;
        if (skipped) coefficients.ClearBlock(plane, x, y, size);
        else
        {
            end = coefficients.ReadInto(reader, plane, x, y, size, 0, ref transform, reference != null, delta, splitLuma);
            AvifDecoder.Require((reference != null && size < 32) || transform == 1);
            if (splitLuma) AvifDecoder.Require(transform == 1);
            if (end > 0) ResidualTransform.ReconstructVideo(delta, size, plane == 0 ? quantizer : chromaQuantizer, transform, end);
        }

        if (!blended.IsEmpty)
        {
            for (int row = 0; row < size; row++)
                for (int col = 0; col < size; col++)
                {
                    int value = blended[blendOffset + row * blendStride + col];
                    if (end != 0) value += delta[row * size + col];
                    decodedVideo[start + row * stride + col] = (byte)Math.Clamp(value, 0, 255);
                }
            return;
        }
        bool useWarp = warp.Valid && size >= 8;
        if (useWarp || (regularFilter && reference != null && (compound || motion.NeedsInterpolation)))
        {
            Span<int> prediction = stackalloc int[size * size];
            if (useWarp) warp.Predict(reference.AsSpan(offset), stride, rows, x, y, size, plane == 0 ? 0 : 1, prediction);
            else if (compound)
                PredictRegularCompound(reference!, olderReference!, motion, futureMotion, offset, stride, rows, x, y, size,
                    plane == 0 ? 1 : 2, prediction, interpolation: interpolation);
            else VideoInterpolation.Predict(reference.AsSpan(offset), stride, rows, x, y, size, size, motion, plane == 0 ? 1 : 2,
                size == 4, prediction, interpolation);
            if (Sse2.IsSupported)
            {
                StoreVideoPrediction(prediction, delta, start, stride, size, end != 0);
                return;
            }
            for (int row = 0; row < size; row++)
                for (int col = 0; col < size; col++)
                {
                    int i = row * size + col;
                    int value = prediction[i] + (end == 0 ? 0 : delta[i]);
                    decodedVideo[start + row * stride + col] = (byte)Math.Clamp(value, 0, 255);
                }
            return;
        }

        bool translated = (motion.EighthX | motion.EighthY) != 0;
        if (Sse2.IsSupported && !compound && reference is not null && !translated && end != 0)
        {
            AddVideoResidual(reference, delta, start, start, stride, size);
            return;
        }
        if (!compound && reference != null && translated && !motion.HasFinePhase)
        {
            int scale = plane == 0 ? 1 : 2;
            int dx = motion.X * 2 / scale, dy = motion.Y * 2 / scale;
            int sx = x + (dx >> 3), sy = y + (dy >> 3);
            if (sx >= 0 && sx + size < stride && sy >= 0 && sy + size < rows)
            {
                int fx = dx & 7, fy = dy & 7;
                if (Sse2.IsSupported && (fx | fy) == 0)
                {
                    int source = offset + sy * stride + sx;
                    if (end != 0) AddVideoResidual(reference, delta, source, start, stride, size);
                    else
                        for (int row = 0; row < size; row++)
                            reference.AsSpan(source + row * stride, size).CopyTo(decodedVideo.AsSpan(start + row * stride));
                    return;
                }
                if (Sse2.IsSupported && size >= 8)
                {
                    StoreBilinearPrediction(reference, delta, offset + sy * stride + sx, start, stride, size, fx, fy, end != 0);
                    return;
                }
                int tl = (8 - fx) * (8 - fy), tr = fx * (8 - fy), bl = (8 - fx) * fy, br = fx * fy;
                for (int row = 0; row < size; row++)
                {
                    int src = offset + (sy + row) * stride + sx;
                    for (int col = 0; col < size; col++)
                    {
                        int i = src + col;
                        int value = (tl * reference[i] + tr * reference[i + 1] + bl * reference[i + stride]
                            + br * reference[i + stride + 1] + 32) >> 6;
                        if (end != 0) value += delta[row * size + col];
                        decodedVideo[start + row * stride + col] = (byte)Math.Clamp(value, 0, 255);
                    }
                }
                return;
            }
        }
        int dc = 128;
        if (reference == null && (x != 0 || y != 0))
        {
            int sum = 0, count = x != 0 && y != 0 ? 2 * size : size;
            if (y != 0)
                for (int i = 0; i < size; i++) sum += decodedVideo[start - stride + i];
            if (x != 0)
                for (int i = 0; i < size; i++) sum += decodedVideo[start + i * stride - 1];
            dc = (sum + count / 2) / count;
        }
        for (int row = 0; row < size; row++)
        {
            int dest = start + row * stride;
            if (!compound && reference != null && !translated && end == 0)
            {
                reference.AsSpan(dest, size).CopyTo(decodedVideo.AsSpan(dest));
                continue;
            }
            for (int col = 0; col < size; col++)
            {
                int value = compound ? CompoundSample(reference!, olderReference!, motion, futureMotion,
                    offset, stride, rows, x + col, y + row, plane == 0 ? 1 : 2)
                    : reference == null ? dc : !translated ? reference[dest + col]
                    : motion.Sample(reference, offset, stride, rows, x + col, y + row, plane == 0 ? 1 : 2);
                if (end != 0) value += delta[row * size + col];
                decodedVideo[dest + col] = (byte)Math.Clamp(value, 0, 255);
            }
        }
    }

    private bool TransferTransformTree(SymbolReader? reader, int x, int y, int units, bool skipped, bool split = false)
    {
        double before = videoStatistics is null ? 0 : writer.EstimatedBitCount;
        bool splitLuma = transformTree!.Transfer(reader, writer, x, y, units, skipped, split);
        if (videoStatistics is { } stats)
        {
            stats.PartitionBits += writer.EstimatedBitCount - before;
            if (splitLuma) stats.SplitTransformBlocks++;
        }
        return splitLuma;
    }

    private bool TryWriteSplitLuma(int[] differences, int[] prediction, int x, int y, int parent, int[] parentLevels,
        ref bool zeroResidual)
    {
        int child = parent / 2, samples = child * child;
        int step = CoefficientTables.AcQuant[quantizer];
        double lambda = .6 * step * step / 64;
        int[] parentReconstruction = ResidualTransform.Reconstruct(parentLevels, parent, quantizer);
        double parentCost = VideoError(differences, prediction, parentReconstruction) +
            lambda * coefficients.Model(0, x, y, parent).InterRate(parentLevels, 1);
        double splitCost = 4 * lambda;
        var choices = new (int[] Levels, int[] Pixels)[4];
        var residual = new int[samples];
        var predicted = new int[samples];
        Span<double> targets = stackalloc double[samples];
        for (int i = 0; i < choices.Length; i++)
        {
            int dx = (i & 1) * child, dy = (i >> 1) * child;
            for (int row = 0; row < child; row++)
            {
                differences.AsSpan((dy + row) * parent + dx, child).CopyTo(residual.AsSpan(row * child));
                prediction.AsSpan((dy + row) * parent + dx, child).CopyTo(predicted.AsSpan(row * child));
            }
            var model = coefficients.Model(0, x + dx, y + dy, child, adaptRates: AdaptInterCoefficientRates, splitLuma: true);
            int[] levels = optimizeInter
                ? ResidualTransform.QuantizeVideoDct(residual, child, quantizer, targets, acBias: InterAcQuantizationBias)
                : ResidualTransform.QuantizeVideo(residual, child, quantizer, acBias: InterAcQuantizationBias);
            if (optimizeInter) model.Optimize(levels, targets, quantizer, .18 * step * step / 64, interTransform: 1);
            int[] restored = ResidualTransform.Reconstruct(levels, child, quantizer);
            splitCost += VideoError(residual, predicted, restored) + lambda * model.InterRate(levels, 1);
            if (splitCost >= parentCost) return false;
            for (int sample = 0; sample < samples; sample++)
                restored[sample] = Math.Clamp(predicted[sample] + restored[sample], 0, 255);
            choices[i] = (levels, restored);
        }

        TransferTransformTree(null, x / 8, y / 8, parent / 8, skipped: false, split: true);
        for (int i = 0; i < choices.Length; i++)
        {
            int px = x + (i & 1) * child, py = y + (i >> 1) * child;
            var (levels, pixels) = choices[i];
            double before = videoStatistics is null ? 0 : writer.EstimatedBitCount;
            coefficients.Write(levels, 0, px, py, child, inter: true, splitLuma: true);
            if (videoStatistics is { } stats)
            {
                stats.ResidualBits[0] += writer.EstimatedBitCount - before;
                if (optimizeInter) stats.OptimizedDctBlocks[child == 8 ? 0 : 1]++;
                foreach (int level in levels)
                    if (level != 0)
                    {
                        stats.NonzeroLevels[0]++;
                        zeroResidual = false;
                    }
            }
            for (int row = 0; row < child; row++)
                pixels.AsSpan(row * child, child).CopyTo(reconstructed[0].AsSpan((py + row) * width + px));
        }
        return true;
    }

    private void ChooseInterTransform(int[] differences, int[] prediction, int x, int y, int size,
        ref int transform, ref int[] levels, out int[] reconstruction)
    {
        int step = CoefficientTables.AcQuant[quantizer];
        double lambda = .6 * step * step / 64;
        var model = coefficients.Model(0, x, y, size);
        reconstruction = ResidualTransform.Reconstruct(levels, size, quantizer, transform);
        double bestCost = VideoError(differences, prediction, reconstruction) + lambda * model.InterRate(levels, transform);
        foreach (int candidate in (ReadOnlySpan<int>)[0, 2, 3, 4])
        {
            int[] trialLevels = candidate == 0 ? IdentityLevels(differences, quantizer) :
                ResidualTransform.Quantize(differences, size, quantizer, candidate);
            if (!trialLevels.AsSpan().ContainsAnyExcept(0)) continue;
            int[] trial = ResidualTransform.Reconstruct(trialLevels, size, quantizer, candidate);
            double cost = VideoError(differences, prediction, trial) + lambda * model.InterRate(trialLevels, candidate);
            if (cost >= bestCost) continue;
            bestCost = cost;
            transform = candidate;
            levels = trialLevels;
            reconstruction = trial;
        }
    }

    private void TrimTail(int[] levels, int[] differences, int[] prediction, int px, int py, int transform,
        ref int[]? reconstruction, int size = 8, int maximumLevels = 2)
    {
        int[] scan = size == 8 ? CoefficientTables.Scan8 : size == 16 ? CoefficientTables.Scan16 : CoefficientTables.Scan32;
        int end = scan.Length - 1;
        while (end > 0 && levels[scan[end]] == 0) end--;
        // A trailing unit after a run of zeros can cost more than the detail it adds.
        if (end < 2 || levels[scan[end - 1]] != 0 || Math.Abs(levels[scan[end]]) != 1) return;
        var model = coefficients.Model(0, px, py, size);
        int step = CoefficientTables.AcQuant[quantizer];
        double lambda = .12 * step * step / 64;
        reconstruction ??= ResidualTransform.Reconstruct(levels, size, quantizer, transform);
        double best = VideoError(differences, prediction, reconstruction);
        double saved = 0;
        Span<(int Position, int Level)> removed = stackalloc (int, int)[maximumLevels];
        int bestCount = 0, count = 0;
        while (count < removed.Length && end > 0 && Math.Abs(levels[scan[end]]) == 1)
        {
            int previous = end - 1;
            while (previous >= 0 && levels[scan[previous]] == 0) previous--;
            // Retain a nonzero luma level so chroma inherits the same transform.
            if (previous < 0) break;
            removed[count++] = (scan[end], levels[scan[end]]);
            saved += model.RemoveLast(levels, end, previous, transform);
            int[] trial = ResidualTransform.Reconstruct(levels, size, quantizer, transform);
            double cost = VideoError(differences, prediction, trial) - lambda * saved;
            if (cost < best)
            {
                best = cost;
                reconstruction = trial;
                bestCount = count;
            }
            end = previous;
        }
        for (int i = bestCount; i < count; i++) levels[removed[i].Position] = removed[i].Level;
    }

    private static int VideoError(int[] differences, int[] prediction, int[] delta)
    {
        int error = 0;
        for (int i = 0; i < delta.Length; i++)
        {
            int diff = differences[i] + prediction[i] - Math.Clamp(prediction[i] + delta[i], 0, 255);
            error += diff * diff;
        }
        return error;
    }

    private static int[] IdentityLevels(int[] differences, int quantizer)
    {
        // The separable identity transform has an overall forward scale of eight
        // for the 4, 8 and 16 pixel transforms used here. Match the DCT dead zone.
        int[] levels = new int[differences.Length];
        int step = CoefficientTables.AcQuant[quantizer];
        levels[0] = (int)Math.Round(differences[0] * 8d / CoefficientTables.DcQuant[quantizer]);
        for (int i = 1; i < levels.Length; i++)
            levels[i] = Math.Sign(differences[i]) * ((Math.Abs(differences[i]) * 80 + 3 * step) / (10 * step));
        return levels;
    }

    private static int LevelCost(int[] levels)
    {
        // Approximate significance and magnitude costs without updating the tile CDFs.
        int cost = 0;
        foreach (int level in levels)
            if (level != 0) cost += 4 + 2 * BitOperations.Log2((uint)Math.Abs(level));
        return cost;
    }

    private int PredictionError(ReadOnlySpan<byte> pixels, byte[] reference, VideoMotion motion, int left, int top, int extent, int limit)
    {
        int offset = 0;
        int total = 0;
        for (int plane = 0; plane < 3; plane++)
        {
            int scale = plane == 0 ? 1 : 2;
            int stride = strides[plane], rows = heights[plane];
            int dx = motion.X / (4 * scale), dy = motion.Y / (4 * scale);
            for (int y = top / scale; y < (top + extent) / scale; y++)
            {
                int start = offset + Math.Clamp(y + dy, 0, rows - 1) * stride;
                for (int x = left / scale; x < (left + extent) / scale; x++)
                {
                    int error = pixels[offset + y * stride + x] - reference[start + Math.Clamp(x + dx, 0, stride - 1)];
                    total += error * error;
                    if (total > limit) return total;
                }
            }
            offset += stride * rows;
        }
        return total;
    }

    private void VideoSymbol(SymbolReader? reader, AdaptiveCdf distribution, int value)
    {
        if (reader == null) writer.Write(value, distribution);
        else AvifDecoder.Require(reader.Read(distribution) == value);
    }
}
