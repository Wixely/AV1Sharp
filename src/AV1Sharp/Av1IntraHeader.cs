namespace AV1Sharp;

internal sealed record Av1DeblockDeltas(int[] References, int[] Modes)
{
    internal static readonly Av1DeblockDeltas Default = new([1, 0, 0, 0, -1, 0, -1, -1], [0, 0]);
}

internal readonly record struct Av1IntraDeblock(int Vertical, int Horizontal, int U, int V, int Sharpness,
    Av1DeblockDeltas? Deltas, bool DeltaEnabled)
{
    internal bool Enabled => (Vertical | Horizontal | U | V) != 0;
}

internal readonly record struct Av1CdefStrength(int LumaPrimary, int LumaSecondary, int ChromaPrimary, int ChromaSecondary)
{
    internal bool Enabled => (LumaPrimary | LumaSecondary | ChromaPrimary | ChromaSecondary) != 0;
}

internal sealed class Av1IntraHeader
{
    internal int Width { get; private set; }
    internal int Height { get; private set; }
    internal int RenderWidth { get; private set; }
    internal int RenderHeight { get; private set; }
    internal int UpscaledWidth { get; private set; }
    internal int SuperResolutionDenominator { get; private set; } = 8;
    internal int OrderHint { get; private set; }
    internal int FrameId { get; private set; }
    internal bool Shown { get; private set; } = true;
    internal bool Showable { get; private set; }
    internal bool IsKey { get; private set; } = true;
    internal int RefreshFlags { get; private set; } = 255;
    internal bool DisableCdfUpdate { get; private set; }
    internal bool DisableFrameEndCdfUpdate { get; private set; } = true;
    internal bool ScreenContentTools { get; private set; }
    internal bool AllowBlockCopy { get; private set; }
    internal bool FilterIntra { get; private set; }
    internal bool FilterIntraEdges { get; private set; }
    internal int SuperblockSize { get; private set; }
    internal bool Monochrome { get; private set; }
    internal int BitDepth { get; }
    internal bool SubsamplingY { get; }
    internal int Quantizer { get; private set; }
    internal int YDc { get; private set; }
    internal int UDc { get; private set; }
    internal int UAc { get; private set; }
    internal int VDc { get; private set; }
    internal int VAc { get; private set; }
    internal int YMatrix { get; private set; } = 15;
    internal int UMatrix { get; private set; } = 15;
    internal int VMatrix { get; private set; } = 15;
    internal Av1Segmentation Segmentation { get; private set; } = Av1Segmentation.Disabled;
    internal int[] SegmentDeltas => Segmentation.QuantizerDeltas;
    internal int ActiveSegments => Segmentation.ActiveSegments;
    internal bool UpdateSegmentMap { get; private set; } = true;
    internal bool PredictSegmentMap { get; private set; }
    internal int? DeltaQuantizerShift { get; private set; }
    internal int? DeltaDeblockingShift { get; private set; }
    internal bool SeparateDeblockingDeltas { get; private set; }
    internal Av1IntraDeblock Deblocking { get; private set; }
    internal Av1CdefStrength[] Cdef { get; private set; } = [];
    internal int CdefDamping { get; private set; } = 3;
    internal int CdefBits { get; private set; }
    internal bool SelectTransformSize { get; set; }
    internal bool ReducedTransforms { get; set; }
    internal bool Lossless => LosslessSegments == 255;
    internal int LosslessSegments { get; private set; }
    internal bool IsLosslessSegment(int segment) => (LosslessSegments & (1 << segment)) != 0;
    // Transform type signalling uses the segment-adjusted base quantizer and ignores superblock deltas.
    internal bool SignalsTransformType(int segment) => Quantizer + (SegmentDeltas.Length == 0 ? 0 : SegmentDeltas[segment]) > 0;
    internal Av1TileLayout Tiles { get; set; } = null!;
    internal Av1Restoration? Restoration { get; private set; }
    internal Av1FilmGrain? FilmGrain { get; private set; }

    internal void SetInterGeometry(Av1ReferenceSize geometry)
    {
        Width = UpscaledWidth = geometry.Width;
        Height = geometry.Height;
        RenderWidth = geometry.RenderWidth;
        RenderHeight = geometry.RenderHeight;
    }

    internal Av1ReferenceSize ReferenceSize => new(UpscaledWidth, Height, RenderWidth, RenderHeight);

    internal void SetRenderSize(int width, int height)
    {
        RenderWidth = width;
        RenderHeight = height;
    }

    internal void ReadSuperResolution(ref AvifDecoder.Bits bits, Av1SequenceHeader sequence)
    {
        if (!sequence.EnableSuperResolution || !bits.Flag()) return;
        SuperResolutionDenominator = bits.Take(3) + 9;
        Width = (UpscaledWidth * 8 + SuperResolutionDenominator / 2) / SuperResolutionDenominator;
        AvifDecoder.Require(Width > 0 && Width < UpscaledWidth);
    }

    internal Av1IntraHeader(Av1SequenceHeader sequence, bool screenContentTools = false)
    {
        FilterIntra = sequence.EnableFilterIntra;
        FilterIntraEdges = sequence.EnableIntraEdgeFilter;
        SuperblockSize = sequence.Use128PixelSuperblocks ? 128 : 64;
        Monochrome = sequence.Color.Monochrome;
        BitDepth = sequence.Color.BitDepth;
        SubsamplingY = sequence.Color.SubsamplingY;
        ScreenContentTools = screenContentTools;
    }

    internal AvifEncoderOptions DecoderOptions(bool subsampled) => new()
    {
        Quantizer = Quantizer,
        ChromaSubsampling = subsampled,
        LumaDcQuantizerDelta = YDc,
        ChromaQuantizerDelta = UAc,
        VChromaQuantizerDelta = VAc
    };

    internal static ReadOnlySpan<byte> Read(ReadOnlySpan<byte> frame, Av1SequenceHeader sequence, out Av1IntraHeader header,
        int temporalId = 0, int spatialId = 0, bool standalone = false, bool allowReferenceIntra = false,
        Av1VideoDecodeLimits? limits = null)
    {
        var bits = new AvifDecoder.Bits(frame);
        header = new(sequence);
        header.ReadPicture(ref bits, sequence, temporalId, spatialId, allowReferenceIntra);
        if (limits is { } bound) AvifDecoder.Require(bound.Contains(header.UpscaledWidth, header.Height));
        header.Tiles = Av1TileLayout.Read(ref bits, header.Width, header.Height, sequence.Use128PixelSuperblocks);
        header.ReadQuantization(ref bits, sequence.Color);
        header.ReadFilters(ref bits, sequence);
        if (!header.Lossless) header.SelectTransformSize = bits.Flag();
        header.ReducedTransforms = bits.Flag();
        if (sequence.FilmGrainParametersPresent && (header.Shown || header.Showable))
            header.FilmGrain = Av1FilmGrain.Read(ref bits, sequence.Color, inter: false);
        if (standalone)
        {
            bits.ExpectTrailingBits();
            return [];
        }
        return bits.Tile();
    }

    private void ReadPicture(ref AvifDecoder.Bits bits, Av1SequenceHeader sequence, int temporalId, int spatialId, bool allowReferenceIntra)
    {
        bool reduced = sequence.ReducedStillPictureHeader;
        bool errorResilient = true;
        if (!reduced)
        {
            AvifDecoder.Require(!bits.Flag());
            int frameType = bits.Take(2);
            IsKey = frameType == 0;
            Shown = bits.Flag();
            AvifDecoder.Require(IsKey && Shown || allowReferenceIntra && frameType is 0 or 2);
            if (Shown) sequence.ReadPresentationTime(ref bits);
            Showable = Shown ? !IsKey : bits.Flag();
            if (!IsKey || !Shown) errorResilient = bits.Flag();
        }
        DisableCdfUpdate = bits.Flag();
        ScreenContentTools = sequence.ScreenContentTools == 2 ? bits.Flag() : sequence.ScreenContentTools != 0;
        if (ScreenContentTools && sequence.ForceIntegerMotion == 2) bits.Take(1);
        FrameId = bits.Take(sequence.FrameIdBits);
        bool overrideSize = !reduced && bits.Flag();
        OrderHint = bits.Take(sequence.OrderHintBits);
        sequence.ReadBufferRemovalTimes(ref bits, temporalId, spatialId);
        if (!IsKey || !Shown)
        {
            RefreshFlags = bits.Take(8);
            AvifDecoder.Require(IsKey || RefreshFlags != 255);
            if (RefreshFlags != 255 && errorResilient && sequence.OrderHintBits != 0)
                for (int i = 0; i < Av1Syntax.ReferenceSlots; i++) bits.Take(sequence.OrderHintBits);
        }
        Width = UpscaledWidth = overrideSize ? bits.Take(sequence.WidthBits) + 1 : sequence.MaxWidth;
        Height = overrideSize ? bits.Take(sequence.HeightBits) + 1 : sequence.MaxHeight;
        ReadSuperResolution(ref bits, sequence);
        bool renderSizeDifferent = bits.Flag();
        RenderWidth = renderSizeDifferent ? bits.Take(16) + 1 : UpscaledWidth;
        RenderHeight = renderSizeDifferent ? bits.Take(16) + 1 : Height;
        AllowBlockCopy = ScreenContentTools && Width == UpscaledWidth && bits.Flag();
        if (!reduced && !DisableCdfUpdate) DisableFrameEndCdfUpdate = bits.Flag();
    }

    internal void ReadQuantization(ref AvifDecoder.Bits bits, Av1ColorConfiguration color,
        Av1Segmentation? primarySegments = null)
    {
        Quantizer = bits.Take(8);
        YDc = bits.Delta();
        if (!color.Monochrome)
        {
            bool separate = color.SeparateUvDeltaQ && bits.Flag();
            UDc = bits.Delta();
            UAc = bits.Delta();
            VDc = separate ? bits.Delta() : UDc;
            VAc = separate ? bits.Delta() : UAc;
        }
        if (bits.Flag())
        {
            YMatrix = bits.Take(4);
            UMatrix = bits.Take(4);
            VMatrix = color.SeparateUvDeltaQ ? bits.Take(4) : UMatrix;
        }
        bool segmented = bits.Flag();
        if (segmented)
        {
            if (primarySegments is { } primary)
            {
                UpdateSegmentMap = bits.Flag();
                PredictSegmentMap = UpdateSegmentMap && bits.Flag();
                if (!bits.Flag())
                {
                    Segmentation = primary.QuantizerDeltas.Length == 0 ? new(new int[8], new Av1SegmentMode[8], 1) : primary;
                }
            }
            if (SegmentDeltas.Length == 0)
            {
                var deltas = new int[8];
                var modes = new Av1SegmentMode[8];
                sbyte[]? deblockingDeltas = null;
                int active = 1;
                for (int i = 0; i < deltas.Length; i++)
                {
                    bool adjustQuantizer = bits.Flag();
                    if (adjustQuantizer)
                    {
                        deltas[i] = Math.Clamp(bits.Signed(9), -255, 255);
                    }
                    bool adjustDeblocking = false;
                    for (int component = 0; component < 4; component++)
                    {
                        if (!bits.Flag()) continue;
                        deblockingDeltas ??= new sbyte[32];
                        deblockingDeltas[i * 4 + component] = (sbyte)Math.Clamp(bits.Signed(7), -63, 63);
                        adjustDeblocking = true;
                    }
                    int? reference = bits.Flag() ? bits.Take(3) : null;
                    bool skip = bits.Flag(), global = bits.Flag();
                    modes[i] = new(reference, skip, global);
                    if (adjustQuantizer || adjustDeblocking || modes[i].BeforeSkip) active = i + 1;
                }
                Segmentation = new(deltas, modes, active, deblockingDeltas);
            }
        }
        if ((YDc | UDc | UAc | VDc | VAc) == 0)
        {
            if (!segmented) LosslessSegments = Quantizer == 0 ? 255 : 0;
            else
                for (int segment = 0; segment < SegmentDeltas.Length; segment++)
                    if (Quantizer + SegmentDeltas[segment] <= 0) LosslessSegments |= 1 << segment;
        }
        if (Quantizer > 0 && bits.Flag())
        {
            AvifDecoder.Require(!Lossless);
            DeltaQuantizerShift = bits.Take(2);
            if (!AllowBlockCopy && bits.Flag())
            {
                DeltaDeblockingShift = bits.Take(2);
                SeparateDeblockingDeltas = bits.Flag();
            }
        }
    }

    internal void ReadFilters(ref AvifDecoder.Bits bits, Av1SequenceHeader sequence, Av1DeblockDeltas? primary = null)
    {
        if (AllowBlockCopy) return;
        if (!Lossless) ReadDeblockingAndCdef(ref bits, sequence, primary);
        if (sequence.EnableRestoration && (!Lossless || Width != UpscaledWidth))
            Restoration = Av1Restoration.Read(ref bits, sequence, UpscaledWidth, Height, SuperResolutionDenominator);
    }

    private void ReadDeblockingAndCdef(ref AvifDecoder.Bits bits, Av1SequenceHeader sequence, Av1DeblockDeltas? primary)
    {
        int vertical = bits.Take(6), horizontal = bits.Take(6);
        bool chromaLevels = (vertical | horizontal) != 0 && !sequence.Color.Monochrome;
        int u = chromaLevels ? bits.Take(6) : 0, v = chromaLevels ? bits.Take(6) : 0;
        int sharpness = bits.Take(3);
        bool deltaEnabled = bits.Flag();
        var deltas = primary ?? Av1DeblockDeltas.Default;
        if (deltaEnabled && bits.Flag())
        {
            deltas = new(deltas.References.ToArray(), deltas.Modes.ToArray());
            for (int i = 0; i < deltas.References.Length; i++)
                if (bits.Flag()) deltas.References[i] = bits.Signed(7);
            for (int i = 0; i < deltas.Modes.Length; i++)
                if (bits.Flag()) deltas.Modes[i] = bits.Signed(7);
        }
        Deblocking = new(vertical, horizontal, u, v, sharpness, deltas, deltaEnabled);
        if (sequence.EnableCdef)
        {
            CdefDamping = bits.Take(2) + 3;
            CdefBits = bits.Take(2);
            Cdef = new Av1CdefStrength[1 << CdefBits];
            for (int i = 0; i < Cdef.Length; i++)
            {
                int luma = bits.Take(4), lumaSecondary = ReadSecondary(ref bits);
                int chroma = sequence.Color.Monochrome ? 0 : bits.Take(4);
                int chromaSecondary = sequence.Color.Monochrome ? 0 : ReadSecondary(ref bits);
                Cdef[i] = new(luma, lumaSecondary, chroma, chromaSecondary);
            }
        }
    }

    private static int ReadSecondary(ref AvifDecoder.Bits bits)
    {
        int value = bits.Take(2);
        return value == 3 ? 4 : value;
    }
}
