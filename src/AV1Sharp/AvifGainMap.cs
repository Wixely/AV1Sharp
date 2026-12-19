using static AV1Sharp.AvifContainer;

namespace AV1Sharp;

public readonly record struct AvifGainFraction(long Numerator, uint Denominator)
{
    public double Value => (double)Numerator / Denominator;
}

public readonly record struct AvifGainChannel(AvifGainFraction Minimum, AvifGainFraction Maximum, AvifGainFraction Gamma,
    AvifGainFraction BaseOffset, AvifGainFraction AlternateOffset);

public sealed record AvifGainMapParameters(AvifGainFraction BaseHeadroom, AvifGainFraction AlternateHeadroom,
    AvifGainChannel Red, AvifGainChannel Green, AvifGainChannel Blue, bool UseBaseColourSpace);

public sealed record AvifGainMapAlternate(int ColorPrimaries, int TransferCharacteristics, int MatrixCoefficients,
    bool FullRange, int? BitDepth, bool Monochrome, AvifImageMetadata Metadata);

public sealed record DecodedAvifGainMap(DecodedAvifPlanes BaseImage, DecodedAvifPlanes GainImage,
    AvifGainMapParameters Parameters, AvifGainMapAlternate Alternate);

internal static class AvifGainMap
{
    internal static AvifGainMapParameters Read(ReadOnlySpan<byte> payload)
    {
        var bits = new AvifDecoder.Bits(payload);
        AvifDecoder.Require(bits.Take(8) == 0 && bits.Take(16) == 0);
        int writer = bits.Take(16);
        bool multiple = bits.Flag(), baseSpace = bits.Flag();
        bits.Take(6);
        var baseHeadroom = ReadFraction(ref bits, signed: false);
        var alternateHeadroom = ReadFraction(ref bits, signed: false);
        AvifDecoder.Require((decimal)baseHeadroom.Numerator * alternateHeadroom.Denominator !=
            (decimal)alternateHeadroom.Numerator * baseHeadroom.Denominator);
        var red = ReadChannel(ref bits);
        var green = multiple ? ReadChannel(ref bits) : red;
        var blue = multiple ? ReadChannel(ref bits) : red;
        AvifDecoder.Require(writer != 0 || bits.Remaining == 0);
        return new(baseHeadroom, alternateHeadroom, red, green, blue, baseSpace);

        static AvifGainChannel ReadChannel(ref AvifDecoder.Bits bits)
        {
            var channel = new AvifGainChannel(ReadFraction(ref bits, signed: true), ReadFraction(ref bits, signed: true),
                ReadFraction(ref bits, signed: false), ReadFraction(ref bits, signed: true), ReadFraction(ref bits, signed: true));
            AvifDecoder.Require(channel.Gamma.Numerator != 0 && channel.Minimum.Value <= channel.Maximum.Value);
            return channel;
        }

        static AvifGainFraction ReadFraction(ref AvifDecoder.Bits bits, bool signed)
        {
            uint value = bits.Unsigned(32), denominator = bits.Unsigned(32);
            AvifDecoder.Require(denominator != 0);
            return new(signed ? unchecked((int)value) : value, denominator);
        }
    }

    internal static byte[] Write(AvifGainMapParameters parameters)
    {
        if ((decimal)parameters.BaseHeadroom.Numerator * parameters.AlternateHeadroom.Denominator ==
            (decimal)parameters.AlternateHeadroom.Numerator * parameters.BaseHeadroom.Denominator)
            throw new ArgumentException("The base and alternate display headroom must differ.", nameof(parameters));
        bool separate = parameters.Red != parameters.Green || parameters.Red != parameters.Blue;
        List<byte[]> parts =
        [
            [0, 0, 0, 0, 0, (byte)((separate ? 128 : 0) | (parameters.UseBaseColourSpace ? 64 : 0))],
            Fraction(parameters.BaseHeadroom, signed: false), Fraction(parameters.AlternateHeadroom, signed: false)
        ];
        AppendChannel(parameters.Red);
        if (separate)
        {
            AppendChannel(parameters.Green);
            AppendChannel(parameters.Blue);
        }
        return parts.SelectMany(part => part).ToArray();

        void AppendChannel(AvifGainChannel channel)
        {
            if (channel.Gamma.Numerator <= 0 || channel.Minimum.Value > channel.Maximum.Value)
                throw new ArgumentException("Invalid gain range or gamma.", nameof(parameters));
            parts.Add(Fraction(channel.Minimum, signed: true));
            parts.Add(Fraction(channel.Maximum, signed: true));
            parts.Add(Fraction(channel.Gamma, signed: false));
            parts.Add(Fraction(channel.BaseOffset, signed: true));
            parts.Add(Fraction(channel.AlternateOffset, signed: true));
        }

        static byte[] Fraction(AvifGainFraction number, bool signed)
        {
            if (number.Denominator == 0 || (signed ? number.Numerator is < int.MinValue or > int.MaxValue :
                number.Numerator is < 0 or > uint.MaxValue))
                throw new ArgumentException("The fraction cannot be represented in AVIF gain map metadata.", nameof(parameters));
            return [.. U32(unchecked((uint)number.Numerator)), .. U32(number.Denominator)];
        }
    }
}
