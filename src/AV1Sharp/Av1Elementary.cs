namespace AV1Sharp;

public enum Av1ElementaryFormat
{
    LowOverhead,
    AnnexB
}

public static class Av1Elementary
{
    public static IEnumerable<Av1Picture> DecodePictures(Stream source, Av1ElementaryFormat format,
        Av1VideoDecodeLimits? limits = null, int operatingPoint = 0, bool applyFilmGrain = true)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)format, (uint)Av1ElementaryFormat.AnnexB);
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)operatingPoint, 31u);
        var decoder = new Av1Decoder(limits ?? Av1VideoDecodeLimits.Default, applyFilmGrain: applyFilmGrain);
        return Pictures(source, format, decoder, operatingPoint);
    }

    private static IEnumerable<Av1Picture> Pictures(Stream source, Av1ElementaryFormat format, Av1Decoder decoder, int point)
    {
        using var packet = new MemoryStream();
        int nextByte = source.ReadByte();
        while (nextByte >= 0)
        {
            packet.SetLength(0);
            IReadOnlyList<Av1Picture> pictures;
            if (format == Av1ElementaryFormat.AnnexB)
            {
                int length = ReadLength(source, packet, nextByte);
                AvifDecoder.Require(length > 0);
                Append(source, packet, length);
                pictures = decoder.DecodeAnnexBPictures(packet.GetBuffer().AsSpan(0, (int)packet.Length), point);
            }
            else
            {
                ReadLowOverhead(source, packet, ref nextByte);
                pictures = decoder.DecodeTemporalUnit(packet.GetBuffer().AsSpan(0, (int)packet.Length), point);
            }
            foreach (var picture in pictures) yield return picture;
            if (format == Av1ElementaryFormat.AnnexB) nextByte = source.ReadByte();
        }
    }

    private static void ReadLowOverhead(Stream source, MemoryStream packet, ref int header)
    {
        while (header >= 0)
        {
            if (Av1Obu.TypeOf((byte)header) == Av1ObuType.TemporalDelimiter && packet.Length != 0) return;
            AvifDecoder.Require((header & 0x82) == 2 && packet.Length < Av1Syntax.MaximumPacket);
            packet.WriteByte((byte)header);
            if ((header & 4) != 0)
            {
                AvifDecoder.Require(packet.Length < Av1Syntax.MaximumPacket);
                packet.WriteByte((byte)ReadRequiredByte(source));
            }
            int length = ReadLength(source, packet, ReadRequiredByte(source));
            Append(source, packet, length);
            header = source.ReadByte();
        }
    }

    private static int ReadLength(Stream source, MemoryStream packet, int firstByte)
    {
        ulong length = 0;
        int part = firstByte;
        for (int i = 0; i < 8; i++)
        {
            AvifDecoder.Require(packet.Length < Av1Syntax.MaximumPacket);
            packet.WriteByte((byte)part);
            length |= (ulong)(part & 127) << (7 * i);
            if ((part & 128) == 0)
            {
                AvifDecoder.Require(length <= Av1Syntax.MaximumPacket);
                return (int)length;
            }
            if (i < 7) part = ReadRequiredByte(source);
        }
        throw new InvalidDataException("Invalid AV1 OBU length.");
    }

    private static void Append(Stream source, MemoryStream packet, int count)
    {
        int offset = (int)packet.Length;
        AvifDecoder.Require(count <= Av1Syntax.MaximumPacket - offset);
        packet.SetLength(offset + count);
        source.ReadExactly(packet.GetBuffer().AsSpan(offset, count));
        packet.Position = packet.Length;
    }

    private static int ReadRequiredByte(Stream source)
    {
        int value = source.ReadByte();
        if (value < 0) throw new EndOfStreamException("Truncated AV1 stream.");
        return value;
    }
}
