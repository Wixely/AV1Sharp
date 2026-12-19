using System.Buffers.Binary;
using System.Numerics;

namespace AV1Sharp;

internal sealed class AvifIccProfile(AvifIccProfile.MatrixTransform? matrix, AvifIccLookup? lookup)
{
    internal sealed record MatrixTransform(Vector3 Red, Vector3 Green, Vector3 Blue, ToneCurve RedCurve,
        ToneCurve GreenCurve, ToneCurve BlueCurve);

    internal static AvifIccProfile Read(ReadOnlySpan<byte> profile)
    {
        const uint xyz = 0x58595A20, lab = 0x4C616220;
        Require(profile.Length >= 132 && U32(profile) == profile.Length && profile[8] is 2 or 4 &&
            U32(profile[16..]) == 0x52474220 && U32(profile[20..]) is xyz or lab &&
            profile[36..40].SequenceEqual("acsp"u8));
        Require(profile[12..16].SequenceEqual("mntr"u8) || profile[12..16].SequenceEqual("scnr"u8) ||
            profile[12..16].SequenceEqual("spac"u8) || profile[12..16].SequenceEqual("prtr"u8));
        uint count = U32(profile[128..]);
        Require(count is >= 1 and <= 4096 && count <= (profile.Length - 132) / 12);
        int tableEnd = 132 + 12 * (int)count;
        var tags = new Dictionary<uint, (int Offset, int Size)>();
        for (int position = 132; position < tableEnd; position += 12)
        {
            uint id = U32(profile[position..]), offset = U32(profile[(position + 4)..]), size = U32(profile[(position + 8)..]);
            Require(offset >= tableEnd && offset <= profile.Length && size >= 8 && size <= profile.Length - offset);
            Require(tags.TryAdd(id, ((int)offset, (int)size)));
        }
        // A2B1 is the media-relative transform. ICC permits A2B0 as its fallback.
        if (tags.TryGetValue(0x41324231, out var inputTag) || tags.TryGetValue(0x41324230, out inputTag))
            return new(null, AvifIccLookup.Read(profile.Slice(inputTag.Offset, inputTag.Size), U32(profile[20..]) == lab));

        Require(U32(profile[20..]) == xyz);
        return new(new(Column(Tag(profile, 0x7258595A)), Column(Tag(profile, 0x6758595A)), Column(Tag(profile, 0x6258595A)),
            ToneCurve.Read(Tag(profile, 0x72545243)), ToneCurve.Read(Tag(profile, 0x67545243)), ToneCurve.Read(Tag(profile, 0x62545243))), null);

        ReadOnlySpan<byte> Tag(ReadOnlySpan<byte> input, uint id)
        {
            Require(tags.TryGetValue(id, out var tag));
            return input.Slice(tag.Offset, tag.Size);
        }
    }

    internal void ConvertToXyz(Span<float> rgb)
    {
        if (lookup is not null)
        {
            lookup.ConvertToXyz(rgb);
            return;
        }
        var transform = matrix!;
        for (int i = 0; i < rgb.Length; i += 3)
        {
            Vector3 xyz = transform.Red * transform.RedCurve.Evaluate(rgb[i]) +
                transform.Green * transform.GreenCurve.Evaluate(rgb[i + 1]) +
                transform.Blue * transform.BlueCurve.Evaluate(rgb[i + 2]);
            rgb[i] = xyz.X;
            rgb[i + 1] = xyz.Y;
            rgb[i + 2] = xyz.Z;
        }
    }

    private static Vector3 Column(ReadOnlySpan<byte> tag)
    {
        Require(tag.Length == 20 && tag[..4].SequenceEqual("XYZ "u8));
        return new((float)Fixed(tag[8..]), (float)Fixed(tag[12..]), (float)Fixed(tag[16..]));
    }

    internal sealed class ToneCurve
    {
        private readonly ushort[]? samples;
        private readonly double scale, gamma, offset, threshold, slope, lowOffset, highOffset;

        internal ToneCurve(ushort[] samples) => this.samples = samples;

        private ToneCurve(double gamma, double scale = 1, double offset = 0, double threshold = 0,
            double slope = 0, double lowOffset = 0, double highOffset = 0)
        {
            Require(gamma > 0 && scale > 0 && slope >= 0);
            if (threshold <= 1) Require(scale * Math.Max(0, threshold) + offset >= -1e-12);
            this.gamma = gamma;
            this.scale = scale;
            this.offset = offset;
            this.threshold = threshold;
            this.slope = slope;
            this.lowOffset = lowOffset;
            this.highOffset = highOffset;
        }

        internal static ToneCurve Read(ReadOnlySpan<byte> tag)
        {
            Require(tag.Length >= 12);
            if (tag[..4].SequenceEqual("curv"u8))
            {
                uint count = U32(tag[8..]);
                Require(count <= (tag.Length - 12) / 2);
                if (count == 0) return new(1);
                if (count == 1) return new(U16(tag[12..]) / 256d);
                var samples = new ushort[count];
                for (int i = 0; i < samples.Length; i++)
                {
                    samples[i] = U16(tag[(12 + 2 * i)..]);
                    Require(i == 0 || samples[i] >= samples[i - 1]);
                }
                return new(samples);
            }
            Require(tag[..4].SequenceEqual("para"u8));
            int kind = U16(tag[8..]);
            ReadOnlySpan<int> counts = [1, 3, 4, 5, 7];
            Require((uint)kind < counts.Length && tag.Length >= 12 + 4 * counts[kind]);
            Span<double> coefficients = stackalloc double[7];
            for (int i = 0; i < counts[kind]; i++) coefficients[i] = Fixed(tag[(12 + 4 * i)..]);
            double g = coefficients[0], a = coefficients[1], b = coefficients[2], c = coefficients[3];
            if (kind == 0) return new(g);
            Require(a > 0);
            double d = kind <= 2 ? -b / a : coefficients[4];
            return kind switch
            {
                1 => new(g, a, b, d),
                2 => new(g, a, b, d, lowOffset: c, highOffset: c),
                3 => new(g, a, b, d, c),
                _ => new(g, a, b, d, c, coefficients[6], coefficients[5])
            };
        }

        internal static int EncodedLength(ReadOnlySpan<byte> tag)
        {
            Require(tag.Length >= 12);
            if (tag[..4].SequenceEqual("curv"u8))
            {
                uint count = U32(tag[8..]);
                Require(count <= (tag.Length - 12) / 2);
                return 12 + 2 * (int)count;
            }
            ReadOnlySpan<int> counts = [1, 3, 4, 5, 7];
            int kind = U16(tag[8..]);
            Require(tag[..4].SequenceEqual("para"u8) && (uint)kind < counts.Length && 12 + 4 * counts[kind] <= tag.Length);
            return 12 + 4 * counts[kind];
        }

        internal float Evaluate(float value)
        {
            if (samples is { } table)
            {
                double index = (double)Math.Clamp(value, 0, 1) * (table.Length - 1);
                int start = (int)index, end = Math.Min(start + 1, table.Length - 1);
                return (float)((table[start] + (table[end] - table[start]) * (index - start)) / ushort.MaxValue);
            }
            double result = value < threshold ? slope * value + lowOffset :
                Math.Pow(Math.Max(0, scale * value + offset), gamma) + highOffset;
            return (float)Math.Clamp(result, 0, 1);
        }
    }

    internal static uint U32(ReadOnlySpan<byte> value) => BinaryPrimitives.ReadUInt32BigEndian(value);
    internal static ushort U16(ReadOnlySpan<byte> value) => BinaryPrimitives.ReadUInt16BigEndian(value);
    internal static double Fixed(ReadOnlySpan<byte> value) => BinaryPrimitives.ReadInt32BigEndian(value) / 65536d;

    internal static void Require(bool condition)
    {
        if (!condition) throw new InvalidDataException("Invalid or unsupported ICC RGB profile.");
    }
}
