namespace AV1Sharp;

internal readonly record struct Av1GlobalMotion(int Type, int First, int Second, int A, int B, int C, int D)
{
    private const int One = 1 << 16;
    internal bool IsTranslation => Type == 1;
    internal bool IsAffine => Type >= 2;

    internal static Av1GlobalMotion Read(ref AvifDecoder.Bits bits, Av1GlobalMotion previous, bool highPrecision)
    {
        if (!bits.Flag()) return default;
        int type = bits.Flag() ? 2 : bits.Flag() ? 1 : 3;
        int a = One, b = 0, c = 0, d = One;
        if (type >= 2)
        {
            a = ReadParameter(ref bits, previous.Type == 0 ? One : previous.A, 12, 1, One);
            b = ReadParameter(ref bits, previous.B, 12, 1, 0);
            c = type == 3 ? ReadParameter(ref bits, previous.C, 12, 1, 0) : -b;
            d = type == 3 ? ReadParameter(ref bits, previous.Type == 0 ? One : previous.D, 12, 1, One) : a;
        }
        int absoluteBits = type == 1 ? highPrecision ? 9 : 8 : 12;
        int precisionShift = type == 1 ? highPrecision ? 13 : 14 : 10;
        int first = ReadParameter(ref bits, previous.First, absoluteBits, precisionShift, 0);
        int second = ReadParameter(ref bits, previous.Second, absoluteBits, precisionShift, 0);
        return new(type, first, second, a, b, c, d);
    }

    internal VideoMotion Vector(int x, int y, int width, int height, bool highPrecision, bool integer)
    {
        if (Type == 0) return default;
        int column = Second >> 13, row = First >> 13;
        if (IsAffine)
        {
            x += width / 2 - 1;
            y += height / 2 - 1;
            column = Project((A - One) * x + B * y + First);
            row = Project(C * x + (D - One) * y + Second);
        }
        if (integer)
        {
            column = Math.Sign(column) * ((Math.Abs(column) + 3) & ~7);
            row = Math.Sign(row) * ((Math.Abs(row) + 3) & ~7);
        }
        return VideoMotion.FromEighths(column, row, false);

        int Project(int value)
        {
            int shift = highPrecision ? 13 : 14;
            int rounded = Math.Sign(value) * ((Math.Abs(value) + (1 << (shift - 1))) >> shift);
            return highPrecision ? rounded : 2 * rounded;
        }
    }

    internal WarpedPrediction Warp() => IsAffine ? WarpedPrediction.Create(First, Second, A, B, C, D) : default;

    private static int ReadParameter(ref AvifDecoder.Bits bits, int previous, int absoluteBits, int shift, int identity)
    {
        int maximum = 1 << absoluteBits;
        int symbols = 2 * maximum + 1;
        int center = ((previous - identity) >> shift) + maximum;
        int offset = 0, width = 3;
        while (symbols > offset + 3 * (1 << width))
        {
            if (!bits.Flag()) return Value(offset + bits.Take(width));
            offset += 1 << width;
            if (offset > 8) width++;
        }
        return Value(offset + bits.NonSymmetric(symbols - offset));

        int Value(int coded)
        {
            bool mirror = 2 * center > symbols;
            int reference = mirror ? symbols - 1 - center : center;
            int offsetFromReference = (coded & 1) == 0 ? coded / 2 : -(coded + 1) / 2;
            int value = coded > 2 * reference ? coded : reference + offsetFromReference;
            if (mirror) value = symbols - 1 - value;
            return ((value - maximum) << shift) + identity;
        }
    }
}
