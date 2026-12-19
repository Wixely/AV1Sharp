namespace AV1Sharp;

public sealed class Av1Encoder
{
    private byte[]? reference;
    private byte[]? older;
    private byte[]? sourceForRepeat;
    private VideoMotion[,]? previousVectors;
    private VideoFrameEntropy? previousEntropy;
    private readonly int keyFrameInterval;
    private readonly int quantizer;
    private readonly bool useSecondReference;
    private int sinceKey;
    private int newestSlot;
    internal Action<VideoEncodingStatistics>? ReportStatistics { get; set; }
    internal bool UseLocalMotion { get; init; }
    internal bool WideLocalMotion { get; init; }
    internal bool ExtendedLocalMotion { get; init; }
    internal bool FarLocalMotion { get; init; }
    internal bool RateDistortionSkip { get; init; }
    internal bool IntraBlockRefresh { get; init; }
    internal int ChromaDeblockingStrength { get; init; }
    internal int ChromaCdefStrength { get; init; }
    internal bool RefineRegularMotion { get; init; }
    internal bool HighPrecision { get; init; }
    internal bool RefineLargeMotion { get; init; }
    internal bool UseFullResolutionMotionCost { get; init; }
    internal bool WiderFineMotionSearch { get; init; }
    internal bool AdaptInterCoefficientRates { get; init; }
    internal bool SearchBothPartitionReferences { get; init; }
    internal int InterDeadZone { get; init; } = 70;
    internal bool OverlapMotion { get; init; }
    internal bool UseLocalWarp { get; init; }
    internal bool UseGlobalWarp { get; init; }
    internal bool UseTemporalSeeds { get; init; }
    internal bool CompareLocalWarp { get; init; }
    internal bool UseDirectionalKeyFrames { get; init; }
    internal bool SearchKeyFrameModes { get; init; }
    internal bool ReuseVideoEntropy { get; init; }
    internal bool UseIntraOnlyRefresh { get; init; }
    internal bool FastIntraRefresh { get; init; }
    internal int ChromaQuantizerDelta { get; init; }
    internal int KeyQuantizerDelta { get; init; }
    internal int KeyAdaptiveQuantization { get; init; }
    internal int InterAdaptiveQuantization { get; init; }
    internal int RetainedReferenceInterval { get; init; }
    internal int LocalPartitionUnits { get; init; } = 1;
    internal VideoFilterMode FilterMode { get; init; }
    internal bool ReuseRepeatedFrames { get; init; }
    internal bool OptimizeInterCoefficients { get; init; }
    internal bool OptimizeInterTails { get; init; }
    internal bool OptimizeInterChroma { get; init; }
    internal bool UseDirectionalInterTransforms { get; init; }
    internal int DeblockingStrength { get; init; }
    internal int CdefStrength { get; init; }
    internal bool AllowTransformSplit { get; init; }
    internal bool SplitMediumTransforms { get; init; }

    public int Width { get; }
    public int Height { get; }
    public int FrameBytes => Width * Height * 3 / 2;
    public bool EnableWienerRestoration { get; init; }
    public bool EnableSimilarPictureReuse { get; init; }

    public Av1Encoder(int width, int height, int quantizer = 60, int keyFrameInterval = 30)
        : this(width, height, quantizer, keyFrameInterval, 1) { }

    public Av1Encoder(int width, int height, int quantizer, int keyFrameInterval, int referenceFrames)
    {
        if (referenceFrames is < 1 or > 2) throw new ArgumentOutOfRangeException(nameof(referenceFrames));
        useSecondReference = referenceFrames == 2;
        if (!Av1Syntax.ValidSize(width, height)) throw new ArgumentException("Expected multiples of eight up to 1920 by 1080.");
        ArgumentOutOfRangeException.ThrowIfLessThan(quantizer, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(quantizer, 255);
        ArgumentOutOfRangeException.ThrowIfLessThan(keyFrameInterval, 1);
        Width = width;
        Height = height;
        this.quantizer = quantizer;
        this.keyFrameInterval = keyFrameInterval;
    }

    public byte[] EncodeFrame(ReadOnlySpan<byte> yuv420, bool forceKeyFrame = false)
        => EncodeFrame(yuv420, forceKeyFrame, 0);

    internal byte[] EncodeFrame(ReadOnlySpan<byte> yuv420, bool forceKeyFrame, int interQuantizerDelta)
    {
        if (yuv420.Length != FrameBytes) throw new ArgumentException("Expected one planar YUV420 frame.", nameof(yuv420));
        bool key = reference == null || forceKeyFrame || sinceKey >= keyFrameInterval;
        bool reuseRepeats = ReuseRepeatedFrames;
        if (reuseRepeats && !key && sinceKey > 1 && yuv420.SequenceEqual(sourceForRepeat))
            return ShowPreviousPicture();
        // A keyframe fills both slots. The optional anchor survives several displayed pictures.
        bool retainOlder = RetainedReferenceInterval > 1;
        int previousSlot = !retainOlder && useSecondReference && sinceKey == 1 ? 1 : newestSlot;
        bool refreshOlder = !retainOlder || (sinceKey - 1) % RetainedReferenceInterval == 0;
        int refreshSlot = useSecondReference && refreshOlder ? 1 - previousSlot : previousSlot;
        var statistics = ReportStatistics is null ? null : new VideoEncodingStatistics { KeyFrame = key };
        var vectors = !key && UseTemporalSeeds ? new VideoMotion[Height / 8, Width / 8] : null;
        int pictureQuantizer = Math.Clamp(quantizer + (key ? KeyQuantizerDelta : interQuantizerDelta), 1, 255);
        var savedEntropy = !key && ReuseVideoEntropy ? new VideoFrameEntropy(pictureQuantizer, previousEntropy) : null;
        byte[] obu = EncodePicture(yuv420, Width, Height, pictureQuantizer, key ? null : reference, older,
            previousSlot, refreshSlot, out byte[] picture, statistics: statistics, singleLocal: UseLocalMotion || UseTemporalSeeds,
            localPartitionUnits: LocalPartitionUnits, filterMode: FilterMode, optimizeInter: OptimizeInterCoefficients,
            expandedTransforms: UseDirectionalInterTransforms, deblockingStrength: DeblockingStrength, cdefStrength: CdefStrength,
            allowTransformSplit: AllowTransformSplit, wideLocalMotion: WideLocalMotion, localWarp: UseLocalWarp,
            directionalKey: UseDirectionalKeyFrames, chromaDelta: ChromaQuantizerDelta, refineRegularMotion: RefineRegularMotion,
            compareLocalWarp: CompareLocalWarp, optimizeInterTails: OptimizeInterTails,
            useGlobalWarp: UseGlobalWarp, splitMediumTransforms: SplitMediumTransforms, previousVectors: previousVectors,
            outputVectors: vectors, highPrecision: HighPrecision, overlapMotion: OverlapMotion,
            refineLargeMotion: RefineLargeMotion, fullResolutionMotionCost: UseFullResolutionMotionCost,
            searchBothPartitionReferences: SearchBothPartitionReferences, interDeadZone: InterDeadZone,
            extendedLocalMotion: ExtendedLocalMotion, chromaDeblocking: ChromaDeblockingStrength,
            widerFineMotionSearch: WiderFineMotionSearch, adaptInterCoefficientRates: AdaptInterCoefficientRates,
            chromaCdef: ChromaCdefStrength, optimizeInterChroma: OptimizeInterChroma, searchKeyFrameModes: SearchKeyFrameModes,
            loadEntropy: savedEntropy is null ? null : previousEntropy, saveEntropy: savedEntropy,
            keyAdaptiveQuantization: KeyAdaptiveQuantization, interAdaptiveQuantization: InterAdaptiveQuantization,
            wienerRestoration: EnableWienerRestoration, farLocalMotion: FarLocalMotion,
            rateDistortionSkip: RateDistortionSkip, intraBlockRefresh: IntraBlockRefresh);
        if (!key && UseIntraOnlyRefresh && HasLargePictureChange(yuv420, reference!, Width, Height, 12))
        {
            var intraStatistics = ReportStatistics is null ? null : new VideoEncodingStatistics { IntraOnlyFrame = true };
            byte[] intra = EncodePicture(yuv420, Width, Height, pictureQuantizer, null, null, previousSlot, refreshSlot,
                out byte[] intraPicture, statistics: intraStatistics, deblockingStrength: DeblockingStrength,
                cdefStrength: CdefStrength, directionalKey: true, chromaDelta: ChromaQuantizerDelta, intraOnly: true,
                chromaCdef: ChromaCdefStrength, searchKeyFrameModes: SearchKeyFrameModes && !FastIntraRefresh,
                keyAdaptiveQuantization: KeyAdaptiveQuantization, wienerRestoration: EnableWienerRestoration,
                intraBlockRefresh: IntraBlockRefresh);
            if (PreferIntraRefresh(yuv420, picture, obu.Length, intraPicture, intra.Length, pictureQuantizer))
            {
                obu = intra;
                picture = intraPicture;
                vectors = null;
                savedEntropy = null;
                statistics = intraStatistics;
            }
        }
        if (EnableSimilarPictureReuse && !key && sinceKey > 1 && obu.Length > 3 &&
            CanShowPreviousPicture(yuv420, picture, reference!, Width, Height))
            return ShowPreviousPicture();

        // Advertise restoration syntax so managed readers use the general tile decoder for mixed intra and inter blocks.
        byte[] sequence = key ? AvifEncoder.Obu(1, Av1Syntax.Sequence(Width, Height,
            enableCdef: CdefStrength != 0 || ChromaCdefStrength != 0, enableWarp: UseLocalWarp || CompareLocalWarp || OverlapMotion,
            enableRestoration: EnableWienerRestoration || IntraBlockRefresh)) : [];
        byte[] packet = [0x12, 0, .. sequence, .. obu];
        if (key || !useSecondReference) older = null;
        else if (refreshOlder) older = reference;
        reference = picture;
        previousVectors = vectors;
        previousEntropy = savedEntropy;
        newestSlot = key ? 0 : refreshSlot;
        sinceKey = key ? 1 : sinceKey + 1;
        if (reuseRepeats) yuv420.CopyTo(sourceForRepeat ??= new byte[FrameBytes]);
        if (statistics is not null)
        {
            statistics.PacketBytes = packet.Length;
            ReportStatistics?.Invoke(statistics);
        }
        return packet;
    }

    private byte[] ShowPreviousPicture()
    {
        byte[] packet = [0x12, 0, .. Av1Syntax.ShowExisting(newestSlot)];
        previousVectors = null;
        sinceKey++;
        ReportStatistics?.Invoke(new VideoEncodingStatistics { PacketBytes = packet.Length, RepeatedFrame = true });
        return packet;
    }

    internal static bool CanShowPreviousPicture(ReadOnlySpan<byte> original, byte[] coded, byte[] previous, int width, int height)
    {
        long codedError = 0, additionalError = 0;
        int lastLumaSample = width * height - 1;
        for (int i = 0; i < original.Length; i++)
        {
            int currentDelta = original[i] - coded[i], previousDelta = original[i] - previous[i];
            codedError += currentDelta * currentDelta;
            additionalError += previousDelta * previousDelta - currentDelta * currentDelta;
            if (i == lastLumaSample && 4 * additionalError > codedError) return false;
        }
        return 4 * additionalError <= codedError && Av1Ivf.SimilarDisplayBlocks(original, coded, previous, width, height);
    }

    internal static bool HasLargePictureChange(ReadOnlySpan<byte> original, ReadOnlySpan<byte> previous,
        int width, int height, int threshold)
    {
        int error = 0, count = 0;
        for (int y = 4; y < height; y += 16)
            for (int x = 4; x < width; x += 16)
            {
                int i = y * width + x;
                error += Math.Abs(original[i] - previous[i]);
                count++;
            }
        return error > threshold * count;
    }

    internal static bool PreferIntraRefresh(ReadOnlySpan<byte> original, ReadOnlySpan<byte> interPicture,
        int interBytes, ReadOnlySpan<byte> intraPicture, int intraBytes, int quantizer)
    {
        int step = CoefficientTables.AcQuant[quantizer];
        return DistortionDifference(original, interPicture, intraPicture) +
            .4 * step * step * (intraBytes - interBytes) / 8d < 0;
    }

    internal static byte[] EncodePicture(ReadOnlySpan<byte> pixels, int width, int height, int q,
        byte[]? past, byte[]? alternate, int previousSlot, int refreshSlot, out byte[] picture,
        bool hidden = false, int futureDistance = 0, VideoEncodingStatistics? statistics = null,
        ReadOnlySpan<byte> referenceHints = default, byte orderHint = 0, CompoundEncodingMode compoundMode = default,
        bool singleLocal = false, int localPartitionUnits = 1, VideoFilterMode filterMode = default, bool optimizeInter = false,
        bool expandedTransforms = false, int deblockingStrength = 0, int cdefStrength = 0, bool allowTransformSplit = false,
        bool wideLocalMotion = false, bool localWarp = false, bool directionalKey = false, int chromaDelta = 0, int alternateSlot = -1,
        bool refineRegularMotion = false, bool compareLocalWarp = false,
        bool optimizeInterTails = false, bool useGlobalWarp = false, bool splitMediumTransforms = false,
        VideoMotion[,]? previousVectors = null, VideoMotion[,]? outputVectors = null, bool highPrecision = false,
        bool overlapMotion = false, bool refineLargeMotion = false, bool intraOnly = false,
        bool searchBothPartitionReferences = false, bool fullResolutionMotionCost = false, int interDeadZone = 70,
        bool extendedLocalMotion = false, int chromaDeblocking = 0, bool widerFineMotionSearch = false,
        bool adaptInterCoefficientRates = false, int chromaCdef = 0, bool optimizeInterChroma = false, bool searchKeyFrameModes = false,
        VideoFrameEntropy? loadEntropy = null, VideoFrameEntropy? saveEntropy = null, int keyAdaptiveQuantization = 0,
        int interAdaptiveQuantization = 0, bool wienerRestoration = false, double[]? anchorImportance = null,
        bool farLocalMotion = false, bool rateDistortionSkip = false, bool intraBlockRefresh = false)
    {
        bool key = past is null;
        if (key) interAdaptiveQuantization = 0;
        bool signalCdef = cdefStrength != 0 || chromaCdef != 0;
        int chromaCdefLevel = key ? 0 : chromaCdef;
        fullResolutionMotionCost |= widerFineMotionSearch;
        optimizeInter |= adaptInterCoefficientRates || optimizeInterChroma;
        highPrecision = !key && (highPrecision || fullResolutionMotionCost);
        localWarp |= overlapMotion;
        if (!key && compareLocalWarp)
        {
            var translatedVectors = outputVectors is null ? null : new VideoMotion[height / 8, width / 8];
            byte[] translation = EncodeMotionCandidate(pixels, referenceHints, false, null, translatedVectors, out byte[] translatedPicture);
            byte[] warped = EncodeMotionCandidate(pixels, referenceHints, true, null, outputVectors, out byte[] warpedPicture);
            int step = CoefficientTables.AcQuant[q];
            double rate = .15 * step * step / 64;
            bool useWarp = DistortionDifference(pixels, translatedPicture, warpedPicture) +
                rate * 8 * (warped.Length - translation.Length) < 0;
            if (statistics is not null)
                return EncodeMotionCandidate(pixels, referenceHints, useWarp, statistics, outputVectors, out picture);
            if (!useWarp && outputVectors is not null) Array.Copy(translatedVectors!, outputVectors, outputVectors.Length);
            picture = useWarp ? warpedPicture : translatedPicture;
            return useWarp ? warped : translation;
        }
        directionalKey = key && (directionalKey || searchKeyFrameModes || keyAdaptiveQuantization != 0);
        expandedTransforms &= !key;
        if (key) chromaDeblocking = 0;
        allowTransformSplit &= !key;
        extendedLocalMotion |= farLocalMotion;
        wideLocalMotion |= extendedLocalMotion;
        singleLocal = !key && (singleLocal || localWarp || highPrecision || extendedLocalMotion || intraBlockRefresh);
        localWarp &= !key;
        if (!singleLocal && filterMode != VideoFilterMode.Regular) filterMode = VideoFilterMode.Bilinear;
        bool oppositeReferences = Av1Syntax.HasOppositeOrderHints(referenceHints, orderHint, previousSlot,
            alternateSlot < 0 ? 1 - previousSlot : alternateSlot);
        if (compoundMode != CompoundEncodingMode.None && !oppositeReferences)
            compoundMode = CompoundEncodingMode.None;
        VideoMotion[] motions = key ? [] :
            VideoMotion.Estimate(pixels, past!, width, height, alternate, futureDistance);
        if (singleLocal && alternate is not null)
        {
            int olderIndex = Array.FindIndex(motions, motion => motion.Older);
            if (olderIndex < 0)
            {
                olderIndex = motions.Length - 1;
                motions[olderIndex] = new(0, 0, true);
            }
            (motions[1], motions[olderIndex]) = (motions[olderIndex], motions[1]);
        }
        if (compoundMode >= CompoundEncodingMode.Residual)
        {
            var stationaryFuture = new VideoMotion(0, 0, true);
            var candidates = motions.Distinct().Where(motion => motion != default && motion != stationaryFuture).ToArray();
            var forward = candidates.Where(motion => !motion.Older).Take(3).ToArray();
            Array.Clear(motions);
            forward.CopyTo(motions, 1);
            motions[4] = stationaryFuture;
            candidates.Except(forward).Take(2).ToArray().CopyTo(motions, 5);
            if (compoundMode >= CompoundEncodingMode.FractionalRateDistortion)
            {
                var forwardMotion = candidates.FirstOrDefault(motion => !motion.Older);
                var backwardMotion = candidates.FirstOrDefault(motion => motion.Older, stationaryFuture);
                motions[1] = forwardMotion;
                motions[6] = backwardMotion;
                if (compoundMode >= CompoundEncodingMode.LocalRateDistortion && !motions[6].Older)
                    motions[6] = stationaryFuture;
            }
        }
        else if (compoundMode == CompoundEncodingMode.Skip)
        {
            // The first reference with the future order hint supplies its fallback motion.
            var stationaryFuture = new VideoMotion(0, 0, true);
            int position = Array.IndexOf(motions, stationaryFuture);
            if (position == -1) position = motions.Length - 1;
            Array.Copy(motions, 1, motions, 2, position - 1);
            motions[1] = stationaryFuture;
        }
        var options = directionalKey ? (searchKeyFrameModes ? new AvifEncoderOptions
        {
            EnableAdaptiveRateEstimation = true,
            ExtendedSearch = true
        } : AvifEncoderOptions.Fast) with
        {
            Quantizer = q,
            AdaptiveQuantization = keyAdaptiveQuantization,
            ChromaQuantizerDelta = chromaDelta
        } : new() { Quantizer = q, ChromaQuantizerDelta = chromaDelta };
        var codec = new ResidualTile(null, width, height, options, planarIntra: directionalKey ? pixels : default)
        {
            WideLocalMotion = wideLocalMotion,
            ExtendedLocalMotion = extendedLocalMotion,
            FarLocalMotion = farLocalMotion,
            RateDistortionSkip = rateDistortionSkip,
            IntraBlockRefresh = intraBlockRefresh,
            ChromaDeblockingStrength = chromaDeblocking,
            ChromaCdefStrength = chromaCdefLevel,
            EnableWienerRestoration = wienerRestoration,
            SearchBothPartitionReferences = searchBothPartitionReferences,
            UseFullResolutionMotionCost = fullResolutionMotionCost,
            WiderFineMotionSearch = widerFineMotionSearch,
            AdaptInterCoefficientRates = adaptInterCoefficientRates,
            InterAcQuantizationBias = (100 - interDeadZone) / 100d,
            RefineRegularMotion = refineRegularMotion,
            HighPrecision = highPrecision,
            OverlapMotion = overlapMotion,
            RefineLargeMotion = refineLargeMotion,
            OptimizeInterTails = optimizeInterTails,
            OptimizeInterChroma = optimizeInterChroma,
            InterAdaptiveQuantization = interAdaptiveQuantization,
            AnchorImportance = anchorImportance,
            OppositeSingleReferences = oppositeReferences,
            CompoundDistances = compoundMode == CompoundEncodingMode.DistanceWeighted
                ? (Math.Abs((int)(sbyte)(referenceHints[previousSlot] - orderHint)),
                    Math.Abs((int)(sbyte)(referenceHints[alternateSlot < 0 ? 1 - previousSlot : alternateSlot] - orderHint)))
                : default,
            SplitMediumTransforms = splitMediumTransforms,
            PreviousVectors = previousVectors,
            OutputVectors = outputVectors,
            LoadVideoEntropy = loadEntropy,
            SaveVideoEntropy = saveEntropy
        };
        bool sampleFilter = filterMode is VideoFilterMode.Sampled or VideoFilterMode.SampledSwitchable;
        bool regularFilter = filterMode is VideoFilterMode.Regular or VideoFilterMode.Switchable ||
            (sampleFilter && codec.PreferRegularFilter(pixels, past!, motions, localPartitionUnits));
        bool switchableFilter = regularFilter && filterMode is VideoFilterMode.Switchable or VideoFilterMode.SampledSwitchable;
        var (globalWarp, affineMotion) = !key && useGlobalWarp && referenceHints.IsEmpty ?
            VideoGlobalMotion.Choose(pixels, past!, alternate, width, height, motions, regularFilter) : default;
        if (globalWarp.Valid)
        {
            codec.GlobalWarp = globalWarp;
            motions[VideoGlobalMotion.Segment] = affineMotion;
        }
        bool compareFilters = filterMode == VideoFilterMode.Adaptive;
        byte[] tile = directionalKey ? codec.EncodeVideoIntra(pixels, out picture, deblockingStrength, cdefStrength) :
            codec.EncodeVideo(pixels, past, motions, out picture, alternate, compareFilters ? null : statistics, compoundMode,
                singleLocal, localPartitionUnits, regularFilter, optimizeInter, expandedTransforms, deblockingStrength, cdefStrength,
                allowTransformSplit, localWarp, switchableFilter);
        int deblockingLevel = codec.DeblockingLevel;
        int chromaDeblockingLevel = codec.ChromaDeblockingLevel;
        int cdefLevel = codec.CdefLevel;
        if (compareFilters)
        {
            var regularVectors = outputVectors is null ? null : new VideoMotion[height / 8, width / 8];
            var regularCodec = new ResidualTile(null, width, height, options)
            {
                WideLocalMotion = wideLocalMotion, RefineRegularMotion = refineRegularMotion, HighPrecision = highPrecision,
                ExtendedLocalMotion = extendedLocalMotion,
                FarLocalMotion = farLocalMotion,
                RateDistortionSkip = rateDistortionSkip,
                IntraBlockRefresh = intraBlockRefresh,
                ChromaDeblockingStrength = chromaDeblocking,
                ChromaCdefStrength = chromaCdefLevel,
                EnableWienerRestoration = wienerRestoration,
                SearchBothPartitionReferences = searchBothPartitionReferences,
                UseFullResolutionMotionCost = fullResolutionMotionCost,
                WiderFineMotionSearch = widerFineMotionSearch,
                AdaptInterCoefficientRates = adaptInterCoefficientRates,
                InterAcQuantizationBias = (100 - interDeadZone) / 100d,
                OptimizeInterTails = optimizeInterTails, OverlapMotion = overlapMotion, RefineLargeMotion = refineLargeMotion,
                OptimizeInterChroma = optimizeInterChroma,
                InterAdaptiveQuantization = interAdaptiveQuantization,
                AnchorImportance = anchorImportance,
                GlobalWarp = globalWarp, SplitMediumTransforms = splitMediumTransforms,
                PreviousVectors = previousVectors, OutputVectors = regularVectors
            };
            byte[] regularTile = regularCodec.EncodeVideo(pixels, past, motions, out byte[] regularPicture, alternate, null,
                compoundMode, singleLocal, localPartitionUnits, regularFilter: true, optimizeInter: optimizeInter,
                expandedTransforms: expandedTransforms, deblockingStrength: deblockingStrength, cdefStrength: cdefStrength,
                allowTransformSplit: allowTransformSplit, localWarp: localWarp);
            int step = CoefficientTables.AcQuant[q];
            double costDifference = .15 * step * step / 64 * (regularTile.Length - tile.Length) * 8 +
                DistortionDifference(pixels, picture, regularPicture);
            regularFilter = costDifference < 0;
            if (regularFilter)
            {
                if (outputVectors is not null) Array.Copy(regularVectors!, outputVectors, outputVectors.Length);
                tile = regularTile;
                picture = regularPicture;
                deblockingLevel = regularCodec.DeblockingLevel;
                chromaDeblockingLevel = regularCodec.ChromaDeblockingLevel;
                cdefLevel = regularCodec.CdefLevel;
            }
            if (statistics is not null)
            {
                var measured = new ResidualTile(null, width, height, options)
                {
                    WideLocalMotion = wideLocalMotion, RefineRegularMotion = refineRegularMotion, HighPrecision = highPrecision,
                    ExtendedLocalMotion = extendedLocalMotion,
                    FarLocalMotion = farLocalMotion,
                    RateDistortionSkip = rateDistortionSkip,
                    IntraBlockRefresh = intraBlockRefresh,
                    ChromaDeblockingStrength = chromaDeblocking,
                    ChromaCdefStrength = chromaCdefLevel,
                    EnableWienerRestoration = wienerRestoration,
                    SearchBothPartitionReferences = searchBothPartitionReferences,
                    UseFullResolutionMotionCost = fullResolutionMotionCost,
                    WiderFineMotionSearch = widerFineMotionSearch,
                    AdaptInterCoefficientRates = adaptInterCoefficientRates,
                    InterAcQuantizationBias = (100 - interDeadZone) / 100d,
                    OptimizeInterTails = optimizeInterTails, OverlapMotion = overlapMotion, RefineLargeMotion = refineLargeMotion,
                    OptimizeInterChroma = optimizeInterChroma,
                    InterAdaptiveQuantization = interAdaptiveQuantization,
                    AnchorImportance = anchorImportance,
                    GlobalWarp = globalWarp, SplitMediumTransforms = splitMediumTransforms,
                    PreviousVectors = previousVectors, OutputVectors = outputVectors
                };
                tile = measured.EncodeVideo(pixels, past, motions, out picture, alternate, statistics, compoundMode,
                    singleLocal, localPartitionUnits, regularFilter, optimizeInter, expandedTransforms, deblockingStrength, cdefStrength,
                    allowTransformSplit, localWarp);
                deblockingLevel = measured.DeblockingLevel;
                chromaDeblockingLevel = measured.ChromaDeblockingLevel;
                cdefLevel = measured.CdefLevel;
            }
        }
        if (statistics is not null)
        {
            statistics.TileBytes = tile.Length;
            statistics.RegularFilter = regularFilter;
            statistics.DeblockingLevel = deblockingLevel;
            statistics.CdefLevel = cdefLevel;
        }
        byte[] header = Av1Syntax.Header(width, height, q, key && !intraOnly, motions, previousSlot, refreshSlot, hidden,
            referenceHints, orderHint, compoundMode != CompoundEncodingMode.None,
            forceBilinear: compoundMode >= CompoundEncodingMode.LocalRateDistortion || singleLocal, singleLocal: singleLocal,
            regularFilter: regularFilter, expandedTransforms: expandedTransforms, deblockingStrength: deblockingLevel,
            cdefStrength: signalCdef ? cdefLevel : -1, allowTransformSplit: allowTransformSplit, localWarp: localWarp,
            chromaDelta: chromaDelta, switchableFilter: switchableFilter, alternateSlot: alternateSlot,
            cdefPresets: codec.CdefPresets, globalWarp: globalWarp, highPrecision: highPrecision, intraOnly: intraOnly,
            chromaDeblocking: chromaDeblockingLevel, chromaCdef: chromaCdefLevel, previousEntropy: loadEntropy,
            saveEntropy: saveEntropy is not null, intraAdaptiveQuantization: directionalKey ? keyAdaptiveQuantization : 0,
            deltaQuantizerShift: interAdaptiveQuantization != 0 ? ResidualTile.VideoQuantizerShift : null,
            enableWienerRestoration: wienerRestoration, signalNoRestoration: intraBlockRefresh);
        return AvifEncoder.Obu(6, [.. header, .. tile]);

        byte[] EncodeMotionCandidate(ReadOnlySpan<byte> original, ReadOnlySpan<byte> hints, bool warp,
            VideoEncodingStatistics? outputStats, VideoMotion[,]? motionOutput, out byte[] reconstructed) =>
            EncodePicture(original, width, height, q, past, alternate, previousSlot, refreshSlot, out reconstructed,
                hidden, futureDistance, outputStats, hints, orderHint, compoundMode, singleLocal: true,
                localPartitionUnits: localPartitionUnits, filterMode: filterMode, optimizeInter: optimizeInter,
                expandedTransforms: expandedTransforms, deblockingStrength: deblockingStrength, cdefStrength: cdefStrength,
                allowTransformSplit: allowTransformSplit, wideLocalMotion: wideLocalMotion, localWarp: warp, chromaDelta: chromaDelta,
                alternateSlot: alternateSlot, refineRegularMotion: refineRegularMotion,
                optimizeInterTails: optimizeInterTails, useGlobalWarp: useGlobalWarp, splitMediumTransforms: splitMediumTransforms,
                previousVectors: previousVectors, outputVectors: motionOutput, highPrecision: highPrecision,
                overlapMotion: warp && overlapMotion, refineLargeMotion: refineLargeMotion,
                searchBothPartitionReferences: searchBothPartitionReferences, fullResolutionMotionCost: fullResolutionMotionCost,
                interDeadZone: interDeadZone, extendedLocalMotion: extendedLocalMotion, chromaDeblocking: chromaDeblocking,
                widerFineMotionSearch: widerFineMotionSearch, adaptInterCoefficientRates: adaptInterCoefficientRates,
                chromaCdef: chromaCdef, optimizeInterChroma: optimizeInterChroma, searchKeyFrameModes: searchKeyFrameModes,
                keyAdaptiveQuantization: keyAdaptiveQuantization, interAdaptiveQuantization: interAdaptiveQuantization,
                anchorImportance: anchorImportance,
                wienerRestoration: wienerRestoration, farLocalMotion: farLocalMotion, rateDistortionSkip: rateDistortionSkip,
                intraBlockRefresh: intraBlockRefresh);
    }

    private static long DistortionDifference(ReadOnlySpan<byte> original, ReadOnlySpan<byte> bilinear, ReadOnlySpan<byte> regular)
    {
        long difference = 0;
        for (int i = 0; i < original.Length; i++)
        {
            int a = original[i] - bilinear[i], b = original[i] - regular[i];
            difference += b * b - a * a;
        }
        return difference;
    }
}
