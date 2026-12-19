namespace AV1Sharp;

internal static class Av1LosslessLevel
{
    private readonly record struct Limit(int Level, int PictureSize, long DisplayRate, int HeaderRate,
        int MainBitsPerSecond, int HighBitsPerSecond, int MainCompression, int HighCompression);

    // AV1 Annex A.
    private static readonly Limit[] Limits =
    [
        new(0, 147456, 4423680, 150, 1500000, 0, 2, 0),
        new(1, 278784, 8363520, 150, 3000000, 0, 2, 0),
        new(4, 665856, 19975680, 150, 6000000, 0, 2, 0),
        new(5, 1065024, 31950720, 150, 10000000, 0, 2, 0),
        new(8, 2359296, 70778880, 300, 12000000, 30000000, 4, 4),
        new(9, 2359296, 141557760, 300, 20000000, 50000000, 4, 4),
        new(12, 8912896, 267386880, 300, 30000000, 100000000, 6, 4),
        new(13, 8912896, 534773760, 300, 40000000, 160000000, 8, 4),
        new(14, 8912896, 1069547520, 300, 60000000, 240000000, 8, 4),
        new(16, 35651584, 1069547520, 300, 60000000, 240000000, 8, 4),
        new(17, 35651584, 2139095040, 300, 100000000, 480000000, 8, 4),
        new(18, 35651584, 4278190080L, 300, 160000000, 800000000, 8, 4),
    ];

    internal static int SelectStill(int width, int height, int profile, int codedBytes, Av1TileLayout? layout)
    {
        int area = width * height;
        int profileFactor = profile == 0 ? 15 : profile == 1 ? 30 : 36;
        long uncompressedBytes = (long)area * profileFactor >> 3;
        long compressedBytes = Math.Max(0, codedBytes - 128);
        if (width < 16 || height < 16 || 4 * compressedBytes > 5 * uncompressedBytes)
            return 31;
        if (layout is not null)
            for (int i = 0; i < layout.Count; i++)
            {
                var (_, _, tileWidth, tileHeight) = layout.Bounds(i);
                if (tileWidth < 8 || tileHeight < 8) return 31;
            }
        double bits = codedBytes * 8d / (profile + 1);
        foreach (var limit in Limits)
        {
            var (widthLimit, heightLimit, tileLimit) = GeometryLimits(limit.Level);
            if (area <= limit.PictureSize && width <= widthLimit && height <= heightLimit &&
                (layout?.Count ?? 1) <= tileLimit && (layout?.Columns ?? 1) <= ColumnLimit(limit.Level) && bits <= limit.MainBitsPerSecond)
                return limit.Level;
        }
        return 31;
    }

    internal static (int Level, bool HighTier) Select(Av1IvfInfo info, int profile, int packetBudget, Av1TileLayout layout)
    {
        double framesPerSecond = (double)info.TimeBaseDenominator / info.TimeBaseNumerator;
        int area = info.Width * info.Height;
        double sampleRate = area * framesPerSecond;
        double compression = (area * (profile == 0 ? 15 : profile == 1 ? 30 : 36) >> 3) / (double)(packetBudget - 128);
        double bitrate = packetBudget * 8d * Math.Max(1, framesPerSecond) / (profile + 1);
        if (Math.Min(info.Width, info.Height) < 16 || framesPerSecond > 300)
            return (31, false);
        for (int i = 0; i < layout.Count; i++)
        {
            var (_, _, tileWidth, tileHeight) = layout.Bounds(i);
            int paddedWidth = (tileWidth + 3) & ~3, paddedHeight = (tileHeight + 3) & ~3;
            if (tileWidth < 8 || tileHeight < 8 || paddedWidth * paddedHeight * framesPerSecond > 588251136)
                return (31, false);
        }

        foreach (var limit in Limits)
        {
            var (widthLimit, heightLimit, maximumTiles) = GeometryLimits(limit.Level);
            if (info.Width > widthLimit || info.Height > heightLimit) continue;
            if (layout.Columns > ColumnLimit(limit.Level) || layout.Count > maximumTiles ||
                framesPerSecond * layout.Count > maximumTiles * 120) continue;
            if (area > limit.PictureSize || sampleRate > limit.DisplayRate || framesPerSecond > limit.HeaderRate) continue;
            double speed = sampleRate / limit.DisplayRate;
            if (bitrate <= limit.MainBitsPerSecond && compression >= Math.Max(.8, limit.MainCompression * speed))
                return (limit.Level, false);
            if (bitrate <= limit.HighBitsPerSecond && compression >= Math.Max(.8, limit.HighCompression * speed))
                return (limit.Level, true);
        }
        return (31, false);
    }

    private static (int Width, int Height, int Tiles) GeometryLimits(int level) => level switch
    {
        0 => (2048, 1152, 8),
        1 => (2816, 1584, 8),
        4 => (4352, 2448, 16),
        5 => (5504, 3096, 16),
        < 12 => (6144, 3456, 32),
        < 16 => (8192, 4352, 64),
        _ => (16384, 8704, 128)
    };

    private static int ColumnLimit(int level) => level < 4 ? 4 : level < 8 ? 6 : level < 16 ? 8 : 16;
}
