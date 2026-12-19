using static System.Buffers.Binary.BinaryPrimitives;

namespace AV1Sharp;

public sealed class Av1MediaFrame
{
    internal Av1MediaFrame(decimal time, DecodedAvifPlanes image, int? profile) =>
        (TimeSeconds, Image, Profile) = (time, image, profile);

    public int? Profile { get; }
    public decimal TimeSeconds { get; }
    public DecodedAvifPlanes Image { get; }
    public DecodedRgbaImage ToRgba() => AvifDecoder.RenderPlanes(Image);
    public void WritePng(Stream destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        Png.Write(destination, ToRgba());
    }

    internal static Av1MediaFrame From(Av1Picture picture, decimal time)
    {
        var c = picture.ColorInfo;
        return new(time, new(picture.Width, picture.Height, picture.BitDepth, picture.SubsamplingX,
            picture.SubsamplingY, c.ChromaSamplePosition, c.ColorPrimaries, c.TransferCharacteristics,
            c.MatrixCoefficients, c.FullRange, picture.Pixels) { Monochrome = picture.Monochrome }, picture.Profile);
    }
}

public sealed class Av1Media : IDisposable
{
    private readonly Stream file;
    private int busy;
    private (int Count, decimal Duration)? measured;
    private readonly Func<IEnumerable<Av1MediaFrame>> read;
    private readonly Func<(int Count, decimal Duration)> timing;
    public string Format { get; }
    public (uint Numerator, uint Denominator)? TimeBase { get; }

    public static Av1Media Open(string path) => OpenOwned(File.OpenRead(path));

    public static Av1Media Open(ReadOnlyMemory<byte> data)
    {
        if (!System.Runtime.InteropServices.MemoryMarshal.TryGetArray(data, out var segment))
            segment = data.ToArray();
        return OpenOwned(new MemoryStream(segment.Array!, segment.Offset, segment.Count, false));
    }

    private static Av1Media OpenOwned(Stream input)
    {
        try { return new(input); }
        catch { input.Dispose(); throw; }
    }

    private Av1Media(Stream input)
    {
        file = input;
        Span<byte> signature = stackalloc byte[8];
        input.ReadExactly(signature);
        input.Position = 0;
        if (signature[..4].SequenceEqual("DKIF"u8))
        {
            Format = "IVF";
            var header = Av1Ivf.ReadFormat(input);
            TimeBase = (header.TimeBaseNumerator, header.TimeBaseDenominator);
            read = Ivf;
            timing = () => ScanIvf(header);
            return;
        }

        if (input.Length > AvifDecoder.MaximumSequenceFileBytes)
            throw new NotSupportedException("MP4, WebM and AVIF input is limited to 64 MiB.");
        byte[] bytes = new byte[input.Length];
        input.ReadExactly(bytes);
        if (ReadUInt32BigEndian(signature) == 0x1a45dfa3)
        {
            Format = "WebM";
            var webm = new WebM(bytes);
            read = webm.Frames;
            timing = () => (webm.Count, webm.Duration);
            return;
        }
        if (!signature[4..].SequenceEqual("ftyp"u8)) throw new NotSupportedException("Unknown input format.");
        var reader = new AvifItemReader.Reader(bytes, new(0, bytes.Length));
        var brands = reader.Box().Content;
        bool animation = AvifSequenceReader.HasSequenceBrand(bytes, brands);
        if (!animation && AvifSequenceReader.HasSequenceBrand(bytes, brands, "avif"))
        {
            Format = "AVIF";
            var still = AvifDecoder.DecodeNative(bytes);
            read = () => [new(0, still, null)];
            timing = () => (1, 0);
            return;
        }
        Format = animation ? "AVIF sequence" : "MP4";
        var sequence = AvifSequenceReader.Read(bytes, Av1VideoDecodeLimits.Default, video: !animation);
        var track = sequence.Color;
        var samples = track.Samples;
        long start = samples.Min(s => s.Timestamp);
        decimal duration = (samples.Max(s => s.Timestamp + s.Duration) - start) / (decimal)track.Timescale;
        timing = () => (samples.Length, duration);
        TimeBase = (1, track.Timescale);
        read = () => Sequence(bytes, sequence, start);
    }

    private static IEnumerable<Av1MediaFrame> Sequence(byte[] bytes, AvifSequenceReader.Sequence sequence, long start)
    {
        var track = sequence.Color;
        var order = Enumerable.Range(0, track.Samples.Length).OrderBy(i => track.Samples[i].Timestamp).ToArray();
        var pending = new Dictionary<int, DecodedAvifFrame>();
        int index = 0, display = 0;
        long memory = 0;
        foreach (var frame in AvifDecoder.DecodeSamples(bytes, sequence, Av1VideoDecodeLimits.Default))
        {
            pending.Add(index++, frame);
            memory += frame.Image.Samples.Length + (frame.Image.Alpha?.Length ?? 0);
            if (memory > AvifDecoder.MaximumDecodedSequenceBytes)
                throw new InvalidDataException("Reordered pictures exceed the memory budget.");
            while (display < order.Length && pending.Remove(order[display], out var next))
            {
                display++;
                memory -= next.Image.Samples.Length + (next.Image.Alpha?.Length ?? 0);
                yield return new((next.Timestamp - start) / (decimal)track.Timescale, next.Image, track.Configuration[1] >> 5);
            }
        }
    }

    private IEnumerable<Av1MediaFrame> Ivf()
    {
        file.Position = 0;
        long? start = null;
        decimal previous = 0;
        foreach (var timed in Av1Ivf.DecodeNativeTimedFrames(file))
        {
            start ??= timed.Timestamp;
            decimal seconds = ((decimal)timed.Timestamp - start.Value) * timed.TimeBaseNumerator / timed.TimeBaseDenominator;
            if (seconds < previous) throw new InvalidDataException("IVF timestamps must be in display order.");
            yield return Av1MediaFrame.From(timed.Picture, seconds);
            previous = seconds;
        }
    }

    private (int, decimal) ScanIvf(Av1IvfInfo header)
    {
        file.Position = 32;
        Span<byte> packet = stackalloc byte[12];
        int count = 0;
        long first = 0, last = 0;
        decimal step = 1;
        while (header.PacketCount == 0 ? file.Position < file.Length : count < header.PacketCount)
        {
            file.ReadExactly(packet);
            int size = ReadInt32LittleEndian(packet);
            if (size is <= 0 or > Av1Syntax.MaximumPacket || size > file.Length - file.Position)
                throw new InvalidDataException("Invalid IVF packet size.");
            long current = ReadInt64LittleEndian(packet[4..]);
            if (count == 0) first = current;
            else if (current < last) throw new InvalidDataException("IVF timestamps must be in display order.");
            else if (current > last) step = (decimal)current - last;
            last = current;
            file.Position += size;
            count = checked(count + 1);
        }
        decimal duration = ((decimal)last - first + step) * header.TimeBaseNumerator / header.TimeBaseDenominator;
        return (count, duration);
    }

    public IEnumerable<Av1MediaFrame> DecodeFrames()
    {
        ObjectDisposedException.ThrowIf(!file.CanRead, this);
        if (Interlocked.Exchange(ref busy, 1) != 0) throw new InvalidOperationException("Finish the current enumeration first.");
        try
        {
            foreach (var frame in read()) yield return frame;
        }
        finally { Volatile.Write(ref busy, 0); }
    }

    public Av1MediaFrame DecodeFirstFrame() => DecodeFrames().First();
    public decimal DurationSeconds => Measure().Duration;
    public int FrameCount => Measure().Count;

    private (int Count, decimal Duration) Measure()
    {
        ObjectDisposedException.ThrowIf(!file.CanRead, this);
        if (measured is { } cached) return cached;
        long offset = file.Position;
        try { return measured ??= timing(); }
        finally { file.Position = offset; }
    }

    public void Dispose() => file.Dispose();
}
