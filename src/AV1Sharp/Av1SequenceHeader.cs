namespace AV1Sharp;

internal readonly record struct Av1ColorConfiguration(int BitDepth, bool Monochrome, int Primaries, int Transfer,
    int Matrix, bool FullRange, bool SubsamplingX, bool SubsamplingY, int ChromaSamplePosition, bool SeparateUvDeltaQ)
{
    internal int Profile => BitDepth == 12 || (!Monochrome && SubsamplingX && !SubsamplingY) ? 2 :
        Monochrome || SubsamplingX ? 0 : 1;
    internal static Av1ColorConfiguration Alpha(int bitDepth) => new(bitDepth, true, 2, 2, 2, true, true, true, 0, false);
}

internal readonly record struct Av1Timing(uint UnitsPerDisplayTick, uint TimeScale, uint? TicksPerPictureMinusOne);

internal readonly record struct Av1DecoderModel(int BufferDelayBits, uint UnitsPerDecodingTick,
    int BufferRemovalTimeBits, int FramePresentationTimeBits);

internal readonly record struct Av1OperatingPoint(int Idc, int Level, bool HighTier, uint? DecoderBufferDelay,
    uint? EncoderBufferDelay, bool LowDelay, int? InitialDisplayDelay);

internal sealed class Av1SequenceHeader
{
    internal int Profile { get; private init; }
    internal bool StillPicture { get; private init; }
    internal bool ReducedStillPictureHeader { get; private init; }
    internal Av1Timing? Timing { get; private set; }
    internal Av1DecoderModel? DecoderModel { get; private set; }
    internal Av1OperatingPoint[] OperatingPoints { get; private set; } = [];
    internal int WidthBits { get; private set; }
    internal int HeightBits { get; private set; }
    internal int MaxWidth { get; private set; }
    internal int MaxHeight { get; private set; }
    internal int FrameIdBits { get; private set; }
    internal int DeltaFrameIdBits { get; private set; }
    internal bool Use128PixelSuperblocks { get; private set; }
    internal bool EnableFilterIntra { get; private set; }
    internal bool EnableIntraEdgeFilter { get; private set; }
    internal bool EnableInterIntraCompound { get; private set; }
    internal bool EnableMaskedCompound { get; private set; }
    internal bool EnableWarpedMotion { get; private set; }
    internal bool EnableDualFilter { get; private set; }
    internal bool EnableJointCompound { get; private set; }
    internal bool EnableReferenceMotionVectors { get; private set; }
    internal int ScreenContentTools { get; private set; } = 2;
    internal int ForceIntegerMotion { get; private set; } = 2;
    internal int OrderHintBits { get; private set; }
    internal bool EnableSuperResolution { get; private set; }
    internal bool EnableCdef { get; private set; }
    internal bool EnableRestoration { get; private set; }
    internal Av1ColorConfiguration Color { get; private set; }
    internal bool FilmGrainParametersPresent { get; private set; }

    internal void ReadPresentationTime(ref AvifDecoder.Bits bits)
    {
        if (DecoderModel is { } model && Timing?.TicksPerPictureMinusOne is null)
            bits.Take(model.FramePresentationTimeBits);
    }

    internal void ReadBufferRemovalTimes(ref AvifDecoder.Bits bits, int temporalId, int spatialId)
    {
        if (DecoderModel is not { } model || !bits.Flag()) return;
        foreach (var point in OperatingPoints)
        {
            bool inLayer = (point.Idc & (1 << temporalId)) != 0 && (point.Idc & (1 << (spatialId + 8))) != 0;
            if (point.DecoderBufferDelay.HasValue && (point.Idc == 0 || inLayer))
                bits.Take(model.BufferRemovalTimeBits);
        }
    }

    internal static Av1SequenceHeader Read(ReadOnlySpan<byte> payload)
    {
        var bits = new AvifDecoder.Bits(payload);
        var sequence = new Av1SequenceHeader
        {
            Profile = bits.Take(3),
            StillPicture = bits.Flag(),
            ReducedStillPictureHeader = bits.Flag()
        };
        AvifDecoder.Require(sequence.Profile <= 2 && (!sequence.ReducedStillPictureHeader || sequence.StillPicture));
        sequence.ReadOperatingPoints(ref bits);
        sequence.WidthBits = bits.Take(4) + 1;
        sequence.HeightBits = bits.Take(4) + 1;
        sequence.MaxWidth = bits.Take(sequence.WidthBits) + 1;
        sequence.MaxHeight = bits.Take(sequence.HeightBits) + 1;
        if (!sequence.ReducedStillPictureHeader && bits.Flag())
        {
            sequence.DeltaFrameIdBits = bits.Take(4) + 2;
            sequence.FrameIdBits = sequence.DeltaFrameIdBits + bits.Take(3) + 1;
            AvifDecoder.Require(sequence.FrameIdBits <= 16);
        }
        sequence.Use128PixelSuperblocks = bits.Flag();
        sequence.EnableFilterIntra = bits.Flag();
        sequence.EnableIntraEdgeFilter = bits.Flag();
        if (!sequence.ReducedStillPictureHeader) sequence.ReadInterFeatures(ref bits);
        sequence.EnableSuperResolution = bits.Flag();
        sequence.EnableCdef = bits.Flag();
        sequence.EnableRestoration = bits.Flag();
        sequence.Color = ReadColor(ref bits, sequence.Profile);
        sequence.FilmGrainParametersPresent = bits.Flag();
        bits.ExpectTrailingBits();
        return sequence;
    }

    private void ReadOperatingPoints(ref AvifDecoder.Bits bits)
    {
        if (ReducedStillPictureHeader)
        {
            OperatingPoints = [new(0, bits.Take(5), false, null, null, false, null)];
            return;
        }
        if (bits.Flag())
        {
            uint ticks = bits.Unsigned(32), scale = bits.Unsigned(32);
            AvifDecoder.Require(ticks != 0 && scale != 0);
            Timing = new(ticks, scale, bits.Flag() ? bits.Uvlc() : null);
            if (bits.Flag())
                DecoderModel = new(bits.Take(5) + 1, bits.Unsigned(32), bits.Take(5) + 1, bits.Take(5) + 1);
        }
        bool displayDelayPresent = bits.Flag();
        OperatingPoints = new Av1OperatingPoint[bits.Take(5) + 1];
        for (int i = 0; i < OperatingPoints.Length; i++)
        {
            int idc = bits.Take(12), level = bits.Take(5);
            bool highTier = level > 7 && bits.Flag();
            uint? decoderDelay = null, encoderDelay = null;
            bool lowDelay = false;
            if (DecoderModel is { } model && bits.Flag())
            {
                decoderDelay = bits.Unsigned(model.BufferDelayBits);
                encoderDelay = bits.Unsigned(model.BufferDelayBits);
                lowDelay = bits.Flag();
            }
            int? displayDelay = displayDelayPresent && bits.Flag() ? bits.Take(4) + 1 : null;
            OperatingPoints[i] = new(idc, level, highTier, decoderDelay, encoderDelay, lowDelay, displayDelay);
        }
    }

    private void ReadInterFeatures(ref AvifDecoder.Bits bits)
    {
        EnableInterIntraCompound = bits.Flag();
        EnableMaskedCompound = bits.Flag();
        EnableWarpedMotion = bits.Flag();
        EnableDualFilter = bits.Flag();
        bool orderHints = bits.Flag();
        if (orderHints)
        {
            EnableJointCompound = bits.Flag();
            EnableReferenceMotionVectors = bits.Flag();
        }
        ScreenContentTools = bits.Flag() ? 2 : bits.Take(1);
        if (ScreenContentTools != 0) ForceIntegerMotion = bits.Flag() ? 2 : bits.Take(1);
        if (orderHints) OrderHintBits = bits.Take(3) + 1;
    }

    private static Av1ColorConfiguration ReadColor(ref AvifDecoder.Bits bits, int profile)
    {
        bool highBitDepth = bits.Flag();
        int depth = !highBitDepth ? 8 : profile == 2 && bits.Flag() ? 12 : 10;
        bool monochrome = profile != 1 && bits.Flag();
        int primaries = 2, transfer = 2, matrix = 2;
        if (bits.Flag())
        {
            primaries = bits.Take(8);
            transfer = bits.Take(8);
            matrix = bits.Take(8);
        }
        if (monochrome) return new(depth, true, primaries, transfer, matrix, bits.Flag(), true, true, 0, false);
        if (primaries == 1 && transfer == 13 && matrix == 0)
            return new(depth, false, primaries, transfer, matrix, true, false, false, 0, bits.Flag());

        bool fullRange = bits.Flag();
        bool subX = profile == 0 || (profile == 2 && (depth != 12 || bits.Flag()));
        bool subY = profile == 0 || (profile == 2 && depth == 12 && subX && bits.Flag());
        int position = subX && subY ? bits.Take(2) : 0;
        AvifDecoder.Require(position != 3);
        return new(depth, false, primaries, transfer, matrix, fullRange, subX, subY, position, bits.Flag());
    }
}
