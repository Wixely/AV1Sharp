using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace AV1Sharp;

internal enum VideoFilterMode
{
    Bilinear,
    Regular,
    Adaptive,
    Sampled,
    Switchable,
    SampledSwitchable
}

internal static partial class VideoInterpolation
{
    // AV1 regular and narrow regular filters at eighth-pixel phases.
    // The unused outer taps are zero. Coefficients are divided by two.
    private static ReadOnlySpan<sbyte> Regular =>
    [
        0, 0, 64, 0, 0, 0,
        1, -5, 61, 9, -2, 0,
        1, -7, 55, 19, -5, 1,
        1, -8, 47, 29, -6, 1,
        1, -7, 38, 38, -7, 1,
        1, -6, 29, 47, -8, 1,
        1, -5, 19, 55, -7, 1,
        0, -2, 9, 61, -5, 1
    ];

    private static ReadOnlySpan<sbyte> Narrow =>
    [
        0, 0, 64, 0, 0, 0,
        0, -4, 61, 9, -2, 0,
        0, -6, 55, 19, -4, 0,
        0, -7, 47, 29, -5, 0,
        0, -6, 38, 38, -6, 0,
        0, -5, 29, 47, -7, 0,
        0, -4, 19, 55, -6, 0,
        0, -2, 9, 61, -4, 0
    ];

    internal static void Predict(ReadOnlySpan<byte> plane, int stride, int rows, int x, int y, int width, int height,
        VideoMotion motion, int scale, bool narrow, Span<int> prediction, int filter = 0)
    {
        if (filter != 0 && (filter != 2 || !narrow))
        {
            PredictAlternate(plane, stride, rows, x, y, width, height, motion, scale, filter, narrow, narrow, prediction);
            return;
        }
        bool fine = motion.HasFinePhase;
        int bits = fine ? 4 : 3;
        int dx = (fine ? motion.EighthX : motion.X) * 2 / scale;
        int dy = (fine ? motion.EighthY : motion.Y) * 2 / scale;
        int sx = x + (dx >> bits), sy = y + (dy >> bits);
        int mask = (1 << bits) - 1;
        int fx = dx & mask, fy = dy & mask;
        var table = fine ? (narrow ? FineNarrow : FineRegular) : (narrow ? Narrow : Regular);
        int tableStride = fine ? 8 : 6, firstTap = fine ? 1 : 0;
        var horizontal = table.Slice(fx * tableStride + firstTap, 6);
        var vertical = table.Slice(fy * tableStride + firstTap, 6);
        int top = fy == 0 ? 0 : -2;
        int intermediateRows = fy == 0 ? height : height + 5;
        Span<short> intermediate = stackalloc short[width * intermediateRows];
        bool interior = sx >= 2 && sx + width + 2 < stride;
        bool wideHorizontal = Sse2.IsSupported && interior && fx != 0 && width >= 8;
        Span<Vector128<short>> horizontalWeights = stackalloc Vector128<short>[6];
        if (wideHorizontal)
            for (int tap = 0; tap < 6; tap++) horizontalWeights[tap] = Vector128.Create((short)horizontal[tap]);
        for (int row = 0; row < intermediateRows; row++)
        {
            int offset = Math.Clamp(sy + row + top, 0, rows - 1) * stride;
            int col = 0;
            if (wideHorizontal)
                for (; col + 8 <= width; col += 8)
                {
                    var sum = Vector128.Create((short)2);
                    ref byte first = ref Unsafe.Add(ref MemoryMarshal.GetReference(plane), offset + sx + col - 2);
                    for (int tap = 0; tap < 6; tap++)
                    {
                        var packed = Vector128.CreateScalar(Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref first, tap))).AsByte();
                        var samples = Sse2.UnpackLow(packed, Vector128<byte>.Zero).AsInt16();
                        sum = Sse2.Add(sum, Sse2.MultiplyLow(samples, horizontalWeights[tap]));
                    }
                    Sse2.ShiftRightArithmetic(sum, 2).CopyTo(intermediate[(row * width + col)..]);
                }
            for (; col < width; col++)
            {
                int px = sx + col;
                int value;
                if (fx == 0) value = plane[offset + Math.Clamp(px, 0, stride - 1)] << 4;
                else if (interior)
                {
                    int start = offset + px - 2;
                    int sum = horizontal[0] * plane[start] + horizontal[1] * plane[start + 1] +
                        horizontal[2] * plane[start + 2] + horizontal[3] * plane[start + 3] +
                        horizontal[4] * plane[start + 4] + horizontal[5] * plane[start + 5];
                    value = (sum + 2) >> 2;
                }
                else
                {
                    int sum = 0;
                    for (int tap = 0; tap < 6; tap++)
                        sum += horizontal[tap] * plane[offset + Math.Clamp(px + tap - 2, 0, stride - 1)];
                    value = (sum + 2) >> 2;
                }
                intermediate[row * width + col] = (short)value;
            }
        }
        bool wideVertical = Sse41.IsSupported && fy != 0 && width >= 8;
        Span<Vector128<short>> verticalWeights = stackalloc Vector128<short>[3];
        if (wideVertical)
            for (int pair = 0; pair < 3; pair++)
            {
                uint first = unchecked((ushort)vertical[2 * pair]);
                uint second = unchecked((ushort)vertical[2 * pair + 1]);
                uint packed = first | (second << 16);
                verticalWeights[pair] = Vector128.Create(packed).AsInt16();
            }
        for (int row = 0; row < height; row++)
        {
            int col = 0;
            if (wideVertical)
                for (; col + 8 <= width; col += 8)
                {
                    int i = row * width + col;
                    var low = Vector128.Create(512);
                    var high = low;
                    for (int pair = 0; pair < 3; pair++)
                    {
                        var first = Vector128.LoadUnsafe(ref intermediate[i + (2 * pair) * width]);
                        var second = Vector128.LoadUnsafe(ref intermediate[i + (2 * pair + 1) * width]);
                        low = Sse2.Add(low, Sse2.MultiplyAddAdjacent(Sse2.UnpackLow(first, second), verticalWeights[pair]));
                        high = Sse2.Add(high, Sse2.MultiplyAddAdjacent(Sse2.UnpackHigh(first, second), verticalWeights[pair]));
                    }
                    Clamp(Sse2.ShiftRightArithmetic(low, 10)).CopyTo(prediction[i..]);
                    Clamp(Sse2.ShiftRightArithmetic(high, 10)).CopyTo(prediction[(i + 4)..]);
                }
            for (; col < width; col++)
            {
                int i = row * width + col;
                int value;
                if (fy == 0) value = (intermediate[i] + 8) >> 4;
                else
                {
                    int sum = vertical[0] * intermediate[i] + vertical[1] * intermediate[i + width] +
                        vertical[2] * intermediate[i + 2 * width] + vertical[3] * intermediate[i + 3 * width] +
                        vertical[4] * intermediate[i + 4 * width] + vertical[5] * intermediate[i + 5 * width];
                    value = (sum + 512) >> 10;
                }
                prediction[i] = Math.Clamp(value, 0, 255);
            }
        }

        static Vector128<int> Clamp(Vector128<int> values) =>
            Sse41.Min(Sse41.Max(values, Vector128<int>.Zero), Vector128.Create(255));
    }

    internal static void PredictRectangle(ReadOnlySpan<byte> plane, int stride, int rows, int x, int y, int width, int height,
        VideoMotion motion, int scale, int filter, Span<int> prediction, bool compound = false, int bitDepth = 8, int? scaleY = null,
        int? verticalFilter = null) =>
        PredictAlternate(plane, stride, rows, x, y, width, height, motion, scale, filter, width <= 4, height <= 4,
            prediction, fullPhases: true, compound: compound, bitDepth: bitDepth, scaleY: scaleY, verticalFilter: verticalFilter);

    internal static void ShiftScaled420(ReadOnlySpan<byte> reference, int referenceWidth, int width, int height,
        VideoMotion motion, Span<byte> destination, bool narrowChroma, ReadOnlySpan<byte> sharedLuma = default)
    {
        var geometry = new Av1ReferenceSize(referenceWidth, height, referenceWidth, height);
        Span<int> prediction = stackalloc int[64];
        int firstPlane = sharedLuma.IsEmpty ? 0 : 1;
        if (firstPlane == 1) sharedLuma[..(width * height)].CopyTo(destination);
        for (int plane = firstPlane, inputOffset = firstPlane * referenceWidth * height,
            outputOffset = firstPlane * width * height; plane < 3; plane++)
        {
            int scale = plane == 0 ? 1 : 2;
            int stride = width / scale, sourceStride = referenceWidth / scale, rows = height / scale;
            int block = plane != 0 && narrowChroma ? 4 : 8;
            for (int y = 0; y < rows; y += block)
                for (int x = 0; x < stride; x += block)
                {
                    int w = Math.Min(block, stride - x), h = Math.Min(block, rows - y);
                    PredictScaled(reference.Slice(inputOffset, sourceStride * rows), sourceStride, rows, x, y,
                        w, h, motion, scale, scale, 0, 0, prediction, false, 8, geometry, width, height);
                    for (int row = 0; row < h; row++)
                        for (int col = 0; col < w; col++)
                            destination[outputOffset + (y + row) * stride + x + col] = (byte)prediction[row * w + col];
                }
            inputOffset += sourceStride * rows;
            outputOffset += stride * rows;
        }
    }

    internal static void PredictScaled(ReadOnlySpan<byte> plane, int stride, int rows, int x, int y, int width, int height,
        VideoMotion motion, int scaleX, int scaleY, int filter, int verticalFilter, Span<int> prediction, bool compound, int bitDepth,
        Av1ReferenceSize reference, int pictureWidth, int pictureHeight)
    {
        int xScale = ((reference.Width << 14) + pictureWidth / 2) / pictureWidth;
        int yScale = ((reference.Height << 14) + pictureHeight / 2) / pictureHeight;
        int stepX = (xScale + 8) >> 4, stepY = (yScale + 8) >> 4;
        int startX = Start(x, motion.EighthX, scaleX, xScale);
        int startY = Start(y, motion.EighthY, scaleY, yScale);
        var horizontal = FineFilter(filter, width <= 4);
        var vertical = FineFilter(verticalFilter, height <= 4);
        int bytes = bitDepth == 8 ? 1 : 2;
        int horizontalShift = bitDepth == 12 ? 4 : 2;
        int verticalShift = compound ? 6 : bitDepth == 12 ? 8 : 10;
        int horizontalRound = 1 << (horizontalShift - 1), verticalRound = 1 << (verticalShift - 1);
        int top = startY >> 10;
        int intermediateRows = ((startY + (height - 1) * stepY) >> 10) - top + 8;
        Span<short> intermediate = stackalloc short[width * intermediateRows];
        for (int col = 0; col < width; col++)
        {
            int position = startX + col * stepX, phase = (position >> 6) & 15, anchor = (position >> 10) - 3;
            for (int row = 0; row < intermediateRows; row++)
            {
                int source = Math.Clamp(top + row - 3, 0, rows - 1) * stride;
                int sum = 0;
                for (int tap = 0; tap < 8; tap++)
                    sum += Weight(horizontal, phase, tap) *
                        AvifDecoder.ReadSample(plane, source + Math.Clamp(anchor + tap, 0, stride - 1), bytes);
                intermediate[row * width + col] = (short)((sum + horizontalRound) >> horizontalShift);
            }
        }
        int max = (1 << bitDepth) - 1;
        for (int row = 0; row < height; row++)
        {
            int position = startY + row * stepY, phase = (position >> 6) & 15, anchor = (position >> 10) - top;
            for (int col = 0; col < width; col++)
            {
                int sum = 0;
                for (int tap = 0; tap < 8; tap++)
                    sum += Weight(vertical, phase, tap) * intermediate[(anchor + tap) * width + col];
                int value = (sum + verticalRound) >> verticalShift;
                prediction[row * width + col] = compound ? value : Math.Clamp(value, 0, max);
            }
        }
        static int Start(int offset, int motion, int subsampling, int scale)
        {
            long centered = ((offset << 4) + (2 * motion) / subsampling + 8) * (long)scale - (8 << 14);
            return (int)(Math.Sign(centered) * ((Math.Abs(centered) + 128) >> 8)) + 32;
        }
    }

    private static ReadOnlySpan<sbyte> FineFilter(int filter, bool narrow) => filter switch
    {
        1 => narrow ? FineNarrowSmooth : FineSmooth,
        2 when !narrow => FineSharp,
        3 => [],
        _ => narrow ? FineNarrow : FineRegular
    };

    private static int Weight(ReadOnlySpan<sbyte> table, int phase, int tap) =>
        table.IsEmpty ? (tap == 3 ? 64 - 4 * phase : tap == 4 ? 4 * phase : 0) : table[phase * 8 + tap];

    private static void PredictAlternate(ReadOnlySpan<byte> plane, int stride, int rows, int x, int y, int width, int height,
        VideoMotion motion, int scale, int filter, bool narrowX, bool narrowY, Span<int> prediction, bool fullPhases = false,
        bool compound = false, int bitDepth = 8, int? scaleY = null, int? verticalFilter = null)
    {
        bool fine = fullPhases || motion.HasFinePhase;
        int bits = fine ? 4 : 3;
        int dx = (fine ? motion.EighthX : motion.X) * 2 / scale;
        int dy = (fine ? motion.EighthY : motion.Y) * 2 / (scaleY ?? scale);
        int sx = x + (dx >> bits), sy = y + (dy >> bits);
        int mask = (1 << bits) - 1;
        int fx = dx & mask, fy = dy & mask;
        var horizontal = Filter(narrowX);
        var vertical = verticalFilter.HasValue ? FineFilter(verticalFilter.Value, narrowY) : Filter(narrowY);
        int top = fy == 0 ? 0 : -3;
        int count = fy == 0 ? height : height + 7;
        int bytes = bitDepth == 8 ? 1 : 2;
        int horizontalShift = bitDepth == 12 ? 4 : 2;
        int horizontalRound = 1 << (horizontalShift - 1);
        int verticalShift = compound ? 6 : bitDepth == 12 ? 8 : 10;
        int verticalRound = 1 << (verticalShift - 1);
        int max = (1 << bitDepth) - 1;
        Span<short> intermediate = stackalloc short[width * count];
        bool interior = sx >= 3 && sx + width + 3 < stride;
        for (int row = 0; row < count; row++)
        {
            int offset = Math.Clamp(sy + row + top, 0, rows - 1) * stride;
            for (int col = 0; col < width; col++)
            {
                int px = sx + col;
                int sum = 0;
                if (fx == 0) sum = AvifDecoder.ReadSample(plane, offset + Math.Clamp(px, 0, stride - 1), bytes) << 6;
                else if (interior)
                    for (int tap = 0; tap < 8; tap++) sum += Weight(horizontal, fx, tap) * AvifDecoder.ReadSample(plane, offset + px + tap - 3, bytes);
                else
                    for (int tap = 0; tap < 8; tap++)
                        sum += Weight(horizontal, fx, tap) * AvifDecoder.ReadSample(plane, offset + Math.Clamp(px + tap - 3, 0, stride - 1), bytes);
                intermediate[row * width + col] = (short)((sum + horizontalRound) >> horizontalShift);
            }
        }
        for (int row = 0; row < height; row++)
            for (int col = 0; col < width; col++)
            {
                int i = row * width + col;
                int sum = 0;
                if (fy == 0) sum = intermediate[i] << 6;
                else
                    for (int tap = 0; tap < 8; tap++) sum += Weight(vertical, fy, tap) * intermediate[i + tap * width];
                int value = (sum + verticalRound) >> verticalShift;
                prediction[i] = compound ? value : Math.Clamp(value, 0, max);
            }

        ReadOnlySpan<sbyte> Filter(bool narrow) => fine ? FineFilter(filter, narrow) :
            filter == 2 ? Sharp : narrow ? NarrowSmooth : Smooth;
    }

    internal static void Shift(byte[] reference, byte[] result, int width, int height, VideoMotion motion,
        byte[]? widePrediction = null)
    {
        Span<int> block = stackalloc int[32 * 32];
        int offset = 0;
        for (int plane = 0; plane < 3; plane++)
        {
            int scale = plane == 0 ? 1 : 2;
            int stride = width / scale, rows = height / scale;
            if (plane == 0 && widePrediction is not null)
                widePrediction.AsSpan(0, width * height).CopyTo(result);
            else
                for (int y = 0; y < rows; y += 32)
                    for (int x = 0; x < stride; x += 32)
                    {
                        int w = Math.Min(32, stride - x), h = Math.Min(32, rows - y);
                        Predict(reference.AsSpan(offset), stride, rows, x, y, w, h, motion, scale,
                            narrow: widePrediction is not null, block);
                        for (int row = 0; row < h; row++)
                            for (int col = 0; col < w; col++)
                                result[offset + (y + row) * stride + x + col] = (byte)block[row * w + col];
                    }
            offset += stride * rows;
        }
    }
}
