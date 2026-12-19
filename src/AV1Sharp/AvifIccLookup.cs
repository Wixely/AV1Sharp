using System.Numerics;
using static AV1Sharp.AvifIccProfile;

namespace AV1Sharp;

internal sealed class AvifIccLookup(ToneCurve[]? input, AvifIccLookup.ColorTable? table, ToneCurve[]? middle,
    AvifIccLookup.ColorMatrix? matrix, ToneCurve[]? output, bool lab, bool legacyLab)
{
    internal static AvifIccLookup Read(ReadOnlySpan<byte> tag, bool lab)
    {
        Require(tag.Length >= 12 && tag[8] == 3 && tag[9] == 3);
        if (tag[..4].SequenceEqual("mAB "u8)) return ReadAtoB(tag, lab);
        bool eightBit = tag[..4].SequenceEqual("mft1"u8);
        Require(eightBit ? lab && tag.Length >= 48 : tag.Length >= 52 && tag[..4].SequenceEqual("mft2"u8));

        int precision = eightBit ? 1 : 2;
        int grid = tag[10];
        int inputCount = eightBit ? 256 : U16(tag[48..]);
        int outputCount = eightBit ? 256 : U16(tag[50..]);
        Require(inputCount is >= 2 and <= 4096 && outputCount is >= 2 and <= 4096 && grid >= 2);
        for (int i = 0; i < 9; i++)
            Require(U32(tag[(12 + i * 4)..]) == (i % 4 == 0 ? 65536u : 0));
        int inputBytes = 3 * inputCount * precision, tableBytes = 3 * grid * grid * grid * precision;
        var data = tag[(eightBit ? 48 : 52)..];
        Require(data.Length >= inputBytes + tableBytes + 3 * outputCount * precision);
        return new(ReadTables(data, inputCount, precision),
            new(grid, grid, grid, ReadValues(data.Slice(inputBytes, tableBytes), precision)), null, null,
            ReadTables(data[(inputBytes + tableBytes)..], outputCount, precision), lab, lab && !eightBit);
    }

    private static AvifIccLookup ReadAtoB(ReadOnlySpan<byte> tag, bool lab)
    {
        Require(tag.Length >= 32);
        Span<int> offsets = stackalloc int[5];
        for (int i = 0; i < offsets.Length; i++)
        {
            uint offset = U32(tag[(12 + i * 4)..]);
            Require(offset == 0 || (offset >= 32 && offset < tag.Length && (offset & 3) == 0));
            offsets[i] = (int)offset;
        }
        Require(offsets[0] != 0 && (offsets[1] == 0) == (offsets[2] == 0) && (offsets[3] == 0) == (offsets[4] == 0));
        var b = ReadCurves(Element(tag, offsets, 0));
        var transform = offsets[1] != 0 ? ColorMatrix.Read(Element(tag, offsets, 1)) : (ColorMatrix?)null;
        var m = offsets[2] != 0 ? ReadCurves(Element(tag, offsets, 2)) : null;
        var clut = offsets[3] != 0 ? ColorTable.Read(Element(tag, offsets, 3)) : null;
        var a = offsets[4] != 0 ? ReadCurves(Element(tag, offsets, 4)) : null;
        return new(a, clut, m, transform, b, lab, false);
    }

    private static ReadOnlySpan<byte> Element(ReadOnlySpan<byte> tag, ReadOnlySpan<int> offsets, int index)
    {
        int start = offsets[index], end = tag.Length;
        foreach (int next in offsets)
            if (next > start && next < end) end = next;
        return tag[start..end];
    }

    private static ToneCurve[] ReadCurves(ReadOnlySpan<byte> element)
    {
        var curves = new ToneCurve[3];
        for (int i = 0; i < curves.Length; i++)
        {
            int length = ToneCurve.EncodedLength(element);
            int aligned = (length + 3) & ~3;
            curves[i] = ToneCurve.Read(element[..length]);
            if (i < curves.Length - 1)
            {
                Require(aligned <= element.Length);
                element = element[aligned..];
            }
        }
        return curves;
    }

    private static ToneCurve[] ReadTables(ReadOnlySpan<byte> data, int count, int precision)
    {
        int bytes = count * precision;
        return
        [
            new(ReadValues(data[..bytes], precision)),
            new(ReadValues(data.Slice(bytes, bytes), precision)),
            new(ReadValues(data.Slice(2 * bytes, bytes), precision))
        ];
    }

    private static ushort[] ReadValues(ReadOnlySpan<byte> data, int precision)
    {
        var values = new ushort[data.Length / precision];
        for (int i = 0; i < values.Length; i++)
            values[i] = precision == 1 ? (ushort)(257 * data[i]) : U16(data[(i * 2)..]);
        return values;
    }

    internal void ConvertToXyz(Span<float> pixels)
    {
        for (int i = 0; i < pixels.Length; i += 3)
        {
            var value = new Vector3(pixels[i], pixels[i + 1], pixels[i + 2]);
            if (input is not null) value = Apply(input, value);
            if (table is not null) value = table.Interpolate(value);
            if (middle is not null) value = Apply(middle, value);
            if (matrix is { } transform) value = transform.Apply(value);
            if (output is not null) value = Apply(output, value);
            Vector3 xyz = lab ? LabToXyz(value, legacyLab) : value * (65535f / 32768);
            pixels[i] = xyz.X;
            pixels[i + 1] = xyz.Y;
            pixels[i + 2] = xyz.Z;
        }
    }

    private static Vector3 Apply(ToneCurve[] curves, Vector3 value) =>
        new(curves[0].Evaluate(value.X), curves[1].Evaluate(value.Y), curves[2].Evaluate(value.Z));

    private static Vector3 LabToXyz(Vector3 value, bool legacy)
    {
        if (legacy) value = Vector3.Min(value * (65535f / 65280), Vector3.One);
        float y = (value.X * 100 + 16) / 116;
        float x = y + (value.Y * 255 - 128) / 500;
        float z = y - (value.Z * 255 - 128) / 200;
        return new(.9642f * Inverse(x), Inverse(y), .8249f * Inverse(z));

        static float Inverse(float component) => component > 6f / 29
            ? component * component * component
            : 3f * 6 / 29 * 6 / 29 * (component - 4f / 29);
    }

    internal readonly record struct ColorMatrix(Vector3 Red, Vector3 Green, Vector3 Blue, Vector3 Offset)
    {
        internal static ColorMatrix Read(ReadOnlySpan<byte> element)
        {
            Require(element.Length >= 48);
            return new(new((float)Fixed(element), (float)Fixed(element[12..]), (float)Fixed(element[24..])),
                new((float)Fixed(element[4..]), (float)Fixed(element[16..]), (float)Fixed(element[28..])),
                new((float)Fixed(element[8..]), (float)Fixed(element[20..]), (float)Fixed(element[32..])),
                new((float)Fixed(element[36..]), (float)Fixed(element[40..]), (float)Fixed(element[44..])));
        }

        internal Vector3 Apply(Vector3 value) =>
            Vector3.Clamp(Red * value.X + Green * value.Y + Blue * value.Z + Offset, Vector3.Zero, Vector3.One);
    }

    internal sealed class ColorTable(int red, int green, int blue, ushort[] values)
    {
        internal static ColorTable Read(ReadOnlySpan<byte> element)
        {
            Require(element.Length >= 20);
            int red = element[0], green = element[1], blue = element[2], precision = element[16];
            Require(red >= 2 && green >= 2 && blue >= 2 && precision is 1 or 2);
            int length = 3 * red * green * blue * precision;
            Require(length <= element.Length - 20);
            return new(red, green, blue, ReadValues(element.Slice(20, length), precision));
        }

        internal Vector3 Interpolate(Vector3 input)
        {
            var (r, dr) = Position(input.X, red);
            var (g, dg) = Position(input.Y, green);
            var (b, db) = Position(input.Z, blue);
            int redStep = 3 * green * blue, greenStep = 3 * blue;
            int start = r * redStep + g * greenStep + b * 3;
            var first = (Fraction: dr, Step: redStep);
            var second = (Fraction: dg, Step: greenStep);
            var third = (Fraction: db, Step: 3);
            if (first.Fraction < second.Fraction) (first, second) = (second, first);
            if (second.Fraction < third.Fraction) (second, third) = (third, second);
            if (first.Fraction < second.Fraction) (first, second) = (second, first);
            int next = start + first.Step, last = next + second.Step;
            return (At(start) * (1 - first.Fraction) + At(next) * (first.Fraction - second.Fraction) +
                At(last) * (second.Fraction - third.Fraction) + At(last + third.Step) * third.Fraction) / 65535;
        }

        private Vector3 At(int index) => new(values[index], values[index + 1], values[index + 2]);

        private static (int Index, float Fraction) Position(float value, int size)
        {
            float position = Math.Clamp(value, 0, 1) * (size - 1);
            int index = Math.Min((int)position, size - 2);
            return (index, position - index);
        }
    }
}
