namespace AV1Sharp;

internal enum Av1ObuType
{
    SequenceHeader = 1,
    TemporalDelimiter = 2,
    FrameHeader = 3,
    TileGroup = 4,
    Metadata = 5,
    Frame = 6,
    RedundantFrameHeader = 7,
    TileList = 8,
    Padding = 15
}

internal readonly ref struct Av1Obu(Av1ObuType type, int temporalId, int spatialId, ReadOnlySpan<byte> payload, bool hasExtension = false)
{
    internal Av1ObuType Type { get; } = type;
    internal int TemporalId { get; } = temporalId;
    internal int SpatialId { get; } = spatialId;
    internal bool HasExtension { get; } = hasExtension;
    internal ReadOnlySpan<byte> Payload { get; } = payload;

    internal static Av1ObuType TypeOf(byte header) => (Av1ObuType)((header >> 3) & 15);

    internal static bool IsAncillary(Av1ObuType type) =>
        type is Av1ObuType.Metadata or Av1ObuType.Padding || (int)type is 0 or >= 9 and <= 14;

    internal void WriteLowOverhead(Stream output)
    {
        bool extension = HasExtension || TemporalId != 0 || SpatialId != 0;
        output.WriteByte((byte)(((int)Type << 3) | (extension ? 6 : 2)));
        if (extension) output.WriteByte((byte)((TemporalId << 5) | (SpatialId << 3)));
        WriteLength(output, Payload.Length);
        output.Write(Payload);
    }

    private static void WriteLength(Stream output, int length)
    {
        do
        {
            byte part = (byte)(length & 127);
            length >>= 7;
            output.WriteByte((byte)(part | (length == 0 ? 0 : 128)));
        } while (length != 0);
    }

    internal static Av1Obu Read(ref ReadOnlySpan<byte> input, bool lengthDelimited = false)
    {
        var source = input;
        AvifDecoder.Require(!source.IsEmpty);
        int header = source[0];
        AvifDecoder.Require((header & 0x80) == 0);
        source = source[1..];
        var type = TypeOf((byte)header);
        int temporalId = 0, spatialId = 0;
        bool extension = (header & 4) != 0;
        if (extension)
        {
            AvifDecoder.Require(!source.IsEmpty);
            temporalId = source[0] >> 5;
            spatialId = (source[0] >> 3) & 3;
            source = source[1..];
        }
        bool hasSize = (header & 2) != 0;
        AvifDecoder.Require(hasSize || lengthDelimited);
        int size = hasSize ? ReadLength(ref source) : source.Length;
        AvifDecoder.Require(size <= source.Length && (!lengthDelimited || size == source.Length));
        if (type == Av1ObuType.TemporalDelimiter && size > 0)
        {
            var trailing = new AvifDecoder.Bits(source[..size]);
            trailing.ExpectTrailingBits();
        }
        input = source[size..];
        return new(type, temporalId, spatialId, source[..size], extension);
    }

    internal static Av1Obu ReadTileGroup(ref ReadOnlySpan<byte> units, int temporalId, int spatialId,
        scoped ReadOnlySpan<byte> frameHeader)
    {
        while (true)
        {
            var obu = Read(ref units);
            if (IsAncillary(obu.Type)) continue;
            AvifDecoder.Require(obu.TemporalId == temporalId && obu.SpatialId == spatialId);
            if (obu.Type == Av1ObuType.RedundantFrameHeader)
            {
                AvifDecoder.Require(!frameHeader.IsEmpty && obu.Payload.TrimEnd((byte)0).SequenceEqual(frameHeader.TrimEnd((byte)0)));
                continue;
            }
            AvifDecoder.Require(obu.Type == Av1ObuType.TileGroup);
            return obu;
        }
    }

    internal static ReadOnlySpan<byte> ReadAnnexBUnit(ref ReadOnlySpan<byte> input)
    {
        var source = input;
        int size = ReadLength(ref source);
        AvifDecoder.Require(size > 0 && size <= source.Length);
        input = source[size..];
        return source[..size];
    }

    private static int ReadLength(ref ReadOnlySpan<byte> input)
    {
        ulong value = 0;
        for (int i = 0; i < 8 && i < input.Length; i++)
        {
            int part = input[i];
            value |= (ulong)(part & 127) << (7 * i);
            if ((part & 128) != 0) continue;
            AvifDecoder.Require(value <= Av1Syntax.MaximumPacket);
            input = input[(i + 1)..];
            return (int)value;
        }
        throw new InvalidDataException("Invalid AV1 OBU length.");
    }
}
