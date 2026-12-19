using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace AV1Sharp;

internal static partial class ResidualTransform
{
    internal static void ReconstructVideo(int[] block, int size, int quantizer, int transform, int end)
    {
        if (transform == 1 && end == 1)
        {
            int dc = MaskQuantizedProduct(block[0] * CoefficientTables.DcQuant[quantizer]);
            dc = Math.Clamp(size == 32 ? dc / 2 : dc, -32768, 32767);
            int row = (dc * 2896 + 2048) >> 12;
            row = size == 4 ? row : size == 8 ? (row + 1) >> 1 : (row + 2) >> 2;
            int column = (row * 2896 + 2048) >> 12;
            Array.Fill(block, (column + 8) >> 4);
        }
        else if (transform == 1 && size == 4 && Sse41.IsSupported)
        {
            int ac = CoefficientTables.AcQuant[quantizer];
            var steps = Vector128.Create(ac);
            var a = Dequantize(0, steps.WithElement(0, CoefficientTables.DcQuant[quantizer]));
            var b = Dequantize(4, steps);
            var c = Dequantize(8, steps);
            var d = Dequantize(12, steps);
            TransposeFour(ref a, ref b, ref c, ref d);
            InverseFour(ref a, ref b, ref c, ref d);
            TransposeFour(ref a, ref b, ref c, ref d);
            InverseFour(ref a, ref b, ref c, ref d);
            var rounding = Vector128.Create(8);
            ((a + rounding) >> 4).CopyTo(block, 0);
            ((b + rounding) >> 4).CopyTo(block, 4);
            ((c + rounding) >> 4).CopyTo(block, 8);
            ((d + rounding) >> 4).CopyTo(block, 12);

            Vector128<int> Dequantize(int index, Vector128<int> quantizers)
            {
                var product = Vector128.LoadUnsafe(ref block[index]) * quantizers;
                var magnitude = Ssse3.Abs(product).AsInt32() & Vector128.Create(0xFFFFFF);
                return Clip16(Ssse3.Sign(magnitude, product));
            }
        }
        else if (transform == 1 && size == 8 && Avx2.IsSupported)
        {
            Span<Vector256<int>> lines = stackalloc Vector256<int>[8];
            int ac = CoefficientTables.AcQuant[quantizer];
            for (int i = 0; i < 8; i++)
            {
                var steps = Vector256.Create(ac);
                if (i == 0) steps = steps.WithElement(0, CoefficientTables.DcQuant[quantizer]);
                var product = Vector256.Create(block, i * 8) * steps;
                var magnitude = Avx2.Abs(product).AsInt32() & Vector256.Create(0xFFFFFF);
                lines[i] = Clip16(Avx2.Sign(magnitude, product));
            }
            Transpose(lines);
            InverseEight(lines);
            for (int i = 0; i < 8; i++) lines[i] = (lines[i] + Vector256.Create(1)) >> 1;
            Transpose(lines);
            InverseEight(lines);
            for (int i = 0; i < 8; i++) ((lines[i] + Vector256.Create(8)) >> 4).CopyTo(block, i * 8);
        }
        else if (transform == 1 && size == 16 && Avx2.IsSupported) ReconstructSixteen(block, quantizer);
        else ReconstructInto(block, block, size, quantizer, transform);
    }

    private static void TransposeFour(ref Vector128<int> a, ref Vector128<int> b, ref Vector128<int> c, ref Vector128<int> d)
    {
        var abLow = Sse2.UnpackLow(a, b).AsInt64();
        var abHigh = Sse2.UnpackHigh(a, b).AsInt64();
        var cdLow = Sse2.UnpackLow(c, d).AsInt64();
        var cdHigh = Sse2.UnpackHigh(c, d).AsInt64();
        a = Sse2.UnpackLow(abLow, cdLow).AsInt32();
        b = Sse2.UnpackHigh(abLow, cdLow).AsInt32();
        c = Sse2.UnpackLow(abHigh, cdHigh).AsInt32();
        d = Sse2.UnpackHigh(abHigh, cdHigh).AsInt32();
    }

    private static Vector128<int> Clip16(Vector128<int> value) =>
        Sse41.Min(Sse41.Max(value, Vector128.Create(-32768)), Vector128.Create(32767));

    private static void InverseFour(ref Vector128<int> a, ref Vector128<int> b, ref Vector128<int> c, ref Vector128<int> d)
    {
        var bias = Vector128.Create(2048);
        var evenSum = ((a + c) * 2896 + bias) >> 12;
        var evenDifference = ((a - c) * 2896 + bias) >> 12;
        var oddSum = (b * 3784 + d * 1567 + bias) >> 12;
        var oddDifference = (b * 1567 - d * 3784 + bias) >> 12;
        a = Clip16(evenSum + oddSum);
        b = Clip16(evenDifference + oddDifference);
        c = Clip16(evenDifference - oddDifference);
        d = Clip16(evenSum - oddSum);
    }

    private static void Transpose(Span<Vector256<int>> lines)
    {
        Span<Vector256<int>> pairs = stackalloc Vector256<int>[8];
        for (int i = 0; i < 8; i += 2)
        {
            pairs[i] = Avx2.UnpackLow(lines[i], lines[i + 1]);
            pairs[i + 1] = Avx2.UnpackHigh(lines[i], lines[i + 1]);
        }
        for (int i = 0; i < 2; i++)
        {
            var a = Avx2.UnpackLow(pairs[i].AsInt64(), pairs[i + 2].AsInt64()).AsInt32();
            var b = Avx2.UnpackHigh(pairs[i].AsInt64(), pairs[i + 2].AsInt64()).AsInt32();
            var c = Avx2.UnpackLow(pairs[i + 4].AsInt64(), pairs[i + 6].AsInt64()).AsInt32();
            var d = Avx2.UnpackHigh(pairs[i + 4].AsInt64(), pairs[i + 6].AsInt64()).AsInt32();
            lines[2 * i] = Avx2.Permute2x128(a, c, 0x20);
            lines[2 * i + 1] = Avx2.Permute2x128(b, d, 0x20);
            lines[2 * i + 4] = Avx2.Permute2x128(a, c, 0x31);
            lines[2 * i + 5] = Avx2.Permute2x128(b, d, 0x31);
        }
    }

    private static Vector256<int> Clip16(Vector256<int> value) =>
        Avx2.Min(Avx2.Max(value, Vector256.Create(-32768)), Vector256.Create(32767));

    private static void ReconstructSixteen(int[] block, int quantizer)
    {
        Span<Vector256<int>> lines = stackalloc Vector256<int>[16];
        var ac = Vector256.Create(CoefficientTables.AcQuant[quantizer]);
        var dc = ac.WithElement(0, CoefficientTables.DcQuant[quantizer]);
        var rowBias = Vector256.Create(2);
        for (int firstRow = 0; firstRow < 16; firstRow += 8)
        {
            for (int row = 0; row < 8; row++)
            {
                int offset = (firstRow + row) * 16;
                lines[row] = Dequantize(offset, offset == 0 ? dc : ac);
                lines[row + 8] = Dequantize(offset + 8, ac);
            }
            Transpose(lines[..8]);
            Transpose(lines[8..]);
            InverseSixteen(lines);
            Transpose(lines[..8]);
            Transpose(lines[8..]);
            for (int row = 0; row < 8; row++)
            {
                int offset = (firstRow + row) * 16;
                ((lines[row] + rowBias) >> 2).CopyTo(block, offset);
                ((lines[row + 8] + rowBias) >> 2).CopyTo(block, offset + 8);
            }
        }
        var columnBias = Vector256.Create(8);
        for (int column = 0; column < 16; column += 8)
        {
            for (int row = 0; row < 16; row++) lines[row] = Vector256.LoadUnsafe(ref block[row * 16 + column]);
            InverseSixteen(lines);
            for (int row = 0; row < 16; row++) ((lines[row] + columnBias) >> 4).CopyTo(block, row * 16 + column);
        }

        Vector256<int> Dequantize(int offset, Vector256<int> steps)
        {
            var product = Vector256.LoadUnsafe(ref block[offset]) * steps;
            var magnitude = Avx2.Abs(product).AsInt32() & Vector256.Create(0xFFFFFF);
            return Clip16(Avx2.Sign(magnitude, product));
        }
    }

    private static void InverseSixteen(Span<Vector256<int>> values)
    {
        Span<Vector256<int>> even = stackalloc Vector256<int>[8];
        Span<Vector256<int>> odd = stackalloc Vector256<int>[8];
        for (int i = 0; i < even.Length; i++)
        {
            even[i] = values[2 * i];
            odd[i] = values[(ReversedIndices[i + 8] >> 1)];
        }
        InverseEight(even);
        Rotate(odd, 0, 7, 60, false);
        Rotate(odd, 1, 6, 28, false);
        Rotate(odd, 2, 5, 44, false);
        Rotate(odd, 3, 4, 12, false);
        Combine(odd, 0, 1);
        Combine(odd, 3, 2);
        Combine(odd, 4, 5);
        Combine(odd, 7, 6);
        Rotate(odd, 6, 1, 48, true);
        Rotate(odd, 5, 2, 112, true);
        Combine(odd, 0, 3);
        Combine(odd, 1, 2);
        Combine(odd, 7, 4);
        Combine(odd, 6, 5);
        Rotate(odd, 5, 2, 32, true);
        Rotate(odd, 4, 3, 32, true);
        for (int i = 0; i < 8; i++)
        {
            values[i] = Clip16(even[i] + odd[7 - i]);
            values[15 - i] = Clip16(even[i] - odd[7 - i]);
        }

        static void Combine(Span<Vector256<int>> vector, int first, int second)
        {
            var a = vector[first];
            var b = vector[second];
            vector[first] = Clip16(a + b);
            vector[second] = Clip16(a - b);
        }

        static void Rotate(Span<Vector256<int>> vector, int first, int second, int angle, bool swap)
        {
            int cosine = Cosine[angle], sine = Cosine[(angle - 64) & 255];
            var bias = Vector256.Create(2048);
            var a = vector[first];
            var b = vector[second];
            var sum = (a * cosine - b * sine + bias) >> 12;
            var difference = (a * sine + b * cosine + bias) >> 12;
            vector[first] = swap ? difference : sum;
            vector[second] = swap ? sum : difference;
        }
    }

    // Each lane follows one row or column of the scalar eight-point inverse DCT.
    private static void InverseEight(Span<Vector256<int>> v)
    {
        var bias = Vector256.Create(2048);
        var a = ((v[0] + v[4]) * 2896 + bias) >> 12;
        var b = ((v[0] - v[4]) * 2896 + bias) >> 12;
        var c = (v[2] * 1567 - v[6] * 3784 + bias) >> 12;
        var d = (v[2] * 3784 + v[6] * 1567 + bias) >> 12;
        var e = (v[1] * 799 - v[7] * 4017 + bias) >> 12;
        var f = (v[5] * 3406 - v[3] * 2276 + bias) >> 12;
        var g = (v[5] * 2276 + v[3] * 3406 + bias) >> 12;
        var h = (v[1] * 4017 + v[7] * 799 + bias) >> 12;
        var first = Clip16(h - g);
        var second = Clip16(e - f);
        var even = ((first + second) * 2896 + bias) >> 12;
        var odd = ((first - second) * 2896 + bias) >> 12;
        v[0] = Clip16(Clip16(a + d) + Clip16(h + g));
        v[7] = Clip16(Clip16(a + d) - Clip16(h + g));
        v[1] = Clip16(Clip16(b + c) + even);
        v[6] = Clip16(Clip16(b + c) - even);
        v[2] = Clip16(Clip16(b - c) + odd);
        v[5] = Clip16(Clip16(b - c) - odd);
        v[3] = Clip16(Clip16(a - d) + Clip16(e + f));
        v[4] = Clip16(Clip16(a - d) - Clip16(e + f));
    }
}
