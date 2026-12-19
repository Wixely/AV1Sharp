namespace AV1Sharp;

internal sealed class Av1MotionField(int width, int height, int alternateOrderHint)
{
    private readonly record struct Sample(short X, short Y, byte Distance);
    private readonly Sample[,] samples = new Sample[height, width];
    internal int AlternateOrderHint { get; } = alternateOrderHint;

    internal void Remember(int x, int y, VideoMotion vector, int distance)
    {
        if (distance is > 0 and <= 31 && Math.Abs(vector.EighthX) <= 4095 && Math.Abs(vector.EighthY) <= 4095)
            samples[y, x] = new((short)vector.EighthX, (short)vector.EighthY, (byte)distance);
    }

    internal bool TryProject(int x, int y, int distance, out VideoMotion vector)
    {
        vector = default;
        if ((uint)y >= (uint)samples.GetLength(0) || (uint)x >= (uint)samples.GetLength(1)) return false;
        var sample = samples[y, x];
        if (sample.Distance == 0) return false;
        vector = ProjectVector(sample, distance);
        return true;
    }

    internal static Av1MotionField Estimate(Av1ExternalInterHeader header, Av1MotionField?[] references, int width, int height)
    {
        var field = new Av1MotionField(width, height, 0);
        var last = references[header.Slots[0]];
        if (last is not null && last.AlternateOrderHint != header.ReferenceOrderHints[4]) Project(1, -1);
        int remaining = 1;
        if (header.IsFutureReference[5] && Project(5, 1)) remaining--;
        if (header.IsFutureReference[6] && Project(6, 1)) remaining--;
        if (header.IsFutureReference[7] && remaining >= 0 && Project(7, 1)) remaining--;
        if (remaining >= 0) Project(2, -1);
        return field;

        bool Project(int reference, int sign)
        {
            var source = references[header.Slots[reference - 1]];
            if (source is null || source.samples.GetLength(0) != height || source.samples.GetLength(1) != width) return false;
            int distance = header.ReferenceDistances[reference];
            if (Math.Abs(distance) > 31) return true;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    var sample = source.samples[y, x];
                    if (sample.Distance == 0) continue;
                    var vector = ProjectVector(sample, distance * sign);
                    int px = x + sign * (vector.EighthX / 64), py = y + sign * (vector.EighthY / 64);
                    int baseX = x & ~7, baseY = y & ~7;
                    if ((uint)px < (uint)width && (uint)py < (uint)height &&
                        px >= baseX - 8 && px < baseX + 16 && py >= baseY && py < baseY + 8)
                        field.samples[py, px] = sample;
                }
            return true;
        }
    }

    private static VideoMotion ProjectVector(Sample sample, int distance)
    {
        int scale = Math.Clamp(distance, -31, 31) * (16384 / sample.Distance);
        return VideoMotion.FromEighths(Round(sample.X * scale), Round(sample.Y * scale), false);

        static int Round(int value) => Math.Clamp(Math.Sign(value) * ((Math.Abs(value) + 8192) >> 14), -16383, 16383);
    }
}
