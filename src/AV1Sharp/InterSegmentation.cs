using static AV1Sharp.AvifDecoder;

namespace AV1Sharp;

internal sealed partial class ResidualTile
{
    private sealed class InterSegmentation(Av1IntraHeader coding, byte[,]? previous, byte[,] current,
        AdaptiveCdf[] spatialCdfs, int tileWidth, int tileHeight, int originX, int originY)
    {
        private readonly byte[,]? previousMap = previous is not null && previous.GetLength(0) == current.GetLength(0) &&
            previous.GetLength(1) == current.GetLength(1) ? previous : null;
        private readonly AdaptiveCdf[] predictedCdfs = BinaryCdfs([16384, 16384, 16384]);
        private readonly byte[] above = new byte[tileWidth];
        private readonly byte[] left = new byte[tileHeight];

        internal void TransferCdfs(Av1FrameCdfs state, bool save) => state.Transfer(nameof(predictedCdfs), save, predictedCdfs);

        internal int Read(SymbolReader reader, int x, int y, int width, int height, bool skipped)
        {
            int endX = Math.Min(x + width, tileWidth), endY = Math.Min(y + height, tileHeight);
            int segment;
            bool predict = false;
            if (coding.UpdateSegmentMap && coding.PredictSegmentMap && !skipped)
                predict = reader.Read(predictedCdfs[(y > 0 ? above[x] : 0) + (x > 0 ? left[y] : 0)]) != 0;
            if (!coding.UpdateSegmentMap || predict)
            {
                segment = 0;
                if (previousMap is not null)
                {
                    segment = 7;
                    for (int row = y; row < endY; row++)
                        for (int col = x; col < endX; col++)
                            segment = Math.Min(segment, previousMap[originY + row, originX + col]);
                }
            }
            else
            {
                var (prediction, context) = SegmentContext(x > 0 ? current[originY + y, originX + x - 1] : -1,
                    y > 0 ? current[originY + y - 1, originX + x] : -1,
                    x > 0 && y > 0 ? current[originY + y - 1, originX + x - 1] : -1);
                segment = prediction;
                if (!skipped)
                {
                    int symbol = reader.Read(spatialCdfs[context]);
                    Require(symbol < coding.ActiveSegments);
                    segment = Deinterleave(symbol, prediction, coding.ActiveSegments);
                }
            }
            for (int row = y; row < endY; row++)
                for (int col = x; col < endX; col++)
                    current[originY + row, originX + col] = (byte)segment;
            if (coding.PredictSegmentMap)
            {
                above.AsSpan(x, endX - x).Fill(predict ? (byte)1 : (byte)0);
                left.AsSpan(y, endY - y).Fill(predict ? (byte)1 : (byte)0);
            }
            return segment;
        }
    }
}
