using static System.Buffers.Binary.BinaryPrimitives;

namespace AV1Sharp;

public readonly record struct Av1VideoInfo(int Width, int Height, int FramesPerSecond, int FrameCount);

public readonly record struct Av1IvfInfo(int Width, int Height, uint TimeBaseNumerator, uint TimeBaseDenominator, uint PacketCount);

public readonly record struct Av1LosslessTileLayout(int ColumnLog2, int RowLog2)
{
    private readonly int[]? columnWidths;
    private readonly int[]? rowHeights;

    public Av1LosslessTileLayout(IReadOnlyList<int> columnWidthsInSuperblocks, IReadOnlyList<int> rowHeightsInSuperblocks)
        : this(0, 0)
    {
        ArgumentNullException.ThrowIfNull(columnWidthsInSuperblocks);
        ArgumentNullException.ThrowIfNull(rowHeightsInSuperblocks);
        if (columnWidthsInSuperblocks.Count is < 1 or > 64)
            throw new ArgumentOutOfRangeException(nameof(columnWidthsInSuperblocks), "Use one to 64 tile widths.");
        if (rowHeightsInSuperblocks.Count is < 1 or > 64)
            throw new ArgumentOutOfRangeException(nameof(rowHeightsInSuperblocks), "Use one to 64 tile heights.");
        columnWidths = columnWidthsInSuperblocks.ToArray();
        rowHeights = rowHeightsInSuperblocks.ToArray();
    }

    internal Av1TileLayout Create(int width, int height) => columnWidths is not null
        ? Av1TileLayout.NonUniform(width, height, columnWidths, rowHeights!)
        : Av1TileLayout.Uniform(width, height, ColumnLog2, RowLog2);
}

public readonly record struct Av1ColorInfo(int ColorPrimaries, int TransferCharacteristics, int MatrixCoefficients,
    bool FullRange, int ChromaSamplePosition);

public sealed record Av1TimedPicture(Av1Picture Picture, long Timestamp, uint TimeBaseNumerator, uint TimeBaseDenominator)
{
    public double PresentationSeconds => Timestamp * (double)TimeBaseNumerator / TimeBaseDenominator;
}

public sealed record Av1Picture(int Width, int Height, int Index, bool IsKeyFrame, byte[] Pixels)
{
    public int RenderWidth { get; init; } = Width;
    public int RenderHeight { get; init; } = Height;
    public Av1ColorInfo ColorInfo { get; init; } = new(2, 2, 2, false, 0);
    public int BitDepth { get; init; } = 8;
    public int Profile { get; init; }
    public bool Monochrome { get; init; }
    public bool SubsamplingX { get; init; } = true;
    public bool SubsamplingY { get; init; } = true;
    public int TemporalId { get; init; }
    public int SpatialId { get; init; }
    private int SampleBytes => BitDepth > 8 ? 2 : 1;
    private int LumaLength => Width * Height * SampleBytes;
    private int ChromaLength => Monochrome ? 0 :
        Av1IntraPicture.PlaneLength(Width, Height, SubsamplingX ? 2 : 1, SubsamplingY ? 2 : 1) * SampleBytes;
    public ReadOnlySpan<byte> Y => Pixels.AsSpan(0, LumaLength);
    public ReadOnlySpan<byte> U => Pixels.AsSpan(LumaLength, ChromaLength);
    public ReadOnlySpan<byte> V => Pixels.AsSpan(LumaLength + ChromaLength, ChromaLength);
}

public static class Av1Ivf
{
    private static void ValidateDestination(Stream source, Stream destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (!destination.CanWrite || ReferenceEquals(source, destination))
            throw new ArgumentException("Use a separate writable destination stream.", nameof(destination));
    }

    public static void EncodeLossless(Stream nativePlanes, Stream destination, Av1IvfInfo info,
        int bitDepth = 8, bool monochrome = false, bool subsamplingX = true, bool subsamplingY = true,
        bool fullRange = true, int? maximumPacketBytes = null)
        => EncodeLossless(nativePlanes, destination, info, default(Av1LosslessTileLayout), bitDepth, monochrome,
            subsamplingX, subsamplingY, fullRange, maximumPacketBytes);

    public static void EncodeLossless(Stream nativePlanes, Stream destination, Av1IvfInfo info, Av1LosslessTileLayout tiles,
        int bitDepth = 8, bool monochrome = false, bool subsamplingX = true, bool subsamplingY = true,
        bool fullRange = true, int? maximumPacketBytes = null) =>
        EncodeNativePictures(nativePlanes, destination, info, tiles, 0, bitDepth, monochrome,
            subsamplingX, subsamplingY, fullRange, maximumPacketBytes);

    public static void EncodeNativeIntra(Stream nativePlanes, Stream destination, Av1IvfInfo info, int quantizer,
        int bitDepth = 8, bool monochrome = false, bool subsamplingX = true, bool subsamplingY = true,
        bool fullRange = true, int? maximumPacketBytes = null) =>
        EncodeNativeInter(nativePlanes, destination, info, quantizer, 1, bitDepth, monochrome, subsamplingX,
            subsamplingY, fullRange, maximumPacketBytes);

    public static void EncodeNativeIntra(Stream nativePlanes, Stream destination, Av1IvfInfo info, int quantizer,
        Av1LosslessTileLayout tiles, int bitDepth = 8, bool monochrome = false, bool subsamplingX = true,
        bool subsamplingY = true, bool fullRange = true, int? maximumPacketBytes = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(quantizer, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(quantizer, 255);
        EncodeNativePictures(nativePlanes, destination, info, tiles, quantizer, bitDepth, monochrome, subsamplingX,
            subsamplingY, fullRange, maximumPacketBytes);
    }

    public static void EncodeNativeInter(Stream nativePlanes, Stream destination, Av1IvfInfo info, int quantizer,
        int keyFrameInterval = 30, int bitDepth = 8, bool monochrome = false, bool subsamplingX = true,
        bool subsamplingY = true, bool fullRange = true, int? maximumPacketBytes = null) =>
        EncodeNativeInter(nativePlanes, destination, info, quantizer, default(Av1LosslessTileLayout), keyFrameInterval,
            bitDepth, monochrome, subsamplingX, subsamplingY, fullRange, maximumPacketBytes);

    public static void EncodeNativeInter(Stream nativePlanes, Stream destination, Av1IvfInfo info, int quantizer,
        Av1LosslessTileLayout tiles, int keyFrameInterval = 30, int bitDepth = 8, bool monochrome = false,
        bool subsamplingX = true, bool subsamplingY = true, bool fullRange = true, int? maximumPacketBytes = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(quantizer, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(quantizer, 255);
        ArgumentOutOfRangeException.ThrowIfLessThan(keyFrameInterval, 1);
        EncodeNativePictures(nativePlanes, destination, info, tiles, quantizer, bitDepth, monochrome,
            subsamplingX, subsamplingY, fullRange, maximumPacketBytes, keyFrameInterval);
    }

    private static void EncodeNativePictures(Stream nativePlanes, Stream destination, Av1IvfInfo info,
        Av1LosslessTileLayout tiles, int quantizer, int bitDepth, bool monochrome, bool subsamplingX, bool subsamplingY,
        bool fullRange, int? maximumPacketBytes, int keyFrameInterval = 1)
    {
        ArgumentNullException.ThrowIfNull(nativePlanes);
        ValidateDestination(nativePlanes, destination);
        if (!Av1Syntax.ValidNativeSize(info.Width, info.Height) || info.TimeBaseNumerator == 0 ||
            info.TimeBaseDenominator == 0 || info.PacketCount is 0 or > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(info));
        if (bitDepth is not (8 or 10 or 12)) throw new ArgumentOutOfRangeException(nameof(bitDepth));
        if (!monochrome && !subsamplingX && subsamplingY)
            throw new ArgumentException("AV1 does not define 4:4:0 sampling.", nameof(subsamplingY));

        var color = new Av1ColorConfiguration(bitDepth, monochrome, 2, 2, 2, fullRange,
            monochrome || subsamplingX, monochrome || subsamplingY, 0, false);
        int lumaSamples = info.Width * info.Height;
        int chromaSamples = monochrome ? 0 : Av1IntraPicture.PlaneLength(info.Width, info.Height,
            subsamplingX ? 2 : 1, subsamplingY ? 2 : 1);
        byte[] raw = new byte[(lumaSamples + 2 * chromaSamples) * (bitDepth > 8 ? 2 : 1)];
        int packetBudget = maximumPacketBytes ?? Av1Syntax.MaximumPacket;
        if (packetBudget is < 128 or > Av1Syntax.MaximumPacket)
            throw new ArgumentOutOfRangeException(nameof(maximumPacketBytes));
        var layout = tiles.Create(info.Width, info.Height);
        var (level, highTier) = Av1LosslessLevel.Select(info, color.Profile, packetBudget, layout);

        WriteHeader(destination, info);
        int[][]? previous = null;
        for (int i = 0; i < (int)info.PacketCount; i++)
        {
            nativePlanes.ReadExactly(raw);
            if (bitDepth > 8)
                for (int offset = 1; offset < raw.Length; offset += 2)
                    if (raw[offset] >= (1 << (bitDepth - 8)))
                        throw new InvalidDataException("A native AV1 sample exceeds the declared bit depth.");
            bool key = i % keyFrameInterval == 0;
            var encoder = new NativePictureEncoder(raw, info.Width, info.Height, color, quantizer, key ? null : previous);
            byte[] picture = key ? encoder.Encode(
                sequenceSample: true, level: level, highTier: highTier, layout: layout,
                columnLog2: tiles.ColumnLog2, rowLog2: tiles.RowLog2, retainReconstruction: keyFrameInterval > 1)
                : encoder.EncodeInter(layout, tiles.ColumnLog2, tiles.RowLog2);
            if (picture.Length + 2 > packetBudget)
                throw new InvalidDataException("The native picture exceeds the selected operating point packet budget.");
            WritePacket(destination, i, [0x12, 0, .. picture]);
            if (keyFrameInterval > 1) previous = encoder.Reconstruction;
        }
    }

    public static byte[] Encode(ReadOnlySpan<byte> yuv420, Av1VideoInfo info, int quantizer = 60, int keyFrameInterval = 30)
    {
        var encoder = new Av1Encoder(info.Width, info.Height, quantizer, keyFrameInterval);
        if (yuv420.Length != (long)encoder.FrameBytes * info.FrameCount)
            throw new ArgumentException("Expected exactly the declared number of I420 frames.", nameof(yuv420));
        using var output = new MemoryStream();
        WriteHeader(output, info);
        for (int i = 0; i < info.FrameCount; i++)
            WritePacket(output, i, encoder.EncodeFrame(yuv420.Slice(i * encoder.FrameBytes, encoder.FrameBytes)));
        return output.ToArray();
    }

    public static void Encode(Stream yuv420, Stream destination, Av1VideoInfo info, int quantizer = 60, int keyFrameInterval = 30)
        => Encode(yuv420, destination, info, quantizer, keyFrameInterval, 1);

    public static void Encode(Stream yuv420, Stream destination, Av1VideoInfo info, int quantizer, int keyFrameInterval, int referenceFrames)
        => Encode(yuv420, destination, info, quantizer, keyFrameInterval, referenceFrames, null);

    internal static void EncodeSuperResolution(Stream codedYuv420, Stream destination, Av1VideoInfo displayInfo,
        int denominator, int quantizer, int keyFrameInterval, Action<byte[]>? reportReconstruction = null,
        int? keyQuantizer = null, int referenceFrames = 1, bool enableCdef = false, bool intraBlockRefresh = false,
        bool reuseVideoEntropy = false)
    {
        ArgumentNullException.ThrowIfNull(codedYuv420);
        ArgumentNullException.ThrowIfNull(destination);
        if (!codedYuv420.CanRead || !destination.CanWrite || ReferenceEquals(codedYuv420, destination))
            throw new ArgumentException("Expected a readable source and a separate writable destination.");
        if (denominator is < 9 or > 16) throw new ArgumentOutOfRangeException(nameof(denominator));
        if (quantizer is < 1 or > 255) throw new ArgumentOutOfRangeException(nameof(quantizer));
        if (keyQuantizer is < 1 or > 255) throw new ArgumentOutOfRangeException(nameof(keyQuantizer));
        if (referenceFrames is < 1 or > 2) throw new ArgumentOutOfRangeException(nameof(referenceFrames));
        ArgumentOutOfRangeException.ThrowIfLessThan(keyFrameInterval, 1);
        int displayWidth = displayInfo.Width, height = displayInfo.Height;
        if (!Av1Syntax.ValidSize(displayWidth, height))
            throw new ArgumentOutOfRangeException(nameof(displayInfo));
        int width = (displayWidth * 8 + denominator / 2) / denominator;
        if (!Av1Syntax.ValidSize(width, height))
            throw new ArgumentException("The coded width must be a multiple of eight.", nameof(displayInfo));
        var color = new Av1ColorConfiguration(8, false, 1, 1, 1, false, true, true, 0, false);
        var raw = new byte[width * height * 3 / 2];
        var stationary = new byte[raw.Length];
        var olderStationary = referenceFrames == 2 ? new byte[raw.Length] : null;
        var previousSource = new byte[raw.Length];
        var upscaled = new int[3][];
        NativePictureEncoder.LayerReference? reference = null;
        NativePictureEncoder.LayerReference? older = null;
        VideoFrameEntropy? previousEntropy = null;
        int latestSlot = 0;
        byte[] sequence = AvifEncoder.Obu(1, Av1Syntax.Sequence(displayWidth, height,
            enableCdef: enableCdef, enableSuperResolution: true));
        WriteHeader(destination, displayInfo);
        for (int frame = 0; frame < displayInfo.FrameCount; frame++)
        {
            codedYuv420.ReadExactly(raw);
            bool key = frame % keyFrameInterval == 0;
            bool canReuse = frame % keyFrameInterval > 1;
            if (canReuse && raw.AsSpan().SequenceEqual(previousSource))
            {
                DisplayPrevious(frame);
                continue;
            }
            byte[] reconstruction;
            byte[] picture;
            VideoFrameEntropy? savedEntropy = !key && reuseVideoEntropy ? new(quantizer, previousEntropy) : null;
            int refreshSlot = key || referenceFrames == 1 ? 0 : 1 - latestSlot;
            if (key)
            {
                int q = keyQuantizer ?? quantizer;
                var tile = new ResidualTile(null, width, height, new()
                {
                    Quantizer = q,
                    EnableAdaptiveRateEstimation = true,
                    ExtendedSearch = true
                }, planarIntra: raw);
                byte[] group = tile.EncodeVideoIntra(raw, out reconstruction, deblockingStrength: 0, cdefStrength: 0);
                byte[] header = Av1Syntax.Header(width, height, q, true, [], 0, 0,
                    cdefStrength: enableCdef ? 0 : -1, superResolutionDenominator: denominator);
                picture = AvifEncoder.Obu(6, [.. header, .. group]);
            }
            else
            {
                VideoInterpolation.ShiftScaled420(reference!.Planes, displayWidth, width, height, default,
                    stationary, narrowChroma: true);
                byte[]? alternate = null;
                if (older is not null)
                {
                    alternate = olderStationary!;
                    VideoInterpolation.ShiftScaled420(older.Planes, displayWidth, width, height, default,
                        alternate, narrowChroma: true);
                }
                VideoMotion[] motions = VideoMotion.Estimate(raw, stationary, width, height, alternate);
                if (alternate is not null)
                {
                    int olderIndex = Array.FindIndex(motions, motion => motion.Older);
                    if (olderIndex < 0)
                    {
                        olderIndex = motions.Length - 1;
                        motions[olderIndex] = new(0, 0, true);
                    }
                    (motions[1], motions[olderIndex]) = (motions[olderIndex], motions[1]);
                }
                var tile = new ResidualTile(null, width, height, new() { Quantizer = quantizer })
                {
                    IntraBlockRefresh = intraBlockRefresh,
                    ScaledVideoReference = reference,
                    ScaledOlderVideoReference = older,
                    SearchBothPartitionReferences = alternate is not null,
                    HighPrecision = true,
                    UseFullResolutionMotionCost = true,
                    WideLocalMotion = true,
                    ExtendedLocalMotion = true,
                    FarLocalMotion = true,
                    RefineLargeMotion = true,
                    OptimizeInterChroma = true,
                    AdaptInterCoefficientRates = true,
                    InterAcQuantizationBias = 0,
                    ChromaDeblockingStrength = 12,
                    LoadVideoEntropy = savedEntropy is null ? null : previousEntropy,
                    SaveVideoEntropy = savedEntropy
                };
                byte[] group = tile.EncodeVideo(raw, stationary, motions, out reconstruction, alternate,
                    singleLocal: true, localPartitionUnits: 4, regularFilter: true, optimizeInter: true,
                    deblockingStrength: 12, cdefStrength: enableCdef ? -2 : 0, allowTransformSplit: true);
                byte[] header = Av1Syntax.Header(width, height, quantizer, false, motions, latestSlot, refreshSlot, singleLocal: true,
                    regularFilter: true, allowTransformSplit: true, highPrecision: true, deblockingStrength: tile.DeblockingLevel,
                    cdefStrength: enableCdef ? tile.CdefLevel : -1, cdefPresets: tile.CdefPresets,
                    chromaDeblocking: tile.ChromaDeblockingLevel, superResolutionDenominator: denominator,
                    previousEntropy: savedEntropy is null ? null : previousEntropy, saveEntropy: savedEntropy is not null);
                picture = AvifEncoder.Obu(6, [.. header, .. group]);
            }
            if (canReuse && Av1Encoder.CanShowPreviousPicture(raw, reconstruction, stationary, width, height))
            {
                DisplayPrevious(frame);
                continue;
            }
            WritePacket(destination, frame, key ? [0x12, 0, .. sequence, .. picture] : [0x12, 0, .. picture]);
            for (int plane = 0, offset = 0; plane < upscaled.Length; plane++)
            {
                int scale = plane == 0 ? 1 : 2;
                int stride = width / scale, rows = height / scale;
                var samples = new int[stride * rows];
                for (int i = 0; i < samples.Length; i++) samples[i] = reconstruction[offset + i];
                upscaled[plane] = Av1SuperResolution.Upscale(samples, stride, stride, rows, displayWidth / scale, color.BitDepth);
                offset += samples.Length;
            }
            older = !key && referenceFrames == 2 ? reference : null;
            reference = NativePictureEncoder.LayerReference.Pack(upscaled, displayWidth, height, color);
            latestSlot = refreshSlot;
            previousEntropy = savedEntropy;
            reportReconstruction?.Invoke(reference.Planes);
            raw.CopyTo(previousSource, 0);
        }

        void DisplayPrevious(int frame)
        {
            WritePacket(destination, frame, [0x12, 0, .. Av1Syntax.ShowExisting(latestSlot)]);
            reportReconstruction?.Invoke(reference!.Planes);
        }
    }

    public static void EncodeWithCadenceQuantization(Stream yuv420, Stream destination, Av1VideoInfo info,
        int quantizer = 60, int keyFrameInterval = 30, int referenceFrames = 1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(quantizer, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(quantizer, 255);
        if (referenceFrames is < 1 or > 2) throw new ArgumentOutOfRangeException(nameof(referenceFrames));
        EncodeWithCadenceQuantization(yuv420, destination, info, keyFrameInterval, (output, group, phase, offset) =>
        {
            int interQ = Math.Min(255, quantizer + offset);
            Encode(yuv420, output, group, interQ, keyFrameInterval, referenceFrames, reportStatistics: null,
                keyQuantizerDelta: quantizer - interQ, cadencePhase: phase);
        });
    }

    public static bool TryEncodeToTargetBytes(Stream yuv420, Stream destination, Av1VideoInfo info, long targetBytes,
        out int quantizer, int keyFrameInterval = 30, int referenceFrames = 1)
    {
        ArgumentNullException.ThrowIfNull(yuv420);
        ValidateDestination(yuv420, destination);
        ArgumentOutOfRangeException.ThrowIfLessThan(targetBytes, 1);
        if (!yuv420.CanRead || !yuv420.CanSeek)
            throw new ArgumentException("Target-size encoding requires a readable, seekable source.", nameof(yuv420));
        long start = yuv420.Position;
        using var counter = new PacketByteCounter(targetBytes);
        quantizer = 0;
        try
        {
            int low = 1, high = 255;
            while (low <= high)
            {
                int candidate = (low + high) / 2;
                yuv420.Position = start;
                counter.Reset();
                try
                {
                    Encode(yuv420, counter, info, candidate, keyFrameInterval, referenceFrames);
                    quantizer = candidate;
                    high = candidate - 1;
                }
                catch (TargetSizeExceededException)
                {
                    low = candidate + 1;
                }
            }
        }
        finally { yuv420.Position = start; }

        if (quantizer == 0) return false;
        Encode(yuv420, destination, info, quantizer, keyFrameInterval, referenceFrames);
        return true;
    }

    private sealed class TargetSizeExceededException : IOException;

    private sealed class PacketByteCounter(long limit) : Stream
    {
        private long bytes;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => bytes;
        public override long Position { get => bytes; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => Advance(count);
        public override void Write(ReadOnlySpan<byte> buffer) => Advance(buffer.Length);

        internal void Reset() => bytes = 0;

        private void Advance(int count)
        {
            if (count > limit - bytes) throw new TargetSizeExceededException();
            bytes += count;
        }
    }

    internal static void Encode(Stream yuv420, Stream destination, Av1VideoInfo info, int quantizer,
        int keyFrameInterval, int referenceFrames, Action<VideoEncodingStatistics>? reportStatistics, bool singleLocal = false,
        int localPartitionUnits = 1, VideoFilterMode filterMode = default, bool reuseRepeats = false, bool optimizeInter = false,
        bool expandedTransforms = false, int deblockingStrength = 0, int cdefStrength = 0, bool allowTransformSplit = false,
        bool wideLocalMotion = false, bool localWarp = false, bool directionalKey = false, int chromaDelta = 0,
        bool refineRegularMotion = false, int retainedReferenceInterval = 0,
        bool compareLocalWarp = false, bool optimizeInterTails = false, bool useGlobalWarp = false, bool splitMediumTransforms = false,
        bool useTemporalSeeds = false, bool highPrecision = false, bool overlapMotion = false,
        bool refineLargeMotion = false, int keyQuantizerDelta = 0, bool intraOnlyRefresh = false,
        bool fullResolutionMotionCost = false, int interDeadZone = 70, bool searchBothPartitionReferences = false,
        bool extendedLocalMotion = false, int chromaDeblocking = 0, bool widerFineMotionSearch = false,
        bool adaptInterCoefficientRates = false, int chromaCdef = 0, bool optimizeInterChroma = false, bool searchKeyFrameModes = false,
        bool reuseVideoEntropy = false, int keyAdaptiveQuantization = 0, int interAdaptiveQuantization = 0, bool wienerRestoration = false,
        bool reuseSimilarPictures = false, bool fastIntraRefresh = false, int cadencePhase = -1, bool farLocalMotion = false,
        bool rateDistortionSkip = false, bool intraBlockRefresh = false)
    {
        ArgumentNullException.ThrowIfNull(yuv420);
        ValidateDestination(yuv420, destination);
        ArgumentOutOfRangeException.ThrowIfLessThan(deblockingStrength, -1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(deblockingStrength, 63);
        ArgumentOutOfRangeException.ThrowIfNegative(chromaDeblocking);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(chromaDeblocking, 63);
        ArgumentOutOfRangeException.ThrowIfLessThan(cdefStrength, -2);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(cdefStrength, 15);
        ArgumentOutOfRangeException.ThrowIfNegative(chromaCdef);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(chromaCdef, 15);
        ArgumentOutOfRangeException.ThrowIfLessThan(chromaDelta, -63);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(chromaDelta, 63);
        ArgumentOutOfRangeException.ThrowIfLessThan(keyQuantizerDelta, -63);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(keyQuantizerDelta, 63);
        ArgumentOutOfRangeException.ThrowIfNegative(keyAdaptiveQuantization);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(keyAdaptiveQuantization, 32);
        ArgumentOutOfRangeException.ThrowIfNegative(interAdaptiveQuantization);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(interAdaptiveQuantization, 32);
        ArgumentOutOfRangeException.ThrowIfLessThan(retainedReferenceInterval, 0);
        ArgumentOutOfRangeException.ThrowIfLessThan(interDeadZone, 50);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(interDeadZone, 100);
        if (retainedReferenceInterval > 1 && referenceFrames != 2)
            throw new ArgumentException("Retaining an older picture requires two reference slots.", nameof(referenceFrames));
        if (searchBothPartitionReferences && referenceFrames != 2)
            throw new ArgumentException("Searching both partition references requires two reference slots.", nameof(referenceFrames));
        if (reuseVideoEntropy && (!localWarp && !overlapMotion || compareLocalWarp || filterMode == VideoFilterMode.Adaptive ||
            keyFrameInterval < 2))
            throw new ArgumentException("Reusing CDFs requires the low-delay local warp mode with a single prediction trial.", nameof(reuseVideoEntropy));
        var encoder = new Av1Encoder(info.Width, info.Height, quantizer, keyFrameInterval, referenceFrames)
        {
            ReportStatistics = reportStatistics,
            UseLocalMotion = singleLocal || wideLocalMotion || extendedLocalMotion || farLocalMotion || highPrecision || searchBothPartitionReferences,
            HighPrecision = highPrecision,
            UseFullResolutionMotionCost = fullResolutionMotionCost,
            WiderFineMotionSearch = widerFineMotionSearch,
            AdaptInterCoefficientRates = adaptInterCoefficientRates,
            SearchBothPartitionReferences = searchBothPartitionReferences,
            InterDeadZone = interDeadZone,
            OverlapMotion = overlapMotion,
            RefineLargeMotion = refineLargeMotion,
            WideLocalMotion = wideLocalMotion,
            ExtendedLocalMotion = extendedLocalMotion,
            FarLocalMotion = farLocalMotion,
            RateDistortionSkip = rateDistortionSkip,
            IntraBlockRefresh = intraBlockRefresh,
            ChromaDeblockingStrength = chromaDeblocking,
            ChromaCdefStrength = chromaCdef,
            EnableWienerRestoration = wienerRestoration,
            EnableSimilarPictureReuse = reuseSimilarPictures,
            OptimizeInterChroma = optimizeInterChroma,
            SearchKeyFrameModes = searchKeyFrameModes,
            ReuseVideoEntropy = reuseVideoEntropy,
            RefineRegularMotion = refineRegularMotion,
            UseLocalWarp = localWarp,
            UseGlobalWarp = useGlobalWarp,
            UseTemporalSeeds = useTemporalSeeds,
            CompareLocalWarp = compareLocalWarp,
            UseDirectionalKeyFrames = directionalKey,
            UseIntraOnlyRefresh = intraOnlyRefresh,
            FastIntraRefresh = fastIntraRefresh,
            ChromaQuantizerDelta = chromaDelta,
            KeyQuantizerDelta = keyQuantizerDelta,
            KeyAdaptiveQuantization = keyAdaptiveQuantization,
            InterAdaptiveQuantization = interAdaptiveQuantization,
            RetainedReferenceInterval = retainedReferenceInterval,
            LocalPartitionUnits = searchBothPartitionReferences ? Math.Max(4, localPartitionUnits) : localPartitionUnits,
            FilterMode = filterMode,
            ReuseRepeatedFrames = reuseRepeats,
            OptimizeInterCoefficients = optimizeInter || optimizeInterTails,
            OptimizeInterTails = optimizeInterTails,
            UseDirectionalInterTransforms = expandedTransforms,
            DeblockingStrength = deblockingStrength,
            CdefStrength = cdefStrength,
            AllowTransformSplit = allowTransformSplit || splitMediumTransforms,
            SplitMediumTransforms = splitMediumTransforms
        };
        WriteHeader(destination, info);
        byte[] raw = new byte[encoder.FrameBytes];
        for (int i = 0; i < info.FrameCount; i++)
        {
            yuv420.ReadExactly(raw);
            int interQuantizerDelta = cadencePhase < 0 ? 0 : (i & 3) == cadencePhase ? -12 : 4;
            WritePacket(destination, i, encoder.EncodeFrame(raw, forceKeyFrame: false, interQuantizerDelta));
        }
    }

    public static void EncodeBuffered(Stream yuv420, Stream destination, Av1VideoInfo info, int quantizer = 60,
        int keyFrameInterval = 30, int groupSize = 4)
        => EncodeBuffered(yuv420, destination, info, quantizer, keyFrameInterval, groupSize, CompoundEncodingMode.None);

    internal static void EncodeBuffered(Stream yuv420, Stream destination, Av1VideoInfo info, int quantizer,
        int keyFrameInterval, int groupSize, CompoundEncodingMode compoundMode, bool singleLocal = false,
        int localPartitionUnits = 1, VideoFilterMode filterMode = default, bool optimizeInter = false,
        int deblockingStrength = 0, int cdefStrength = 0, bool wideLocalMotion = false, bool localWarp = false,
        bool directionalKey = false, int chromaDelta = 0, bool retainAnchors = false, int anchorQuantizerDelta = 0,
        bool hierarchicalAnchors = false, bool refineRegularMotion = false,
        bool compareLocalWarp = false, bool optimizeInterTails = false, bool useGlobalWarp = false, bool highPrecision = false,
        bool overlapMotion = false,
        bool refineLargeMotion = false, int keyQuantizerDelta = 0, bool intraOnlyRefresh = false,
        bool expandedTransforms = false, bool allowTransformSplit = false, bool splitMediumTransforms = false,
        bool searchBothPartitionReferences = false, bool fullResolutionMotionCost = false, int interDeadZone = 70,
        bool extendedLocalMotion = false, int chromaDeblocking = 0, bool widerFineMotionSearch = false,
        bool adaptInterCoefficientRates = false, int chromaCdef = 0, int anchorNoiseFilter = 0,
        int keyAdaptiveQuantization = 0, bool searchKeyFrameModes = false, int anchorDisplayTolerance = 0,
        int interAdaptiveQuantization = 0, int leafReferenceSpan = 0, bool wienerRestoration = false,
        int anchorAdaptiveQuantization = 0, int motionAnchorFilter = 0, bool fastIntraRefresh = false,
        bool rollingLeafReferences = false, IReadOnlyList<long>? qualityReference = null, bool anchorReuseLookahead = false,
        bool refineHiddenAnchors = false, bool reuseBufferedPictures = false, int? bufferedPictureLoss = null,
        bool alignBufferedGroups = false, bool rateDistortionSkip = false)
    {
        ArgumentNullException.ThrowIfNull(yuv420);
        ValidateDestination(yuv420, destination);
        if (!Av1Syntax.ValidSize(info.Width, info.Height)) throw new ArgumentOutOfRangeException(nameof(info));
        ArgumentOutOfRangeException.ThrowIfLessThan(quantizer, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(quantizer, 255);
        ArgumentOutOfRangeException.ThrowIfLessThan(keyFrameInterval, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(groupSize, 2);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(groupSize, 16);
        ArgumentOutOfRangeException.ThrowIfLessThan(deblockingStrength, -1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(deblockingStrength, 63);
        ArgumentOutOfRangeException.ThrowIfNegative(chromaDeblocking);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(chromaDeblocking, 63);
        ArgumentOutOfRangeException.ThrowIfLessThan(cdefStrength, -2);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(cdefStrength, 15);
        ArgumentOutOfRangeException.ThrowIfNegative(chromaCdef);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(chromaCdef, 15);
        ArgumentOutOfRangeException.ThrowIfLessThan(chromaDelta, -63);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(chromaDelta, 63);
        ArgumentOutOfRangeException.ThrowIfLessThan(keyQuantizerDelta, -63);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(keyQuantizerDelta, 63);
        ArgumentOutOfRangeException.ThrowIfLessThan(anchorQuantizerDelta, -63);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(anchorQuantizerDelta, 63);
        ArgumentOutOfRangeException.ThrowIfNegative(anchorNoiseFilter);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(anchorNoiseFilter, 32);
        ArgumentOutOfRangeException.ThrowIfNegative(anchorDisplayTolerance);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(anchorDisplayTolerance, 50);
        if (anchorDisplayTolerance != 0 && !hierarchicalAnchors)
            throw new ArgumentException("Approximate anchor display requires hierarchical anchors.", nameof(anchorDisplayTolerance));
        if (leafReferenceSpan != 0 && (leafReferenceSpan is < 4 or > 16 || !hierarchicalAnchors || anchorDisplayTolerance != 0))
            throw new ArgumentException("Rolling leaf references require hierarchical anchors and a span of 4–16 pictures.",
                nameof(leafReferenceSpan));
        ArgumentOutOfRangeException.ThrowIfNegative(keyAdaptiveQuantization);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(keyAdaptiveQuantization, 32);
        ArgumentOutOfRangeException.ThrowIfNegative(interAdaptiveQuantization);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(interAdaptiveQuantization, 32);
        ArgumentOutOfRangeException.ThrowIfLessThan(interDeadZone, 50);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(interDeadZone, 100);
        localWarp |= overlapMotion;
        singleLocal |= wideLocalMotion || extendedLocalMotion || localWarp || compareLocalWarp;
        singleLocal |= highPrecision || searchBothPartitionReferences || fullResolutionMotionCost || widerFineMotionSearch;
        if (searchBothPartitionReferences) localPartitionUnits = Math.Max(4, localPartitionUnits);
        if (compoundMode != CompoundEncodingMode.None)
        {
            bool mixed = compoundMode == CompoundEncodingMode.DifferenceWeighted && singleLocal;
            if (useGlobalWarp)
                throw new ArgumentException("Compound encoding does not support global warp.");
            if (!mixed && (singleLocal || cdefStrength != 0 || chromaCdef != 0))
                throw new ArgumentException("Combining local vectors and CDEF with compound prediction requires the difference-weighted mode.");
        }
        if (compoundMode != CompoundEncodingMode.None &&
            (expandedTransforms || compoundMode != CompoundEncodingMode.DifferenceWeighted && (intraOnlyRefresh || allowTransformSplit)))
            throw new ArgumentException("This compound mode does not support intra-only refresh or the selected transforms.");
        ArgumentOutOfRangeException.ThrowIfNegative(anchorAdaptiveQuantization);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(anchorAdaptiveQuantization, 32);
        ArgumentOutOfRangeException.ThrowIfNegative(motionAnchorFilter);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(motionAnchorFilter, 8);
        if (compoundMode != CompoundEncodingMode.None && interAdaptiveQuantization != 0)
            throw new ArgumentException("Adaptive quantization for predicted pictures requires single-reference blocks.", nameof(interAdaptiveQuantization));
        if (compoundMode != CompoundEncodingMode.None && anchorAdaptiveQuantization != 0 &&
            !rollingLeafReferences && !(hierarchicalAnchors && compoundMode == CompoundEncodingMode.DifferenceWeighted))
            throw new ArgumentException("Adaptive anchor quantization requires single-reference blocks, rolling leaf references or hierarchical difference-weighted prediction.",
                nameof(anchorAdaptiveQuantization));
        if (compoundMode == CompoundEncodingMode.DifferenceWeighted && filterMode is not (VideoFilterMode.Regular or VideoFilterMode.Switchable))
            throw new ArgumentException("Difference-weighted compound prediction requires regular or switchable interpolation.", nameof(filterMode));
        if (rollingLeafReferences && (!retainAnchors || hierarchicalAnchors ||
            compoundMode != CompoundEncodingMode.DifferenceWeighted || !singleLocal))
            throw new ArgumentException("Rolling leaf references require retained, non-hierarchical compound groups with local motion.",
                nameof(rollingLeafReferences));
        if (qualityReference is not null && (!rollingLeafReferences || qualityReference.Count != info.FrameCount))
            throw new ArgumentException("A quality reference requires one error measurement per buffered picture.", nameof(qualityReference));
        if (anchorReuseLookahead && (!rollingLeafReferences || anchorAdaptiveQuantization == 0))
            throw new ArgumentException("Anchor reuse lookahead requires adaptive quantization with rolling leaf references.",
                nameof(anchorReuseLookahead));
        if (refineHiddenAnchors && qualityReference is null)
            throw new ArgumentException("Refining hidden anchors requires a guarded quality reference.", nameof(refineHiddenAnchors));
        if (reuseBufferedPictures && qualityReference is null)
            throw new ArgumentException("Reusing buffered pictures requires a guarded quality reference.", nameof(reuseBufferedPictures));
        if (bufferedPictureLoss is < 0 or > 45 || bufferedPictureLoss is not null && qualityReference is null)
            throw new ArgumentException("A buffered picture loss target requires a guarded quality reference and a value from 0 to 45.",
                nameof(bufferedPictureLoss));
        if (alignBufferedGroups && !rollingLeafReferences)
            throw new ArgumentException("Aligning buffered groups requires rolling leaf references.", nameof(alignBufferedGroups));
        if (rateDistortionSkip && !rollingLeafReferences)
            throw new ArgumentException("Rate-distortion skip for buffered pictures requires rolling leaf references.",
                nameof(rateDistortionSkip));
        retainAnchors |= hierarchicalAnchors;
        optimizeInter |= optimizeInterTails;
        WriteHeader(destination, info);

        int width = info.Width, height = info.Height;
        const int reuseLookaheadPictures = 3;
        var frames = new byte[groupSize + (anchorReuseLookahead ? reuseLookaheadPictures : 0)][];
        int hiddenAdaptiveQuantization = anchorAdaptiveQuantization == 0 ? interAdaptiveQuantization : anchorAdaptiveQuantization;
        for (int i = 0; i < frames.Length; i++) frames[i] = new byte[width * height * 3 / 2];
        byte[] pastSource = new byte[frames[0].Length];
        bool orderHints = compoundMode != CompoundEncodingMode.None;
        int anchorQuantizer = Math.Clamp(quantizer + anchorQuantizerDelta, 1, 255);
        int keyQuantizer = Math.Clamp(quantizer + keyQuantizerDelta, 1, 255);
        double displayedErrorRatio = bufferedPictureLoss is int loss ? Math.Pow(10, loss / 1000d) : 1.109174815;
        int displayedAttempts = bufferedPictureLoss is null ? 3 : 5;
        const double anchorErrorRatio = 0.812830516; // 0.9 dB above the reference.
        byte[] hints = orderHints ? new byte[Av1Syntax.ReferenceSlots] : [];
        for (int index = 0; index < info.FrameCount;)
        {
            yuv420.ReadExactly(frames[0]);
            if (intraOnlyRefresh || alignBufferedGroups) frames[0].CopyTo(pastSource, 0);
            int queued = 0;
            hints.AsSpan().Fill((byte)index);
            byte[] key = Av1Encoder.EncodePicture(frames[0], width, height, keyQuantizer, null, null, 0, 0, out byte[] past,
                referenceHints: hints, orderHint: (byte)index, deblockingStrength: deblockingStrength, cdefStrength: cdefStrength,
                directionalKey: directionalKey, chromaDelta: chromaDelta, chromaCdef: chromaCdef,
                keyAdaptiveQuantization: keyAdaptiveQuantization, searchKeyFrameModes: searchKeyFrameModes,
                wienerRestoration: wienerRestoration);
            WritePacket(destination, index++, [0x12, 0, .. AvifEncoder.Obu(1,
                Av1Syntax.Sequence(width, height, orderHints, enableCdef: cdefStrength != 0 || chromaCdef != 0,
                    enableWarp: localWarp || compareLocalWarp, enableJointCompound: compoundMode == CompoundEncodingMode.DistanceWeighted,
                    enableMaskedCompound: compoundMode == CompoundEncodingMode.DifferenceWeighted,
                    enableRestoration: wienerRestoration)), .. key]);
            int remaining = Math.Min(keyFrameInterval - 1, info.FrameCount - index);
            int pastSlot = 0;
            bool pastShowable = false;
            while (remaining > 0)
            {
                int count = Math.Min(remaining, groupSize);
                for (; queued < count; queued++) yuv420.ReadExactly(frames[queued]);
                bool cut = intraOnlyRefresh && Av1Encoder.HasLargePictureChange(frames[0], pastSource, width, height, 15);
                if (cut)
                {
                    count = 1;
                }
                else if (intraOnlyRefresh || alignBufferedGroups)
                {
                    for (int i = 1; i < count; i++)
                    {
                        byte[] prior = i == 1 ? pastSource : frames[i - 2];
                        bool split = intraOnlyRefresh && Av1Encoder.HasLargePictureChange(frames[i], frames[i - 1], width, height, 15);
                        split |= alignBufferedGroups &&
                            !Av1Encoder.HasLargePictureChange(frames[i - 1], prior, width, height, 2) &&
                            Av1Encoder.HasLargePictureChange(frames[i], frames[i - 1], width, height, 6);
                        if (split)
                        {
                            count = i;
                            break;
                        }
                    }
                }
                bool repeats = true;
                for (int i = 1; i < count && repeats; i++)
                    repeats = frames[0].AsSpan().SequenceEqual(frames[i]);
                int futureSlot = hierarchicalAnchors && !repeats ? (pastSlot + 1) % Av1Syntax.ReferenceSlots : pastSlot == 0 ? 1 : 0;
                int reusable = 0;
                if (reuseBufferedPictures && pastShowable && !cut)
                {
                    while (reusable < count && DisplayError(frames[reusable], past) <= qualityReference![index + reusable])
                        reusable++;
                }
                if (reusable > 0)
                {
                    count = reusable;
                    byte[] display = Av1Syntax.ShowExisting(pastSlot);
                    for (int i = 0; i < count; i++)
                        WritePacket(destination, index++, [0x12, 0, .. display]);
                }
                else if (repeats)
                {
                    int shown = 0;
                    double maximum = double.PositiveInfinity;
                    if (qualityReference is not null)
                    {
                        for (int i = 0; i < count; i++)
                            maximum = Math.Min(maximum, qualityReference[index + i] * displayedErrorRatio);
                    }
                    if (!pastShowable || !pastSource.AsSpan().SequenceEqual(frames[0]) ||
                        (qualityReference is not null && DisplayError(frames[0], past) > maximum))
                    {
                        byte[] preceding = past;
                        byte[] picture = EncodeRepeat(quantizer, out past);
                        if (qualityReference is not null)
                        {
                            int q = quantizer;
                            long bestError = DisplayError(frames[0], past);
                            for (int attempt = 0; attempt < displayedAttempts && bestError > maximum && q > 1; attempt++)
                            {
                                q = FinerQuantizer(q, bestError, maximum);
                                byte[] refined = EncodeRepeat(q, out byte[] reconstruction);
                                long error = DisplayError(frames[0], reconstruction);
                                if (error >= bestError) continue;
                                picture = refined;
                                past = reconstruction;
                                bestError = error;
                            }
                        }

                        byte[] EncodeRepeat(int q, out byte[] reconstruction) =>
                            Av1Encoder.EncodePicture(frames[0], width, height, q,
                                preceding, null, pastSlot, futureSlot, out reconstruction, referenceHints: hints, orderHint: (byte)index,
                                singleLocal: singleLocal, localPartitionUnits: localPartitionUnits, filterMode: filterMode,
                                optimizeInter: optimizeInter, deblockingStrength: deblockingStrength, cdefStrength: cdefStrength,
                                wideLocalMotion: wideLocalMotion, localWarp: localWarp, chromaDelta: chromaDelta,
                                refineRegularMotion: refineRegularMotion, compareLocalWarp: compareLocalWarp,
                                optimizeInterTails: optimizeInterTails, useGlobalWarp: useGlobalWarp, highPrecision: highPrecision,
                                overlapMotion: overlapMotion, refineLargeMotion: refineLargeMotion, expandedTransforms: expandedTransforms,
                                allowTransformSplit: allowTransformSplit, splitMediumTransforms: splitMediumTransforms,
                                fullResolutionMotionCost: fullResolutionMotionCost, interDeadZone: interDeadZone,
                                extendedLocalMotion: extendedLocalMotion, chromaDeblocking: chromaDeblocking,
                                widerFineMotionSearch: widerFineMotionSearch, adaptInterCoefficientRates: adaptInterCoefficientRates,
                                chromaCdef: chromaCdef, interAdaptiveQuantization: interAdaptiveQuantization,
                                wienerRestoration: wienerRestoration, rateDistortionSkip: rateDistortionSkip);
                        if (cut)
                        {
                            byte[] intra = Av1Encoder.EncodePicture(frames[0], width, height, quantizer,
                                null, null, pastSlot, futureSlot, out byte[] intraPicture,
                                referenceHints: compoundMode == CompoundEncodingMode.DifferenceWeighted ? hints : [],
                                orderHint: (byte)index, deblockingStrength: deblockingStrength,
                                cdefStrength: cdefStrength, directionalKey: true, chromaDelta: chromaDelta, intraOnly: true,
                                chromaCdef: chromaCdef, keyAdaptiveQuantization: keyAdaptiveQuantization,
                                searchKeyFrameModes: searchKeyFrameModes && !fastIntraRefresh, wienerRestoration: wienerRestoration);
                            if (Av1Encoder.PreferIntraRefresh(frames[0], past, picture.Length, intraPicture, intra.Length, quantizer))
                            {
                                past = intraPicture;
                                picture = intra;
                            }
                        }
                        if (orderHints) hints[futureSlot] = (byte)index;
                        WritePacket(destination, index++, [0x12, 0, .. picture]);
                        pastSlot = futureSlot;
                        shown++;
                    }
                    for (; shown < count; shown++)
                        WritePacket(destination, index++, [0x12, 0, .. Av1Syntax.ShowExisting(pastSlot)]);
                }
                else
                {
                    byte[] topAnchor = AnchorSource(count - 1);
                    int importanceEnd = count - 2;
                    if (anchorReuseLookahead)
                    {
                        int lookaheadEnd = Math.Min(remaining, count + reuseLookaheadPictures);
                        for (; queued < lookaheadEnd; queued++) yuv420.ReadExactly(frames[queued]);
                        int next = count;
                        while (next < lookaheadEnd && (!intraOnlyRefresh ||
                            !Av1Encoder.HasLargePictureChange(frames[next], frames[next - 1], width, height, 15)))
                            next++;
                        importanceEnd = next - 1;
                    }
                    double[]? topImportance = MeasureAnchor(topAnchor, count - 1, 0, importanceEnd);
                    byte[] hidden = EncodeAnchor(anchorQuantizer, out byte[] future);
                    if (qualityReference is not null)
                    {
                        byte[] originalAnchor = frames[count - 1];
                        long originalError = DisplayError(originalAnchor, future);
                        long referenceError = qualityReference[index + count - 1];
                        double maximum = referenceError * anchorErrorRatio;
                        double displayedMaximum = referenceError * displayedErrorRatio;
                        if (refineHiddenAnchors && originalError > displayedMaximum)
                        {
                            int q = anchorQuantizer;
                            long bestError = originalError;
                            for (int attempt = 0; attempt < 3 && bestError > displayedMaximum && q > 1; attempt++)
                            {
                                q = FinerQuantizer(q, bestError, displayedMaximum);
                                byte[] refined = EncodeAnchor(q, out byte[] reconstruction);
                                long error = DisplayError(originalAnchor, reconstruction);
                                if (error >= bestError) continue;
                                hidden = refined;
                                future = reconstruction;
                                bestError = error;
                            }
                        }
                        int maxIncrease = originalError > maximum ? 0 : Math.Min(18, Math.Max(0, quantizer - anchorQuantizer));
                        int increase = originalError == 0 ? maxIncrease : (int)Math.Clamp(
                            Math.Floor(10 * Math.Log10(maximum / originalError) / .08), 0, maxIncrease);
                        for (int attempt = 0; attempt < 2 && increase >= 2; attempt++, increase /= 2)
                        {
                            byte[] coarser = EncodeAnchor(anchorQuantizer + increase, out byte[] reconstruction);
                            if (coarser.Length >= hidden.Length || DisplayError(originalAnchor, reconstruction) > maximum) continue;
                            hidden = coarser;
                            future = reconstruction;
                            break;
                        }
                    }

                    byte[] EncodeAnchor(int q, out byte[] reconstruction) =>
                        Av1Encoder.EncodePicture(topAnchor, width, height, q,
                        past, null, pastSlot, futureSlot, out reconstruction, hidden: true,
                        referenceHints: hints, orderHint: (byte)(index + count - 1),
                        singleLocal: singleLocal, localPartitionUnits: localPartitionUnits, filterMode: filterMode,
                        optimizeInter: optimizeInter, deblockingStrength: deblockingStrength, cdefStrength: cdefStrength,
                        wideLocalMotion: wideLocalMotion, localWarp: localWarp, chromaDelta: chromaDelta,
                        refineRegularMotion: refineRegularMotion, compareLocalWarp: compareLocalWarp,
                        optimizeInterTails: optimizeInterTails, useGlobalWarp: useGlobalWarp, highPrecision: highPrecision,
                        overlapMotion: overlapMotion, refineLargeMotion: refineLargeMotion, expandedTransforms: expandedTransforms,
                        allowTransformSplit: allowTransformSplit, splitMediumTransforms: splitMediumTransforms,
                        fullResolutionMotionCost: fullResolutionMotionCost, interDeadZone: interDeadZone,
                        extendedLocalMotion: extendedLocalMotion, chromaDeblocking: chromaDeblocking,
                        widerFineMotionSearch: widerFineMotionSearch, adaptInterCoefficientRates: adaptInterCoefficientRates,
                        chromaCdef: chromaCdef, interAdaptiveQuantization: hiddenAdaptiveQuantization,
                        wienerRestoration: wienerRestoration,
                        anchorImportance: topImportance);
                    if (orderHints) hints[futureSlot] = (byte)(index + count - 1);
                    if (hierarchicalAnchors)
                    {
                        int firstPicture = index;
                        var pending = new List<byte[]> { hidden };
                        var trials = anchorDisplayTolerance == 0 ? null : new List<AnchorDisplayTrial>(count);
                        WriteBranch(-1, past, pastSlot, count - 1, future, futureSlot, (1 << pastSlot) | (1 << futureSlot), 1);
                        if (trials is not null)
                        {
                            double budget = trials.Sum(trial => trial.Error) * (Math.Pow(10, anchorDisplayTolerance / 1000d) - 1);
                            foreach (var trial in trials.Where(t => t.Alternate is not null).OrderBy(t => t.CostPerByte))
                            {
                                if (trial.ExtraError > budget) continue;
                                budget -= trial.ExtraError;
                                trial.Selected = trial.Alternate!;
                            }
                            foreach (var trial in trials) WritePacket(destination, index++, trial.Selected);
                        }

                        void WriteBranch(int first, byte[] earlier, int earlierSlot, int last, byte[] later, int laterSlot,
                            int occupied, int depth)
                        {
                            if (last - first >= (leafReferenceSpan == 0 ? 4 : leafReferenceSpan))
                            {
                                int middle = (first + last) / 2;
                                int middleSlot = System.Numerics.BitOperations.TrailingZeroCount(~(uint)occupied);
                                int middleQuantizer = quantizer + (anchorQuantizer - quantizer) / (1 << depth);
                                pending.Add(EncodeBranchPicture(middle, middleQuantizer, earlier, earlierSlot,
                                    later, laterSlot, last, middleSlot, hidden: true, out byte[] center, first + 1));
                                if (orderHints) hints[middleSlot] = (byte)(firstPicture + middle);
                                occupied |= 1 << middleSlot;
                                WriteBranch(first, earlier, earlierSlot, middle, center, middleSlot, occupied, depth + 1);
                                WriteBranch(middle, center, middleSlot, last, later, laterSlot, occupied, depth + 1);
                                return;
                            }
                            int leafSlot = System.Numerics.BitOperations.TrailingZeroCount(~(uint)occupied);
                            byte[] nearest = earlier;
                            int nearestSlot = earlierSlot;
                            for (int frame = first + 1; frame < last; frame++)
                            {
                                int stored = leafReferenceSpan != 0 && frame + 1 < last ? leafSlot : -1;
                                byte[] leaf = EncodeBranchPicture(frame, quantizer, nearest, nearestSlot, later,
                                    laterSlot, last, stored, hidden: false, out byte[] shown);
                                if (stored >= 0)
                                {
                                    if (orderHints) hints[stored] = (byte)(firstPicture + frame);
                                    nearest = shown;
                                    nearestSlot = stored;
                                }
                                byte[] packet = WrapTemporalUnit(pending, leaf);
                                if (trials is null) WritePacket(destination, index++, packet);
                                else
                                {
                                    var trial = new AnchorDisplayTrial(packet, DisplayError(frames[frame], shown));
                                    if (leaf.Length > 3)
                                    {
                                        if ((first >= 0 || pastShowable) && frame - first <= 2)
                                            TryAnchor(earlier, earlierSlot);
                                        if (last - frame <= 2) TryAnchor(later, laterSlot);
                                    }
                                    trials.Add(trial);

                                    void TryAnchor(byte[] anchor, int slot)
                                    {
                                        long difference = DisplayError(frames[frame], anchor) - trial.Error;
                                        if (difference > trial.ExtraError || !SimilarDisplayBlocks(frames[frame], shown, anchor, width, height))
                                            return;
                                        trial.ExtraError = difference;
                                        trial.Alternate = WrapTemporalUnit(pending, Av1Syntax.ShowExisting(slot));
                                    }
                                }
                                pending.Clear();
                            }
                            byte[] display = WrapTemporalUnit(pending, Av1Syntax.ShowExisting(laterSlot));
                            pending.Clear();
                            if (trials is null) WritePacket(destination, index++, display);
                            else trials.Add(new(display, DisplayError(frames[last], later)));
                        }

                        byte[] EncodeBranchPicture(int frame, int q, byte[] earlier, int earlierSlot, byte[] later, int laterSlot,
                            int last, int refresh, bool hidden, out byte[] reconstructed, int firstDependent = 0)
                        {
                            byte[] source = hidden ? AnchorSource(frame) : frames[frame];
                            return Av1Encoder.EncodePicture(source, width, height, q, earlier, later, earlierSlot, refresh,
                                out reconstructed, hidden: hidden, futureDistance: last - frame, singleLocal: singleLocal,
                                referenceHints: hints, orderHint: (byte)(firstPicture + frame),
                                compoundMode: hidden ? CompoundEncodingMode.None : compoundMode,
                                localPartitionUnits: localPartitionUnits, filterMode: filterMode, optimizeInter: optimizeInter,
                                deblockingStrength: deblockingStrength, cdefStrength: cdefStrength, wideLocalMotion: wideLocalMotion,
                                localWarp: localWarp, chromaDelta: chromaDelta, alternateSlot: laterSlot,
                                refineRegularMotion: refineRegularMotion,
                                compareLocalWarp: compareLocalWarp, optimizeInterTails: optimizeInterTails, useGlobalWarp: useGlobalWarp,
                                highPrecision: highPrecision, overlapMotion: overlapMotion, refineLargeMotion: refineLargeMotion,
                                expandedTransforms: expandedTransforms, allowTransformSplit: allowTransformSplit,
                                splitMediumTransforms: splitMediumTransforms, searchBothPartitionReferences: searchBothPartitionReferences,
                                fullResolutionMotionCost: fullResolutionMotionCost, interDeadZone: interDeadZone,
                                extendedLocalMotion: extendedLocalMotion, chromaDeblocking: chromaDeblocking,
                                widerFineMotionSearch: widerFineMotionSearch, adaptInterCoefficientRates: adaptInterCoefficientRates,
                                chromaCdef: chromaCdef, interAdaptiveQuantization: hidden ? hiddenAdaptiveQuantization : interAdaptiveQuantization,
                                wienerRestoration: wienerRestoration,
                                anchorImportance: hidden ? MeasureAnchor(source, frame, firstDependent, last - 1) : null);
                        }
                    }
                    else
                    {
                        int leafSlot = rollingLeafReferences && count > 2
                            ? System.Numerics.BitOperations.TrailingZeroCount(~((1u << pastSlot) | (1u << futureSlot))) : -1;
                        byte[]? previousLeaf = null;
                        for (int i = 0; i < count - 1; i++)
                        {
                            if (reuseBufferedPictures)
                            {
                                long bestError = qualityReference![index];
                                int reuseSlot = -1;
                                if (pastShowable) TryReuse(past, pastSlot);
                                TryReuse(future, futureSlot);
                                if (previousLeaf is not null) TryReuse(previousLeaf, leafSlot);
                                if (reuseSlot >= 0)
                                {
                                    byte[] display = Av1Syntax.ShowExisting(reuseSlot);
                                    WritePacket(destination, index++, i == 0 ? [0x12, 0, .. hidden, .. display] : [0x12, 0, .. display]);
                                    continue;
                                }

                                void TryReuse(byte[] reference, int slot)
                                {
                                    long error = DisplayError(frames[i], reference);
                                    if (error > bestError) return;
                                    bestError = error;
                                    reuseSlot = slot;
                                }
                            }
                            if (!retainAnchors && i > 0 && frames[i].AsSpan().SequenceEqual(frames[i - 1]))
                            {
                                WritePacket(destination, index++, [0x12, 0, .. Av1Syntax.ShowExisting(pastSlot)]);
                                continue;
                            }
                            int refreshSlot = retainAnchors ? (i + 2 < count ? leafSlot : -1) : pastSlot;
                            byte[] preceding = past;
                            int precedingSlot = pastSlot;
                            byte[] picture = EncodeLeaf(quantizer, preceding, precedingSlot, out byte[] shown);
                            if (previousLeaf is not null)
                            {
                                byte[] alternate = EncodeLeaf(quantizer, previousLeaf, leafSlot, out byte[] reconstructed);
                                if (alternate.Length < picture.Length &&
                                    DisplayError(frames[i], reconstructed) <= DisplayError(frames[i], shown))
                                {
                                    picture = alternate;
                                    shown = reconstructed;
                                    preceding = previousLeaf;
                                    precedingSlot = leafSlot;
                                }
                            }
                            if (qualityReference is not null)
                            {
                                long bestError = DisplayError(frames[i], shown);
                                double maximum = qualityReference[index] * displayedErrorRatio;
                                int q = quantizer;
                                for (int attempt = 0; attempt < displayedAttempts && bestError > maximum && q > 1; attempt++)
                                {
                                    q = FinerQuantizer(q, bestError, maximum);
                                    byte[] refined = EncodeLeaf(q, preceding, precedingSlot, out byte[] reconstructed);
                                    long error = DisplayError(frames[i], reconstructed);
                                    if (error >= bestError) continue;
                                    bestError = error;
                                    picture = refined;
                                    shown = reconstructed;
                                }
                            }
                            if (leafSlot >= 0 && refreshSlot == leafSlot)
                            {
                                previousLeaf = shown;
                                hints[leafSlot] = (byte)index;
                            }
                            if (!retainAnchors)
                            {
                                past = shown;
                                if (orderHints) hints[pastSlot] = (byte)index;
                            }
                            WritePacket(destination, index++, i == 0 ? [0x12, 0, .. hidden, .. picture] : [0x12, 0, .. picture]);

                            byte[] EncodeLeaf(int q, byte[] predictor, int predictorSlot, out byte[] reconstruction) =>
                                Av1Encoder.EncodePicture(frames[i], width, height, q,
                                predictor, future, predictorSlot, refreshSlot, out reconstruction,
                                futureDistance: count - i - 1, referenceHints: hints, orderHint: (byte)index,
                                alternateSlot: leafSlot >= 0 ? futureSlot : -1,
                                compoundMode: compoundMode, singleLocal: singleLocal, localPartitionUnits: localPartitionUnits,
                                filterMode: filterMode, optimizeInter: optimizeInter, deblockingStrength: deblockingStrength,
                                cdefStrength: cdefStrength, wideLocalMotion: wideLocalMotion, localWarp: localWarp,
                                chromaDelta: chromaDelta, refineRegularMotion: refineRegularMotion,
                                compareLocalWarp: compareLocalWarp,
                                optimizeInterTails: optimizeInterTails, useGlobalWarp: useGlobalWarp, highPrecision: highPrecision,
                                overlapMotion: overlapMotion, refineLargeMotion: refineLargeMotion,
                                expandedTransforms: expandedTransforms, allowTransformSplit: allowTransformSplit,
                                splitMediumTransforms: splitMediumTransforms, searchBothPartitionReferences: searchBothPartitionReferences,
                                fullResolutionMotionCost: fullResolutionMotionCost, interDeadZone: interDeadZone,
                                extendedLocalMotion: extendedLocalMotion, chromaDeblocking: chromaDeblocking,
                                widerFineMotionSearch: widerFineMotionSearch, adaptInterCoefficientRates: adaptInterCoefficientRates,
                                chromaCdef: chromaCdef, interAdaptiveQuantization: interAdaptiveQuantization,
                                wienerRestoration: wienerRestoration, rateDistortionSkip: rateDistortionSkip);
                        }
                        WritePacket(destination, index++, [0x12, 0, .. Av1Syntax.ShowExisting(futureSlot)]);
                    }
                    byte[] AnchorSource(int frame)
                    {
                        if (motionAnchorFilter != 0)
                            return VideoAnchorFilter.Apply(frames, frame, count, width, height, motionAnchorFilter);
                        return anchorNoiseFilter == 0 ? frames[frame] : FilterAnchor(frames, frame, count, anchorNoiseFilter);
                    }
                    double[]? MeasureAnchor(byte[] anchor, int frame, int first, int last) =>
                        anchorAdaptiveQuantization == 0 || last < first ? null :
                            VideoAnchorImportance.Measure(frames, anchor, width, height, frame, first, last);
                    past = future;
                    pastSlot = futureSlot;
                }

                pastShowable = true;
                (pastSource, frames[count - 1]) = (frames[count - 1], pastSource);
                if (queued > count)
                {
                    // Retain already read pictures on the far side of the cut.
                    Array.Reverse(frames, 0, count);
                    Array.Reverse(frames, count, queued - count);
                    Array.Reverse(frames, 0, queued);
                }
                queued -= count;
                remaining -= count;
            }
        }

        static int FinerQuantizer(int q, long actualError, double maximumError)
        {
            double excessDb = 10 * Math.Log10(actualError / Math.Max(1, maximumError));
            return Math.Max(1, q - (int)Math.Clamp(Math.Ceiling(excessDb / .06), 2, 24));
        }
    }

    internal static void EncodeWithCadenceQuantization(Stream yuv420, Stream destination, Av1VideoInfo info, int keyFrameInterval,
        Action<Stream, Av1VideoInfo, int, int> encodeGop)
    {
        ArgumentNullException.ThrowIfNull(yuv420);
        ArgumentNullException.ThrowIfNull(destination);
        if (!yuv420.CanRead || !yuv420.CanSeek)
            throw new ArgumentException("Cadence quantization requires readable, seekable input.", nameof(yuv420));
        if (!destination.CanWrite || ReferenceEquals(yuv420, destination))
            throw new ArgumentException("Use a separate writable destination stream.", nameof(destination));
        if (!Av1Syntax.ValidSize(info.Width, info.Height)) throw new ArgumentOutOfRangeException(nameof(info));
        if (keyFrameInterval is < 2 or > 120) throw new ArgumentOutOfRangeException(nameof(keyFrameInterval));
        WriteHeader(destination, info);
        byte[] source = new byte[info.Width * info.Height * 3 / 2];
        long[] baselineErrors = new long[keyFrameInterval];
        double maximumPictureErrorRatio = Math.Pow(10, .5 / 10);
        using var baseline = new MemoryStream();
        using var adjusted = new MemoryStream();
        using var refined = new MemoryStream();
        for (int first = 0; first < info.FrameCount;)
        {
            long start = yuv420.Position;
            int count = Math.Min(keyFrameInterval, info.FrameCount - first);
            var group = info with { FrameCount = count };
            baseline.SetLength(0);
            encodeGop(baseline, group, -1, 0);
            long end = yuv420.Position;
            var selected = baseline;

            yuv420.Position = start;
            int phase = DetectFourPictureCadence(yuv420, source, info.Width, info.Height, count);
            if (phase >= 0)
            {
                var (targetError, _) = Measure(baseline, count, start, saveBaseline: true);
                long error = TryCandidate(adjusted, 0);
                if (error > 0 && targetError > error)
                {
                    double qualityMargin = 10 * Math.Log10(targetError / (double)error);
                    int offset = (int)Math.Clamp(Math.Floor((qualityMargin - .02) / .075), 0, 8);
                    if (offset > 0) TryCandidate(refined, offset);
                }

                long TryCandidate(MemoryStream trial, int offset)
                {
                    yuv420.Position = start;
                    trial.SetLength(0);
                    encodeGop(trial, group, phase, offset);
                    var (totalError, withinPictureLimit) = Measure(trial, count, start, saveBaseline: false);
                    if (trial.Length < selected.Length && totalError <= targetError && withinPictureLimit)
                        selected = trial;
                    return totalError;
                }
            }
            yuv420.Position = end;
            AppendGop(destination, selected.GetBuffer().AsSpan(0, checked((int)selected.Length)), first, count);
            first += count;
        }

        (long TotalError, bool WithinPictureLimit) Measure(Stream movie, int count, long start, bool saveBaseline)
        {
            long totalError = 0;
            int position = 0;
            bool withinLimit = true;
            yuv420.Position = start;
            movie.Position = 0;
            foreach (var picture in Pictures(movie, ReadHeader(movie), reuseOutput: true))
            {
                if (position >= count) throw new InvalidDataException("A cadence trial returned too many pictures.");
                yuv420.ReadExactly(source);
                long error = DisplayError(source, picture.Pixels);
                totalError += error;
                if (saveBaseline) baselineErrors[position] = error;
                else withinLimit &= error <= baselineErrors[position] * maximumPictureErrorRatio;
                position++;
            }
            if (position != count) throw new InvalidDataException("A cadence trial returned too few pictures.");
            return (totalError, withinLimit);
        }
    }

    internal static int DetectFourPictureCadence(Stream yuv420, byte[] source, int width, int height, int count)
    {
        if (count < 14) return -1;
        const int stride = 8;
        var previous = new byte[((width + stride - 1) / stride) * ((height + stride - 1) / stride)];
        Span<double> scores = stackalloc double[4];
        Span<int> samples = stackalloc int[4];
        Span<int> positive = stackalloc int[4];
        scores.Clear();
        samples.Clear();
        positive.Clear();
        yuv420.ReadExactly(source);
        Sample();
        double before = 0;
        for (int frame = 1; frame < count; frame++)
        {
            yuv420.ReadExactly(source);
            double after = Sample();
            if (frame > 1)
            {
                int phase = (frame - 1) & 3;
                double asymmetry = (before - after) / (before + after + 1);
                scores[phase] += asymmetry;
                if (asymmetry > .02) positive[phase]++;
                samples[phase]++;
            }
            before = after;
        }
        int best = 0;
        for (int phase = 0; phase < scores.Length; phase++)
        {
            scores[phase] /= samples[phase];
            if (scores[phase] > scores[best]) best = phase;
        }
        double runnerUp = double.NegativeInfinity;
        for (int phase = 0; phase < scores.Length; phase++)
            if (phase != best) runnerUp = Math.Max(runnerUp, scores[phase]);
        return scores[best] >= .04 && scores[best] * .5 >= runnerUp &&
            positive[best] * 3 >= samples[best] * 2 ? best : -1;

        double Sample()
        {
            int total = 0, index = 0;
            for (int y = 0; y < height; y += stride)
                for (int x = 0; x < width; x += stride)
                {
                    byte value = source[y * width + x];
                    total += Math.Abs(value - previous[index]);
                    previous[index++] = value;
                }
            return total / (double)index;
        }
    }

    internal readonly record struct GuardedGopResult(long Start, int Frames, long BaselineBytes, long CandidateBytes,
        long[]? BaselineErrors, long[]? CandidateErrors, string Decision, int Trial, bool Selected);

    internal static void EncodeGuardedBufferedGops(Stream yuv420, Stream destination, Av1VideoInfo info, int keyFrameInterval,
        Action<Stream, Stream, Av1VideoInfo> encodeBaseline,
        Action<Stream, Stream, Av1VideoInfo, IReadOnlyList<long>> encodeCandidate, Action<GuardedGopResult>? report = null,
        Action<Stream, Stream, Av1VideoInfo, IReadOnlyList<long>>? encodeAlternate = null)
    {
        if (!yuv420.CanSeek) throw new ArgumentException("Guarded buffered encoding requires seekable input.", nameof(yuv420));
        if (keyFrameInterval is < 2 or > 120) throw new ArgumentOutOfRangeException(nameof(keyFrameInterval));
        WriteHeader(destination, info);

        const double maximumPictureErrorRatio = 1.122018454; // 0.5 dB below the baseline.
        byte[] source = new byte[info.Width * info.Height * 3 / 2];
        using var baseline = new MemoryStream();
        using var candidate = new MemoryStream();
        using var alternate = encodeAlternate is null ? null : new MemoryStream();
        for (int first = 0; first < info.FrameCount;)
        {
            long start = yuv420.Position;
            int count = Math.Min(keyFrameInterval, info.FrameCount - first);
            var group = info with { FrameCount = count };
            baseline.SetLength(0);
            encodeBaseline(yuv420, baseline, group);
            long end = yuv420.Position;
            var selected = baseline;
            if (count >= 4)
            {
                long[] reference = Measure(baseline, count, start);
                yuv420.Position = start;
                candidate.SetLength(0);
                encodeCandidate(yuv420, candidate, group, reference);
                var primaryResult = Evaluate(candidate, start, reference);
                if (primaryResult.Decision == "Buffered") selected = candidate;
                if (encodeAlternate is not null)
                {
                    yuv420.Position = start;
                    alternate!.SetLength(0);
                    encodeAlternate(yuv420, alternate, group, reference);
                    var alternateResult = Evaluate(alternate, start, reference);
                    if (alternateResult.Decision == "Buffered" && alternate.Length < selected.Length)
                    {
                        if (selected == candidate && alternateResult.Errors!.Sum() > primaryResult.Errors!.Sum())
                            alternateResult.Decision = "PrimaryError";
                        else selected = alternate;
                    }
                    report?.Invoke(new(start / source.Length, count, baseline.Length, alternate.Length, reference,
                        alternateResult.Errors, alternateResult.Decision, 2, selected == alternate));
                }
                report?.Invoke(new(start / source.Length, count, baseline.Length, candidate.Length, reference,
                    primaryResult.Errors, primaryResult.Decision, 1, selected == candidate));
            }
            else report?.Invoke(new(start / source.Length, count, baseline.Length, 0, null, null, "TooShort", 1, false));
            yuv420.Position = end;
            AppendGop(destination, selected.GetBuffer().AsSpan(0, checked((int)selected.Length)), first, count);
            first += count;
        }

        (string Decision, long[]? Errors) Evaluate(Stream trial, long start, long[] reference)
        {
            bool smaller = trial.Length < baseline.Length;
            if (!smaller && report is null) return ("Size", null);
            try
            {
                long[] errors = Measure(trial, reference.Length, start);
                if (!smaller) return ("Size", errors);
                for (int i = 0; i < errors.Length; i++)
                    if (errors[i] > reference[i] * maximumPictureErrorRatio) return ("PictureError", errors);
                return (errors.Sum() > reference.Sum() ? "TotalError" : "Buffered", errors);
            }
            catch (InvalidDataException)
            {
                return ("Decode", null);
            }
        }

        long[] Measure(Stream video, int count, long start)
        {
            video.Position = 0;
            yuv420.Position = start;
            var errors = new long[count];
            int index = 0;
            foreach (var picture in Pictures(video, ReadHeader(video), reuseOutput: true))
            {
                if (index >= count || picture.IsKeyFrame != (index == 0))
                    throw new InvalidDataException("A guarded GOP has unexpected displayed pictures or keyframes.");
                yuv420.ReadExactly(source);
                errors[index++] = DisplayError(source, picture.Pixels);
            }
            if (index != count) throw new InvalidDataException("A guarded GOP is missing displayed pictures.");
            return errors;
        }
    }

    internal enum GopPrediction { LowDelay, QuietLookahead, TexturedLookahead, MixedLookahead }

    internal static void EncodeAdaptiveGops(Stream yuv420, Stream destination, Av1VideoInfo info, int keyFrameInterval,
        Action<Stream, Av1VideoInfo, GopPrediction, int> encodeGop, bool detectTexture = false, bool comparePrediction = false,
        bool adjustAlternateQuantizer = false, bool compareMixed = false)
    {
        if (!yuv420.CanSeek) throw new ArgumentException("Adaptive GOP selection requires seekable input.", nameof(yuv420));
        if (keyFrameInterval is < 2 or > 120) throw new ArgumentOutOfRangeException(nameof(keyFrameInterval));
        WriteHeader(destination, info);

        int frameBytes = info.Width * info.Height * 3 / 2;
        double maximumErrorRatio = Math.Pow(10, .1 / 10); // Allow up to 0.1 dB less PSNR per GOP.
        byte[] earlier = new byte[frameBytes], current = new byte[frameBytes];
        using var gop = new MemoryStream();
        using var candidate = comparePrediction ? new MemoryStream() : null;
        using var adjusted = adjustAlternateQuantizer ? new MemoryStream() : null;
        using var mixed = compareMixed ? new MemoryStream() : null;
        using var mixedAdjusted = compareMixed ? new MemoryStream() : null;
        for (int first = 0; first < info.FrameCount;)
        {
            int count = Math.Min(keyFrameInterval, info.FrameCount - first);
            long start = yuv420.Position;
            var prediction = SelectGopPrediction(count);
            yuv420.Position = start;
            gop.SetLength(0);
            var groupInfo = info with { FrameCount = count };
            encodeGop(gop, groupInfo, prediction, 0);
            var selected = gop;
            if (candidate is not null && count >= 4 && (detectTexture || prediction != GopPrediction.LowDelay))
            {
                var alternate = prediction == GopPrediction.LowDelay ? GopPrediction.TexturedLookahead : GopPrediction.LowDelay;
                long end = yuv420.Position;
                yuv420.Position = start;
                candidate.SetLength(0);
                encodeGop(candidate, groupInfo, alternate, 0);
                if (candidate.Length < gop.Length || adjusted is not null)
                {
                    long baselineError = Measure(gop, start), alternateError = Measure(candidate, start);
                    double errorLimit = baselineError * maximumErrorRatio;
                    if (candidate.Length < gop.Length && alternateError <= errorLimit) selected = candidate;
                    if (adjusted is not null && baselineError > 0 && alternateError > 0)
                    {
                        // Estimate a starting adjustment, then check the actual decoded quality before accepting it.
                        double qualityDifference = 10 * Math.Log10(baselineError / (double)alternateError);
                        int offset = (int)Math.Clamp(Math.Round((qualityDifference - .025) / .05), -32, 32);
                        if (Math.Abs(offset) >= 2)
                        {
                            EncodeAdjusted(offset);
                            if (adjusted.Length < selected.Length)
                            {
                                long adjustedError = Measure(adjusted, start);
                                if (adjustedError <= errorLimit) selected = adjusted;
                                else
                                {
                                    double adjustedQuality = 10 * Math.Log10(baselineError / (double)adjustedError);
                                    double slope = (qualityDifference - adjustedQuality) / offset;
                                    if (slope is >= .01 and <= .2)
                                    {
                                        int refinedOffset = (int)Math.Clamp(Math.Round(offset + (adjustedQuality - .025) / slope), -32, 32);
                                        if (refinedOffset != offset)
                                        {
                                            EncodeAdjusted(refinedOffset);
                                            if (adjusted.Length < selected.Length && Measure(adjusted, start) <= errorLimit)
                                                selected = adjusted;
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
                yuv420.Position = end;

                void EncodeAdjusted(int offset)
                {
                    yuv420.Position = start;
                    adjusted!.SetLength(0);
                    encodeGop(adjusted, groupInfo, alternate, offset);
                }
            }
            if (mixed is not null && count >= 4)
            {
                long end = yuv420.Position;
                double errorLimit = Measure(gop, start) * maximumErrorRatio;
                const int initialOffset = 18;
                yuv420.Position = start;
                mixed.SetLength(0);
                encodeGop(mixed, groupInfo, GopPrediction.MixedLookahead, initialOffset);
                long error = Measure(mixed, start);
                if (mixed.Length < selected.Length && error <= errorLimit) selected = mixed;
                if (errorLimit > 0 && error > 0)
                {
                    double qualityMargin = 10 * Math.Log10(errorLimit / error);
                    int offset = (int)Math.Clamp(Math.Round(initialOffset + (qualityMargin - .06) / .05), -32, 56);
                    if (Math.Abs(offset - initialOffset) >= 2)
                    {
                        yuv420.Position = start;
                        mixedAdjusted!.SetLength(0);
                        encodeGop(mixedAdjusted, groupInfo, GopPrediction.MixedLookahead, offset);
                        if (mixedAdjusted.Length < selected.Length && Measure(mixedAdjusted, start) <= errorLimit)
                            selected = mixedAdjusted;
                    }
                }
                yuv420.Position = end;
            }
            AppendGop(destination, selected.GetBuffer().AsSpan(0, checked((int)selected.Length)), first, count);
            first += count;
        }

        long Measure(Stream movie, long start)
        {
            long error = 0;
            yuv420.Position = start;
            movie.Position = 0;
            foreach (var picture in Pictures(movie, ReadHeader(movie), reuseOutput: true))
            {
                yuv420.ReadExactly(current);
                error += DisplayError(current, picture.Pixels);
            }
            return error;
        }

        GopPrediction SelectGopPrediction(int count)
        {
            if (count < 4) return GopPrediction.LowDelay;
            const int sampleStride = 4;
            int samples = info.Width / sampleStride * (info.Height / sampleStride), stationary = 0, textured = 0;
            int comparisons = Math.Min(count - 1, 8);
            yuv420.ReadExactly(earlier);
            for (int frame = 0; frame < comparisons; frame++)
            {
                yuv420.ReadExactly(current);
                long error = 0, detail = 0;
                for (int y = 1; y < info.Height; y += sampleStride)
                    for (int x = 1; x < info.Width; x += sampleStride)
                    {
                        int index = y * info.Width + x;
                        int difference = current[index] - earlier[index];
                        error += difference * difference;
                        if (detectTexture)
                            detail += Math.Abs(4 * current[index] - current[index - 1] - current[index + 1] -
                                current[index - info.Width] - current[index + info.Width]);
                    }
                if (error <= 16L * samples) stationary++;
                if (detail >= 36L * samples) textured++;
                (earlier, current) = (current, earlier);
            }
            if (stationary * 2 > comparisons) return GopPrediction.QuietLookahead;
            return textured * 2 > comparisons ? GopPrediction.TexturedLookahead : GopPrediction.LowDelay;
        }
    }

    internal static void EncodeParallelGops(Func<Stream> openSource, Stream destination, Av1VideoInfo info,
        int keyFrameInterval, int workers, Action<Stream, Stream, Av1VideoInfo> encode)
    {
        if (keyFrameInterval is < 2 or > 120) throw new ArgumentOutOfRangeException(nameof(keyFrameInterval));
        if (workers is < 2 or > 8) throw new ArgumentOutOfRangeException(nameof(workers));
        WriteHeader(destination, info);

        int frameBytes = info.Width * info.Height * 3 / 2;
        var options = new ParallelOptions { MaxDegreeOfParallelism = workers };
        var outputs = new byte[workers][];
        for (int first = 0; first < info.FrameCount;)
        {
            int batchSize = 1 + (info.FrameCount - first - 1) / keyFrameInterval;
            batchSize = Math.Min(batchSize, workers);
            Parallel.For(0, batchSize, options, index =>
            {
                int start = first + index * keyFrameInterval;
                int length = Math.Min(info.FrameCount - start, keyFrameInterval);
                using Stream source = openSource();
                source.Position = (long)start * frameBytes;
                using var encoded = new MemoryStream();
                encode(source, encoded, info with { FrameCount = length });
                outputs[index] = encoded.ToArray();
            });
            for (int index = 0; index < batchSize; index++)
            {
                int length = Math.Min(info.FrameCount - first, keyFrameInterval);
                AppendGop(destination, outputs[index], first, length);
                first += length;
            }
        }
    }

    private static void AppendGop(Stream destination, ReadOnlySpan<byte> movie, int first, int frames)
    {
        var packets = movie[32..];
        for (int frame = 0; frame < frames; frame++)
        {
            int size = ReadInt32LittleEndian(packets);
            WritePacket(destination, first + frame, packets.Slice(12, size));
            packets = packets[(12 + size)..];
        }
    }

    private sealed class AnchorDisplayTrial(byte[] packet, long error)
    {
        private readonly int originalBytes = packet.Length;
        internal byte[] Selected { get; set; } = packet;
        internal byte[]? Alternate { get; set; }
        internal long Error { get; } = error;
        internal long ExtraError { get; set; } = long.MaxValue;
        internal double CostPerByte => (double)ExtraError / (originalBytes - Alternate!.Length);
    }

    private static long DisplayError(byte[] source, byte[] reconstructed)
    {
        long error = 0;
        for (int i = 0; i < source.Length; i++)
        {
            int difference = source[i] - reconstructed[i];
            error += difference * difference;
        }
        return error;
    }

    internal static bool SimilarDisplayBlocks(ReadOnlySpan<byte> source, byte[] coded, byte[] anchor, int width, int height)
    {
        int offset = 0;
        for (int plane = 0; plane < 3; plane++)
        {
            int scale = plane == 0 ? 1 : 2;
            int stride = width / scale, rows = height / scale, blockSize = 32 / scale;
            for (int top = 0; top < rows; top += blockSize)
                for (int left = 0; left < stride; left += blockSize)
                {
                    int codedError = 0, anchorError = 0;
                    int bottom = Math.Min(top + blockSize, rows), right = Math.Min(left + blockSize, stride);
                    for (int y = top; y < bottom; y++)
                        for (int x = left; x < right; x++)
                        {
                            int i = offset + y * stride + x;
                            int codedDifference = source[i] - coded[i], anchorDifference = source[i] - anchor[i];
                            codedError += codedDifference * codedDifference;
                            anchorError += anchorDifference * anchorDifference;
                        }
                    // Bound concentrated motion error even when it occupies a small portion of the picture.
                    if (anchorError - codedError > Math.Max(2 * codedError, 16 * (bottom - top) * (right - left)))
                        return false;
                }
            offset += stride * rows;
        }
        return true;
    }

    private static byte[] FilterAnchor(byte[][] frames, int center, int count, int threshold)
    {
        byte[] source = frames[center];
        int first = Math.Max(0, center - 2), last = Math.Min(count - 1, center + 2);
        if (first == last) return source;
        var result = new byte[source.Length];
        int centerWeight = 2 * threshold;
        for (int i = 0; i < result.Length; i++)
        {
            int sample = source[i], sum = sample * centerWeight, weight = centerWeight;
            for (int frame = first; frame <= last; frame++)
            {
                if (frame == center) continue;
                int candidate = frames[frame][i];
                int influence = Math.Max(0, threshold - Math.Abs(sample - candidate));
                sum += influence * candidate;
                weight += influence;
            }
            result[i] = (byte)((sum + weight / 2) / weight);
        }
        return result;
    }

    private static byte[] WrapTemporalUnit(List<byte[]> hidden, byte[] shown)
    {
        int length = 2 + shown.Length + hidden.Sum(frame => frame.Length);
        if (length > Av1Syntax.MaximumPacket) throw new InvalidDataException("IVF packet exceeds the supported size.");
        var result = new byte[length];
        result[0] = 0x12;
        int offset = 2;
        foreach (byte[] frame in hidden)
        {
            frame.CopyTo(result, offset);
            offset += frame.Length;
        }
        shown.CopyTo(result, offset);
        return result;
    }

    internal static void WriteHeader(Stream destination, Av1VideoInfo info)
    {
        if (info.FramesPerSecond is < 1 or > 60 || info.FrameCount < 1) throw new ArgumentOutOfRangeException(nameof(info));
        WriteHeader(destination, new Av1IvfInfo(info.Width, info.Height, 1, (uint)info.FramesPerSecond, (uint)info.FrameCount));
    }

    private static void WriteHeader(Stream destination, Av1IvfInfo info)
    {
        Span<byte> header = stackalloc byte[32];
        header.Clear();
        "DKIF"u8.CopyTo(header);
        WriteUInt16LittleEndian(header[6..], 32);
        "AV01"u8.CopyTo(header[8..]);
        WriteUInt16LittleEndian(header[12..], (ushort)info.Width);
        WriteUInt16LittleEndian(header[14..], (ushort)info.Height);
        WriteUInt32LittleEndian(header[16..], info.TimeBaseDenominator);
        WriteUInt32LittleEndian(header[20..], info.TimeBaseNumerator);
        WriteUInt32LittleEndian(header[24..], info.PacketCount);
        destination.Write(header);
    }

    internal static void WritePacket(Stream destination, int index, ReadOnlySpan<byte> packet)
    {
        if (packet.Length > Av1Syntax.MaximumPacket) throw new InvalidDataException("IVF packet exceeds the supported size.");
        Span<byte> header = stackalloc byte[12];
        WriteInt32LittleEndian(header, packet.Length);
        WriteInt64LittleEndian(header[4..], index);
        destination.Write(header);
        destination.Write(packet);
    }

    public static Av1VideoInfo ReadHeader(Stream input)
    {
        var format = ReadFormat(input);
        if (format.TimeBaseDenominator is < 1 or > 60 || format.TimeBaseNumerator != 1 || format.PacketCount is 0 or > int.MaxValue)
            throw new InvalidDataException("Unsupported IVF time base or frame count for the fixed-rate API.");
        return new(format.Width, format.Height, (int)format.TimeBaseDenominator, (int)format.PacketCount);
    }

    public static Av1IvfInfo ReadFormat(Stream input) => ReadFormat(input, Av1VideoDecodeLimits.Default);

    public static Av1IvfInfo ReadFormat(Stream input, Av1VideoDecodeLimits limits)
    {
        ArgumentNullException.ThrowIfNull(input);
        limits.Validate();
        Span<byte> header = stackalloc byte[32];
        input.ReadExactly(header);
        if (!header[..4].SequenceEqual("DKIF"u8) || ReadUInt16LittleEndian(header[4..]) != 0 ||
            ReadUInt16LittleEndian(header[6..]) != 32 || !header.Slice(8, 4).SequenceEqual("AV01"u8))
            throw new InvalidDataException("Expected an AV1 IVF file.");
        int w = ReadUInt16LittleEndian(header[12..]), h = ReadUInt16LittleEndian(header[14..]);
        uint rate = ReadUInt32LittleEndian(header[16..]), scale = ReadUInt32LittleEndian(header[20..]);
        uint count = ReadUInt32LittleEndian(header[24..]);
        if (!limits.Contains(w, h) || rate == 0 || scale == 0)
            throw new InvalidDataException("Unsupported IVF size or time base.");
        return new(w, h, scale, rate, count);
    }

    public static Av1VideoInfo Decode(Stream input, Stream yuv420)
        => Decode(input, yuv420, reportCompoundSkip: null);

    internal static Av1VideoInfo Decode(Stream input, Stream yuv420, Action<int, int, int, int, int, int, double>? reportCompoundSkip)
    {
        ArgumentNullException.ThrowIfNull(yuv420);
        var info = ReadHeader(input);
        foreach (var picture in Pictures(input, info, reuseOutput: true, reportCompoundSkip)) yuv420.Write(picture.Pixels);
        return info;
    }

    public static Av1Picture DecodeFirstKeyFrame(Stream input) => DecodeTimedFrames(input).First().Picture;

    public static IEnumerable<Av1Picture> DecodeFrames(Stream input) => Pictures(input, ReadHeader(input));

    public static IEnumerable<Av1TimedPicture> DecodeTimedFrames(Stream input) => TimedPictures(input, ReadFormat(input), false);

    public static IEnumerable<Av1TimedPicture> DecodeNativeTimedFrames(Stream input) => DecodeNativeTimedFrames(input, applyFilmGrain: true);

    public static IEnumerable<Av1TimedPicture> DecodeNativeTimedFrames(Stream input, bool applyFilmGrain) =>
        TimedPictures(input, ReadFormat(input), true, applyFilmGrain);

    public static IEnumerable<Av1TimedPicture> DecodeNativeTimedFrames(Stream input, Av1VideoDecodeLimits limits, bool applyFilmGrain = true) =>
        TimedPictures(input, ReadFormat(input, limits), true, applyFilmGrain, limits);

    public static IEnumerable<Av1TimedPicture> DecodeScalableTimedFrames(Stream input, int operatingPoint = 0, bool applyFilmGrain = true) =>
        DecodeScalableTimedFrames(input, Av1VideoDecodeLimits.Default, operatingPoint, applyFilmGrain);

    public static IEnumerable<Av1TimedPicture> DecodeScalableTimedFrames(Stream input, Av1VideoDecodeLimits limits,
        int operatingPoint = 0, bool applyFilmGrain = true) =>
        ScalablePictures(input, ReadFormat(input, limits), operatingPoint, applyFilmGrain, limits);

    private static IEnumerable<Av1TimedPicture> ScalablePictures(Stream input, Av1IvfInfo info, int operatingPoint, bool applyFilmGrain,
        Av1VideoDecodeLimits limits)
    {
        var decoder = new Av1Decoder(limits, applyFilmGrain: applyFilmGrain);
        byte[] header = new byte[12], packet = [];
        for (int index = 0; info.PacketCount == 0 || index < info.PacketCount; index = checked(index + 1))
        {
            int headerLength = input.ReadAtLeast(header, header.Length, false);
            if (headerLength == 0 && info.PacketCount == 0) yield break;
            if (headerLength != header.Length) throw new InvalidDataException("Truncated IVF packet header.");
            int size = ReadInt32LittleEndian(header);
            long timestamp = ReadInt64LittleEndian(header.AsSpan(4));
            ReadPacket(input, size, ref packet);
            foreach (var picture in decoder.DecodeTemporalUnit(packet.AsSpan(0, size), operatingPoint))
                yield return new(picture, timestamp, info.TimeBaseNumerator, info.TimeBaseDenominator);
        }
    }

    private static IEnumerable<Av1TimedPicture> TimedPictures(Stream input, Av1IvfInfo info, bool preserveNativePrecision, bool applyFilmGrain = true,
        Av1VideoDecodeLimits? limits = null)
    {
        var decoder = new Av1Decoder(limits ?? Av1VideoDecodeLimits.Default, preserveNativePrecision, applyFilmGrain);
        byte[] header = new byte[12], packet = [];
        for (int index = 0; info.PacketCount == 0 || index < info.PacketCount; index = checked(index + 1))
        {
            int headerLength = input.ReadAtLeast(header, header.Length, false);
            if (headerLength == 0 && info.PacketCount == 0) yield break;
            if (headerLength != header.Length) throw new InvalidDataException("Truncated IVF packet header.");
            int size = ReadInt32LittleEndian(header);
            long timestamp = ReadInt64LittleEndian(header.AsSpan(4));
            byte[] picture = ReadPicture(input, decoder, info.Width, info.Height, size, ref packet, output: null);
            var native = decoder.DescribePicture(picture, index);
            yield return new(native, timestamp,
                info.TimeBaseNumerator, info.TimeBaseDenominator);
        }
    }

    private static IEnumerable<Av1Picture> Pictures(Stream input, Av1VideoInfo info, bool reuseOutput = false,
        Action<int, int, int, int, int, int, double>? reportCompoundSkip = null)
    {
        var decoder = new Av1Decoder();
        byte[] header = new byte[12];
        byte[]? output = null;
        byte[] packet = [];
        for (int i = 0; i < info.FrameCount; i++)
        {
            input.ReadExactly(header);
            int size = ReadInt32LittleEndian(header);
            if (ReadInt64LittleEndian(header.AsSpan(4)) != i) throw new InvalidDataException("Invalid fixed-rate IVF timestamp.");
            byte[] picture = ReadPicture(input, decoder, info.Width, info.Height, size, ref packet, output);
            if (reuseOutput) output = picture;
            reportCompoundSkip?.Invoke(i, decoder.CompoundSkipBlockCount, decoder.CompoundResidualBlockCount,
                decoder.CompoundTranslatedBlockCount, decoder.CompoundLocalBlockCount, decoder.SingleLocalBlockCount,
                decoder.LocalVectorBits);
            yield return decoder.DescribePicture(picture, i);
        }
    }

    private static byte[] ReadPicture(Stream input, Av1Decoder decoder, int width, int height, int size, ref byte[] packet, byte[]? output)
    {
        ReadPacket(input, size, ref packet);
        byte[] picture = decoder.DecodeFrame(packet.AsSpan(0, size), output);
        if (decoder.Width != width || decoder.Height != height) throw new InvalidDataException("Video dimensions differ from the IVF header.");
        return picture;
    }

    private static void ReadPacket(Stream input, int size, ref byte[] packet)
    {
        if (size is <= 0 or > Av1Syntax.MaximumPacket) throw new InvalidDataException("Invalid IVF packet size.");
        if (packet.Length < size) packet = new byte[size];
        input.ReadExactly(packet.AsSpan(0, size));
    }
}
