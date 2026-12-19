namespace AV1Sharp;

internal sealed class ExternalInterReferences
{
    internal readonly record struct Pair(int First, int Second = 0)
    {
        internal bool IsCompound => Second != 0;
        internal bool IsIntra => First == 0;
        internal bool IsBackward => First >= 5;
        internal bool IsUnidirectional => IsCompound && IsBackward == (Second >= 5);
    }

    internal readonly record struct Mask(bool Active, int WedgeIndex, bool Invert, int FirstWeight = 0);
    internal readonly record struct IntraBlend(bool Active, int Mode, int WedgeIndex);

    private readonly AdaptiveCdf[] compound = BinaryCdfs([26828, 24035, 12031, 10640, 2901]);
    private readonly AdaptiveCdf[] compoundType = BinaryCdfs([1198, 2070, 9166, 7499, 22475]);
    private readonly AdaptiveCdf[] compoundGroup = CompoundGroupCdfs();
    internal static AdaptiveCdf[] CompoundGroupCdfs() => BinaryCdfs([26607, 22891, 18840, 24594, 19934, 22674]);
    private readonly AdaptiveCdf[] compoundWeight = CompoundWeightCdfs();
    internal static AdaptiveCdf[] CompoundWeightCdfs() => BinaryCdfs([18244, 12865, 7053, 13259, 9334, 4644]);
    private readonly AdaptiveCdf[] interIntra = BinaryCdfs([26887, 27597, 30237]);
    private readonly AdaptiveCdf[] interIntraMode = [new([1875, 11082, 27332, 32768]), new([2473, 9996, 26388, 32768]),
        new([4238, 11537, 25926, 32768])];
    private readonly AdaptiveCdf[] interIntraWedge = BinaryCdfs([20036, 24957, 26704, 27530, 29564, 29444, 26872]);
    private readonly AdaptiveCdf[] maskedType = MaskedTypeCdfs();
    internal static AdaptiveCdf[] MaskedTypeCdfs() => BinaryCdfs([16384, 16384, 16384, 23431, 13171, 11470, 9770, 9100, 8233, 6172,
        16384, 16384, 16384, 16384, 16384, 16384, 16384, 16384, 11820, 7701, 16384, 16384]);
    private readonly AdaptiveCdf[] wedges =
    [
        new([2438, 4440, 6599, 8663, 11005, 12874, 15751, 18094, 20359, 22362, 24127, 25702, 27752, 29450, 31171, 32768]),
        new([806, 3266, 6005, 6738, 7218, 7367, 7771, 14588, 16323, 17367, 18452, 19422, 22839, 26127, 29629, 32768]),
        new([2779, 3738, 4683, 7213, 7775, 8017, 8655, 14357, 17939, 21332, 24520, 27470, 29456, 30529, 31656, 32768]),
        new([1684, 3625, 5675, 7108, 9302, 11274, 14429, 17144, 19163, 20961, 22884, 24471, 26719, 28714, 30877, 32768]),
        new([1142, 3491, 6277, 7314, 8089, 8355, 9023, 13624, 15369, 16730, 18114, 19313, 22521, 26012, 29550, 32768]),
        new([2742, 4195, 5727, 8035, 8980, 9336, 10146, 14124, 17270, 20533, 23434, 25972, 27944, 29570, 31416, 32768]),
        new([1727, 3948, 6101, 7796, 9841, 12344, 15766, 18944, 20638, 22038, 23963, 25311, 26988, 28766, 31012, 32768]),
        new([154, 987, 1925, 2051, 2088, 2111, 2151, 23033, 23703, 24284, 24985, 25684, 27259, 28883, 30911, 32768]),
        new([1135, 1322, 1493, 2635, 2696, 2737, 2770, 21016, 22935, 25057, 27251, 29173, 30089, 30960, 31933, 32768])
    ];
    private readonly AdaptiveCdf[][] singleReferences =
    [
        BinaryCdfs([4897, 1555, 4236, 8650, 904, 1444]),
        BinaryCdfs([16973, 16751, 19647, 24773, 11014, 15087]),
        BinaryCdfs([29744, 30279, 31194, 31895, 26875, 30304])
    ];
    private readonly AdaptiveCdf[][] uniReferences =
    [
        BinaryCdfs([5284, 3865, 3128]),
        BinaryCdfs([23152, 14173, 15270]),
        BinaryCdfs([31774, 25120, 26710])
    ];
    private readonly AdaptiveCdf[][] biReferences =
    [
        BinaryCdfs([4946, 9468, 1503, 2235, 1423]),
        BinaryCdfs([19891, 22441, 15160, 17182, 15175]),
        BinaryCdfs([30731, 31059, 27544, 30606, 30489])
    ];

    internal void TransferCdfs(Av1FrameCdfs state, bool save)
    {
        state.Transfer(nameof(compound), save, compound);
        state.Transfer(nameof(compoundType), save, compoundType);
        state.Transfer(nameof(compoundGroup), save, compoundGroup);
        state.Transfer(nameof(compoundWeight), save, compoundWeight);
        state.Transfer(nameof(interIntra), save, interIntra);
        state.Transfer(nameof(interIntraMode), save, interIntraMode);
        state.Transfer(nameof(interIntraWedge), save, interIntraWedge);
        state.Transfer(nameof(maskedType), save, maskedType);
        state.Transfer(nameof(wedges), save, wedges);
        state.Transfer(nameof(singleReferences), save, singleReferences);
        state.Transfer(nameof(uniReferences), save, uniReferences);
        state.Transfer(nameof(biReferences), save, biReferences);
    }

    internal Pair Read(SymbolReader reader, bool allowCompound, Pair above, Pair left, bool hasAbove, bool hasLeft)
    {
        if (!allowCompound || reader.Read(compound[CompoundContext(above, left, hasAbove, hasLeft)]) == 0)
        {
            int reference = ReadRef(singleReferences, 0, 1, 4, 5, 7) == 1
                ? (ReadRef(singleReferences, 1, 5, 6, 7, 7) == 1 ? 7 : 5 + ReadRef(singleReferences, 5, 5, 5, 6, 6))
                : (ReadRef(singleReferences, 2, 1, 2, 3, 4) == 1
                    ? 3 + ReadRef(singleReferences, 4, 3, 3, 4, 4) : 1 + ReadRef(singleReferences, 3, 1, 1, 2, 2));
            return new(reference);
        }

        if (reader.Read(compoundType[DirectionContext(above, left, hasAbove, hasLeft)]) == 0)
        {
            if (ReadRef(uniReferences, 0, 1, 4, 5, 7) != 0) return new(5, 7);
            return new(1, ReadRef(uniReferences, 1, 2, 2, 3, 4) == 0 ? 2 : 3 + ReadRef(uniReferences, 2, 3, 3, 4, 4));
        }
        int first = ReadRef(biReferences, 0, 1, 2, 3, 4) == 0
            ? 1 + ReadRef(biReferences, 1, 1, 1, 2, 2) : 3 + ReadRef(biReferences, 2, 3, 3, 4, 4);
        int second = ReadRef(biReferences, 3, 5, 6, 7, 7) != 0 ? 7 : 5 + ReadRef(biReferences, 4, 5, 5, 6, 6);
        return new(first, second);

        int ReadRef(AdaptiveCdf[][] tables, int node, int firstRef, int lastRef, int otherFirst, int otherLast)
        {
            int count = Count(above, firstRef, lastRef) + Count(left, firstRef, lastRef);
            int other = Count(above, otherFirst, otherLast) + Count(left, otherFirst, otherLast);
            return reader.Read(tables[1 + Math.Sign(count - other)][node]);
        }
    }

    internal Mask ReadBlend(SymbolReader reader, ExternalInterMotion.Prediction above, ExternalInterMotion.Prediction left,
        int width, int height, Pair references, Av1ExternalInterHeader header)
    {
        int context = Math.Min(5, Context(above) + Context(left));
        if (!header.MaskedCompound || reader.Read(compoundGroup[context]) == 0)
        {
            if (!header.JointCompound) return default;
            int first = Math.Abs(header.ReferenceDistances[references.First]);
            int second = Math.Abs(header.ReferenceDistances[references.Second]);
            int weightContext = (first == second ? 3 : 0) + NeighborWeight(above) + NeighborWeight(left);
            return reader.Read(compoundWeight[weightContext]) != 0 ? default : new(false, -1, false, DistanceWeight(first, second));
        }
        int block = ResidualTile.IntraBlockIndex(width, height);
        int wedge = -1;
        if (block is >= 3 and <= 9 or 18 or 19 && reader.Read(maskedType[block]) == 0)
            wedge = reader.Read(wedges[block < 10 ? block - 3 : block - 11]);
        return new(true, wedge, reader.ReadBit() != 0);

        static int Context(ExternalInterMotion.Prediction prediction) => prediction.References.IsCompound ?
            (prediction.BlendMask.Active ? 1 : 0) : prediction.References.First == 7 ? 3 : 0;
        static int NeighborWeight(ExternalInterMotion.Prediction prediction) => prediction.References.IsCompound ?
            (prediction.BlendMask.FirstWeight == 0 ? 1 : 0) : prediction.References.First == 7 ? 1 : 0;
    }

    internal IntraBlend ReadIntraBlend(SymbolReader reader, int width, int height)
    {
        int block = ResidualTile.IntraBlockIndex(width, height);
        if (block is < 3 or > 9) return default;
        int group = Math.Max(width, height) >= 8 ? (Math.Min(width, height) >= 8 ? 2 : 1) :
            Math.Min(width, height) >= 4 ? 1 : 0;
        if (reader.Read(interIntra[group]) == 0) return default;
        int mode = reader.Read(interIntraMode[group]);
        int wedge = reader.Read(interIntraWedge[block - 3]) == 0 ? -1 : reader.Read(wedges[block - 3]);
        return new(true, mode, wedge);
    }

    internal static int DistanceWeight(int first, int second)
    {
        first = Math.Min(31, first);
        second = Math.Min(31, second);
        int shorter = second <= first ? 1 : 0, index = 3;
        if (first != 0 && second != 0)
        {
            ReadOnlySpan<int> thresholds = [3, 5, 7];
            for (int i = 0; i < thresholds.Length; i++)
                if (Math.Min(first, second) * thresholds[i] > 2 * Math.Max(first, second))
                {
                    index = i;
                    break;
                }
        }
        ReadOnlySpan<int> weights = [9, 7, 11, 5, 12, 4, 13, 3];
        return weights[index * 2 + shorter];
    }

    internal static void FillDifferenceMask(Span<byte> mask, ReadOnlySpan<int> first, ReadOnlySpan<int> second, int shift, bool invert)
    {
        int rounding = 1 << (shift - 1);
        for (int i = 0; i < mask.Length; i++)
        {
            int weight = Math.Min(64, 38 + ((Math.Abs(first[i] - second[i]) + rounding) >> (shift + 4)));
            mask[i] = (byte)(invert ? 64 - weight : weight);
        }
    }

    private static int Count(Pair pair, int first, int last) =>
        (pair.First >= first && pair.First <= last ? 1 : 0) + (pair.Second >= first && pair.Second <= last ? 1 : 0);

    private static int CompoundContext(Pair above, Pair left, bool hasAbove, bool hasLeft)
    {
        if (hasAbove && hasLeft)
        {
            if (above.IsCompound && left.IsCompound) return 4;
            if (above.IsCompound) return left.IsBackward || left.IsIntra ? 3 : 2;
            if (left.IsCompound) return above.IsBackward || above.IsIntra ? 3 : 2;
            return above.IsBackward != left.IsBackward ? 1 : 0;
        }
        if (!hasAbove && !hasLeft) return 1;
        var available = hasAbove ? above : left;
        return available.IsCompound ? 3 : available.IsBackward ? 1 : 0;
    }

    private static int DirectionContext(Pair above, Pair left, bool hasAbove, bool hasLeft)
    {
        if (!above.IsIntra && !left.IsIntra)
        {
            int same = above.IsBackward == left.IsBackward ? 1 : 0;
            if (!above.IsCompound && !left.IsCompound) return 1 + 2 * same;
            if (!above.IsCompound) return left.IsUnidirectional ? 3 + same : 1;
            if (!left.IsCompound) return above.IsUnidirectional ? 3 + same : 1;
            if (!above.IsUnidirectional && !left.IsUnidirectional) return 0;
            if (above.IsUnidirectional != left.IsUnidirectional) return 2;
            return (above.First == 5) == (left.First == 5) ? 4 : 3;
        }
        if (hasAbove && hasLeft)
        {
            if (above.IsCompound) return above.IsUnidirectional ? 3 : 1;
            if (left.IsCompound) return left.IsUnidirectional ? 3 : 1;
        }
        else if (above.IsCompound || left.IsCompound) return above.IsUnidirectional || left.IsUnidirectional ? 4 : 0;
        return 2;
    }

    private static AdaptiveCdf[] BinaryCdfs(int[] cumulative) =>
        cumulative.Select(value => new AdaptiveCdf([value, 32768])).ToArray();
}
