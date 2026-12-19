using static AV1Sharp.AvifDecoder;
using static AV1Sharp.AvifItemReader;
using IsoRange = AV1Sharp.AvifItemReader.Range;

namespace AV1Sharp;

internal static class AvifSequenceReader
{
    internal const int MaximumFrames = 512;
    private const int MaximumTracks = 16;
    internal readonly record struct Sample(IsoRange Data, long Timestamp, uint Duration, bool Sync);
    internal sealed record Track(uint Id, int Width, int Height, uint Timescale, Sample[] Samples, byte[] Configuration,
        Cicp? Color, AvifImageMetadata Metadata, uint AuxiliaryOf, uint PremultipliedBy, bool IsAlpha, int? RepetitionCount)
    {
        internal long DecodedSampleBytes
        {
            get
            {
                int flags = Configuration[2];
                int count = Av1IntraPicture.SampleCount(Width, Height, (flags & 8) != 0 ? 2 : 1,
                    (flags & 16) != 0, (flags & 4) != 0 ? 2 : 1);
                return (long)count * ((flags & 64) != 0 ? 2 : 1);
            }
        }
    }
    internal sealed record Sequence(Track Color, Track? Alpha, bool Premultiplied);

    internal static Sequence Read(ReadOnlySpan<byte> file, Av1VideoDecodeLimits limits, bool video = false)
    {
        limits.Validate();
        Require(file.Length <= MaximumSequenceFileBytes);
        var top = new Reader(file, new(0, file.Length));
        var brands = top.Box();
        Require(brands.Type == "ftyp" && (video || HasSequenceBrand(file, brands.Content)));
        IsoRange? movie = null;
        var media = new List<IsoRange>();
        while (!top.Empty)
        {
            var box = top.Box();
            if (box.Type == "moov")
            {
                Require(movie is null);
                movie = box.Content;
            }
            else if (box.Type == "mdat") media.Add(box.Content);
            else if (video && box.Type == "moof") throw new NotSupportedException("Fragmented MP4 is not supported.");
        }
        Require(movie.HasValue && media.Count > 0);
        var tables = Children(file, movie!.Value, allowTracks: true);
        uint movieTimescale = Timescale(file, Required(tables, "mvhd"), out _);
        var tracks = new List<Track>();
        var entries = new Reader(file, movie.Value);
        while (!entries.Empty)
        {
            var entry = entries.Box();
            if (entry.Type != "trak") continue;
            Require(tracks.Count < MaximumTracks);
            if (ReadTrack(file, entry.Content, media, movieTimescale, limits, video) is { } track)
            {
                Require(!tracks.Exists(other => other.Id == track.Id));
                tracks.Add(track);
            }
        }
        var main = tracks.Find(track => track.AuxiliaryOf == 0 && !track.IsAlpha) ??
            throw new InvalidDataException(video ? "Missing AV1 video track." : "Missing AVIF image sequence track.");
        var alpha = tracks.Find(track => track.IsAlpha && track.AuxiliaryOf == main.Id);
        Require(main.PremultipliedBy == 0 || (alpha is not null && main.PremultipliedBy == alpha.Id));
        if (alpha is not null)
        {
            Require(alpha.Width == main.Width && alpha.Height == main.Height && alpha.Samples.Length == main.Samples.Length &&
                alpha.RepetitionCount == main.RepetitionCount &&
                (alpha.Metadata.CleanAperture is null || alpha.Metadata.CleanAperture == main.Metadata.CleanAperture) &&
                ((alpha.Metadata.CounterClockwiseQuarterTurns == 0 && alpha.Metadata.MirrorAxis is null) ||
                    (alpha.Metadata.CounterClockwiseQuarterTurns == main.Metadata.CounterClockwiseQuarterTurns &&
                        alpha.Metadata.MirrorAxis == main.Metadata.MirrorAxis)));
            for (int i = 0; i < main.Samples.Length; i++)
            {
                var sample = main.Samples[i];
                var auxiliary = alpha.Samples[i];
                Require((decimal)sample.Timestamp * alpha.Timescale == (decimal)auxiliary.Timestamp * main.Timescale &&
                    (ulong)sample.Duration * alpha.Timescale == (ulong)auxiliary.Duration * main.Timescale &&
                    (!sample.Sync || auxiliary.Sync));
            }
        }
        return new(main, alpha, main.PremultipliedBy != 0);
    }

    private static Track? ReadTrack(ReadOnlySpan<byte> file, IsoRange range, List<IsoRange> media, uint movieTimescale,
        Av1VideoDecodeLimits limits, bool video)
    {
        var track = Children(file, range);
        var mediaBox = Children(file, Required(track, "mdia"));
        var handler = new Reader(file, Required(mediaBox, "hdlr"));
        handler.FullBox(0);
        Require(handler.Number(4) == 0);
        string handlerType = handler.Text(4);
        if (video ? handlerType != "vide" : handlerType is not ("pict" or "auxv")) return null;
        var header = new Reader(file, Required(track, "tkhd"));
        int size = header.FullBox(1, out _) == 0 ? 4 : 8;
        header.Skip(size * 2);
        uint id = (uint)header.Number(4);
        Require(id != 0);
        header.Skip(4);
        ulong trackDuration = header.Number(size);
        header.Skip(16);
        var geometry = header.Remaining.In(file);
        Require(geometry.Length == 44);
        var orientation = AvifTrackOrientation.Read(geometry[..36]);
        uint timeScale = Timescale(file, Required(mediaBox, "mdhd"), out ulong mediaDuration);
        var minf = Children(file, Required(mediaBox, "minf"));
        var dataInfo = Children(file, Required(minf, "dinf"));
        var dataRef = new Reader(file, Required(dataInfo, "dref"));
        Require(dataRef.FullBox(0) == 0 && dataRef.Number(4) == 1);
        var dataEntry = dataRef.Box();
        var url = new Reader(file, dataEntry.Content);
        Require(dataEntry.Type == "url " && url.FullBox(0, out int flags) == 0 && flags == 1 && url.Empty && dataRef.Empty);
        var sampleTable = Children(file, Required(minf, "stbl"));
        var sampleDescription = new Reader(file, Required(sampleTable, "stsd"));
        Require(sampleDescription.FullBox(0) == 0 && sampleDescription.Number(4) == 1);
        var description = sampleDescription.Box();
        if (video && description.Type != "av01") return null;
        Require(description.Type == "av01" && sampleDescription.Empty);
        var visual = new Reader(file, description.Content);
        Require(visual.Number(6) == 0 && visual.Number(2) == 1);
        visual.Skip(16);
        int width = (int)visual.Number(2), height = (int)visual.Number(2);
        if (!limits.Contains(width, height))
            throw new InvalidDataException("The AVIF sequence track exceeds the configured dimensions.");
        visual.Skip(50);
        var properties = Children(file, visual.Remaining, allowColor: true);
        var configuration = Required(properties, "av1C").In(file);
        Require(configuration.Length >= 4 && configuration[0] == 0x81);
        Cicp? color = null;
        byte[]? icc = null;
        bool restricted = false;
        foreach (var box in Boxes(file, visual.Remaining))
        {
            if (box.Type != "colr") continue;
            var colr = new Reader(file, box.Content);
            string kind = colr.Text(4);
            if (kind == "nclx")
            {
                Require(color is null);
                color = new((int)colr.Number(2), (int)colr.Number(2), (int)colr.Number(2), colr.Number(1) == 128);
                Require(colr.Empty);
            }
            else if (kind is "prof" or "rICC")
            {
                Require(icc is null);
                icc = colr.Rest().ToArray();
                restricted = kind == "rICC";
            }
        }
        bool isAlpha = false;
        if (properties.TryGetValue("auxi", out var auxiliary))
        {
            var text = new Reader(file, auxiliary);
            text.FullBox(0);
            isAlpha = text.ReadString() == AlphaType;
        }
        uint auxiliaryOf = 0, premultipliedBy = 0;
        if (track.TryGetValue("tref", out var links))
        {
            var types = Children(file, links);
            if (types.TryGetValue("auxl", out var aux)) auxiliaryOf = TrackId(file, aux);
            if (types.TryGetValue("prem", out var prem)) premultipliedBy = TrackId(file, prem);
        }

        var samples = Samples(file, sampleTable, media, out long decodeDuration);
        Require(samples.Select(sample => sample.Timestamp).Distinct().Count() == samples.Length);
        Require((ulong)decodeDuration == mediaDuration);
        int? repetitions = 0;
        if (track.TryGetValue("edts", out var editBox))
        {
            var edits = Children(file, editBox);
            var edit = new Reader(file, Required(edits, "elst"));
            int editSize = edit.FullBox(1, out int editFlags) == 0 ? 4 : 8;
            Require(editFlags is 0 or 1 && edit.Number(4) == 1);
            ulong segment = edit.Number(editSize);
            Require(segment > 0 && edit.Number(editSize) == 0 && edit.Number(4) == 65536 && edit.Empty);
            decimal rounding = (decimal)segment * timeScale - (decimal)mediaDuration * movieTimescale;
            Require(video ? editFlags == 0 && Math.Abs(rounding) < timeScale : rounding == 0);
            if (editFlags == 1)
            {
                ulong unlimited = size == 4 ? uint.MaxValue : ulong.MaxValue;
                bool repeatsIndefinitely = trackDuration == unlimited || size == 8 && trackDuration == long.MaxValue;
                Require(trackDuration >= segment && (repeatsIndefinitely || (trackDuration - 1) / segment <= int.MaxValue));
                repetitions = repeatsIndefinitely ? null : checked((int)((trackDuration - 1) / segment));
            }
        }
        var metadata = new AvifImageMetadata
        {
            CleanAperture = properties.TryGetValue("clap", out var aperture) ? ReadCrop(aperture.In(file), width, height) : null,
            CounterClockwiseQuarterTurns = orientation.Turns,
            MirrorAxis = orientation.Mirror,
            PixelAspectRatio = properties.TryGetValue("pasp", out var aspectRatio)
                ? AvifPixelAspectRatio.Read(aspectRatio.In(file)) : null,
            IccProfile = icc,
            RestrictedIccProfile = restricted,
            ContentLightLevel = properties.TryGetValue("clli", out var clli) ? AvifHdrMetadata.ReadLightLevel(clli.In(file)) : null,
            MasteringDisplay = properties.TryGetValue("mdcv", out var mdcv) ? AvifHdrMetadata.ReadMasteringDisplay(mdcv.In(file)) : null
        };
        return new(id, width, height, timeScale, samples, configuration.ToArray(), color,
            metadata, auxiliaryOf, premultipliedBy, isAlpha, repetitions);
    }

    private static Sample[] Samples(ReadOnlySpan<byte> file, Dictionary<string, IsoRange> table, List<IsoRange> media,
        out long decodeDuration)
    {
        var lengths = SampleLengths(file, table);
        int count = lengths.Length;
        bool offsets64 = table.TryGetValue("co64", out var chunkBox);
        Require(offsets64 != table.ContainsKey("stco"));
        var chunks = new Reader(file, offsets64 ? chunkBox : Required(table, "stco"));
        chunks.FullBox(0);
        int chunkCount = chunks.Count(4, count);
        var sampleChunks = new Reader(file, Required(table, "stsc"));
        sampleChunks.FullBox(0);
        int runs = sampleChunks.Count(4, chunkCount);
        Require(chunkCount > 0 && runs > 0);
        var layout = new (int First, int Count)[runs];
        for (int i = 0; i < runs; i++)
        {
            int first = sampleChunks.Count(4, chunkCount), perChunk = sampleChunks.Count(4, count);
            Require((i == 0 ? first == 1 : first > layout[i - 1].First) && perChunk > 0 && sampleChunks.Number(4) == 1);
            layout[i] = (first, perChunk);
        }
        Require(sampleChunks.Empty);
        var samples = new Sample[count];
        int index = 0;
        for (int chunk = 1, run = 0; chunk <= chunkCount; chunk++)
        {
            if (run + 1 < runs && layout[run + 1].First == chunk) run++;
            int start = chunks.Count(offsets64 ? 8 : 4, file.Length);
            for (int i = 0; i < layout[run].Count; i++, index++)
            {
                Require(index < count && lengths[index] > 0 && lengths[index] <= file.Length - start);
                var location = new IsoRange(start, lengths[index]);
                Require(media.Exists(part => part.Start <= location.Start && part.End >= location.End));
                samples[index] = new(location, 0, 0, !table.ContainsKey("stss"));
                start = location.End;
            }
        }
        Require(index == count && chunks.Empty);
        var time = new Reader(file, Required(table, "stts"));
        time.FullBox(0);
        int times = time.Count(4, count);
        long clock = 0;
        index = 0;
        for (int i = 0; i < times; i++)
        {
            int frames = time.Count(4, count - index);
            uint duration = (uint)time.Number(4);
            Require(frames > 0 && duration > 0);
            for (int n = 0; n < frames; n++, index++)
            {
                samples[index] = samples[index] with { Timestamp = clock, Duration = duration };
                clock += duration;
            }
        }
        Require(index == count && time.Empty);
        decodeDuration = clock;
        if (table.TryGetValue("ctts", out var composition))
        {
            var offsets = new Reader(file, composition);
            int version = offsets.FullBox(1);
            int entries = offsets.Count(4, count);
            index = 0;
            for (int i = 0; i < entries; i++)
            {
                int frames = offsets.Count(4, count - index);
                uint delta = (uint)offsets.Number(4);
                long signedDelta = version == 0 ? delta : unchecked((int)delta);
                Require(frames > 0);
                for (int n = 0; n < frames; n++, index++)
                    samples[index] = samples[index] with { Timestamp = samples[index].Timestamp + signedDelta };
            }
            Require(index == count && offsets.Empty);
        }
        if (table.TryGetValue("stss", out var sync))
        {
            var keys = new Reader(file, sync);
            keys.FullBox(0);
            int keyCount = keys.Count(4, count), previous = 0;
            for (int i = 0; i < keyCount; i++)
            {
                int at = keys.Count(4, count);
                Require(at > previous);
                samples[at - 1] = samples[at - 1] with { Sync = true };
                previous = at;
            }
            Require(keys.Empty);
        }
        Require(samples[0].Sync);
        return samples;
    }

    private static int[] SampleLengths(ReadOnlySpan<byte> file, Dictionary<string, IsoRange> table)
    {
        bool compact = table.TryGetValue("stz2", out var compactSize);
        Require(compact != table.ContainsKey("stsz"));
        var sizes = new Reader(file, compact ? compactSize : Required(table, "stsz"));
        sizes.FullBox(0, out int flags);
        Require(flags == 0);
        int fixedSize = 0, fieldBits = 32;
        if (compact)
        {
            Require(sizes.Number(3) == 0);
            fieldBits = (int)sizes.Number(1);
            Require(fieldBits is 4 or 8 or 16);
        }
        else fixedSize = sizes.Count(4, MaximumSequenceFileBytes);
        int count = sizes.Count(4, MaximumFrames);
        Require(count > 0);
        var lengths = new int[count];
        if (fixedSize != 0) Array.Fill(lengths, fixedSize);
        else if (fieldBits == 4)
        {
            for (int i = 0; i < count; i += 2)
            {
                int pair = (int)sizes.Number(1);
                lengths[i] = pair >> 4;
                if (i + 1 < count) lengths[i + 1] = pair & 15;
                else Require((pair & 15) == 0);
            }
        }
        else
            for (int i = 0; i < count; i++) lengths[i] = sizes.Count(fieldBits / 8, MaximumSequenceFileBytes);
        Require(sizes.Empty);
        return lengths;
    }

    private static uint Timescale(ReadOnlySpan<byte> file, IsoRange range, out ulong duration)
    {
        var box = new Reader(file, range);
        int width = box.FullBox(1) == 0 ? 4 : 8;
        box.Skip(2 * width);
        uint scale = (uint)box.Number(4);
        duration = box.Number(width);
        Require(scale != 0);
        return scale;
    }

    private static uint TrackId(ReadOnlySpan<byte> file, IsoRange range)
    {
        var box = new Reader(file, range);
        uint id = (uint)box.Number(4);
        Require(id != 0 && box.Empty);
        return id;
    }

    internal static bool HasSequenceBrand(ReadOnlySpan<byte> file, IsoRange range, string brand = "avis")
    {
        var box = new Reader(file, range);
        bool found = box.Text(4) == brand;
        box.Skip(4);
        while (!box.Empty) found |= box.Text(4) == brand;
        return found;
    }

    private static Box[] Boxes(ReadOnlySpan<byte> file, IsoRange range)
    {
        var children = new List<Box>();
        var read = new Reader(file, range);
        while (!read.Empty) children.Add(read.Box());
        return children.ToArray();
    }

    private static Dictionary<string, IsoRange> Children(ReadOnlySpan<byte> file, IsoRange range, bool allowTracks = false,
        bool allowColor = false)
    {
        var children = new Dictionary<string, IsoRange>(StringComparer.Ordinal);
        foreach (var box in Boxes(file, range))
        {
            if ((allowTracks && box.Type == "trak") || (allowColor && box.Type == "colr")) continue;
            Require(children.TryAdd(box.Type, box.Content));
        }
        return children;
    }

    private static IsoRange Required(Dictionary<string, IsoRange> boxes, string type) =>
        boxes.TryGetValue(type, out var box) ? box : throw new InvalidDataException($"Missing AVIF sequence box {type}.");
}
