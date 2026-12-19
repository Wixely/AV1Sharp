namespace AV1Sharp;

// Spatial reference candidates for the encoder's single-tile, non-temporal prediction modes.
internal sealed class CompoundMvStack(bool mixed = false, bool oppositeReferences = false)
{
    internal readonly record struct Prediction(CompoundVideoMode.ReferencePair Pair, VideoMotion Past, VideoMotion Future,
        bool Local = false, int FirstWeight = 0, int DifferenceMask = 0);
    internal readonly record struct Result(int ModeContext, int DrlContext, VideoMotion Past, VideoMotion Future,
        int Count, int NewContext, int RefContext);
    private record struct Entry(VideoMotion Past, VideoMotion Future, int Weight);

    private readonly Entry[] entries = new Entry[8];

    internal static VideoMotion ClampToBlock(VideoMotion motion, int x, int y, int units, int columns, int rows)
    {
        const int eighthsPerUnit = 8 * 8;
        const int border = 16 * 8;
        int left = x * eighthsPerUnit, top = y * eighthsPerUnit;
        int extent = units * eighthsPerUnit;
        return VideoMotion.FromEighths(
            Math.Clamp(motion.EighthX, -(left + extent + border), columns * eighthsPerUnit - left + border),
            Math.Clamp(motion.EighthY, -(top + extent + border), rows * eighthsPerUnit - top + border), motion.Older);
    }

    internal Result Find(int[,] segments, int[,] sizes, Prediction[,] predictions, VideoMotion[] globals,
        CompoundVideoMode.ReferencePair pair, int x, int y, int units)
    {
        int count = 0;
        bool single = pair.Future < 0;
        bool foundNew = false;
        bool above = Scan(y - 1, x, true);
        bool left = Scan(y, x - 1, false);
        above |= Add(x + units, y - 1, 4);
        int close = (above ? 1 : 0) + (left ? 1 : 0);
        int nearest = count;
        bool closeNew = foundNew;
        for (int i = 0; i < nearest; i++) entries[i].Weight += 640;

        above |= Add(x - 1, y - 1, 4);
        above |= Scan(y - 2, x, true);
        left |= Scan(y, x - 2, false);
        above |= Scan(y - 3, x, true);
        left |= Scan(y, x - 3, false);
        int total = (above ? 1 : 0) + (left ? 1 : 0);

        int newContext = close == 0 ? Math.Min(total, 1) : close == 1 ? 3 : closeNew ? 4 : 5;
        if (close == 1 && closeNew) newContext--;
        int refContext = close == 0 ? total : close == 1 ? 2 + total : 5;
        int modeContext = (refContext >> 1) switch
        {
            0 => newContext == 0 ? 0 : 1,
            1 => Math.Min(4, newContext + 1),
            _ => newContext < 2 ? 4 : Math.Min(7, newContext + 3)
        };

        // AV1 sorts the immediate and more distant groups separately.
        Sort(0, nearest);
        Sort(nearest, count);
        if (single)
        {
            if (count < 2)
            {
                for (int i = 0; y > 0 && i < units && count < 2; i += Math.Max(1, sizes[y - 1, x + i]))
                    AddSingleExtra(x + i, y - 1);
                for (int i = 0; x > 0 && i < units && count < 2; i += Math.Max(1, sizes[y + i, x - 1]))
                    AddSingleExtra(x - 1, y + i);
            }
            int context = nearest == 0 ? 2 : nearest == 1 ? 1 : 0;
            return new(modeContext, context, count == 0 ? globals[pair.Past] : entries[0].Past, default, count, newContext, refContext);
        }
        if (count != 0)
        {
            int drlContext = nearest == 0 ? 2 : nearest == 1 ? 1 : 0;
            return new(modeContext, drlContext, entries[0].Past, entries[0].Future, Math.Max(2, count), newContext, refContext);
        }

        // If the exact stack is empty, the first extra candidate in each list is
        // the first same-reference vector, or the first different-reference vector.
        VideoMotion? samePast = null, sameFuture = null, diffPast = null, diffFuture = null;
        for (int i = 0; y > 0 && i < units; i += Math.Max(1, sizes[y - 1, x + i]))
            Extra(x + i, y - 1);
        for (int i = 0; x > 0 && i < units; i += Math.Max(1, sizes[y + i, x - 1]))
            Extra(x - 1, y + i);
        return new(modeContext, 2, samePast ?? diffPast ?? globals[pair.Past], sameFuture ?? diffFuture ?? globals[pair.Future],
            2, newContext, refContext);

        bool Add(int px, int py, int weight)
        {
            if ((uint)px >= (uint)sizes.GetLength(1) || (uint)py >= (uint)sizes.GetLength(0) ||
                sizes[py, px] == 0) return false;
            int segment = segments[py, px];
            if (!single && segment != 7) return false;
            Prediction block = segment == 7 ? predictions[py, px] : new(new(segment, -1), globals[segment], default);
            if (mixed && single && block.Pair.Future >= 0)
            {
                if (block.Pair.Past == pair.Past) block = block with { Pair = pair, Future = default };
                else if (block.Pair.Future == pair.Past)
                    block = block with { Pair = pair, Past = block.Future, Future = default };
            }
            if (block.Pair != pair) return false;
            foundNew |= block.Local;
            for (int i = 0; i < count; i++)
                if (entries[i].Past == block.Past && entries[i].Future == block.Future)
                {
                    entries[i].Weight += weight;
                    return true;
                }
            if (count < entries.Length) entries[count++] = new(block.Past, block.Future, weight);
            return true;
        }

        void AddSingleExtra(int px, int py)
        {
            int segment = segments[py, px];
            var stored = predictions[py, px];
            if (segment == 7 && stored.Pair.Past < 0) return;
            var motion = segment == 7 || (segment == VideoGlobalMotion.Segment && stored.Pair.Past == segment)
                ? stored.Past : globals[segment];
            OfferSingle(motion);
            if (mixed && count < 2 && segment == 7 && stored.Pair.Future >= 0)
                OfferSingle(stored.Future);
        }

        void OfferSingle(VideoMotion motion)
        {
            bool older = globals[pair.Past].Older;
            motion = oppositeReferences && motion.Older != older
                ? VideoMotion.FromEighths(-motion.EighthX, -motion.EighthY, older)
                : motion with { Older = older };
            for (int i = 0; i < count; i++)
                if (entries[i].Past == motion) return;
            entries[count++] = new(motion, default, 2);
        }

        bool Scan(int row, int col, bool horizontal)
        {
            if (row < 0 || col < 0) return false;
            bool found = false;
            for (int i = 0; i < units;)
            {
                int px = col + (horizontal ? i : 0), py = row + (horizontal ? 0 : i);
                int run = Math.Max(1, Math.Min(units, sizes[py, px]));
                found |= Add(px, py, run * 4);
                i += run;
            }
            return found;
        }

        void Sort(int start, int end)
        {
            for (int i = start + 1; i < end; i++)
            {
                Entry entry = entries[i];
                int j = i;
                while (j > start && entries[j - 1].Weight < entry.Weight)
                {
                    entries[j] = entries[j - 1];
                    j--;
                }
                entries[j] = entry;
            }
        }

        void Extra(int px, int py)
        {
            int segment = segments[py, px];
            if (segment == 7)
            {
                Prediction block = predictions[py, px];
                Offer(block.Pair.Past, block.Past);
                if (!mixed || block.Pair.Future >= 0) Offer(block.Pair.Future, block.Future);
            }
            else Offer(segment, globals[segment]);
        }

        void Offer(int reference, VideoMotion motion)
        {
            if (reference == pair.Past) samePast ??= motion;
            else diffPast ??= motion.Older ? VideoMotion.FromEighths(-motion.EighthX, -motion.EighthY, false) : motion;
            if (reference == pair.Future) sameFuture ??= motion;
            else diffFuture ??= motion.Older ? motion : VideoMotion.FromEighths(-motion.EighthX, -motion.EighthY, true);
        }
    }
}
