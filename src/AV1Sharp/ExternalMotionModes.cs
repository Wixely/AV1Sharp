namespace AV1Sharp;

internal sealed class ExternalMotionModes(Av1ExternalInterHeader header, int originX, int originY)
{
    private readonly AdaptiveCdf[] motionMode = MakeMotionCdfs();
    private readonly AdaptiveCdf[] obmc =
        new[] { 16384, 16384, 16384, 10437, 9371, 9301, 17432, 14423, 15142, 25817, 22823, 22083, 30128,
            31014, 31560, 32638, 16384, 16384, 23664, 20901, 24008, 26879 }
        .Select(value => new AdaptiveCdf([value, 32768])).ToArray();
    private readonly WarpedPrediction.Sample[] samples = new WarpedPrediction.Sample[8];

    internal void TransferCdfs(Av1FrameCdfs state, bool save)
    {
        state.Transfer(nameof(motionMode), save, motionMode);
        state.Transfer(nameof(obmc), save, obmc);
    }

    internal int Read(SymbolReader reader, int x, int y, int width, int height, ExternalInterReferences.Pair references,
        VideoMotion vector, IntraBlock[,] blocks, ExternalInterMotion.PredictionMap motion, out WarpedPrediction warp)
    {
        warp = default;
        if (!header.SwitchableMotionMode || references.IsCompound || Math.Min(width, height) < 2) return 0;
        int cols = blocks.GetLength(1), rows = blocks.GetLength(0);
        if (!HasOverlappableNeighbor()) return 0;
        int count = 0, scanned = 0;
        int blockIndex = ResidualTile.IntraBlockIndex(width, height);
        var reference = header.ReferenceSizes[references.First];
        if (header.AllowLocalWarp && !header.IntegerMotion && reference.Width == header.Coding.Width &&
            reference.Height == header.Coding.Height)
        {
            bool topLeft = true, topRight = true;
            if (y > 0)
            {
                int above = blocks[y - 1, x].Width;
                if (above >= width)
                {
                    int offset = -(x & (above - 1));
                    topLeft = offset == 0;
                    topRight = offset + above <= width;
                    Add(x, y - 1);
                }
                else
                    for (int col = x; col < Math.Min(cols, x + width); col += Math.Max(1, (int)blocks[y - 1, col].Width))
                        Add(col, y - 1);
            }
            if (x > 0)
            {
                int left = blocks[y, x - 1].Height;
                if (left >= height)
                {
                    topLeft &= (y & (left - 1)) == 0;
                    Add(x - 1, y);
                }
                else
                    for (int row = y; row < Math.Min(rows, y + height); row += Math.Max(1, (int)blocks[row, x - 1].Height))
                        Add(x - 1, row);
            }
            if (topLeft) Add(x - 1, y - 1);
            if (topRight && Math.Max(width, height) <= 16) Add(x + width, y - 1);
            if (count == 0 && scanned != 0) count = 1;
        }
        int mode = reader.Read(count == 0 ? obmc[blockIndex] : motionMode[blockIndex]);
        if (mode == 2) warp = WarpedPrediction.Fit(samples.AsSpan(0, count), originX + x * 4, originY + y * 4, width * 4, height * 4, vector);
        return mode;

        bool HasOverlappableNeighbor()
        {
            if (y > 0)
                for (int col = x; col < Math.Min(cols, x + width); col += 2)
                    if (!motion[y - 1, col | 1].References.IsIntra) return true;
            if (x > 0)
                for (int row = y; row < Math.Min(rows, y + height); row += 2)
                    if (!motion[row | 1, x - 1].References.IsIntra) return true;
            return false;
        }

        void Add(int col, int row)
        {
            if (scanned == samples.Length || (uint)col >= (uint)cols || (uint)row >= (uint)rows ||
                motion[row, col].References != references || motion[row, col].IntraBlend.Active) return;
            var geometry = blocks[row, col];
            var neighbor = motion[row, col].Vector;
            int difference = Math.Abs(vector.EighthX - neighbor.EighthX) + Math.Abs(vector.EighthY - neighbor.EighthY);
            bool valid = difference <= Math.Clamp(4 * Math.Max(width, height), 16, 112);
            scanned++;
            if (!valid && scanned > 1) return;
            int midX = (col & ~(geometry.Width - 1)) * 4 + geometry.Width * 2 - 1;
            int midY = (row & ~(geometry.Height - 1)) * 4 + geometry.Height * 2 - 1;
            samples[count] = new(originX + midX, originY + midY, neighbor);
            if (valid) count++;
        }
    }

    private static AdaptiveCdf[] MakeMotionCdfs()
    {
        int[] values = [10923, 21845, 10923, 21845, 10923, 21845, 7651, 24760, 4738, 24765, 5391, 25528,
            19419, 26810, 5123, 23606, 11606, 24308, 26260, 29116, 20360, 28062, 21679, 26830, 29516, 30701,
            28898, 30397, 30878, 31335, 32507, 32558, 10923, 21845, 10923, 21845, 28799, 31390, 26431, 30774,
            28973, 31594, 29742, 31203];
        return Enumerable.Range(0, values.Length / 2)
            .Select(i => new AdaptiveCdf([values[i * 2], values[i * 2 + 1], 32768])).ToArray();
    }
}
