namespace AV1Sharp;

// Explicit forward and backward compound references for square video partitions.
// Tables and context rules are from AV1 sections 9.3 and 10.4.
internal sealed class CompoundVideoMode((int First, int Second) distances = default, bool differenceWeights = false,
    bool mixed = false, bool highPrecision = false)
{
    private static readonly int[] SelectCumulative = [26828, 24035, 12031, 10640, 2901];
    private static readonly int[] ReferenceTypeCumulative = [1198, 2070, 9166, 7499, 22475];
    private static readonly int[] ForwardGroupCumulative = [4946, 19891, 30731];
    private static readonly int[] ForwardReferenceCumulative = [9468, 22441, 31059];
    private static readonly int[] BackwardGroupCumulative = [2235, 17182, 30606];
    private static readonly int[] BackwardReferenceCumulative = [1423, 15175, 30489];
    private static readonly int[][] ModeCumulative =
    [
        [7760, 13823, 15808, 17641, 19156, 20666, 26891, 32768],
        [10730, 19452, 21145, 22749, 24039, 25131, 28724, 32768],
        [10664, 20221, 21588, 22906, 24295, 25387, 28436, 32768],
        [13298, 16984, 20471, 24182, 25067, 25736, 26422, 32768],
        [18904, 23325, 25242, 27432, 27898, 28258, 30758, 32768],
        [10725, 17454, 20124, 22820, 24195, 25168, 26046, 32768],
        [17125, 24273, 25814, 27492, 28214, 28704, 30592, 32768],
        [13046, 23214, 24505, 25942, 27435, 28442, 29330, 32768]
    ];

    private readonly AdaptiveCdf isInter = new([806, 32768]);
    private readonly AdaptiveCdf[] select = BinaryTables(SelectCumulative);
    private readonly AdaptiveCdf[] referenceType = BinaryTables(ReferenceTypeCumulative);
    private readonly AdaptiveCdf[] forwardGroup = BinaryTables(ForwardGroupCumulative);
    private readonly AdaptiveCdf[] forwardReference = BinaryTables(ForwardReferenceCumulative);
    private readonly AdaptiveCdf[] backwardGroup = BinaryTables(BackwardGroupCumulative);
    private readonly AdaptiveCdf[] backwardReference = BinaryTables(BackwardReferenceCumulative);
    private readonly AdaptiveCdf[] mode = ModeCumulative.Select(values => new AdaptiveCdf(values)).ToArray();
    private static readonly int[] DrlCumulative = [13104, 24560, 18945];
    private readonly AdaptiveCdf[] drl = BinaryTables(DrlCumulative);
    private readonly AdaptiveCdf[]? weight = distances != default ? ExternalInterReferences.CompoundWeightCdfs() : null;
    private readonly AdaptiveCdf[]? compoundGroup = differenceWeights ? ExternalInterReferences.CompoundGroupCdfs() : null;
    private readonly AdaptiveCdf[]? maskedType = differenceWeights ? ExternalInterReferences.MaskedTypeCdfs() : null;
    private readonly CompoundMvStack stack = new(mixed);
    private readonly VideoMotionDelta motionDelta = new(highPrecision);
    internal VideoMotionDelta MotionDelta => motionDelta;
    internal AdaptiveCdf[] Drl => drl;
    internal double LocalVectorBits => motionDelta.CodedBits;
    internal int DistanceWeight => distances != default ? ExternalInterReferences.DistanceWeight(distances.First, distances.Second) : 0;
    internal bool UsesDifferenceWeights => differenceWeights;
    private const int CompoundSegment = 7;

    private static AdaptiveCdf[] BinaryTables(int[] values) =>
        values.Select(value => new AdaptiveCdf([value, 32768])).ToArray();

    internal CompoundMvStack.Result FindMotionPredictor(int[,] segments, int[,] sizes,
        CompoundMvStack.Prediction[,] references, VideoMotion[] globals, ReferencePair pair, int x, int y, int units)
    {
        var result = stack.Find(segments, sizes, references, globals, pair, x, y, units);
        int columns = sizes.GetLength(1), rows = sizes.GetLength(0);
        return result with
        {
            Past = CompoundMvStack.ClampToBlock(result.Past, x, y, units, columns, rows),
            Future = CompoundMvStack.ClampToBlock(result.Future, x, y, units, columns, rows)
        };
    }

    internal readonly record struct ReferencePair(int Past, int Future)
    {
        internal static ReferencePair Stationary => new(0, 4);
        internal static ReferencePair Translated => new(1, 6);
    }

    internal double Transfer(SymbolReader? reader, SymbolWriter? writer, int[,] segments, int[,] sizes,
        CompoundMvStack.Prediction[,] compoundReferences, VideoMotion[] globals, int x, int y, int units,
        ref CompoundMvStack.Prediction prediction, out bool usesGlobalMotion)
    {
        int above = y > 0 ? segments[y - 1, x] : -1;
        int left = x > 0 ? segments[y, x - 1] : -1;
        bool aboveCompound = above == CompoundSegment && (!mixed || compoundReferences[y - 1, x].Pair.Future >= 0);
        bool leftCompound = left == CompoundSegment && (!mixed || compoundReferences[y, x - 1].Pair.Future >= 0);
        bool aboveBackward = IsBackward(above, y - 1, x), leftBackward = IsBackward(left, y, x - 1);

        int selectContext, typeContext;
        if (above >= 0 && left >= 0)
        {
            selectContext = aboveCompound && leftCompound ? 4 :
                aboveCompound ? (leftBackward ? 3 : 2) :
                leftCompound ? (aboveBackward ? 3 : 2) :
                aboveBackward == leftBackward ? 0 : 1;
            typeContext = aboveCompound && leftCompound ? 0 :
                aboveCompound || leftCompound ? 1 :
                aboveBackward == leftBackward ? 3 : 1;
        }
        else if (above >= 0 || left >= 0)
        {
            selectContext = aboveCompound || leftCompound ? 3 : aboveBackward || leftBackward ? 1 : 0;
            typeContext = aboveCompound || leftCompound ? 0 : 2;
        }
        else
        {
            selectContext = 1;
            typeContext = 2;
        }

        int Counts(int first, int last) =>
            Count(above, y > 0 ? compoundReferences[y - 1, x].Pair : default, first, last) +
            Count(left, x > 0 ? compoundReferences[y, x - 1].Pair : default, first, last);
        int RefContext(int first, int last, int otherFirst, int otherLast) =>
            1 + Math.Sign(Counts(first, last) - Counts(otherFirst, otherLast));

        ReferencePair pair = prediction.Pair;
        int firstWeight = prediction.FirstWeight;
        int differenceMask = prediction.DifferenceMask;
        double bits = 0;
        if (!mixed)
        {
            Expect(isInter, 1);
            Expect(select[selectContext], 1);
        }
        Expect(referenceType[typeContext], 1);
        Expect(forwardGroup[RefContext(0, 1, 2, 3)], 0);
        int past = TransferSymbol(forwardReference[RefContext(0, 0, 1, 1)], pair.Past);
        int future = TransferSymbol(backwardGroup[RefContext(4, 5, 6, 6)], pair.Future == 6 ? 1 : 0) == 1 ? 6 : 4;
        if (future == 4) Expect(backwardReference[RefContext(4, 4, 5, 5)], 0);
        pair = new(past, future);
        AvifDecoder.Require(pair == ReferencePair.Stationary || pair == ReferencePair.Translated);
        var candidates = FindMotionPredictor(segments, sizes, compoundReferences, globals, pair, x, y, units);
        int selectedMode = 6;
        if (prediction.Local)
            selectedMode = prediction.Past == candidates.Past ?
                prediction.Future == candidates.Future ? 0 : 2 :
                prediction.Future == candidates.Future ? 3 : 7;
        int motionMode = TransferSymbol(mode[candidates.ModeContext], selectedMode);
        usesGlobalMotion = motionMode == 6;
        if (motionMode is 0 or 2 or 3 or 7)
        {
            AvifDecoder.Require(pair == ReferencePair.Translated);
            if (motionMode == 7) Expect(drl[candidates.DrlContext], 0);
            VideoMotion pastMotion = candidates.Past, futureMotion = candidates.Future;
            if (motionMode is 3 or 7)
            {
                pastMotion = prediction.Past;
                bits += motionDelta.Transfer(reader, writer, candidates.Past, ref pastMotion);
            }
            if (motionMode is 2 or 7)
            {
                futureMotion = prediction.Future;
                bits += motionDelta.Transfer(reader, writer, candidates.Future, ref futureMotion);
            }
            prediction = new(pair, pastMotion, futureMotion, Local: motionMode != 0);
        }
        else
        {
            AvifDecoder.Require(motionMode == 6);
            prediction = new(pair, globals[past], globals[future]);
        }
        if (weight is not null)
        {
            int context = (distances.First == distances.Second ? 3 : 0) +
                WeightContext(above, y - 1, x) + WeightContext(left, y, x - 1);
            firstWeight = TransferSymbol(weight[context], firstWeight == 0 ? 1 : 0) == 1 ? 0 : DistanceWeight;
            prediction = prediction with { FirstWeight = firstWeight };
        }
        if (compoundGroup is not null)
        {
            int context = Math.Min(5, GroupContext(above, y - 1, x) + GroupContext(left, y, x - 1));
            if (TransferSymbol(compoundGroup[context], differenceMask == 0 ? 0 : 1) != 0)
            {
                Expect(maskedType![ResidualTile.IntraBlockIndex(units * 2, units * 2)], 1);
                if (reader is not null) differenceMask = reader.ReadBit() == 0 ? 1 : -1;
                else if (writer is not null) writer.Literal(differenceMask < 0 ? 1u : 0u, 1);
                else bits++;
            }
            prediction = prediction with { DifferenceMask = differenceMask };
        }
        return bits;

        int WeightContext(int segment, int row, int col) => segment == CompoundSegment
            ? (compoundReferences[row, col].FirstWeight == 0 ? 1 : 0)
            : segment == 6 ? 1 : 0;

        int GroupContext(int segment, int row, int col) => segment == CompoundSegment &&
            (!mixed || compoundReferences[row, col].Pair.Future >= 0)
            ? (compoundReferences[row, col].DifferenceMask == 0 ? 0 : 1)
            : segment == 6 ? 3 : 0;

        bool IsBackward(int segment, int row, int col) => segment is >= 4 and <= 6 ||
            mixed && segment == CompoundSegment && compoundReferences[row, col] is { Pair.Past: >= 4, Pair.Future: < 0 };

        void Expect(AdaptiveCdf cdf, int value) => AvifDecoder.Require(TransferSymbol(cdf, value) == value);

        int TransferSymbol(AdaptiveCdf cdf, int value)
        {
            if (reader is not null) return reader.Read(cdf);
            if (writer is not null) writer.Write(value, cdf);
            else
            {
                int probability = cdf.Values[value] - (value == 0 ? 0 : cdf.Values[value - 1]);
                bits -= Math.Log2(Math.Max(1, probability) / 32768d);
            }
            return value;
        }
    }

    internal double TransferSelection(SymbolWriter? writer, int[,] segments, CompoundMvStack.Prediction[,] references,
        int x, int y, bool compound)
    {
        int above = y > 0 ? segments[y - 1, x] : -1;
        int left = x > 0 ? segments[y, x - 1] : -1;
        bool aboveCompound = above == CompoundSegment && references[y - 1, x].Pair.Future >= 0;
        bool leftCompound = left == CompoundSegment && references[y, x - 1].Pair.Future >= 0;
        bool aboveBackward = IsBackward(above, y - 1, x), leftBackward = IsBackward(left, y, x - 1);
        int context = above >= 0 && left >= 0
            ? aboveCompound && leftCompound ? 4 :
                aboveCompound ? (leftBackward ? 3 : 2) :
                leftCompound ? (aboveBackward ? 3 : 2) :
                aboveBackward == leftBackward ? 0 : 1
            : above >= 0 || left >= 0 ? aboveCompound || leftCompound ? 3 : aboveBackward || leftBackward ? 1 : 0 : 1;
        if (writer is not null)
        {
            writer.Write(1, isInter);
            writer.Write(compound ? 1 : 0, select[context]);
            return 0;
        }
        return -Math.Log2((32768 - isInter.Values[0]) / 32768d) -
            Math.Log2((compound ? 32768 - select[context].Values[0] : select[context].Values[0]) / 32768d);

        bool IsBackward(int segment, int row, int col) => segment is >= 4 and <= 6 ||
            segment == CompoundSegment && references[row, col] is { Pair.Past: >= 4, Pair.Future: < 0 };
    }

    private static int Count(int segment, ReferencePair pair, int first, int last)
    {
        if (segment == CompoundSegment)
            return (pair.Past >= first && pair.Past <= last ? 1 : 0) +
                (pair.Future >= first && pair.Future <= last ? 1 : 0);
        return segment >= first && segment <= last ? 1 : 0;
    }

}
