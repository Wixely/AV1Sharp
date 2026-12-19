using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace AV1Sharp;

internal sealed partial class ResidualTile
{
    private void StoreVideoPrediction(Span<int> prediction, int[] delta, int start, int stride, int size, bool hasResidual)
    {
        if (size == 4)
        {
            for (int row = 0; row < 4; row++)
            {
                var values = Vector128.LoadUnsafe(ref prediction[row * 4]);
                if (hasResidual) values += Vector128.LoadUnsafe(ref delta[row * 4]);
                var packed = Sse2.PackUnsignedSaturate(Sse2.PackSignedSaturate(values, Vector128<int>.Zero), Vector128<short>.Zero);
                Unsafe.WriteUnaligned(ref decodedVideo[start + row * stride], packed.AsUInt32().GetElement(0));
            }
            return;
        }
        int index = 0;
        for (int row = 0; row < size; row++)
            for (int col = 0; col < size; col += 8, index += 8)
            {
                var first = Vector128.LoadUnsafe(ref prediction[index]);
                var second = Vector128.LoadUnsafe(ref prediction[index + 4]);
                if (hasResidual)
                {
                    first += Vector128.LoadUnsafe(ref delta[index]);
                    second += Vector128.LoadUnsafe(ref delta[index + 4]);
                }
                var levels = Sse2.PackSignedSaturate(first, second);
                var bytes = Sse2.PackUnsignedSaturate(levels, Vector128<short>.Zero);
                Unsafe.WriteUnaligned(ref decodedVideo[start + row * stride + col], bytes.AsUInt64().GetElement(0));
            }
    }

    private void AddVideoResidual(byte[] reference, int[] delta, int source, int start, int stride, int size)
    {
        if (size == 4)
        {
            for (int row = 0; row < 4; row++)
            {
                uint packed = Unsafe.ReadUnaligned<uint>(ref reference[source + row * stride]);
                var prediction = Sse2.UnpackLow(Vector128.CreateScalar(packed).AsByte(), Vector128<byte>.Zero).AsInt16();
                var levels = Sse2.PackSignedSaturate(Vector128.LoadUnsafe(ref delta[row * 4]), Vector128<int>.Zero);
                var pixels = Sse2.PackUnsignedSaturate(Sse2.AddSaturate(prediction, levels), Vector128<short>.Zero);
                Unsafe.WriteUnaligned(ref decodedVideo[start + row * stride], pixels.AsUInt32().GetElement(0));
            }
            return;
        }
        int index = 0;
        for (int row = 0; row < size; row++)
            for (int col = 0; col < size; col += 8, index += 8)
            {
                ulong packed = Unsafe.ReadUnaligned<ulong>(ref reference[source + row * stride + col]);
                var bytes = Vector128.CreateScalar(packed).AsByte();
                var prediction = Sse2.UnpackLow(bytes, Vector128<byte>.Zero).AsInt16();
                var levels = Sse2.PackSignedSaturate(Vector128.LoadUnsafe(ref delta[index]), Vector128.LoadUnsafe(ref delta[index + 4]));
                var pixels = Sse2.PackUnsignedSaturate(Sse2.AddSaturate(prediction, levels), Vector128<short>.Zero);
                Unsafe.WriteUnaligned(ref decodedVideo[start + row * stride + col], pixels.AsUInt64().GetElement(0));
            }
    }

    private void StoreBilinearPrediction(byte[] reference, int[] delta, int source, int start, int stride, int size,
        int fx, int fy, bool hasResidual)
    {
        var left = Vector128.Create((ushort)(8 - fx));
        var right = Vector128.Create((ushort)fx);
        var top = Vector128.Create((ushort)(8 - fy));
        var bottom = Vector128.Create((ushort)fy);
        var rounding = Vector128.Create((ushort)32);
        for (int col = 0; col < size; col += 8)
        {
            // Keep the horizontal result for the next row and round only after the vertical pass.
            var upper = FilterRow(source + col);
            for (int row = 0; row < size; row++)
            {
                var lower = FilterRow(source + (row + 1) * stride + col);
                var prediction = ((Sse2.MultiplyLow(upper, top) + Sse2.MultiplyLow(lower, bottom) + rounding) >> 6).AsInt16();
                if (hasResidual)
                {
                    int index = row * size + col;
                    var levels = Sse2.PackSignedSaturate(Vector128.LoadUnsafe(ref delta[index]), Vector128.LoadUnsafe(ref delta[index + 4]));
                    prediction = Sse2.AddSaturate(prediction, levels);
                }
                var packed = Sse2.PackUnsignedSaturate(prediction, Vector128<short>.Zero);
                Unsafe.WriteUnaligned(ref decodedVideo[start + row * stride + col], packed.AsUInt64().GetElement(0));
                upper = lower;
            }
        }

        Vector128<ushort> FilterRow(int offset)
        {
            ulong a = Unsafe.ReadUnaligned<ulong>(ref reference[offset]);
            ulong b = Unsafe.ReadUnaligned<ulong>(ref reference[offset + 1]);
            var first = Sse2.UnpackLow(Vector128.CreateScalar(a).AsByte(), Vector128<byte>.Zero).AsUInt16();
            var second = Sse2.UnpackLow(Vector128.CreateScalar(b).AsByte(), Vector128<byte>.Zero).AsUInt16();
            return Sse2.MultiplyLow(first, left) + Sse2.MultiplyLow(second, right);
        }
    }
}
