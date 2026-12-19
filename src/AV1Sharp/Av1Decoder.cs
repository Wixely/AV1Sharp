namespace AV1Sharp;

public readonly record struct Av1VideoDecodeLimits(int MaximumWidth, int MaximumHeight)
{
    internal static readonly Av1VideoDecodeLimits Default = new(1920, 1080);
    internal const int MaximumSupportedWidth = 16384, MaximumSupportedHeight = 8704, MaximumSupportedPixels = 35_651_584;
    public int MaximumDecodedPixels { get; init; } = 4096 * 2304;

    internal bool Contains(int width, int height) => width > 0 && width <= MaximumWidth && height > 0 &&
        height <= MaximumHeight && (long)width * height <= MaximumDecodedPixels;

    internal void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(MaximumWidth, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(MaximumWidth, MaximumSupportedWidth);
        ArgumentOutOfRangeException.ThrowIfLessThan(MaximumHeight, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(MaximumHeight, MaximumSupportedHeight);
        ArgumentOutOfRangeException.ThrowIfLessThan(MaximumDecodedPixels, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(MaximumDecodedPixels, MaximumSupportedPixels);
    }
}

public sealed class Av1Decoder
{
    private readonly bool preserveNativePrecision;
    private readonly bool layered;
    private readonly bool applyFilmGrain;
    private readonly Av1VideoDecodeLimits limits;
    private int? selectedOperatingPoint;
    private int displayedPictures;
    private readonly byte[]?[] references = new byte[Av1Syntax.ReferenceSlots][];
    private int hiddenSlots;
    private int showableSlots;
    private readonly byte[] orderHints = new byte[8];
    private readonly int[] frameIds = new int[Av1Syntax.ReferenceSlots];
    private readonly Av1ReferenceSize[] referenceSizes = new Av1ReferenceSize[Av1Syntax.ReferenceSlots];
    private readonly Av1FrameCdfs?[] referenceCdfs = new Av1FrameCdfs[Av1Syntax.ReferenceSlots];
    private readonly Av1DeblockDeltas?[] referenceDeltas = new Av1DeblockDeltas[Av1Syntax.ReferenceSlots];
    private readonly Av1Segmentation?[] referenceSegments = new Av1Segmentation[Av1Syntax.ReferenceSlots];
    private readonly Av1MotionField?[] referenceMotion = new Av1MotionField[Av1Syntax.ReferenceSlots];
    private readonly Av1FilmGrain?[] referenceGrain = new Av1FilmGrain[Av1Syntax.ReferenceSlots];
    private readonly Av1GlobalMotion[]?[] referenceGlobalMotion = new Av1GlobalMotion[Av1Syntax.ReferenceSlots][];
    private readonly byte[,]?[] referenceSegmentMaps = new byte[Av1Syntax.ReferenceSlots][,];
    private int keyReferenceSlots;
    private VideoFrameEntropy? previousVideoEntropy;
    private bool orderedSequence;
    private bool cdefSequence;
    private bool warpedSequence;
    private bool canDecodeInter;
    private bool extendedSlots;
    private Av1SequenceHeader? sequenceHeader;
    private Av1SequenceHeader? pendingSequence;
    private VideoDecodeBuffers? decodeBuffers;
    public int Width { get; private set; }
    public int Height { get; private set; }
    public int RenderWidth { get; private set; }
    public int RenderHeight { get; private set; }
    public Av1ColorInfo ColorInfo
    {
        get
        {
            if (sequenceHeader is not { Color: var color }) return new(2, 2, 2, false, 0);
            return new(color.Primaries, color.Transfer, color.Matrix, color.FullRange, color.ChromaSamplePosition);
        }
    }
    public int BitDepth => sequenceHeader?.Color.BitDepth ?? 8;
    public bool Monochrome => sequenceHeader?.Color.Monochrome ?? false;
    public bool SubsamplingX => sequenceHeader?.Color.SubsamplingX ?? true;
    public bool SubsamplingY => sequenceHeader?.Color.SubsamplingY ?? true;
    internal Av1ColorConfiguration Color => sequenceHeader!.Color;
    internal Av1SequenceHeader Sequence => sequenceHeader!;
    public bool IsKeyFrame { get; private set; }
    internal int CompoundSkipBlockCount { get; private set; }
    internal int CompoundResidualBlockCount { get; private set; }
    internal int CompoundTranslatedBlockCount { get; private set; }
    internal int CompoundLocalBlockCount { get; private set; }
    internal int SingleLocalBlockCount { get; private set; }
    internal double LocalVectorBits { get; private set; }

    public Av1Decoder() : this(false) { }

    public Av1Decoder(bool preserveNativePrecision) : this(preserveNativePrecision, applyFilmGrain: true) { }

    public Av1Decoder(bool preserveNativePrecision, bool applyFilmGrain) : this(preserveNativePrecision, applyFilmGrain, layered: false) { }

    public Av1Decoder(Av1VideoDecodeLimits limits, bool preserveNativePrecision = true, bool applyFilmGrain = true)
        : this(preserveNativePrecision, applyFilmGrain, layered: false, limits) { }

    internal Av1Decoder(bool preserveNativePrecision, bool applyFilmGrain, bool layered, Av1VideoDecodeLimits? limits = null)
    {
        this.preserveNativePrecision = preserveNativePrecision;
        this.applyFilmGrain = applyFilmGrain;
        this.layered = layered;
        this.limits = limits ?? Av1VideoDecodeLimits.Default;
        this.limits.Validate();
    }

    public byte[] DecodeFrame(ReadOnlySpan<byte> packet) => DecodeFrame(packet, null);

    public byte[] DecodeAnnexBTemporalUnit(ReadOnlySpan<byte> input)
        => DecodeFrame(NormalizeAnnexB(input, out _));

    public IReadOnlyList<Av1Picture> DecodeAnnexBPictures(ReadOnlySpan<byte> input, int operatingPoint = 0)
    {
        byte[] normalized = NormalizeAnnexB(input, out var boundaries);
        if (boundaries is null) return DecodeTemporalUnit(normalized, operatingPoint);
        var decoder = new Av1Decoder(preserveNativePrecision, applyFilmGrain, layered, limits);
        CopyDecodeStateTo(decoder);
        var pictures = new List<Av1Picture>();
        boundaries.Add(normalized.Length);
        int start = 0;
        long bytes = 0;
        foreach (int end in boundaries)
        {
            foreach (var picture in decoder.DecodeTemporalUnit(normalized.AsSpan(start, end - start), operatingPoint))
            {
                bytes += picture.Pixels.Length;
                AvifDecoder.Require(pictures.Count < 32 && bytes <= limits.MaximumDecodedPixels * 24L);
                pictures.Add(picture);
            }
            start = end;
        }
        decoder.CopyDecodeStateTo(this);
        return pictures;
    }

    public IReadOnlyList<Av1Picture> DecodeTemporalUnit(ReadOnlySpan<byte> packet, int operatingPoint = 0)
    {
        if ((uint)operatingPoint > 31) throw new ArgumentOutOfRangeException(nameof(operatingPoint));
        if (selectedOperatingPoint is { } current && current != operatingPoint)
            throw new InvalidOperationException("Keep the operating point fixed for the lifetime of a decoder.");
        AvifDecoder.Require(packet.Length is > 0 and <= Av1Syntax.MaximumPacket);
        var units = packet;
        var sequence = pendingSequence ?? sequenceHeader;
        var frames = new List<(int Start, int End, int TemporalId, int SpatialId, bool HasExtension)>();
        bool sequenceInUnit = false;
        while (!units.IsEmpty)
        {
            int position = packet.Length - units.Length;
            var obu = Av1Obu.Read(ref units);
            if (obu.Type == Av1ObuType.SequenceHeader)
            {
                AvifDecoder.Require(frames.Count == 0);
                sequence = Av1SequenceHeader.Read(obu.Payload);
                sequenceInUnit = true;
            }
            if (obu.Type == Av1ObuType.TemporalDelimiter) AvifDecoder.Require(frames.Count == 0 && !sequenceInUnit);
            if (obu.Type is not (Av1ObuType.Frame or Av1ObuType.FrameHeader)) continue;
            AvifDecoder.Require(frames.Count < 32);
            if (frames.Count > 0)
            {
                var previous = frames[^1];
                frames[^1] = previous with { End = position };
            }
            frames.Add((position, packet.Length, obu.TemporalId, obu.SpatialId, obu.HasExtension));
        }
        if (frames.Count == 0)
        {
            AvifDecoder.Require(!sequenceInUnit);
            SkipLeadingUnits(ref packet);
            AvifDecoder.Require(packet.IsEmpty);
            return [];
        }
        AvifDecoder.Require(sequence is not null && operatingPoint < sequence.OperatingPoints.Length);
        int idc = sequence!.OperatingPoints[operatingPoint].Idc;
        var output = new List<Av1Picture>(4);
        var decoder = this;
        if (frames.Count > 1)
        {
            decoder = new(preserveNativePrecision, applyFilmGrain, layered, limits);
            CopyDecodeStateTo(decoder);
        }
        var announced = sequenceInUnit ? sequence : pendingSequence;
        foreach (var frame in frames)
        {
            bool selected = idc == 0 || !frame.HasExtension ||
                ((idc & (1 << frame.TemporalId)) != 0 && (idc & (1 << (8 + frame.SpatialId))) != 0);
            if (!selected) continue;
            byte[]? pixels = decoder.DecodePacket(packet[frame.Start..frame.End], output: null, general: true,
                allowHiddenOnly: true, announcedSequence: announced);
            announced = null;
            if (pixels is null) continue;
            AvifDecoder.Require(output.Count < 4);
            output.Add(decoder.DescribePicture(pixels, checked(decoder.displayedPictures++), frame.TemporalId, frame.SpatialId));
        }
        decoder.pendingSequence = announced;
        decoder.selectedOperatingPoint = operatingPoint;
        if (decoder != this) decoder.CopyDecodeStateTo(this);
        return output;
    }

    internal Av1Picture DescribePicture(byte[] pixels, int index, int temporalId = 0, int spatialId = 0) =>
        new(Width, Height, index, IsKeyFrame, pixels)
        {
            RenderWidth = RenderWidth, RenderHeight = RenderHeight, ColorInfo = ColorInfo,
            Profile = Sequence.Profile, BitDepth = BitDepth, Monochrome = Monochrome, SubsamplingX = SubsamplingX, SubsamplingY = SubsamplingY,
            TemporalId = temporalId, SpatialId = spatialId
        };

    private void CopyDecodeStateTo(Av1Decoder destination)
    {
        references.CopyTo(destination.references, 0);
        orderHints.CopyTo(destination.orderHints, 0);
        frameIds.CopyTo(destination.frameIds, 0);
        referenceSizes.CopyTo(destination.referenceSizes, 0);
        referenceCdfs.CopyTo(destination.referenceCdfs, 0);
        referenceDeltas.CopyTo(destination.referenceDeltas, 0);
        referenceSegments.CopyTo(destination.referenceSegments, 0);
        referenceMotion.CopyTo(destination.referenceMotion, 0);
        referenceGrain.CopyTo(destination.referenceGrain, 0);
        referenceGlobalMotion.CopyTo(destination.referenceGlobalMotion, 0);
        referenceSegmentMaps.CopyTo(destination.referenceSegmentMaps, 0);
        destination.selectedOperatingPoint = selectedOperatingPoint;
        destination.displayedPictures = displayedPictures;
        destination.hiddenSlots = hiddenSlots;
        destination.showableSlots = showableSlots;
        destination.keyReferenceSlots = keyReferenceSlots;
        destination.previousVideoEntropy = previousVideoEntropy;
        destination.orderedSequence = orderedSequence;
        destination.cdefSequence = cdefSequence;
        destination.warpedSequence = warpedSequence;
        destination.canDecodeInter = canDecodeInter;
        destination.extendedSlots = extendedSlots;
        destination.sequenceHeader = sequenceHeader;
        destination.pendingSequence = pendingSequence;
        destination.decodeBuffers = decodeBuffers;
        destination.Width = Width;
        destination.Height = Height;
        destination.RenderWidth = RenderWidth;
        destination.RenderHeight = RenderHeight;
        destination.IsKeyFrame = IsKeyFrame;
        destination.CompoundSkipBlockCount = CompoundSkipBlockCount;
        destination.CompoundResidualBlockCount = CompoundResidualBlockCount;
        destination.CompoundTranslatedBlockCount = CompoundTranslatedBlockCount;
        destination.CompoundLocalBlockCount = CompoundLocalBlockCount;
        destination.SingleLocalBlockCount = SingleLocalBlockCount;
        destination.LocalVectorBits = LocalVectorBits;
    }

    private static byte[] NormalizeAnnexB(ReadOnlySpan<byte> input, out List<int>? boundaries)
    {
        AvifDecoder.Require(input.Length <= Av1Syntax.MaximumPacket);
        var frames = Av1Obu.ReadAnnexBUnit(ref input);
        AvifDecoder.Require(input.IsEmpty);
        boundaries = null;
        using var normalized = new MemoryStream();
        while (!frames.IsEmpty)
        {
            var units = Av1Obu.ReadAnnexBUnit(ref frames);
            while (!units.IsEmpty)
            {
                var data = Av1Obu.ReadAnnexBUnit(ref units);
                var obu = Av1Obu.Read(ref data, lengthDelimited: true);
                if (obu.Type == Av1ObuType.TemporalDelimiter && normalized.Length != 0)
                {
                    boundaries ??= [];
                    AvifDecoder.Require(boundaries.Count < 31);
                    boundaries.Add((int)normalized.Length);
                }
                obu.WriteLowOverhead(normalized);
            }
        }
        return normalized.ToArray();
    }

    internal byte[] DecodeFrame(ReadOnlySpan<byte> packet, byte[]? output) =>
        DecodePacket(packet, output, layered, allowHiddenOnly: false)!;

    private byte[]? DecodePacket(ReadOnlySpan<byte> packet, byte[]? output, bool general, bool allowHiddenOnly,
        Av1SequenceHeader? announcedSequence = null)
    {
        AvifDecoder.Require(packet.Length is > 0 and <= Av1Syntax.MaximumPacket);
        SkipLeadingUnits(ref packet);
        var firstUnits = packet;
        var first = Av1Obu.Read(ref firstUnits);
        if (first.Type == Av1ObuType.SequenceHeader)
        {
            AvifDecoder.Require(general || first.SpatialId == 0 && first.TemporalId == 0);
            announcedSequence = Av1SequenceHeader.Read(first.Payload);
            SkipLeadingUnits(ref firstUnits);
            first = Av1Obu.Read(ref firstUnits);
        }
        if (announcedSequence is { } sequence)
        {
            if (general && !sequence.StillPicture && !first.Payload.IsEmpty && (first.Payload[0] >> 4) != 1)
            {
                var native = sequence.Color;
                bool compatible = native is { BitDepth: 8, Monochrome: false, SubsamplingX: true, SubsamplingY: true };
                AvifDecoder.Require((compatible || preserveNativePrecision) && !sequence.StillPicture && !sequence.ReducedStillPictureHeader);
                AvifDecoder.Require((first.Payload[0] >> 4) == 0 || sequenceHeader is not null);
                return DecodeExternalInter(first, firstUnits, output, general, allowHiddenOnly, sequence);
            }
            return DecodeKey(first, firstUnits, sequence, output, general);
        }
        if (sequenceHeader is not null && (first.Type is Av1ObuType.Frame or Av1ObuType.FrameHeader) &&
            !first.Payload.IsEmpty && (first.Payload[0] >> 4) == 1)
            return DecodeKey(first, firstUnits, sequenceHeader, output, general);

        if (references[0] is null && keyReferenceSlots == 0) throw new InvalidDataException("A video sequence must begin with a keyframe.");
        return canDecodeInter && !general ? DecodeInter(first, firstUnits, output) :
            DecodeExternalInter(first, firstUnits, output, general, allowHiddenOnly);
    }

    private static void SkipLeadingUnits(ref ReadOnlySpan<byte> packet, bool allowDelimiter = true)
    {
        while (!packet.IsEmpty)
        {
            var type = Av1Obu.TypeOf(packet[0]);
            if (Av1Obu.IsAncillary(type) || (allowDelimiter && type == Av1ObuType.TemporalDelimiter))
                Av1Obu.Read(ref packet);
            else break;
        }
    }

    private byte[] DecodeKey(Av1Obu frame, ReadOnlySpan<byte> units, Av1SequenceHeader sequence, byte[]? output, bool general)
    {
        var color = sequence.Color;
        bool legacyFormat = color is { BitDepth: 8, Monochrome: false, SubsamplingX: true, SubsamplingY: true };
        AvifDecoder.Require((legacyFormat || preserveNativePrecision) &&
            (general || !sequence.StillPicture && sequence.OperatingPoints.Length == 1 && sequence.OperatingPoints[0].Idc == 0));
        AvifDecoder.Require(frame.Type is Av1ObuType.Frame or Av1ObuType.FrameHeader && (general || frame.TemporalId == 0 && frame.SpatialId == 0));
        bool standalone = frame.Type == Av1ObuType.FrameHeader;
        var tile = Av1IntraHeader.Read(frame.Payload, sequence, out var intra, frame.TemporalId, frame.SpatialId, standalone,
            limits: limits);
        int width = intra.UpscaledWidth, height = intra.Height;
        int length = Av1IntraPicture.SampleCount(width, height, color.SubsamplingX ? 2 : 1, color.Monochrome,
            color.SubsamplingY ? 2 : 1) * (color.BitDepth > 8 ? 2 : 1);
        byte[] picture = output?.Length == length ? output : new byte[length];
        bool aligned = intra.Width == width && Av1Syntax.ValidSize(width, height) && intra.Tiles.Count == 1;
        bool legacyInter = !general && legacyFormat && aligned && sequence.DecoderModel is null && sequence.FrameIdBits == 0 && !sequence.Use128PixelSuperblocks &&
            !sequence.EnableFilterIntra && !sequence.EnableIntraEdgeFilter && !sequence.EnableInterIntraCompound &&
            !sequence.EnableMaskedCompound && !sequence.EnableDualFilter && !sequence.EnableJointCompound &&
            !sequence.EnableReferenceMotionVectors && sequence.ScreenContentTools == 0 && !sequence.EnableSuperResolution &&
            !sequence.EnableRestoration && !sequence.FilmGrainParametersPresent && sequence.OrderHintBits is 0 or 8 &&
            (sequence.OrderHintBits == 0 || (!sequence.EnableWarpedMotion && !sequence.EnableCdef)) && !color.SeparateUvDeltaQ;
        var cdfs = legacyInter ? null : new Av1FrameCdfs(CoefficientWriter.QuantizerContext(intra.Quantizer));
        var saveCdfs = intra.DisableFrameEndCdfUpdate ? null : cdfs;
        var savedSegments = SegmentMap(intra);
        var buffers = aligned ? GetDecodeBuffers(width, height) : null;
        if (standalone) Av1IntraPicture.DecodeGroups(units, intra, color.SubsamplingX, picture, buffers, saveCdfs, frame.TemporalId, frame.SpatialId,
            savedSegments, frame.Payload);
        else
        {
            SkipLeadingUnits(ref units, allowDelimiter: false);
            AvifDecoder.Require(units.IsEmpty);
            Av1IntraPicture.Decode(tile, intra, color.SubsamplingX, picture, buffers, saveCdfs, savedSegments);
        }

        byte[] stored = !general && references[0]?.Length == length ? references[0]! : new byte[length];
        picture.CopyTo(stored, 0);
        Array.Fill(references, stored);
        hiddenSlots = showableSlots = 0;
        previousVideoEntropy = null;
        keyReferenceSlots = 0;
        orderHints.AsSpan().Fill((byte)intra.OrderHint);
        Array.Fill(frameIds, intra.FrameId);
        Array.Fill(referenceSizes, intra.ReferenceSize);
        Array.Fill(referenceCdfs, cdfs);
        Array.Fill(referenceDeltas, intra.Deblocking.Deltas);
        Array.Fill(referenceSegments, intra.Segmentation);
        Array.Clear(referenceMotion);
        Array.Fill(referenceGrain, intra.FilmGrain);
        Array.Clear(referenceGlobalMotion);
        Array.Fill(referenceSegmentMaps, savedSegments);
        extendedSlots = false;
        orderedSequence = sequence.OrderHintBits == 8;
        cdefSequence = sequence.EnableCdef;
        warpedSequence = sequence.EnableWarpedMotion;
        canDecodeInter = legacyInter;
        sequenceHeader = sequence;
        Width = width;
        Height = height;
        RenderWidth = intra.RenderWidth;
        RenderHeight = intra.RenderHeight;
        IsKeyFrame = true;
        SetCounts(default);
        if (applyFilmGrain) intra.FilmGrain?.Apply(picture, width, height, color);
        return picture;
    }

    private byte[] DecodeInter(Av1Obu first, ReadOnlySpan<byte> packet, byte[]? output)
    {
        int width = Width, height = Height;
        AvifDecoder.Require(first.TemporalId == 0 && first.SpatialId == 0);
        if (first.Type == Av1ObuType.FrameHeader)
        {
            int slot = Av1Syntax.ParseShowExisting(first.Payload);
            SkipLeadingUnits(ref packet, allowDelimiter: false);
            AvifDecoder.Require(packet.IsEmpty && (showableSlots & (1 << slot)) != 0);
            return DisplayStoredInter(slot, output);
        }

        AvifDecoder.Require(first.Type == Av1ObuType.Frame);
        scoped ReadOnlySpan<byte> frame = first.Payload;
        int length = width * height * 3 / 2;
        var stored = references;
        int pendingHidden = hiddenSlots;
        int pendingShowable = showableSlots;
        bool useExtendedSlots = extendedSlots;
        Span<byte> hints = orderedSequence ? stackalloc byte[8] : [];
        if (orderedSequence) orderHints.CopyTo(hints);
        if (IsHidden(frame))
        {
            stored = (byte[]?[])references.Clone();
            do
            {
                AvifDecoder.Require(System.Numerics.BitOperations.PopCount((uint)pendingHidden) < Av1Syntax.ReferenceSlots - 1 &&
                    !packet.IsEmpty);
                var hiddenTile = Av1Syntax.Parse(frame, width, height, false, out var hiddenHeader,
                    hints, hidden: true, hasHiddenReference: pendingHidden != 0, enableCdef: cdefSequence, enableWarp: warpedSequence);
                int slot = hiddenHeader.RefreshSlot;
                useExtendedSlots |= slot >= 2;
                int slotBit = 1 << slot;
                AvifDecoder.Require((pendingHidden & slotBit) == 0 && slot != hiddenHeader.PreviousSlot && slot != hiddenHeader.AlternateSlot);
                var hiddenPicture = new byte[length];
                DecodeTile(hiddenTile, width, height, hiddenHeader, stored, hiddenPicture);
                stored[slot] = hiddenPicture;
                pendingHidden |= slotBit;
                pendingShowable |= slotBit;
                if (orderedSequence) hints[slot] = hiddenHeader.OrderHint;
                SkipLeadingUnits(ref packet, allowDelimiter: false);
                var next = Av1Obu.Read(ref packet);
                AvifDecoder.Require(next.TemporalId == 0 && next.SpatialId == 0);
                if (next.Type == Av1ObuType.FrameHeader)
                {
                    int displaySlot = Av1Syntax.ParseShowExisting(next.Payload);
                    SkipLeadingUnits(ref packet, allowDelimiter: false);
                    AvifDecoder.Require(packet.IsEmpty && (pendingShowable & (1 << displaySlot)) != 0);
                    stored.CopyTo(references, 0);
                    hiddenSlots = pendingHidden;
                    showableSlots = pendingShowable;
                    extendedSlots = useExtendedSlots;
                    if (orderedSequence) hints.CopyTo(orderHints);
                    return DisplayStoredInter(displaySlot, output);
                }
                AvifDecoder.Require(next.Type == Av1ObuType.Frame);
                frame = next.Payload;
            }
            while (IsHidden(frame));
        }

        SkipLeadingUnits(ref packet, allowDelimiter: false);
        AvifDecoder.Require(packet.IsEmpty);
        var tile = Av1Syntax.Parse(frame, width, height, false, out var header, hints,
            hasHiddenReference: pendingHidden != 0, enableCdef: cdefSequence, enableWarp: warpedSequence,
            allowExtendedSlots: useExtendedSlots, previousEntropy: previousVideoEntropy);
        int refresh = header.RefreshSlot;
        AvifDecoder.Require(refresh < 0 || (pendingHidden & (1 << refresh)) == 0);
        byte[] picture = output?.Length == length ? output : new byte[length];
        var initialEntropy = header.LoadEntropy ? previousVideoEntropy : null;
        var savedEntropy = header.SaveEntropy ? new VideoFrameEntropy(header.Q, initialEntropy) : null;
        var counts = DecodeTile(tile, width, height, header, stored, picture, initialEntropy, savedEntropy);

        // Commit slot changes only after the complete temporal unit has decoded.
        if (stored != references) stored.CopyTo(references, 0);
        if (refresh >= 0)
        {
            byte[]? destination = references[refresh];
            bool shared = false;
            if (destination is not null)
                for (int slot = 0; slot < references.Length; slot++)
                    shared |= slot != refresh && destination == references[slot];
            if (destination?.Length != length || shared)
                destination = new byte[length];
            picture.CopyTo(destination, 0);
            references[refresh] = destination;
            pendingShowable |= 1 << refresh;
        }
        showableSlots = pendingShowable;
        previousVideoEntropy = savedEntropy;
        hiddenSlots = pendingHidden;
        extendedSlots = useExtendedSlots;
        if (orderedSequence)
        {
            if (refresh >= 0) hints[refresh] = header.OrderHint;
            hints.CopyTo(orderHints);
        }
        IsKeyFrame = false;
        RenderWidth = width;
        RenderHeight = height;
        SetCounts(counts);
        return picture;
    }

    private byte[] DisplayStoredInter(int slot, byte[]? output)
    {
        byte[] stored = references[slot]!;
        byte[] result = output?.Length == stored.Length ? output : new byte[stored.Length];
        stored.CopyTo(result, 0);
        hiddenSlots &= ~(1 << slot);
        IsKeyFrame = false;
        RenderWidth = Width;
        RenderHeight = Height;
        SetCounts(default);
        return result;
    }

    private byte[]? DecodeExternalInter(scoped Av1Obu frame, ReadOnlySpan<byte> units, byte[]? output, bool general, bool allowHiddenOnly,
        Av1SequenceHeader? incomingSequence = null)
    {
        SkipLeadingUnits(ref units, allowDelimiter: false);
        var sequence = incomingSequence ?? sequenceHeader!;
        var color = sequence.Color;
        bool staged = !units.IsEmpty || incomingSequence is not null;
        var pictures = staged ? (byte[]?[])references.Clone() : references;
        var ids = staged ? (int[])frameIds.Clone() : frameIds;
        var sizes = staged ? referenceSizes.ToArray() : referenceSizes;
        var hints = staged ? (byte[])orderHints.Clone() : orderHints;
        var savedCdfs = staged ? (Av1FrameCdfs?[])referenceCdfs.Clone() : referenceCdfs;
        var deltas = staged ? (Av1DeblockDeltas?[])referenceDeltas.Clone() : referenceDeltas;
        var segments = staged ? referenceSegments.ToArray() : referenceSegments;
        var motionFields = staged ? referenceMotion.ToArray() : referenceMotion;
        var grain = staged ? referenceGrain.ToArray() : referenceGrain;
        var globalMotion = staged ? referenceGlobalMotion.ToArray() : referenceGlobalMotion;
        var segmentMaps = staged ? referenceSegmentMaps.ToArray() : referenceSegmentMaps;
        int showable = showableSlots, keySlots = keyReferenceSlots;
        int width = Width, height = Height;
        int renderWidth = RenderWidth, renderHeight = RenderHeight;
        byte[]? picture = null;
        bool displayedKey = false;
        Av1FilmGrain? displayGrain = null;
        for (int count = 0; picture is null; count++)
        {
            AvifDecoder.Require(count <= Av1Syntax.ReferenceSlots && (general || frame is { TemporalId: 0, SpatialId: 0 }));
            bool standalone = frame.Type == Av1ObuType.FrameHeader;
            AvifDecoder.Require((standalone || frame.Type == Av1ObuType.Frame) && !frame.Payload.IsEmpty);
            if (standalone && (frame.Payload[0] & 128) != 0)
            {
                var bits = new AvifDecoder.Bits(frame.Payload);
                bits.Expect(1, 1);
                int slot = bits.Take(3);
                sequence.ReadPresentationTime(ref bits);
                if (sequence.FrameIdBits != 0) bits.Expect(sequence.FrameIdBits, ids[slot]);
                bits.ExpectTrailingBits();
                AvifDecoder.Require(units.IsEmpty && (showable & (1 << slot)) != 0);
                byte[] repeated = pictures[slot]!;
                picture = output?.Length == repeated.Length ? output : new byte[repeated.Length];
                repeated.CopyTo(picture, 0);
                width = sizes[slot].Width;
                height = sizes[slot].Height;
                renderWidth = sizes[slot].RenderWidth;
                renderHeight = sizes[slot].RenderHeight;
                displayGrain = grain[slot];
                if ((keySlots & (1 << slot)) != 0)
                {
                    Array.Fill(pictures, repeated);
                    Array.Fill(ids, ids[slot]);
                    Array.Fill(sizes, sizes[slot]);
                    Array.Fill(hints, hints[slot]);
                    Array.Fill(savedCdfs, savedCdfs[slot]);
                    Array.Fill(deltas, deltas[slot]);
                    Array.Fill(segments, segments[slot]);
                    Array.Fill(motionFields, motionFields[slot]);
                    Array.Fill(grain, displayGrain);
                    Array.Fill(globalMotion, globalMotion[slot]);
                    Array.Fill(segmentMaps, segmentMaps[slot]);
                    keySlots = showable = 0;
                    displayedKey = true;
                }
                break;
            }
            int frameType = frame.Payload[0] >> 5;
            bool intraPicture = frameType is 0 or 2;
            var tile = intraPicture
                ? Av1ExternalInterHeader.ReadReferenceIntra(frame.Payload, sequence, out var header, frame.TemporalId, frame.SpatialId, standalone, limits)
                : Av1ExternalInterHeader.Read(frame.Payload, sequence, sizes, ids, hints, deltas, segments, grain, globalMotion,
                    out header, frame.TemporalId, frame.SpatialId, standalone, limits);
            int length = Av1IntraPicture.SampleCount(header.Coding.UpscaledWidth, header.Coding.Height, color.SubsamplingX ? 2 : 1,
                color.Monochrome, color.SubsamplingY ? 2 : 1) * (color.BitDepth > 8 ? 2 : 1);
            byte[] decoded = header.Shown && output?.Length == length ? output : new byte[length];
            int context = CoefficientWriter.QuantizerContext(header.Coding.Quantizer);
            var primary = header.PrimaryReferenceSlot < 0 ? null : savedCdfs[header.PrimaryReferenceSlot] ??
                throw new InvalidDataException("Missing AV1 primary reference CDFs.");
            var saveCdfs = header.RefreshFlags == 0 || header.DisableFrameEndCdfUpdate ? null : new Av1FrameCdfs(context, primary);
            var previousSegments = header.PrimaryReferenceSlot < 0 ? null : segmentMaps[header.PrimaryReferenceSlot];
            var savedSegments = SegmentMap(header.Coding);
            Av1MotionField? motion = null;
            if (!header.IntraPicture)
                motion = DecodeExternalTiles(tile, standalone, ref units, header, pictures, decoded, primary, saveCdfs,
                    motionFields, frame.TemporalId, frame.SpatialId, previousSegments, savedSegments, frame.Payload, color);
            else if (standalone)
                Av1IntraPicture.DecodeGroups(ref units, header.Coding, color.SubsamplingX, decoded, null, saveCdfs, frame.TemporalId, frame.SpatialId,
                    savedSegments, frame.Payload);
            else
                Av1IntraPicture.Decode(tile, header.Coding, color.SubsamplingX, decoded, saveCdfs: saveCdfs, savedSegments: savedSegments);
            SkipLeadingUnits(ref units, allowDelimiter: false);
            AvifDecoder.Require(header.Shown ? units.IsEmpty : !units.IsEmpty || allowHiddenOnly);
            if (header.RefreshFlags != 0)
            {
                byte[] stored = header.Shown ? decoded.ToArray() : decoded;
                var cdfs = saveCdfs ?? primary ?? new Av1FrameCdfs(context);
                if (savedSegments is not null && !header.Coding.UpdateSegmentMap)
                {
                    // Prediction uses a block's minimum segment, while the reference keeps the original map.
                    if (previousSegments is not null && previousSegments.GetLength(0) == savedSegments.GetLength(0) &&
                        previousSegments.GetLength(1) == savedSegments.GetLength(1))
                        savedSegments = previousSegments;
                    else
                        Array.Clear(savedSegments);
                }
                for (int i = 0; i < pictures.Length; i++)
                {
                    if ((header.RefreshFlags & (1 << i)) == 0) continue;
                    pictures[i] = stored;
                    ids[i] = header.FrameId;
                    sizes[i] = header.Coding.ReferenceSize;
                    hints[i] = (byte)header.OrderHint;
                    savedCdfs[i] = cdfs;
                    deltas[i] = header.Coding.Deblocking.Deltas;
                    segments[i] = header.Coding.Segmentation;
                    motionFields[i] = motion;
                    grain[i] = header.FilmGrain;
                    globalMotion[i] = header.GlobalMotion;
                    segmentMaps[i] = savedSegments;
                }
                showable = header.Showable ? showable | header.RefreshFlags : showable & ~header.RefreshFlags;
                keySlots = intraPicture && header.Coding.IsKey ? keySlots | header.RefreshFlags : keySlots & ~header.RefreshFlags;
            }
            if (header.Shown)
            {
                picture = decoded;
                width = header.Coding.UpscaledWidth;
                height = header.Coding.Height;
                renderWidth = header.Coding.RenderWidth;
                renderHeight = header.Coding.RenderHeight;
                displayGrain = header.FilmGrain;
            }
            else
            {
                if (units.IsEmpty) break;
                frame = Av1Obu.Read(ref units);
                SkipLeadingUnits(ref units, allowDelimiter: false);
            }
        }
        if (staged)
        {
            pictures.CopyTo(references, 0);
            ids.CopyTo(frameIds, 0);
            sizes.CopyTo(referenceSizes, 0);
            hints.CopyTo(orderHints, 0);
            savedCdfs.CopyTo(referenceCdfs, 0);
            deltas.CopyTo(referenceDeltas, 0);
            segments.CopyTo(referenceSegments, 0);
            motionFields.CopyTo(referenceMotion, 0);
            grain.CopyTo(referenceGrain, 0);
            globalMotion.CopyTo(referenceGlobalMotion, 0);
            segmentMaps.CopyTo(referenceSegmentMaps, 0);
        }
        showableSlots = showable;
        keyReferenceSlots = keySlots;
        if (incomingSequence is not null)
        {
            sequenceHeader = sequence;
            canDecodeInter = false;
        }
        Width = width;
        Height = height;
        RenderWidth = renderWidth;
        RenderHeight = renderHeight;
        IsKeyFrame = displayedKey;
        SetCounts(default);
        if (applyFilmGrain && picture is not null) displayGrain?.Apply(picture, width, height, color);
        return picture;
    }

    private static byte[,]? SegmentMap(Av1IntraHeader coding) => coding.SegmentDeltas.Length == 0 ? null :
        new byte[((coding.Height + 7) / 8) * 2, ((coding.Width + 7) / 8) * 2];

    private static Av1MotionField? DecodeExternalTiles(scoped ReadOnlySpan<byte> payload, bool standalone, ref ReadOnlySpan<byte> units,
        Av1ExternalInterHeader header, byte[]?[] pictures, byte[] output, Av1FrameCdfs? primary, Av1FrameCdfs? savedCdfs,
        Av1MotionField?[] referenceFields, int temporalId, int spatialId, byte[,]? previousSegments, byte[,]? savedSegments,
        scoped ReadOnlySpan<byte> frameHeader, Av1ColorConfiguration color)
    {
        var coding = header.Coding;
        var layout = coding.Tiles;
        int cols = (coding.Width + 7) / 8, rows = (coding.Height + 7) / 8;
        var estimated = header.UseReferenceMotion ? Av1MotionField.Estimate(header, referenceFields, cols, rows) : null;
        var stored = header.SaveReferenceMotion && header.RefreshFlags != 0 ? new Av1MotionField(cols, rows, header.ReferenceOrderHints[7]) : null;
        var reconstruction = layout.Count > 1 || coding.SuperResolutionDenominator != 8 ?
            new IntraFrameReconstruction(coding, color.SubsamplingX, inter: true) : null;
        int next = 0;
        if (!standalone) DecodeGroup(payload);
        else while (next < layout.Count)
        {
            var obu = Av1Obu.ReadTileGroup(ref units, temporalId, spatialId, frameHeader);
            DecodeGroup(obu.Payload);
        }
        AvifDecoder.Require(next == layout.Count);
        reconstruction?.Finish(output);
        return stored;

        void DecodeGroup(scoped ReadOnlySpan<byte> groupPayload)
        {
            var group = new Av1TileGroup(groupPayload, layout, next);
            while (group.MoveNext(out int index, out var tile))
            {
                var (x, y, width, height) = layout.Bounds(index);
                var codec = new ResidualTile(null, width, height, coding.DecoderOptions(color.SubsamplingX),
                    decodeVideo: true, chromaSubsamplingY: color.SubsamplingY);
                var tileCdfs = index == layout.ContextUpdateTile ? savedCdfs : null;
                codec.DecodeExternalInter(tile, header, pictures, output, primary, tileCdfs, estimated, stored, reconstruction, x, y,
                    previousSegments, savedSegments);
                next++;
            }
        }
    }

    private void SetCounts((int Skip, int Residual, int Translated, int Local, int Single, double VectorBits) counts)
    {
        CompoundSkipBlockCount = counts.Skip;
        CompoundResidualBlockCount = counts.Residual;
        CompoundTranslatedBlockCount = counts.Translated;
        CompoundLocalBlockCount = counts.Local;
        SingleLocalBlockCount = counts.Single;
        LocalVectorBits = counts.VectorBits;
    }

    private static bool IsHidden(ReadOnlySpan<byte> frame)
    {
        AvifDecoder.Require(!frame.IsEmpty);
        return (frame[0] >> 4) == 2;
    }

    private VideoDecodeBuffers GetDecodeBuffers(int width, int height)
    {
        if (decodeBuffers?.Fits(width, height) != true) decodeBuffers = new(width, height);
        else decodeBuffers.Clear();
        return decodeBuffers;
    }

    private (int Skip, int Residual, int Translated, int Local, int Single, double VectorBits) DecodeTile(
        ReadOnlySpan<byte> tile, int width, int height, Av1Syntax.FrameHeader header, byte[]?[] references, byte[] picture,
        VideoFrameEntropy? loadEntropy = null, VideoFrameEntropy? saveEntropy = null)
    {
        var options = new AvifEncoderOptions { Quantizer = header.Q, ChromaQuantizerDelta = header.ChromaDelta };
        var codec = new ResidualTile(null, width, height, options, decodeVideo: true, videoBuffers: GetDecodeBuffers(width, height))
        {
            GlobalWarp = header.GlobalWarp,
            HighPrecision = header.HighPrecision,
            LoadVideoEntropy = loadEntropy,
            SaveVideoEntropy = saveEntropy
        };
        if (header.Motions.Length == 0)
        {
            codec.DecodeVideoIntra(tile, picture, header.DeblockingStrength, header.CdefStrength);
            return default;
        }
        byte[]? previous = references[header.PreviousSlot];
        byte[]? alternate = header.AlternateSlot < 0 ? null : references[header.AlternateSlot];
        AvifDecoder.Require(previous is not null && (header.AlternateSlot < 0 || alternate is not null));
        codec.DecodeVideo(tile, previous, header.Motions, alternate, picture, header.CompoundSkip, header.Bilinear, header.SingleLocal,
            header.ExpandedTransforms, header.DeblockingStrength, header.CdefStrength, header.AllowTransformSplit, header.LocalWarp,
            header.SwitchableFilter, header.CdefPresets, header.ChromaDeblocking, header.ChromaCdef, header.DeltaQuantizerShift);
        return (codec.CompoundSkipBlockCount, codec.CompoundResidualBlockCount, codec.CompoundTranslatedBlockCount,
            codec.CompoundLocalBlockCount, codec.SingleLocalBlockCount, codec.LocalVectorBits);
    }
}
