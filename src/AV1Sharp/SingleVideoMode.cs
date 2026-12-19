namespace AV1Sharp;

// Explicit LAST and LAST2 blocks in the low-delay subset.
// Tables and context rules are from AV1 sections 9.3 and 10.4.
internal sealed class SingleVideoMode(bool highPrecision, bool mixed = false, bool oppositeReferences = false,
    CompoundVideoMode? compound = null, bool explicitIntra = false)
{
    private static readonly int[] ReferenceGroupCumulative = [4897, 16973, 29744];
    private static readonly int[] ForwardGroupCumulative = [4236, 19647, 31194];
    private static readonly int[] ForwardReferenceCumulative = [8650, 24773, 31895];
    private static readonly int[] BackwardGroupCumulative = [1555, 16751, 30279];
    private static readonly int[] BackwardReferenceCumulative = [1444, 15087, 30304];
    private static readonly int[] NewMotionCumulative = [24035, 16630, 15339, 8386, 12222, 4676];
    private static readonly int[] ReferenceMotionCumulative = [23974, 24188, 17848, 28622, 24312, 19923];
    private static readonly int[] DrlCumulative = [13104, 24560, 18945];
    private readonly AdaptiveCdf inter = new([806, 32768]);
    private readonly AdaptiveCdf[] referenceGroup = BinaryTables(ReferenceGroupCumulative);
    private readonly AdaptiveCdf[] forwardGroup = BinaryTables(ForwardGroupCumulative);
    private readonly AdaptiveCdf[] forwardReference = BinaryTables(ForwardReferenceCumulative);
    private readonly AdaptiveCdf[]? backwardGroup = mixed ? BinaryTables(BackwardGroupCumulative) : null;
    private readonly AdaptiveCdf[]? backwardReference = mixed ? BinaryTables(BackwardReferenceCumulative) : null;
    private readonly AdaptiveCdf[] newMotion = BinaryTables(NewMotionCumulative);
    private readonly AdaptiveCdf zeroMotion = new([2175, 32768]);
    private readonly AdaptiveCdf[] referenceMotion = BinaryTables(ReferenceMotionCumulative);
    private readonly AdaptiveCdf[] drl = compound?.Drl ?? BinaryTables(DrlCumulative);
    private readonly CompoundMvStack stack = new(mixed, oppositeReferences);
    private readonly VideoMotionDelta motionDelta = compound?.MotionDelta ?? new(highPrecision);

    internal double LocalVectorBits => motionDelta.CodedBits;

    internal void TransferCdfs(Av1FrameCdfs state, bool save)
    {
        state.Transfer(nameof(inter), save, inter, zeroMotion);
        state.Transfer(nameof(referenceGroup), save, referenceGroup);
        state.Transfer(nameof(forwardGroup), save, forwardGroup);
        state.Transfer(nameof(forwardReference), save, forwardReference);
        state.Transfer(nameof(newMotion), save, newMotion);
        state.Transfer(nameof(referenceMotion), save, referenceMotion);
        state.Transfer(nameof(drl), save, drl);
        motionDelta.TransferCdfs(state, save);
    }

    private static AdaptiveCdf[] BinaryTables(int[] values) =>
        values.Select(value => new AdaptiveCdf([value, 32768])).ToArray();

    internal CompoundMvStack.Result FindPredictor(int[,] segments, int[,] sizes, CompoundMvStack.Prediction[,] motionGrid,
        VideoMotion[] globals, int x, int y, int units, int reference = 0)
    {
        var result = stack.Find(segments, sizes, motionGrid, globals, new(reference, -1), x, y, units);
        if (Math.Abs(result.Past.EighthX) <= 2 * VideoMotion.MaximumLocalTranslation &&
            Math.Abs(result.Past.EighthY) <= 2 * VideoMotion.MaximumLocalTranslation) return result;

        var predictor = CompoundMvStack.ClampToBlock(result.Past, x, y, units, sizes.GetLength(1), sizes.GetLength(0));
        return result with { Past = predictor };
    }

    internal double Transfer(SymbolReader? reader, SymbolWriter? writer, int[,] segments, int[,] sizes,
        CompoundMvStack.Prediction[,] motionGrid, VideoMotion[] globals, int x, int y, int units, ref VideoMotion motion,
        out bool usesNew, ref int reference)
    {
        int above = y > 0 ? segments[y - 1, x] : -1;
        int left = x > 0 ? segments[y, x - 1] : -1;
        var abovePair = above == 7 ? motionGrid[y - 1, x].Pair : new CompoundVideoMode.ReferencePair(above, -1);
        var leftPair = left == 7 ? motionGrid[y, x - 1].Pair : new CompoundVideoMode.ReferencePair(left, -1);
        int Counts(int first, int last) => Count(abovePair.Past, first, last) + Count(leftPair.Past, first, last) +
            (mixed ? Count(abovePair.Future, first, last) + Count(leftPair.Future, first, last) : 0);
        int RefContext(int first, int last, int otherFirst, int otherLast) =>
            1 + Math.Sign(Counts(first, last) - Counts(otherFirst, otherLast));

        double bits = 0;
        if (!mixed && !explicitIntra) TransferSymbol(inter, 1);
        bool backward = mixed && reference == 4;
        TransferSymbol(referenceGroup[RefContext(0, 3, 4, 6)], backward ? 1 : 0);
        if (backward)
        {
            TransferSymbol(backwardGroup![RefContext(4, 5, 6, 6)], 0);
            TransferSymbol(backwardReference![RefContext(4, 4, 5, 5)], 0);
        }
        else
        {
            TransferSymbol(forwardGroup[RefContext(0, 1, 2, 3)], 0);
            var referenceCdf = forwardReference[RefContext(0, 0, 1, 1)];
            if (reader is null) TransferSymbol(referenceCdf, reference);
            else
            {
                reference = reader.Read(referenceCdf);
                AvifDecoder.Require(reference == 0 || globals[reference].Older);
            }
        }
        var predictor = FindPredictor(segments, sizes, motionGrid, globals, x, y, units, reference);
        bool reuse = reader is null ? motion == predictor.Past : reader.Read(newMotion[predictor.NewContext]) == 1;
        if (reader is null) TransferSymbol(newMotion[predictor.NewContext], reuse ? 1 : 0);
        usesNew = !reuse;
        if (reuse)
        {
            TransferSymbol(zeroMotion, 1);
            TransferSymbol(referenceMotion[predictor.RefContext], 0);
            motion = predictor.Past;
            return bits;
        }
        if (predictor.Count > 1) TransferSymbol(drl[predictor.DrlContext], 0);

        return bits + motionDelta.Transfer(reader, writer, predictor.Past, ref motion);

        void TransferSymbol(AdaptiveCdf cdf, int value)
        {
            if (reader is not null) AvifDecoder.Require(reader.Read(cdf) == value);
            else if (writer is not null) writer.Write(value, cdf);
            else
            {
                int probability = cdf.Values[value] - (value == 0 ? 0 : cdf.Values[value - 1]);
                bits -= Math.Log2(Math.Max(1, probability) / 32768d);
            }
        }
    }

    internal double EstimateLast(int[,] segments, int[,] sizes,
        CompoundMvStack.Prediction[,] motionGrid, VideoMotion[] globals, int x, int y, int units, ref VideoMotion motion,
        out bool usesNew)
    {
        int reference = 0;
        return Transfer(null, null, segments, sizes, motionGrid, globals, x, y, units, ref motion, out usesNew, ref reference);
    }

    private static int Count(int segment, int first, int last) => segment >= first && segment <= last ? 1 : 0;
}
