using static AV1Sharp.AvifContainer;
using static System.Buffers.Binary.BinaryPrimitives;

namespace AV1Sharp;

internal static class AvifSequenceWriter
{
    private static readonly byte[] IdentityMatrix =
        [.. U32(65536), .. U32(0), .. U32(0), .. U32(0), .. U32(65536), .. U32(0), .. U32(0), .. U32(0), .. U32(1u << 30)];

    internal static byte[] Movie(int width, int height, Av1ColorConfiguration color, AvifImageMetadata? metadata,
        uint[] durations, uint timescale, int? repetitionCount, bool premultiplied, byte[][] colorSamples, uint[] colorOffsets,
        byte[][]? alphaSamples, uint[]? alphaOffsets, (int Level, bool HighTier) colorOperatingPoint,
        (int Level, bool HighTier) alphaOperatingPoint, int keyFrameInterval)
    {
        ulong cycle = (ulong)durations.Sum(value => (long)value);
        ulong playback = repetitionCount is { } count ? checked(cycle * ((ulong)count + 1)) : ulong.MaxValue;
        uint nextTrack = alphaSamples is null ? 2u : 3u;
        byte[] header = FullBox("mvhd", 1u << 24, new byte[16], U32(timescale), U64(playback), U32(65536), U16(256),
            new byte[10], IdentityMatrix, new byte[24], U32(nextTrack));
        int displayWidth = metadata?.CleanAperture?.Width ?? width, displayHeight = metadata?.CleanAperture?.Height ?? height;
        byte[] orientation = AvifTrackOrientation.Write(metadata?.CounterClockwiseQuarterTurns ?? 0, metadata?.MirrorAxis,
            displayWidth, displayHeight);
        byte[] main = Track(1, color, colorSamples, colorOffsets, colorOperatingPoint);
        byte[] alpha = alphaSamples is null ? [] : Track(2, Av1ColorConfiguration.Alpha(color.BitDepth), alphaSamples, alphaOffsets!,
            alphaOperatingPoint);
        return Box("moov", header, main, alpha);

        byte[] Track(uint id, Av1ColorConfiguration format, byte[][] samples, uint[] offsets, (int Level, bool HighTier) operatingPoint)
        {
            bool auxiliary = id == 2;
            int interval = auxiliary ? 1 : keyFrameInterval;
            bool inter = interval > 1 && samples.Length > 1;
            byte[] trackHeader = FullBox("tkhd", (1u << 24) | 1, new byte[16], U32(id), U32(0), U64(playback),
                new byte[16], orientation, U32((uint)displayWidth << 16), U32((uint)displayHeight << 16));
            byte[] links = auxiliary ? Box("tref", Box("auxl", U32(1))) :
                premultiplied ? Box("tref", Box("prem", U32(2))) : [];
            byte[] edits = repetitionCount == 0 ? [] : Box("edts", FullBox("elst", (1u << 24) | 1, U32(1), U64(cycle), U64(0), U32(65536)));
            byte[] mediaHeader = FullBox("mdhd", 1u << 24, new byte[16], U32(timescale), U64(cycle), U16(0x55c4), U16(0));
            byte[] handler = FullBox("hdlr", 0, U32(0), Text(auxiliary ? "auxv" : "pict"), new byte[12], [0]);
            byte[] videoHeader = FullBox("vmhd", 1, new byte[8]);
            byte[] data = Box("dinf", FullBox("dref", 0, U32(1), FullBox("url ", 1)));
            byte[] visual = new byte[78];
            WriteUInt16BigEndian(visual.AsSpan(6), 1);
            WriteUInt16BigEndian(visual.AsSpan(24), (ushort)width);
            WriteUInt16BigEndian(visual.AsSpan(26), (ushort)height);
            WriteUInt32BigEndian(visual.AsSpan(28), 72u << 16);
            WriteUInt32BigEndian(visual.AsSpan(32), 72u << 16);
            WriteUInt16BigEndian(visual.AsSpan(40), 1);
            "AV1Sharp"u8.CopyTo(visual.AsSpan(43));
            visual[42] = 8;
            WriteUInt16BigEndian(visual.AsSpan(74), 24);
            WriteUInt16BigEndian(visual.AsSpan(76), ushort.MaxValue);
            byte[] auxiliaryInfo = auxiliary ? FullBox("auxi", 0, Text(AvifItemReader.AlphaType), [0]) : [];
            byte[] profile = !auxiliary && metadata?.IccProfile is { } icc ?
                Box("colr", Text(metadata.RestrictedIccProfile ? "rICC" : "prof"), icc) : [];
            byte[] lightLevel = !auxiliary && metadata?.ContentLightLevel is { } level ? AvifHdrMetadata.LightLevel(level) : [];
            byte[] mastering = !auxiliary && metadata?.MasteringDisplay is { } display ? AvifHdrMetadata.MasteringDisplay(display) : [];
            byte[] aspectRatio = !auxiliary && metadata?.PixelAspectRatio is { } ratio ? AspectRatio(ratio) : [];
            byte[] aperture = metadata?.CleanAperture is { } crop ? CleanAperture(crop, width, height) : [];
            byte[] entry = Box("av01", visual, Configuration(format, operatingPoint.Level, operatingPoint.HighTier),
                auxiliary ? [] : ColorInformation(format),
                profile, lightLevel, mastering, aspectRatio, aperture, auxiliaryInfo, FullBox("ccst", 0, U32(inter ? 0x44000000u : 0xc0000000u)));
            byte[] sampleDescription = FullBox("stsd", 0, U32(1), entry);
            byte[] time = FullBox("stts", 0, DurationRuns(durations));
            byte[] chunks = FullBox("stsc", 0, U32(1), U32(1), U32(1), U32(1));
            byte[] sizes = FullBox("stsz", 0, [U32(0), U32((uint)samples.Length), .. samples.Select(sample => U32((uint)sample.Length))]);
            byte[] locations = FullBox("stco", 0, [U32((uint)offsets.Length), .. offsets.Select(U32)]);
            uint syncCount = (uint)((samples.Length - 1) / interval + 1);
            byte[] sync = FullBox("stss", 0, [U32(syncCount), .. Enumerable.Range(0, (int)syncCount).Select(i => U32((uint)(i * interval + 1)))]);
            byte[] table = Box("stbl", sampleDescription, time, chunks, sizes, locations, sync);
            return Box("trak", trackHeader, links, edits, Box("mdia", mediaHeader, handler, Box("minf", videoHeader, data, table)));
        }
    }

    private static byte[][] DurationRuns(uint[] durations)
    {
        List<byte[]> entries = [[]];
        for (int i = 0; i < durations.Length;)
        {
            int end = i + 1;
            while (end < durations.Length && durations[end] == durations[i]) end++;
            entries.Add(U32((uint)(end - i)));
            entries.Add(U32(durations[i]));
            i = end;
        }
        entries[0] = U32((uint)(entries.Count - 1) / 2);
        return entries.ToArray();
    }

    private static byte[] U64(ulong value)
    {
        var bytes = new byte[8];
        WriteUInt64BigEndian(bytes, value);
        return bytes;
    }
}
