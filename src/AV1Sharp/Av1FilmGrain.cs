namespace AV1Sharp;

internal sealed record Av1FilmGrain(int Seed, Av1FilmGrain.Plane Luma, Av1FilmGrain.Plane U, Av1FilmGrain.Plane V,
    bool ChromaFromLuma, int ScalingShift, int Lag, int CoefficientShift, int GrainShift, bool Overlap, bool Restricted)
{
    internal readonly record struct Point(int Sample, int Scale);
    internal readonly record struct Plane(Point[] Points, int[] Coefficients, int SampleWeight = 0, int LumaWeight = 0, int Offset = 0);

    internal static Av1FilmGrain? Read(ref AvifDecoder.Bits bits, Av1ColorConfiguration color, bool inter,
        Av1FilmGrain?[]? referenceGrain = null, int[]? slots = null)
    {
        if (!bits.Flag()) return null;
        int seed = bits.Take(16);
        if (inter && !bits.Flag())
        {
            int slot = bits.Take(3);
            AvifDecoder.Require(slots!.Contains(slot));
            var previous = referenceGrain![slot];
            return previous is null ? null : previous with { Seed = seed };
        }

        Point[] luma = ReadPoints(ref bits, 14);
        bool chromaFromLuma = !color.Monochrome && bits.Flag();
        bool explicitChroma = !color.Monochrome && !chromaFromLuma &&
            (!color.SubsamplingX || !color.SubsamplingY || luma.Length > 0);
        Point[] cb = explicitChroma ? ReadPoints(ref bits, 10) : [];
        Point[] cr = explicitChroma ? ReadPoints(ref bits, 10) : [];
        if (color.SubsamplingX && color.SubsamplingY) AvifDecoder.Require((cb.Length == 0) == (cr.Length == 0));
        int scale = bits.Take(2) + 8;
        int lag = bits.Take(2);
        int lumaCount = 2 * lag * (lag + 1), chromaCount = lumaCount + (luma.Length > 0 ? 1 : 0);
        var lumaPlane = new Plane(luma, luma.Length > 0 ? ReadCoefficients(ref bits, lumaCount) : []);
        int[] cbCoefficients = chromaFromLuma || cb.Length > 0 ? ReadCoefficients(ref bits, chromaCount) : [];
        int[] crCoefficients = chromaFromLuma || cr.Length > 0 ? ReadCoefficients(ref bits, chromaCount) : [];
        int shift = bits.Take(2) + 6, grain = bits.Take(2);
        var cbPlane = ReadChroma(ref bits, cb, cbCoefficients);
        var crPlane = ReadChroma(ref bits, cr, crCoefficients);
        return new(seed, lumaPlane, cbPlane, crPlane, chromaFromLuma, scale, lag, shift, grain, bits.Flag(), bits.Flag());

        static Plane ReadChroma(ref AvifDecoder.Bits bits, Point[] points, int[] coefficients) =>
            points.Length == 0 ? new(points, coefficients) :
                new(points, coefficients, bits.Take(8) - 128, bits.Take(8) - 128, bits.Take(9) - 256);

        static Point[] ReadPoints(ref AvifDecoder.Bits bits, int limit)
        {
            int count = bits.Take(4);
            AvifDecoder.Require(count <= limit);
            var points = new Point[count];
            for (int i = 0; i < count; i++)
            {
                points[i] = new(bits.Take(8), bits.Take(8));
                AvifDecoder.Require(i == 0 || points[i].Sample > points[i - 1].Sample);
            }
            return points;
        }

        static int[] ReadCoefficients(ref AvifDecoder.Bits bits, int count)
        {
            var coefficients = new int[count];
            for (int i = 0; i < count; i++) coefficients[i] = bits.Take(8) - 128;
            return coefficients;
        }
    }

    internal void Apply(byte[] samples, int width, int height, Av1ColorConfiguration color)
    {
        int depth = color.BitDepth, depthShift = depth - 8, bytes = depth > 8 ? 2 : 1;
        int sampleMax = (1 << depth) - 1;
        int min = Restricted ? 16 << depthShift : 0;
        int lumaMax = Restricted ? 235 << depthShift : sampleMax;
        int chromaMax = Restricted && color.Matrix != 0 ? 240 << depthShift : lumaMax;
        int grainCenter = 128 << depthShift;
        int subX = color.SubsamplingX ? 1 : 0, subY = color.SubsamplingY ? 1 : 0;
        int area = width * height, chromaArea = ((width + subX) >> subX) * ((height + subY) >> subY);
        int[] lumaGrain = Generate(Luma, Seed, 82, 73, 0, 0, null);
        if (!color.Monochrome)
        {
            Add(U, Seed ^ 0xb524, area, subX, subY, chromaMax, chroma: true);
            Add(V, Seed ^ 0x49d8, area + chromaArea, subX, subY, chromaMax, chroma: true);
        }
        Add(Luma, Seed, 0, 0, 0, lumaMax, chroma: false);

        int[] Generate(Plane plane, int seed, int grainWidth, int grainHeight, int sx, int sy, int[]? luma)
        {
            var values = new int[grainWidth * grainHeight];
            for (int i = 0; i < values.Length; i++)
                values[i] = Round(FilmGrainGaussian.Values[Random(ref seed, 11)], 12 - depth + GrainShift);
            for (int row = 3; row < grainHeight; row++)
                for (int col = 3; col < grainWidth - 3; col++)
                {
                    int at = row * grainWidth + col, index = 0, sum = 0;
                    for (int dy = -Lag; dy <= 0; dy++)
                        for (int dx = -Lag; dx <= (dy == 0 ? -1 : Lag); dx++)
                            if (index < plane.Coefficients.Length)
                                sum += values[at + dy * grainWidth + dx] * plane.Coefficients[index++];
                    if (luma is not null && Luma.Points.Length > 0)
                    {
                        int lx = ((col - 3) << sx) + 3, ly = ((row - 3) << sy) + 3, average = 0;
                        for (int dy = 0; dy <= sy; dy++)
                            for (int dx = 0; dx <= sx; dx++)
                                average += luma[(ly + dy) * 82 + lx + dx];
                        sum += Round(average, sx + sy) * plane.Coefficients[index];
                    }
                    values[at] = ClipGrain(values[at] + Round(sum, CoefficientShift));
                }
            return values;
        }

        void Add(Plane plane, int noiseSeed, int offset, int sx, int sy, int maximum, bool chroma)
        {
            if (plane.Points.Length == 0 && !(chroma && ChromaFromLuma)) return;
            int grainWidth = sx == 0 ? 82 : 44, grainHeight = sy == 0 ? 73 : 38;
            var noise = chroma ? Generate(plane, noiseSeed, grainWidth, grainHeight, sx, sy, lumaGrain) : lumaGrain;
            var scales = BuildScale(chroma && ChromaFromLuma ? Luma.Points : plane.Points);
            int w = (width + sx) >> sx, h = (height + sy) >> sy;
            int blockWidth = 32 >> sx, blockHeight = 32 >> sy, overlapWidth = 2 >> sx, overlapHeight = 2 >> sy;
            int columns = ((w + blockWidth - 1) / blockWidth) * blockWidth + overlapWidth;
            var stripe = new int[columns * (blockHeight + overlapHeight)];
            var previous = new int[columns * overlapHeight];
            for (int top = 0, stripeIndex = 0; top < h; top += blockHeight, stripeIndex++)
            {
                int seed = Seed ^ (((stripeIndex * 37 + 178) & 255) << 8) ^ ((stripeIndex * 173 + 105) & 255);
                for (int left = 0; left < w; left += blockWidth)
                {
                    int random = Random(ref seed, 8);
                    int gx = sx == 0 ? 9 + (random >> 4) * 2 : 6 + (random >> 4);
                    int gy = sy == 0 ? 9 + (random & 15) * 2 : 6 + (random & 15);
                    for (int y = 0; y < blockHeight + overlapHeight; y++)
                        for (int x = 0; x < blockWidth + overlapWidth; x++)
                        {
                            int i = y * columns + left + x;
                            int value = noise[(gy + y) * grainWidth + gx + x];
                            stripe[i] = Overlap && left > 0 && x < overlapWidth ? Blend(stripe[i], value, overlapWidth, x) : value;
                        }
                }
                for (int row = 0; row < Math.Min(blockHeight, h - top); row++)
                    for (int x = 0; x < w; x++)
                    {
                        int i = row * columns + x;
                        int value = Overlap && top > 0 && row < overlapHeight ? Blend(previous[i], stripe[i], overlapHeight, row) : stripe[i];
                        int at = offset + (top + row) * w + x;
                        int sample = AvifDecoder.ReadSample(samples, at, bytes), index = sample;
                        if (chroma)
                        {
                            int lumaX = x << sx, lumaRow = ((top + row) << sy) * width;
                            int luma = AvifDecoder.ReadSample(samples, lumaRow + lumaX, bytes);
                            if (sx != 0)
                                luma = Round(luma + AvifDecoder.ReadSample(samples, lumaRow + Math.Min(lumaX + 1, width - 1), bytes), 1);
                            index = ChromaFromLuma ? luma : Math.Clamp(
                                ((luma * plane.LumaWeight + sample * plane.SampleWeight) >> 6) + (plane.Offset << depthShift), 0, sampleMax);
                        }
                        int weight = InterpolatedScale(scales, index, depthShift);
                        int result = Math.Clamp(sample + Round(value * weight, ScalingShift), min, maximum);
                        samples[at * bytes] = (byte)result;
                        if (bytes == 2) samples[at * bytes + 1] = (byte)(result >> 8);
                    }
                if (Overlap) stripe.AsSpan(blockHeight * columns, previous.Length).CopyTo(previous);
            }
        }

        int ClipGrain(int value) => Math.Clamp(value, -grainCenter, grainCenter - 1);
        int Blend(int prior, int current, int length, int step) => ClipGrain(Round(length == 1 ?
            23 * prior + 22 * current : step == 0 ? 27 * prior + 17 * current : 17 * prior + 27 * current, 5));
    }

    private static int[] BuildScale(Point[] points)
    {
        var scale = new int[256];
        if (points.Length == 0) return scale;
        scale.AsSpan(0, points[0].Sample).Fill(points[0].Scale);
        for (int i = 1; i < points.Length; i++)
        {
            var left = points[i - 1];
            var right = points[i];
            int width = right.Sample - left.Sample;
            int step = (right.Scale - left.Scale) * ((65536 + width / 2) / width);
            for (int x = 0; x < width; x++) scale[left.Sample + x] = left.Scale + Round(x * step, 16);
        }
        scale.AsSpan(points[^1].Sample).Fill(points[^1].Scale);
        return scale;
    }

    private static int InterpolatedScale(int[] scale, int sample, int shift)
    {
        int index = sample >> shift;
        if (shift == 0 || index == 255) return scale[index];
        int fraction = sample - (index << shift);
        return scale[index] + Round((scale[index + 1] - scale[index]) * fraction, shift);
    }

    private static int Random(ref int state, int bits)
    {
        int feedback = (state ^ (state >> 1) ^ (state >> 3) ^ (state >> 12)) & 1;
        state = (state >> 1) | (feedback << 15);
        return state >> (16 - bits);
    }

    private static int Round(int value, int shift) => shift == 0 ? value : (value + (1 << (shift - 1))) >> shift;
}
