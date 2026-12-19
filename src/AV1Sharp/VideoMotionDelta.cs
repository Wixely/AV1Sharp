using System.Numerics;

namespace AV1Sharp;

// AV1 motion-vector differences for fractional motion.
internal sealed class VideoMotionDelta(bool highPrecision = false, bool integerPrecision = false,
    int motionLimit = 2 * VideoMotion.MaximumFarLocalTranslation)
{
    private static readonly int[] OffsetCumulative = [17408, 17920, 18944, 20480, 22528, 24576, 28672, 29952, 29952, 30720];
    private readonly AdaptiveCdf joint = new([4096, 11264, 19328, 32768]);
    private readonly Component vertical = new();
    private readonly Component horizontal = new();
    internal double CodedBits { get; private set; }

    internal void TransferCdfs(Av1FrameCdfs state, bool save)
    {
        state.Transfer(nameof(joint), save, joint);
        vertical.TransferCdfs(state, save, nameof(vertical));
        horizontal.TransferCdfs(state, save, nameof(horizontal));
    }

    internal double Transfer(SymbolReader? reader, SymbolWriter? writer, VideoMotion predictor, ref VideoMotion motion)
    {
        int dy = motion.EighthY - predictor.EighthY, dx = motion.EighthX - predictor.EighthX;
        double before = reader?.EstimatedBitCount ?? writer?.EstimatedBitCount ?? 0;
        double bits = 0;
        int which = Symbol(joint, (dy != 0 ? 2 : 0) | (dx != 0 ? 1 : 0), reader, writer, ref bits);
        dy = (which & 2) != 0 ? vertical.Transfer(reader, writer, dy, highPrecision, integerPrecision, ref bits) : 0;
        dx = (which & 1) != 0 ? horizontal.Transfer(reader, writer, dx, highPrecision, integerPrecision, ref bits) : 0;
        motion = VideoMotion.FromEighths(predictor.EighthX + dx, predictor.EighthY + dy, predictor.Older);
        AvifDecoder.Require(Math.Abs(motion.EighthX) <= motionLimit && Math.Abs(motion.EighthY) <= motionLimit);
        if (reader is not null) CodedBits += reader.EstimatedBitCount - before;
        else if (writer is not null) CodedBits += writer.EstimatedBitCount - before;
        return bits;
    }

    private sealed class Component
    {
        private readonly AdaptiveCdf sign = new([16384, 32768]);
        private readonly AdaptiveCdf classes = new([28672, 30976, 31858, 32320, 32551, 32656, 32740, 32757, 32762, 32767, 32768]);
        private readonly AdaptiveCdf classZero = new([27648, 32768]);
        private readonly AdaptiveCdf[] classZeroFraction =
            [new([16384, 24576, 26624, 32768]), new([12288, 21248, 24128, 32768])];
        private readonly AdaptiveCdf fraction = new([8192, 17408, 21248, 32768]);
        private readonly AdaptiveCdf classZeroHigh = new([20480, 32768]);
        private readonly AdaptiveCdf high = new([16384, 32768]);
        private readonly AdaptiveCdf[] offset = OffsetCumulative.Select(value => new AdaptiveCdf([value, 32768])).ToArray();

        internal void TransferCdfs(Av1FrameCdfs state, bool save, string axis)
        {
            state.Transfer(axis + nameof(sign), save, sign, classes, classZero, fraction, classZeroHigh, high);
            state.Transfer(axis + nameof(classZeroFraction), save, classZeroFraction);
            state.Transfer(axis + nameof(offset), save, offset);
        }

        internal int Transfer(SymbolReader? reader, SymbolWriter? writer, int eighths, bool highPrecision, bool integerPrecision,
            ref double bits)
        {
            int magnitude = Math.Abs(eighths) - 1;
            int signBit = Symbol(sign, eighths < 0 ? 1 : 0, reader, writer, ref bits);
            int kind = Symbol(classes, magnitude < 16 ? 0 : BitOperations.Log2((uint)magnitude) - 3, reader, writer, ref bits);
            int baseValue = kind == 0 ? 0 : 8 << kind;
            int remainder = magnitude - baseValue;
            int whole = remainder >> 3;
            if (kind == 0)
            {
                whole = Symbol(classZero, whole, reader, writer, ref bits);
            }
            else
            {
                int decoded = 0;
                for (int i = 0; i < kind; i++)
                    decoded |= Symbol(offset[i], (whole >> i) & 1, reader, writer, ref bits) << i;
                whole = decoded;
            }
            int subpixel = integerPrecision ? 3 :
                Symbol(kind == 0 ? classZeroFraction[whole] : fraction, (remainder >> 1) & 3, reader, writer, ref bits);
            int fine = highPrecision ? Symbol(kind == 0 ? classZeroHigh : high, remainder & 1, reader, writer, ref bits) : 1;
            int result = baseValue + 8 * whole + 2 * subpixel + fine + 1;
            return signBit == 0 ? result : -result;
        }
    }

    private static int Symbol(AdaptiveCdf cdf, int value, SymbolReader? reader, SymbolWriter? writer, ref double bits)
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
