using static AV1Sharp.AvifDecoder;

namespace AV1Sharp;

internal readonly record struct Av1ReferenceSize(int Width, int Height, int RenderWidth, int RenderHeight);

internal sealed class Av1ExternalInterHeader
{
    internal bool DisableCdfUpdate { get; private init; }
    internal int FrameId { get; private init; }
    internal int RefreshFlags { get; private init; }
    internal int OrderHint { get; private init; }
    internal int[] Slots { get; } = new int[7];
    internal Av1ReferenceSize[] ReferenceSizes { get; } = new Av1ReferenceSize[8];
    internal bool[] IsFutureReference { get; } = new bool[8];
    internal int[] ReferenceDistances { get; } = new int[8];
    internal byte[] ReferenceOrderHints { get; } = new byte[8];
    internal Av1GlobalMotion[] GlobalMotion { get; } = new Av1GlobalMotion[8];
    internal bool UseReferenceMotion { get; private set; }
    internal bool SaveReferenceMotion { get; private init; }
    internal bool SwitchableMotionMode { get; private set; }
    internal bool AllowLocalWarp { get; private set; }
    internal bool ReferenceSelect { get; private set; }
    internal (int First, int Second)? SkipReferences { get; private set; }
    internal bool MaskedCompound { get; private init; }
    internal bool JointCompound { get; private init; }
    internal bool DualFilter { get; private init; }
    internal bool InterIntraCompound { get; private init; }
    internal required Av1IntraHeader Coding { get; init; }
    internal bool IntegerMotion { get; private set; }
    internal bool HighPrecisionMotion { get; private set; }
    internal int InterpolationFilter { get; private set; }
    internal bool DisableFrameEndCdfUpdate { get; private set; }
    internal int PrimaryReferenceSlot { get; private set; } = -1;
    internal bool Shown { get; private init; }
    internal bool Showable { get; private init; }
    internal bool IntraPicture { get; private init; }
    internal Av1FilmGrain? FilmGrain { get; private set; }

    internal static ReadOnlySpan<byte> ReadReferenceIntra(ReadOnlySpan<byte> payload, Av1SequenceHeader sequence,
        out Av1ExternalInterHeader header, int temporalId, int spatialId, bool standalone, Av1VideoDecodeLimits limits)
    {
        var tile = Av1IntraHeader.Read(payload, sequence, out var coding, temporalId, spatialId, standalone,
            allowReferenceIntra: true, limits);
        header = new()
        {
            IntraPicture = true,
            Coding = coding,
            FrameId = coding.FrameId,
            OrderHint = coding.OrderHint,
            RefreshFlags = coding.RefreshFlags,
            Shown = coding.Shown,
            Showable = coding.Showable,
            DisableCdfUpdate = coding.DisableCdfUpdate,
            DisableFrameEndCdfUpdate = coding.DisableFrameEndCdfUpdate,
            FilmGrain = coding.FilmGrain
        };
        return tile;
    }

    internal static ReadOnlySpan<byte> Read(ReadOnlySpan<byte> payload, Av1SequenceHeader sequence,
        ReadOnlySpan<Av1ReferenceSize> referenceSizes, ReadOnlySpan<int> referenceIds, ReadOnlySpan<byte> orderHints,
        ReadOnlySpan<Av1DeblockDeltas?> referenceDeltas, ReadOnlySpan<Av1Segmentation?> referenceSegments, Av1FilmGrain?[] referenceGrain,
        Av1GlobalMotion[]?[] referenceGlobalMotion, out Av1ExternalInterHeader header, int temporalId, int spatialId, bool standalone,
        Av1VideoDecodeLimits limits)
    {
        var bits = new Bits(payload);
        bits.Expect(1);
        int type = bits.Take(2);
        Require(type is 1 or 3);
        bool switching = type == 3;
        bool shown = bits.Flag();
        if (shown) sequence.ReadPresentationTime(ref bits);
        bool showable = shown || bits.Flag();
        bool errorResilient = switching || bits.Flag();
        bool disableCdfUpdate = bits.Flag();
        bool screenTools = sequence.ScreenContentTools == 2 ? bits.Flag() : sequence.ScreenContentTools != 0;
        bool forceIntegerMotion = screenTools &&
            (sequence.ForceIntegerMotion == 2 ? bits.Flag() : sequence.ForceIntegerMotion != 0);
        int id = bits.Take(sequence.FrameIdBits);
        bool sizeOverride = switching || bits.Flag();
        int orderHintBits = sequence.OrderHintBits;
        int orderHint = bits.Take(orderHintBits);
        int primary = errorResilient ? 7 : bits.Take(3);
        sequence.ReadBufferRemovalTimes(ref bits, temporalId, spatialId);
        header = new()
        {
            DisableCdfUpdate = disableCdfUpdate,
            FrameId = id,
            OrderHint = orderHint,
            RefreshFlags = switching ? 255 : bits.Take(8),
            Coding = new(sequence, screenTools),
            Shown = shown,
            Showable = showable,
            MaskedCompound = sequence.EnableMaskedCompound,
            JointCompound = sequence.EnableJointCompound,
            DualFilter = sequence.EnableDualFilter,
            InterIntraCompound = sequence.EnableInterIntraCompound,
            SaveReferenceMotion = sequence.EnableReferenceMotionVectors
        };
        int validSlots = 255;
        bool shortReferences = false;
        if (orderHintBits != 0)
        {
            if (errorResilient)
                for (int i = 0; i < orderHints.Length; i++)
                    if (orderHints[i] != bits.Take(orderHintBits)) validSlots &= ~(1 << i);
            shortReferences = bits.Flag();
            if (shortReferences)
            {
                int last = bits.Take(3), golden = bits.Take(3);
                AssignShortReferences(header.Slots, last, golden, orderHints, orderHint, orderHintBits);
            }
        }
        for (int i = 0; i < header.Slots.Length; i++)
        {
            int slot = shortReferences ? header.Slots[i] : bits.Take(3);
            Require((validSlots & (1 << slot)) != 0);
            header.Slots[i] = slot;
            header.ReferenceSizes[i + 1] = referenceSizes[slot];
            if (orderHintBits != 0)
            {
                int distance = RelativeDistance(orderHints[slot], header.OrderHint, orderHintBits);
                header.ReferenceDistances[i + 1] = distance;
                header.ReferenceOrderHints[i + 1] = orderHints[slot];
                header.IsFutureReference[i + 1] = distance > 0;
            }
            if (sequence.FrameIdBits != 0)
            {
                int delta = bits.Take(sequence.DeltaFrameIdBits) + 1;
                int expected = (id - delta) & ((1 << sequence.FrameIdBits) - 1);
                Require(referenceIds[slot] == expected);
            }
        }
        if (primary != 7) header.PrimaryReferenceSlot = header.Slots[primary];
        Av1ReferenceSize geometry = default;
        if (sizeOverride && !errorResilient)
            for (int i = 1; i < header.ReferenceSizes.Length; i++)
                if (bits.Flag())
                {
                    geometry = header.ReferenceSizes[i];
                    Require(geometry.Width != 0 && geometry.Height != 0);
                    break;
                }
        bool fromReference = geometry.Width != 0;
        int width = fromReference ? geometry.Width : sizeOverride ? bits.Take(sequence.WidthBits) + 1 : sequence.MaxWidth;
        int height = fromReference ? geometry.Height : sizeOverride ? bits.Take(sequence.HeightBits) + 1 : sequence.MaxHeight;
        Require(limits.Contains(width, height) && width <= sequence.MaxWidth && height <= sequence.MaxHeight);
        var coding = header.Coding;
        coding.SetInterGeometry(fromReference ? geometry : new(width, height, width, height));
        coding.ReadSuperResolution(ref bits, sequence);
        if (!fromReference)
        {
            bool separateRenderSize = bits.Flag();
            if (separateRenderSize) coding.SetRenderSize(bits.Take(16) + 1, bits.Take(16) + 1);
        }
        header.IntegerMotion = forceIntegerMotion;
        header.HighPrecisionMotion = !forceIntegerMotion && bits.Flag();
        header.InterpolationFilter = bits.Flag() ? -1 : bits.Take(2);
        header.SwitchableMotionMode = bits.Flag();
        header.UseReferenceMotion = !errorResilient && sequence.EnableReferenceMotionVectors && bits.Flag();
        header.DisableFrameEndCdfUpdate = disableCdfUpdate || bits.Flag();
        coding.Tiles = Av1TileLayout.Read(ref bits, coding.Width, coding.Height, sequence.Use128PixelSuperblocks);
        coding.ReadQuantization(ref bits, sequence.Color, header.PrimaryReferenceSlot < 0 ? null :
            referenceSegments[header.PrimaryReferenceSlot] ?? Av1Segmentation.Disabled);
        coding.ReadFilters(ref bits, sequence, header.PrimaryReferenceSlot < 0 ? null : referenceDeltas[header.PrimaryReferenceSlot]);
        if (!coding.Lossless) coding.SelectTransformSize = bits.Flag();
        header.ReferenceSelect = bits.Flag();
        if (header.ReferenceSelect && orderHintBits != 0)
        {
            ReadOnlySpan<byte> referenceHints = header.ReferenceOrderHints;
            int forward = -1, backward = -1;
            for (int i = 1; i < referenceHints.Length; i++)
            {
                int distance = header.ReferenceDistances[i];
                if (distance < 0 && (forward < 0 || RelativeDistance(referenceHints[i], referenceHints[forward], orderHintBits) > 0))
                    forward = i;
                if (distance > 0 && (backward < 0 || RelativeDistance(referenceHints[i], referenceHints[backward], orderHintBits) < 0))
                    backward = i;
            }
            if (forward >= 0 && backward < 0)
                for (int i = 1; i < referenceHints.Length; i++)
                    if (RelativeDistance(referenceHints[i], referenceHints[forward], orderHintBits) < 0 &&
                        (backward < 0 || RelativeDistance(referenceHints[i], referenceHints[backward], orderHintBits) > 0))
                        backward = i;
            if (forward >= 0 && backward >= 0 && bits.Flag())
                header.SkipReferences = (Math.Min(forward, backward), Math.Max(forward, backward));
        }
        header.AllowLocalWarp = !errorResilient && sequence.EnableWarpedMotion && bits.Flag();
        coding.ReducedTransforms = bits.Flag();
        var previousMotion = header.PrimaryReferenceSlot < 0 ? null : referenceGlobalMotion[header.PrimaryReferenceSlot];
        for (int reference = 1; reference < header.GlobalMotion.Length; reference++)
            header.GlobalMotion[reference] = Av1GlobalMotion.Read(ref bits, previousMotion?[reference] ?? default, header.HighPrecisionMotion);
        if (sequence.FilmGrainParametersPresent && (header.Shown || header.Showable))
            header.FilmGrain = Av1FilmGrain.Read(ref bits, sequence.Color, inter: !switching, referenceGrain, header.Slots);
        if (standalone)
        {
            bits.ExpectTrailingBits();
            return [];
        }
        return bits.Tile();
    }

    private static int RelativeDistance(int a, int b, int bits)
    {
        int half = 1 << (bits - 1);
        return ((a - b + half) & (2 * half - 1)) - half;
    }

    private static void AssignShortReferences(int[] references, int last, int golden, ReadOnlySpan<byte> hints, int orderHint, int bits)
    {
        Array.Fill(references, -1);
        references[0] = last;
        references[3] = golden;
        int[] distances = new int[8];
        int oldest = 0;
        for (int i = 0; i < distances.Length; i++)
        {
            distances[i] = RelativeDistance(hints[i], orderHint, bits);
            if (distances[i] < distances[oldest]) oldest = i;
        }
        Require(distances[last] < 0 && distances[golden] < 0);
        int used = (1 << last) | (1 << golden);
        references[6] = Find(future: true, latest: true);
        references[4] = Find(future: true, latest: false);
        references[5] = Find(future: true, latest: false);
        foreach (int i in (ReadOnlySpan<int>)[1, 2, 4, 5, 6])
            if (references[i] < 0) references[i] = Find(future: false, latest: true);
        for (int i = 0; i < references.Length; i++)
            if (references[i] < 0) references[i] = oldest;

        int Find(bool future, bool latest)
        {
            int selected = -1;
            for (int i = 0; i < distances.Length; i++)
            {
                if ((used & (1 << i)) != 0 || (distances[i] >= 0) != future) continue;
                if (selected < 0 || (latest ? distances[i] >= distances[selected] : distances[i] < distances[selected]))
                    selected = i;
            }
            if (selected >= 0) used |= 1 << selected;
            return selected;
        }
    }
}
