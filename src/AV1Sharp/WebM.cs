using static System.Buffers.Binary.BinaryPrimitives;

namespace AV1Sharp;

internal sealed class WebM
{
    private readonly byte[] data;
    private readonly List<(int Offset, int Size, decimal Time)> packets = [];
    internal int Count => packets.Count;
    internal decimal Duration { get; }

    internal WebM(byte[] bytes)
    {
        data = bytes;
        var root = new Element(0, 0, bytes.Length);
        var segment = Child(root, 0x18538067);
        var info = Child(segment, 0x1549a966);
        decimal scale = (Number(info, 0x2ad7b1) ?? 1000000) / 1000000000m;
        if (scale <= 0) throw new InvalidDataException("Invalid WebM time scale.");
        var tracks = Child(segment, 0x1654ae6b);
        var video = Children(tracks).FirstOrDefault(t => t.Id == 0xae && Number(t, 0x83) == 1 &&
            Payload(Child(t, 0x86)).SequenceEqual("V_AV1"u8));
        long track = Number(video, 0xd7) ?? throw new InvalidDataException("Missing AV1 track.");
        foreach (var cluster in Children(segment).Where(c => c.Id == 0x1f43b675))
        {
            long baseTime = Number(cluster, 0xe7) ?? throw new InvalidDataException("Missing cluster time.");
            foreach (var item in Children(cluster))
            {
                if (item.Id is not (0xa3 or 0xa0)) continue;
                var block = item.Id == 0xa3 ? item : Child(item, 0xa1);
                int offset = block.Start;
                if (Vint(ref offset, block.End, false) != track) continue;
                if (block.End - offset <= 3 || (data[offset + 2] & 6) != 0)
                    throw new InvalidDataException("Expected a complete, unlaced WebM block.");
                decimal time = ((decimal)baseTime + ReadInt16BigEndian(data.AsSpan(offset))) * scale;
                if (Count >= 100000 || Count > 0 && time < packets[^1].Time)
                    throw new InvalidDataException("Expected at most 100000 WebM blocks in display order.");
                packets.Add((offset + 3, block.End - offset - 3, time));
            }
        }
        if (Count == 0) throw new InvalidDataException("Empty WebM track.");
        decimal step = Number(video, 0x23e383) / 1000000000m ?? (Count > 1 ? packets[^1].Time - packets[^2].Time : 0);
        Duration = packets[^1].Time - packets[0].Time + step;
    }

    internal IEnumerable<Av1MediaFrame> Frames()
    {
        var decoder = new Av1Decoder(preserveNativePrecision: true);
        foreach (var (offset, size, time) in packets)
        {
            byte[] pixels = decoder.DecodeFrame(data.AsSpan(offset, size));
            yield return Av1MediaFrame.From(decoder.DescribePicture(pixels, 0), time - packets[0].Time);
        }
    }

    private readonly record struct Element(long Id, int Start, int End);
    private ReadOnlySpan<byte> Payload(Element e) => data.AsSpan(e.Start, e.End - e.Start);
    private Element Child(Element parent, long id) => Children(parent).FirstOrDefault(e => e.Id == id);

    private long? Number(Element parent, long id)
    {
        var element = Child(parent, id);
        if (element.Id == 0) return null;
        var bytes = Payload(element);
        if (bytes.Length is 0 or > 8) throw new InvalidDataException("Invalid WebM integer.");
        long value = 0;
        foreach (byte b in bytes) value = checked(value * 256 + b);
        return value;
    }

    private IEnumerable<Element> Children(Element parent)
    {
        int position = parent.Start;
        while (position < parent.End)
        {
            long id = Vint(ref position, parent.End, true);
            long length = Vint(ref position, parent.End, false);
            if (length > parent.End - position) throw new InvalidDataException("Truncated WebM element.");
            int end = position + (int)length;
            yield return new(id, position, end);
            position = end;
        }
    }

    private long Vint(ref int position, int end, bool identifier)
    {
        if (position >= end || data[position] == 0) throw new InvalidDataException("Invalid WebM element.");
        int first = data[position++];
        int mask = 128, extra = 0;
        while ((first & mask) == 0) { mask >>= 1; extra++; }
        if (end - position < extra || identifier && extra > 3) throw new InvalidDataException("Invalid WebM length.");
        long value = identifier ? first : first ^ mask;
        for (int i = 0; i < extra; i++) value = (value << 8) | data[position++];
        return value;
    }
}
