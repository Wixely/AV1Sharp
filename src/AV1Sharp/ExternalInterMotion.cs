using System.Runtime.CompilerServices;

namespace AV1Sharp;

internal sealed class ExternalInterMotion(Av1ExternalInterHeader header, IntraBlock[,] blocks, Av1MotionField? estimatedMotion,
    int originX, int originY)
{
    internal readonly record struct Prediction(VideoMotion Vector, VideoMotion SecondVector, int Filter, int VerticalFilter, bool UsesNewVector,
        bool UsesGlobalMotion, ExternalInterReferences.Pair References, bool SkipMode, bool Overlap,
        WarpedPrediction Warp, WarpedPrediction SecondWarp, ExternalInterReferences.Mask BlendMask, ExternalInterReferences.IntraBlend IntraBlend);

    internal sealed class PredictionMap(int columns, int rows)
    {
        private readonly int[,] indices = new int[rows, columns];
        private Prediction[] entries = new Prediction[Math.Min(4096, columns * rows / 16 + 1)];
        private int count = 1;

        internal ref readonly Prediction this[int y, int x] => ref entries[indices[y, x]];

        internal void Remember(int x, int y, int width, int height, Prediction prediction)
        {
            if (count == entries.Length)
            {
                AvifDecoder.Require(count <= columns * rows);
                Array.Resize(ref entries, Math.Min(columns * rows + 1, entries.Length * 2));
            }
            int index = count++;
            entries[index] = prediction;
            int right = Math.Min(x + width, columns), bottom = Math.Min(y + height, rows);
            for (int row = y; row < bottom; row++)
                for (int col = x; col < right; col++)
                    indices[row, col] = index;
        }
    }

    private record struct Candidate(VideoMotion Vector, VideoMotion Second, int Weight);
    private const int ImmediateWeight = 640;
    private readonly PredictionMap predictions = new(blocks.GetLength(1), blocks.GetLength(0));
    private readonly Candidate[] stack = new Candidate[8];
    private readonly VideoMotionDelta delta = new(header.HighPrecisionMotion, header.IntegerMotion, short.MaxValue);
    private VideoMotionDelta? blockCopyDelta;
    private readonly ExternalMotionModes motionModes = new(header, originX, originY);
    private readonly AdaptiveCdf[] newMotion = BinaryCdfs([24035, 16630, 15339, 8386, 12222, 4676]);
    private readonly AdaptiveCdf[] globalMotion = BinaryCdfs([2175, 1054]);
    private readonly AdaptiveCdf[] referenceMotion = BinaryCdfs([23974, 24188, 17848, 28622, 24312, 19923]);
    private readonly AdaptiveCdf[] drl = BinaryCdfs([13104, 24560, 18945]);
    private readonly AdaptiveCdf[] filters =
    [
        new([31935, 32720, 32768]), new([5568, 32719, 32768]), new([422, 2938, 32768]), new([28244, 32608, 32768]),
        new([31206, 31953, 32768]), new([4862, 32121, 32768]), new([770, 1152, 32768]), new([20889, 25637, 32768]),
        new([31910, 32724, 32768]), new([4120, 32712, 32768]), new([305, 2247, 32768]), new([27403, 32636, 32768]),
        new([31022, 32009, 32768]), new([2963, 32093, 32768]), new([601, 943, 32768]), new([14969, 21398, 32768])
    ];
    private readonly AdaptiveCdf[] compoundModes =
    [
        new([7760, 13823, 15808, 17641, 19156, 20666, 26891, 32768]),
        new([10730, 19452, 21145, 22749, 24039, 25131, 28724, 32768]),
        new([10664, 20221, 21588, 22906, 24295, 25387, 28436, 32768]),
        new([13298, 16984, 20471, 24182, 25067, 25736, 26422, 32768]),
        new([18904, 23325, 25242, 27432, 27898, 28258, 30758, 32768]),
        new([10725, 17454, 20124, 22820, 24195, 25168, 26046, 32768]),
        new([17125, 24273, 25814, 27492, 28214, 28704, 30592, 32768]),
        new([13046, 23214, 24505, 25942, 27435, 28442, 29330, 32768])
    ];
    private static ReadOnlySpan<byte> CompoundContexts => [0, 1, 1, 1, 1, 1, 2, 3, 4, 4, 4, 4, 5, 6, 7];

    internal Prediction At(int x, int y) => predictions[y, x];

    internal void Save(Av1MotionField saved)
    {
        int width = blocks.GetLength(1) / 2, height = blocks.GetLength(0) / 2;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                var prediction = predictions[y * 2 + 1, x * 2 + 1];
                var refs = prediction.References;
                saved.Remember(x + originX / 8, y + originY / 8, prediction.Vector, -header.ReferenceDistances[refs.First]);
                saved.Remember(x + originX / 8, y + originY / 8, prediction.SecondVector, -header.ReferenceDistances[refs.Second]);
            }
    }

    internal void TransferCdfs(Av1FrameCdfs state, bool save)
    {
        state.Transfer(nameof(newMotion), save, newMotion);
        state.Transfer(nameof(globalMotion), save, globalMotion);
        state.Transfer(nameof(referenceMotion), save, referenceMotion);
        state.Transfer(nameof(drl), save, drl);
        state.Transfer(nameof(filters), save, filters);
        state.Transfer(nameof(compoundModes), save, compoundModes);
        delta.TransferCdfs(state, save);
        motionModes.TransferCdfs(state, save);
    }

    // Keep the candidate scan on a single optimized compilation. On .NET 10 tiered profiling changed the results for separate tile groups.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal Prediction Read(SymbolReader reader, int x, int y, int width, int height, ExternalInterReferences.Pair references,
        bool skipMode, ExternalInterReferences? referenceSyntax, bool blockCopy = false, bool forceGlobal = false)
    {
        int miWidth = blocks.GetLength(1), miHeight = blocks.GetLength(0);
        var firstModel = header.GlobalMotion[references.First];
        var secondModel = header.GlobalMotion[references.Second];
        var firstGlobal = firstModel.Vector(originX + x * 4, originY + y * 4, width * 4, height * 4,
            header.HighPrecisionMotion, header.IntegerMotion);
        var secondGlobal = secondModel.Vector(originX + x * 4, originY + y * 4, width * 4, height * 4,
            header.HighPrecisionMotion, header.IntegerMotion);
        int count = 0;
        bool newNeighbor = false;
        bool above = Scan(true, 1);
        bool left = Scan(false, 1);
        if (Math.Max(width, height) <= 16) above |= Add(x + width, y - 1, 4);
        int close = (above ? 1 : 0) + (left ? 1 : 0);
        int nearest = count;
        bool closeNew = newNeighbor;
        for (int i = 0; i < nearest; i++) stack[i].Weight += ImmediateWeight;
        int zeroContext = 0;
        if (estimatedMotion is not null) ScanTemporal();
        above |= Add(x - 1, y - 1, 4);
        above |= Scan(true, 3);
        left |= Scan(false, 3);
        if (height > 1) above |= Scan(true, 5);
        if (width > 1) left |= Scan(false, 5);
        int total = (above ? 1 : 0) + (left ? 1 : 0);
        int newContext = close == 0 ? Math.Min(total, 1) : (close == 1 ? 3 : 5) - (closeNew ? 1 : 0);
        int refContext = close == 0 ? total : close == 1 ? 2 + total : 5;
        Sort(0, nearest);
        Sort(nearest, count);
        if (references.IsCompound)
        {
            if (count < 2) ExtraCompound();
        }
        else
        {
            Extra(true);
            Extra(false);
        }
        // Candidate discovery stops at tile edges. A reference picture spans the frame.
        int frameX = originX / 4 + x, frameY = originY / 4 + y;
        int frameColumns = 2 * ((header.Coding.Width + 7) >> 3), frameRows = 2 * ((header.Coding.Height + 7) >> 3);
        int leftEdge = -(frameX + width) * 32 - 128, rightEdge = (frameColumns - frameX) * 32 + 128;
        int topEdge = -(frameY + height) * 32 - 128, bottomEdge = (frameRows - frameY) * 32 + 128;
        for (int i = 0; i < count; i++)
        {
            var vector = stack[i].Vector;
            stack[i].Vector = VideoMotion.FromEighths(Math.Clamp(vector.EighthX, leftEdge, rightEdge),
                Math.Clamp(vector.EighthY, topEdge, bottomEdge), false);
            vector = stack[i].Second;
            stack[i].Second = VideoMotion.FromEighths(Math.Clamp(vector.EighthX, leftEdge, rightEdge),
                Math.Clamp(vector.EighthY, topEdge, bottomEdge), false);
        }

        if (blockCopy)
        {
            var predictor = count == 0 ? default : stack[0].Vector;
            if (predictor == default && count > 1) predictor = stack[1].Vector;
            if (predictor == default)
            {
                int superblock = header.Coding.SuperblockSize;
                predictor = y * 4 < superblock ? new VideoMotion(-(superblock + 256) * 4, 0) : new VideoMotion(0, -superblock * 4);
            }
            VideoMotion displacement = default;
            (blockCopyDelta ??= new(integerPrecision: true, motionLimit: short.MaxValue)).Transfer(reader, null, predictor, ref displacement);
            var prediction = new Prediction(displacement, default, 3, 3, false, false, references, false, false, default, default, default, default);
            predictions.Remember(x, y, width, height, prediction);
            return prediction;
        }

        bool useNew = false, useSecondNew = false, useGlobal = forceGlobal;
        int firstIndex = 0, secondIndex = 0;
        if (references.IsCompound)
        {
            int context = CompoundContexts[(refContext >> 1) * 5 + Math.Min(newContext, 4)];
            int mode = skipMode ? 0 : reader.Read(compoundModes[context]);
            useNew = mode is 3 or 5 or 7;
            useSecondNew = mode is 2 or 4 or 7;
            useGlobal = mode == 6;
            int index = mode is 1 or 4 or 5 ? ReadIndex(1) : mode == 7 ? ReadIndex(0) : 0;
            firstIndex = mode == 2 ? 0 : index;
            secondIndex = mode == 3 ? 0 : index;
        }
        else if (!forceGlobal)
        {
            useNew = reader.Read(newMotion[newContext]) == 0;
            useGlobal = !useNew && reader.Read(globalMotion[zeroContext]) == 0;
            if (useNew) firstIndex = ReadIndex(0);
            else if (!useGlobal && reader.Read(referenceMotion[refContext]) != 0) firstIndex = ReadIndex(1);
        }
        VideoMotion motion = !useGlobal && firstIndex < count ? stack[firstIndex].Vector : firstGlobal;
        VideoMotion second = !useGlobal && secondIndex < count ? stack[secondIndex].Second : secondGlobal;
        if (useNew) delta.Transfer(reader, null, motion, ref motion);
        if (useSecondNew) delta.Transfer(reader, null, second, ref second);
        var intraBlend = !skipMode && !references.IsCompound && header.InterIntraCompound ?
            referenceSyntax!.ReadIntraBlend(reader, width, height) : default;
        WarpedPrediction warp = default;
        int motionMode = skipMode || intraBlend.Active || useGlobal && firstModel.IsAffine && !header.IntegerMotion ? 0 :
            motionModes.Read(reader, x, y, width, height, references, motion, blocks, predictions, out warp);
        WarpedPrediction secondWarp = default;
        if (useGlobal && !header.IntegerMotion && motionMode != 2)
        {
            warp = firstModel.Warp();
            secondWarp = secondModel.Warp();
        }
        var blendMask = references.IsCompound && !skipMode && (header.MaskedCompound || header.JointCompound)
            ? referenceSyntax!.ReadBlend(reader, y > 0 ? predictions[y - 1, x] : default, x > 0 ? predictions[y, x - 1] : default,
                width, height, references, header)
            : default;
        int vertical = header.InterpolationFilter, horizontal = vertical;
        if (vertical < 0)
        {
            bool needsFilter = !skipMode && motionMode != 2 &&
                (!useGlobal || Math.Min(width, height) < 2 || firstModel.IsTranslation || secondModel.IsTranslation);
            vertical = needsFilter ? ReadFilter(verticalAxis: true) : 0;
            horizontal = needsFilter && header.DualFilter ? ReadFilter(verticalAxis: false) : vertical;
        }
        var result = new Prediction(motion, second, horizontal, vertical, useNew || useSecondNew, useGlobal, references, skipMode,
            motionMode == 1, warp, secondWarp, blendMask, intraBlend);
        predictions.Remember(x, y, width, height, result);
        return result;

        int ReadFilter(bool verticalAxis)
        {
            int aboveFilter = y > 0 ? FilterFrom(predictions[y - 1, x], verticalAxis) : 3;
            int leftFilter = x > 0 ? FilterFrom(predictions[y, x - 1], verticalAxis) : 3;
            int context = leftFilter == aboveFilter || aboveFilter == 3 ? leftFilter : leftFilter == 3 ? aboveFilter : 3;
            return reader.Read(filters[context + (references.IsCompound ? 4 : 0) + (verticalAxis ? 0 : 8)]);
        }

        int FilterFrom(Prediction prediction, bool verticalAxis) =>
            prediction.References.First == references.First || prediction.References.Second == references.First ?
                (verticalAxis ? prediction.VerticalFilter : prediction.Filter) : 3;

        int ReadIndex(int start)
        {
            int index = start;
            while (index < start + 2 && index + 1 < count)
            {
                int context = stack[index].Weight < ImmediateWeight ? 2 : stack[index + 1].Weight < ImmediateWeight ? 1 : 0;
                if (reader.Read(drl[context]) == 0) break;
                index++;
            }
            return index;
        }

        bool Add(int px, int py, int weight)
        {
            if ((uint)px >= (uint)miWidth || (uint)py >= (uint)miHeight) return false;
            var prediction = predictions[py, px];
            var pair = prediction.References;
            if (references.IsCompound ? pair != references : pair.First != references.First && pair.Second != references.First) return false;
            VideoMotion first = pair.First == references.First ? prediction.Vector : prediction.SecondVector;
            VideoMotion other = references.IsCompound ? prediction.SecondVector : default;
            if (prediction.UsesGlobalMotion && Math.Min(blocks[py, px].Width, blocks[py, px].Height) >= 2)
            {
                if (firstModel.IsAffine) first = firstGlobal;
                if (secondModel.IsAffine) other = secondGlobal;
            }
            newNeighbor |= prediction.UsesNewVector;
            Insert(first, other, weight);
            return true;
        }

        void Insert(VideoMotion first, VideoMotion other, int weight)
        {
            for (int i = 0; i < count; i++)
                if (stack[i].Vector == first && stack[i].Second == other)
                {
                    stack[i].Weight += weight;
                    return;
                }
            if (count < stack.Length) stack[count++] = new(first, other, weight);
        }

        // Eager on-stack replacement has changed this scan's results on .NET 10.
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        void ScanTemporal()
        {
            int stepX = width >= 16 ? 4 : 2, stepY = height >= 16 ? 4 : 2;
            for (int dy = 0; dy < Math.Min(height, 16); dy += stepY)
                for (int dx = 0; dx < Math.Min(width, 16); dx += stepX)
                    ReadTemporal(dx, dy);
            if (width is >= 2 and < 16 && height is >= 2 and < 16)
            {
                Extend(-2, height);
                Extend(width, height);
                Extend(width, height - 2);
            }

            void Extend(int dx, int dy)
            {
                if ((uint)((x & 15) + dx) < 16 && (uint)((y & 15) + dy) < 16) ReadTemporal(dx, dy);
            }

            void ReadTemporal(int dx, int dy)
            {
                int px = (x + dx) >> 1, py = (y + dy) >> 1;
                bool center = dx == 0 && dy == 0;
                if (center) zeroContext = 1;
                px += originX / 8;
                py += originY / 8;
                if (!estimatedMotion!.TryProject(px, py, -header.ReferenceDistances[references.First], out var first)) return;
                VideoMotion other = default;
                if (references.IsCompound &&
                    !estimatedMotion.TryProject(px, py, -header.ReferenceDistances[references.Second], out other)) return;
                first = LowerPrecision(first);
                other = LowerPrecision(other);
                if (center && Math.Abs(first.EighthX - firstGlobal.EighthX) < 16 && Math.Abs(first.EighthY - firstGlobal.EighthY) < 16 &&
                    Math.Abs(other.EighthX - secondGlobal.EighthX) < 16 && Math.Abs(other.EighthY - secondGlobal.EighthY) < 16) zeroContext = 0;
                Insert(first, other, 2);
            }
        }

        VideoMotion LowerPrecision(VideoMotion vector) => header.HighPrecisionMotion ? vector :
            VideoMotion.FromEighths(Round(vector.EighthX), Round(vector.EighthY), false);

        int Round(int eighths) => header.IntegerMotion ? Math.Sign(eighths) * (((Math.Abs(eighths) + 3) >> 3) << 3) :
            2 * (eighths / 2);

        bool Scan(bool horizontal, int distance)
        {
            int start = horizontal ? x : y, cross = horizontal ? y : x;
            int length = horizontal ? width : height, limit = horizontal ? miWidth : miHeight;
            int end = Math.Min(16, Math.Min(length, limit - start));
            int minimumRun = length >= 16 ? 4 : distance > 1 ? 2 : 1;
            int fixedIndex = cross - distance + (distance > 1 ? cross & 1 : 0);
            if (fixedIndex < 0) return false;
            start += distance > 1 ? 1 - (start & 1) : 0;
            bool found = false;
            for (int i = 0; i < end && start + i < limit;)
            {
                int px = horizontal ? start + i : fixedIndex, py = horizontal ? fixedIndex : start + i;
                IntraBlock neighbor = blocks[py, px];
                int run = Math.Max(minimumRun, Math.Min(length, horizontal ? neighbor.Width : neighbor.Height));
                found |= Add(px, py, run * 2);
                i += run;
            }
            return found;
        }

        void Extra(bool horizontal)
        {
            if ((horizontal ? y : x) == 0) return;
            int limit = ExtraLimit();
            for (int i = 0; i < limit && count < 2;)
            {
                int px = horizontal ? x + i : x - 1, py = horizontal ? y - 1 : y + i;
                IntraBlock neighbor = blocks[py, px];
                var previous = predictions[py, px];
                // A compound neighbour can supply two distinct candidates in one scan step.
                OfferSingle(previous.Vector, previous.References.First);
                OfferSingle(previous.SecondVector, previous.References.Second);
                int run = horizontal ? neighbor.Width : neighbor.Height;
                i += Math.Max(1, run);
            }
        }

        void OfferSingle(VideoMotion candidate, int reference)
        {
            if (reference == 0) return;
            candidate = Sign(candidate, reference, references.First);
            for (int i = 0; i < count; i++)
                if (stack[i].Vector == candidate) return;
            stack[count++] = new(candidate, default, 2);
        }

        int ExtraLimit() => Math.Min(16, Math.Min(Math.Min(width, height), Math.Min(miWidth - x, miHeight - y)));

        VideoMotion Sign(VideoMotion candidate, int from, int to) =>
            header.IsFutureReference[from] == header.IsFutureReference[to] ? candidate :
                VideoMotion.FromEighths(-candidate.EighthX, -candidate.EighthY, false);

        void ExtraCompound()
        {
            var first = new ExtraCandidates();
            var second = new ExtraCandidates();
            for (int pass = 0; pass < 2; pass++)
            {
                if ((pass == 0 ? y : x) == 0) continue;
                for (int i = 0; i < ExtraLimit();)
                {
                    int px = pass == 0 ? x + i : x - 1, py = pass == 0 ? y - 1 : y + i;
                    var previous = predictions[py, px];
                    OfferBoth(previous.References.First, previous.Vector);
                    OfferBoth(previous.References.Second, previous.SecondVector);
                    int run = pass == 0 ? blocks[py, px].Width : blocks[py, px].Height;
                    i += Math.Max(1, run);
                }
            }
            Candidate a = new(first.At(0, firstGlobal), second.At(0, secondGlobal), 2);
            Candidate b = new(first.At(1, firstGlobal), second.At(1, secondGlobal), 2);
            if (count == 1) stack[count++] = a.Vector == stack[0].Vector && a.Second == stack[0].Second ? b : a;
            else
            {
                stack[count++] = a;
                stack[count++] = b;
            }

            void OfferBoth(int reference, VideoMotion candidate)
            {
                if (reference == 0) return;
                first.Offer(reference == references.First, Sign(candidate, reference, references.First));
                second.Offer(reference == references.Second, Sign(candidate, reference, references.Second));
            }
        }

        void Sort(int start, int end)
        {
            for (int i = start + 1; i < end; i++)
            {
                Candidate entry = stack[i];
                int j = i;
                while (j > start && stack[j - 1].Weight < entry.Weight)
                {
                    stack[j] = stack[j - 1];
                    j--;
                }
                stack[j] = entry;
            }
        }
    }

    private sealed class ExtraCandidates
    {
        private readonly VideoMotion[] same = new VideoMotion[2], different = new VideoMotion[2];
        private int sameCount, differentCount;

        internal void Offer(bool matches, VideoMotion vector)
        {
            if (matches)
            {
                if (sameCount < 2) same[sameCount++] = vector;
            }
            else if (differentCount < 2) different[differentCount++] = vector;
        }

        internal VideoMotion At(int index, VideoMotion fallback) => index < sameCount ? same[index] :
            index - sameCount < differentCount ? different[index - sameCount] : fallback;
    }

    private static AdaptiveCdf[] BinaryCdfs(int[] cumulative) =>
        cumulative.Select(value => new AdaptiveCdf([value, 32768])).ToArray();
}
