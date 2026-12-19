namespace AV1Sharp;

public sealed record DecodedImage(int Width, int Height, byte[] Pixels)
{
    public AvifImageMetadata? Metadata { get; init; }
}

public sealed record DecodedRgbaImage(int Width, int Height, byte[] Pixels, AvifImageMetadata Metadata);

public enum AvifLinearRgbScale
{
    Relative,
    CandelasPerSquareMetre
}

public sealed record DecodedAvifLinearRgb(int Width, int Height, int ColorPrimaries, AvifLinearRgbScale Scale,
    float[] Pixels, float[]? Alpha, AvifImageMetadata Metadata);

public sealed record DecodedAvifXyz(int Width, int Height, float[] Pixels, float[]? Alpha, AvifImageMetadata Metadata);

public sealed record DecodedAvifFrame(DecodedAvifPlanes Image, long Timestamp, uint Duration, bool IsKeyFrame);

public sealed record DecodedAvifSequence(uint Timescale, int? RepetitionCount, IReadOnlyList<DecodedAvifFrame> Frames);

public readonly record struct AvifSequenceInfo(int Width, int Height, uint Timescale, int? RepetitionCount,
    int FrameCount, bool HasAlpha);

public sealed record AvifItemInfo(ulong Id, string Type, bool Hidden, bool Protected);

public sealed record AvifItemRelationship(string Type, ulong From, ulong To);

public sealed record AvifItemGroup(string Type, ulong Id, IReadOnlyList<ulong> EntityIds);

public sealed record AvifItemDirectory(ulong PrimaryItemId, IReadOnlyList<AvifItemInfo> Items, IReadOnlyList<AvifItemRelationship> Relationships)
{
    public IReadOnlyList<AvifItemGroup> Groups { get; init; } = [];
}

public readonly record struct AvifNativeDecodeLimits(int MaximumDimension, int MaximumDecodedPixels)
{
    internal const int SupportedDimension = 16_384;
    internal const int SupportedPixels = 35_651_584;
}

public sealed record DecodedAvifPlanes(int Width, int Height, int BitDepth, bool SubsamplingX, bool SubsamplingY,
    int ChromaSamplePosition, int ColorPrimaries, int TransferCharacteristics, int MatrixCoefficients, bool FullRange, byte[] Samples)
{
    public AvifImageMetadata? Metadata { get; init; }
    public bool Monochrome { get; init; }
    public byte[]? Alpha { get; init; }
    public bool Premultiplied { get; init; }
}

public static partial class AvifDecoder
{
    public const int MaximumFileBytes = 8 * 1024 * 1024;
    public const int MaximumSequenceFileBytes = 64 * 1024 * 1024;
    internal const int MaximumDecodedSequenceBytes = 128 * 1024 * 1024;
    private static readonly Av1VideoDecodeLimits DefaultSequenceLimits = new(AvifEncoder.MaximumDimension, AvifEncoder.MaximumDimension);

    public static AvifItemDirectory ReadItemDirectory(ReadOnlySpan<byte> file) => AvifItemReader.ReadDirectory(file);

    public static DecodedAvifPlanes DecodeNativeItem(ReadOnlySpan<byte> file, ulong itemId)
    {
        ArgumentOutOfRangeException.ThrowIfZero(itemId);
        return NativePlanes(DecodePicture(AvifItemReader.Read(file, itemId: itemId)));
    }

    public static DecodedAvifPlanes DecodeNativeItem(ReadOnlySpan<byte> file, ulong itemId, AvifNativeDecodeLimits limits)
    {
        ArgumentOutOfRangeException.ThrowIfZero(itemId);
        return DecodeNativeWithinLimits(file, limits, itemId);
    }

    public static DecodedAvifSequence DecodeSequence(ReadOnlySpan<byte> file) => DecodeSequence(file, DefaultSequenceLimits);

    public static DecodedAvifSequence DecodeSequence(ReadOnlySpan<byte> file, Av1VideoDecodeLimits limits)
    {
        var sequence = AvifSequenceReader.Read(file, limits);
        var track = sequence.Color;
        var alpha = sequence.Alpha;
        long frameBytes = track.DecodedSampleBytes + (alpha?.DecodedSampleBytes ?? 0L);
        if (frameBytes * track.Samples.Length > MaximumDecodedSequenceBytes)
            throw new InvalidDataException("The AVIF sequence exceeds the decoded-byte budget.");
        var decoder = new Av1Decoder(limits with { MaximumWidth = track.Width, MaximumHeight = track.Height });
        var alphaDecoder = alpha is null ? null : new Av1Decoder(limits with { MaximumWidth = alpha.Width, MaximumHeight = alpha.Height });
        var frames = new DecodedAvifFrame[track.Samples.Length];
        for (int i = 0; i < frames.Length; i++)
            frames[i] = DecodeSequenceSample(file, sequence, decoder, alphaDecoder, i);
        Array.Sort(frames, (first, second) => first.Timestamp.CompareTo(second.Timestamp));
        for (int i = 1; i < frames.Length; i++) Require(frames[i].Timestamp > frames[i - 1].Timestamp);
        return new(track.Timescale, track.RepetitionCount, frames);
    }

    public static AvifSequenceInfo ReadSequenceInfo(ReadOnlySpan<byte> file) => ReadSequenceInfo(file, DefaultSequenceLimits);

    public static AvifSequenceInfo ReadSequenceInfo(ReadOnlySpan<byte> file, Av1VideoDecodeLimits limits)
    {
        var sequence = AvifSequenceReader.Read(file, limits);
        var track = sequence.Color;
        return new(track.Width, track.Height, track.Timescale, track.RepetitionCount, track.Samples.Length, sequence.Alpha is not null);
    }

    public static IEnumerable<DecodedAvifFrame> DecodeSequenceSamples(ReadOnlyMemory<byte> file) =>
        DecodeSequenceSamples(file, DefaultSequenceLimits);

    public static IEnumerable<DecodedAvifFrame> DecodeSequenceSamples(ReadOnlyMemory<byte> file, Av1VideoDecodeLimits limits)
    {
        var sequence = AvifSequenceReader.Read(file.Span, limits);
        foreach (var frame in DecodeSamples(file, sequence, limits)) yield return frame;
    }

    internal static IEnumerable<DecodedAvifFrame> DecodeSamples(ReadOnlyMemory<byte> file,
        AvifSequenceReader.Sequence sequence, Av1VideoDecodeLimits limits)
    {
        var track = sequence.Color;
        var alpha = sequence.Alpha;
        if (track.DecodedSampleBytes + (alpha?.DecodedSampleBytes ?? 0L) > MaximumDecodedSequenceBytes)
            throw new InvalidDataException("A single AVIF sequence sample exceeds the decoded-byte budget.");
        var decoder = new Av1Decoder(limits with { MaximumWidth = track.Width, MaximumHeight = track.Height });
        var alphaDecoder = alpha is null ? null : new Av1Decoder(limits with { MaximumWidth = alpha.Width, MaximumHeight = alpha.Height });
        for (int i = 0; i < track.Samples.Length; i++)
            yield return DecodeSequenceSample(file.Span, sequence, decoder, alphaDecoder, i);
    }

    private static DecodedAvifFrame DecodeSequenceSample(ReadOnlySpan<byte> file, AvifSequenceReader.Sequence sequence,
        Av1Decoder decoder, Av1Decoder? alphaDecoder, int index)
    {
        var track = sequence.Color;
        var sample = track.Samples[index];
        byte[] pixels = DecodeSample(file, track, decoder, sample);
        byte[]? opacity = sequence.Alpha is { } alpha ? DecodeSample(file, alpha, alphaDecoder!, alpha.Samples[index]) : null;
        return SequenceFrame(sequence, sample, pixels, decoder.Color, opacity, alphaDecoder);
    }

    public static DecodedAvifFrame DecodeSequenceFrame(ReadOnlySpan<byte> file, int displayIndex) =>
        DecodeSequenceFrame(file, displayIndex, DefaultSequenceLimits);

    public static DecodedAvifFrame DecodeSequenceFrame(ReadOnlySpan<byte> file, int displayIndex, Av1VideoDecodeLimits limits)
    {
        var sequence = AvifSequenceReader.Read(file, limits);
        var track = sequence.Color;
        if ((uint)displayIndex >= (uint)track.Samples.Length) throw new ArgumentOutOfRangeException(nameof(displayIndex));
        int index = Enumerable.Range(0, track.Samples.Length).OrderBy(i => track.Samples[i].Timestamp).ElementAt(displayIndex);
        var decoder = new Av1Decoder(limits with { MaximumWidth = track.Width, MaximumHeight = track.Height });
        byte[] pixels = DecodeFromSync(file, track, decoder, index);
        var alpha = sequence.Alpha;
        var alphaDecoder = alpha is null ? null : new Av1Decoder(limits with { MaximumWidth = alpha.Width, MaximumHeight = alpha.Height });
        byte[]? opacity = alpha is null ? null : DecodeFromSync(file, alpha, alphaDecoder!, index);
        return SequenceFrame(sequence, track.Samples[index], pixels, decoder.Color, opacity, alphaDecoder);
    }

    private static byte[] DecodeFromSync(ReadOnlySpan<byte> file, AvifSequenceReader.Track track, Av1Decoder decoder, int index)
    {
        int start = index;
        while (!track.Samples[start].Sync) start--;
        for (int i = start; i < index; i++) DecodeSample(file, track, decoder, track.Samples[i]);
        return DecodeSample(file, track, decoder, track.Samples[index]);
    }

    private static DecodedAvifFrame SequenceFrame(AvifSequenceReader.Sequence sequence, AvifSequenceReader.Sample sample,
        byte[] pixels, Av1ColorConfiguration coded, byte[]? opacity, Av1Decoder? alphaDecoder)
    {
        var track = sequence.Color;
        var color = ApplyColor(coded, track.Color);
        if (alphaDecoder is not null)
            Require(alphaDecoder.Color is { Monochrome: true, FullRange: true } && alphaDecoder.BitDepth == color.BitDepth);
        var image = new DecodedAvifPlanes(track.Width, track.Height, color.BitDepth, color.SubsamplingX, color.SubsamplingY,
            color.ChromaSamplePosition, color.Primaries, color.Transfer, color.Matrix, color.FullRange, pixels)
            { Metadata = track.Metadata, Monochrome = color.Monochrome, Alpha = opacity, Premultiplied = sequence.Premultiplied };
        return new(image, sample.Timestamp, sample.Duration, sample.Sync);
    }

    private static byte[] DecodeSample(ReadOnlySpan<byte> file, AvifSequenceReader.Track track, Av1Decoder decoder,
        AvifSequenceReader.Sample sample)
    {
        var payload = sample.Data.In(file);
        bool sequenceSeen = false;
        while (!payload.IsEmpty)
        {
            var obu = Av1Obu.Read(ref payload);
            if (obu.Type is Av1ObuType.Frame or Av1ObuType.FrameHeader) break;
            if (obu.Type != Av1ObuType.SequenceHeader) continue;
            ValidateConfiguration(track.Configuration, Av1SequenceHeader.Read(obu.Payload));
            sequenceSeen = true;
        }
        Require(!sample.Sync || sequenceSeen);
        byte[] pixels = decoder.DecodeFrame(sample.Data.In(file));
        Require(decoder.Width == track.Width && decoder.Height == track.Height && (!sample.Sync || decoder.IsKeyFrame));
        ValidateConfiguration(track.Configuration, decoder.Sequence);
        return pixels;
    }

    public static DecodedImage DecodeRgb(ReadOnlySpan<byte> file)
    {
        var image = DecodePicture(file);
        var rgb = ConvertRgb(image);
        var (width, height, pixels) = Render(rgb, image.Width, image.Height, image.Metadata, 3);
        return new(width, height, pixels) { Metadata = image.Metadata };
    }

    public static DecodedRgbaImage DecodeRgba(ReadOnlySpan<byte> file)
        => RenderRgba(DecodePicture(file));

    internal static DecodedRgbaImage RenderPlanes(DecodedAvifPlanes image)
    {
        if (image.TransferCharacteristics is 16 or 18)
            throw new NotSupportedException("HDR previews require tone mapping. Use native YUV output.");
        var color = new Av1ColorConfiguration(image.BitDepth, image.Monochrome, image.ColorPrimaries,
            image.TransferCharacteristics, image.MatrixCoefficients == 2 ? 1 : image.MatrixCoefficients,
            image.FullRange, image.SubsamplingX, image.SubsamplingY, image.ChromaSamplePosition, false);
        return RenderRgba(new(image.Width, image.Height, image.Samples, color, image.Metadata ?? new(),
            image.Alpha, image.Premultiplied));
    }

    private static DecodedRgbaImage RenderRgba(Picture image)
    {
        var rgb = ConvertRgb(image);
        var alpha = DisplayAlpha(image);
        var rgba = new byte[image.Width * image.Height * 4];
        for (int i = 0; i < rgba.Length / 4; i++)
        {
            rgb.AsSpan(3 * i, 3).CopyTo(rgba.AsSpan(4 * i, 3));
            rgba[4 * i + 3] = alpha?[i] ?? 255;
        }
        var (width, height, pixels) = Render(rgba, image.Width, image.Height, image.Metadata, 4);
        return new(width, height, pixels, image.Metadata);
    }

    public static DecodedAvifLinearRgb DecodeLinearRgb(ReadOnlySpan<byte> file)
    {
        var image = DecodePicture(file);
        return LinearRgb(image, AvifTransferFunction.Create(image.Color.Transfer));
    }

    public static DecodedAvifXyz DecodeIccXyz(ReadOnlySpan<byte> file)
    {
        var image = DecodePicture(file);
        if (image.Metadata.IccProfile is not { } embedded)
            throw new InvalidDataException("The AVIF file does not have an ICC profile.");
        var profile = AvifIccProfile.Read(embedded);
        var encoded = LinearRgb(image, new(8));
        profile.ConvertToXyz(encoded.Pixels);
        return new(encoded.Width, encoded.Height, encoded.Pixels, encoded.Alpha, encoded.Metadata);
    }

    public static DecodedAvifLinearRgb DecodeGainMappedRgb(ReadOnlySpan<byte> file, double displayHeadroom,
        double referenceWhiteCandelasPerSquareMetre = 203)
    {
        if (!double.IsFinite(displayHeadroom) || displayHeadroom < 0)
            throw new ArgumentOutOfRangeException(nameof(displayHeadroom));
        if (!double.IsFinite(referenceWhiteCandelasPerSquareMetre) || referenceWhiteCandelasPerSquareMetre <= 0)
            throw new ArgumentOutOfRangeException(nameof(referenceWhiteCandelasPerSquareMetre));
        var image = AvifItemReader.Read(file, readGainMap: true);
        var map = image.GainMap ?? throw new InvalidDataException("The AVIF file has no supported gain map for the primary image.");
        var source = DecodePicture(image);
        if (source.Metadata.IccProfile is not null || map.Alternate.Metadata.IccProfile is not null || source.Color.Transfer == 18)
            throw new InvalidDataException("Gain map rendering requires CICP colour information and display-referred base samples.");
        var metadata = source.Metadata;
        var sourceImage = LinearRgb(source with { Metadata = new() }, AvifTransferFunction.Create(source.Color.Transfer));
        byte[] samples = DecodeDisplayItem(map.Gain, out var mapColor);
        var gainImage = LinearRgb(new(map.Gain.Width, map.Gain.Height, samples,
            mapColor.Matrix == 2 ? mapColor with { Matrix = 6 } : mapColor, new(), null, false), new(8));
        Require(map.Gain.Metadata is { CleanAperture: null, CounterClockwiseQuarterTurns: 0, MirrorAxis: null });
        var parameters = map.Parameters;
        double baseline = parameters.BaseHeadroom.Value, alternate = parameters.AlternateHeadroom.Value;
        double weight = Math.Clamp((displayHeadroom - baseline) / (alternate - baseline), 0, 1);
        double sign = alternate > baseline ? 1 : -1;
        double baseScale = sourceImage.Scale == AvifLinearRgbScale.CandelasPerSquareMetre ? 1 / referenceWhiteCandelasPerSquareMetre : 1;
        var result = sourceImage.Pixels;
        int outputPrimaries = weight == 0 || parameters.UseBaseColourSpace ? source.Color.Primaries : map.Alternate.ColorPrimaries;
        AvifColorPrimaries.ConvertLinear(result, source.Color.Primaries, outputPrimaries);
        Span<AvifGainChannel> channels = [parameters.Red, parameters.Green, parameters.Blue];
        for (int channel = 0; channel < channels.Length; channel++)
        {
            var curve = channels[channel];
            double min = curve.Minimum.Value, range = curve.Maximum.Value - min, gamma = 1 / curve.Gamma.Value;
            double from = curve.BaseOffset.Value, to = curve.AlternateOffset.Value;
            for (int i = channel; i < gainImage.Pixels.Length; i += 3)
                gainImage.Pixels[i] = (float)(min + range * Math.Pow(gainImage.Pixels[i], gamma));
            for (int y = 0; y < source.Height; y++)
                for (int x = 0; x < source.Width; x++)
                {
                    int i = 3 * (y * source.Width + x) + channel;
                    double value = result[i] * baseScale;
                    if (weight != 0)
                    {
                        double gain = Resample(x, y, channel);
                        value = (value + from) * Math.Pow(2, sign * weight * gain) - to;
                    }
                    Require(double.IsFinite(value) && Math.Abs(value) <= float.MaxValue);
                    result[i] = (float)Math.Max(0, value);
                }
        }
        var (displayWidth, displayHeight, pixels) = Render(result, source.Width, source.Height, metadata, 3);
        return new(displayWidth, displayHeight, outputPrimaries, AvifLinearRgbScale.Relative, pixels,
            sourceImage.Alpha is null ? null : Render(sourceImage.Alpha, source.Width, source.Height, metadata, 1).Pixels, metadata);

        double Resample(int x, int y, int channel)
        {
            double fx = Math.Clamp((x + .5) * gainImage.Width / source.Width - .5, 0, gainImage.Width - 1);
            double fy = Math.Clamp((y + .5) * gainImage.Height / source.Height - .5, 0, gainImage.Height - 1);
            int x0 = (int)fx, y0 = (int)fy, x1 = Math.Min(x0 + 1, gainImage.Width - 1), y1 = Math.Min(y0 + 1, gainImage.Height - 1);
            double dx = fx - x0, dy = fy - y0;
            double top = At(x0, y0) * (1 - dx) + At(x1, y0) * dx;
            double bottom = At(x0, y1) * (1 - dx) + At(x1, y1) * dx;
            return top * (1 - dy) + bottom * dy;

            float At(int col, int row) => gainImage.Pixels[3 * (row * gainImage.Width + col) + channel];
        }
    }

    private static DecodedAvifLinearRgb LinearRgb(Picture image, AvifTransferFunction transfer)
    {
        var color = image.Color;
        int width = image.Width, height = image.Height, area = width * height;
        int bytes = color.BitDepth > 8 ? 2 : 1, scale = 1 << (color.BitDepth - 8), maximum = (1 << color.BitDepth) - 1;
        float[] rgb = new float[area * 3];
        float[]? alpha = image.Alpha is null ? null : new float[area];
        int chromaStride = color.SubsamplingX ? (width + 1) / 2 : width;
        int chromaLength = chromaStride * (color.SubsamplingY ? (height + 1) / 2 : height) * bytes;
        var (red, greenU, greenV, blue) = color.Monochrome || color.Matrix == 0 ? default : MatrixCoefficients(color.Matrix);
        ReadOnlySpan<byte> u = color.Monochrome ? [] : image.Samples.AsSpan(area * bytes, chromaLength);
        ReadOnlySpan<byte> v = color.Monochrome ? [] : image.Samples.AsSpan(area * bytes + chromaLength, chromaLength);
        double lumaMin = color.FullRange ? 0 : 16 * scale;
        double lumaRange = color.FullRange ? maximum : 219 * scale;
        double chromaRange = color.FullRange ? maximum : 224 * scale;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x;
                double luma = (ReadSample(image.Samples, i, bytes) - lumaMin) / lumaRange;
                double r = luma, g = luma, b = luma;
                if (!color.Monochrome)
                {
                    if (color.Matrix == 0)
                    {
                        r = (double)ReadSample(v, i, bytes) / maximum;
                        b = (double)ReadSample(u, i, bytes) / maximum;
                    }
                    else
                    {
                        double cb = (Interpolate(u, chromaStride, x, y, color, bytes) - 128 * scale) / chromaRange;
                        double cr = (Interpolate(v, chromaStride, x, y, color, bytes) - 128 * scale) / chromaRange;
                        r += red * cr;
                        g -= greenU * cb + greenV * cr;
                        b += blue * cb;
                    }
                }
                if (alpha is not null)
                {
                    double opacity = (double)ReadSample(image.Alpha!, i, bytes) / maximum;
                    alpha[i] = (float)opacity;
                    if (image.Premultiplied)
                    {
                        if (opacity == 0) r = g = b = 0;
                        else { r /= opacity; g /= opacity; b /= opacity; }
                    }
                }
                rgb[3 * i] = transfer.Linear(r);
                rgb[3 * i + 1] = transfer.Linear(g);
                rgb[3 * i + 2] = transfer.Linear(b);
            }
        var (displayWidth, displayHeight, pixels) = Render(rgb, width, height, image.Metadata, 3);
        return new(displayWidth, displayHeight, color.Primaries, transfer.Scale, pixels,
            alpha is null ? null : Render(alpha, width, height, image.Metadata, 1).Pixels, image.Metadata);
    }

    private static byte[] ConvertRgb(Picture image)
    {
        byte[] pixels = image.Samples;
        int width = image.Width, height = image.Height;
        var color = image.Color;
        int sampleBytes = color.BitDepth > 8 ? 2 : 1;
        int area = width * height, scale = 1 << (color.BitDepth - 8);
        double fullScale = 255d / ((1 << color.BitDepth) - 1);
        var alpha = image.Premultiplied ? DisplayAlpha(image) : null;
        bool subsampled = color.SubsamplingX || color.SubsamplingY;
        if (color.Monochrome)
        {
            var gray = new byte[width * height * 3];
            for (int i = 0; i < area; i++)
            {
                int sample = ReadSample(pixels, i, sampleBytes);
                gray[3 * i] = gray[3 * i + 1] = gray[3 * i + 2] = color.FullRange ? Clip(sample * fullScale) :
                    Clip((sample - 16 * scale) * 255d / (219 * scale));
            }
            return StraightRgb(gray, alpha, image.Premultiplied);
        }
        if (color.Matrix == 0) return StraightRgb(PackIdentity(pixels, area, sampleBytes, fullScale), alpha, image.Premultiplied);
        var rgb = new byte[width * height * 3];
        var (red, greenU, greenV, blue) = MatrixCoefficients(color.Matrix);
        double lumaScale = color.FullRange ? fullScale : 255d / (219 * scale);
        double chromaScale = color.FullRange ? fullScale : 255d / (224 * scale);
        int lumaOffset = color.FullRange ? 0 : 16 * scale;
        int stride = color.SubsamplingX ? (width + 1) / 2 : width;
        int planeSize = stride * (color.SubsamplingY ? (height + 1) / 2 : height) * sampleBytes;
        ReadOnlySpan<byte> u = pixels.AsSpan(area * sampleBytes, planeSize);
        ReadOnlySpan<byte> v = pixels.AsSpan(area * sampleBytes + planeSize);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x;
                double luma = (ReadSample(pixels, i, sampleBytes) - lumaOffset) * lumaScale;
                double cb = ((subsampled ? Interpolate(u, stride, x, y, color, sampleBytes) : ReadSample(u, i, sampleBytes)) - 128 * scale) * chromaScale;
                double cr = ((subsampled ? Interpolate(v, stride, x, y, color, sampleBytes) : ReadSample(v, i, sampleBytes)) - 128 * scale) * chromaScale;
                rgb[3 * i] = Clip(luma + red * cr);
                rgb[3 * i + 1] = Clip(luma - greenU * cb - greenV * cr);
                rgb[3 * i + 2] = Clip(luma + blue * cb);
            }
        return StraightRgb(rgb, alpha, image.Premultiplied);
    }

    private static byte[]? DisplayAlpha(Picture image)
    {
        if (image.Alpha is not { } alpha || image.Color.BitDepth == 8) return image.Alpha;
        double scale = 255d / ((1 << image.Color.BitDepth) - 1);
        var display = new byte[alpha.Length / 2];
        for (int i = 0; i < display.Length; i++) display[i] = Clip(ReadSample(alpha, i, 2) * scale);
        return display;
    }

    internal static int ReadSample(ReadOnlySpan<byte> plane, int index, int sampleBytes) =>
        sampleBytes == 1 ? plane[index] : plane[index * 2] | (plane[index * 2 + 1] << 8);

    public static DecodedAvifPlanes DecodeNative(ReadOnlySpan<byte> file)
        => NativePlanes(DecodePicture(file));

    public static DecodedAvifPlanes DecodeNative(ReadOnlySpan<byte> file, AvifNativeDecodeLimits limits)
        => DecodeNativeWithinLimits(file, limits, itemId: null);

    private static DecodedAvifPlanes DecodeNativeWithinLimits(ReadOnlySpan<byte> file, AvifNativeDecodeLimits limits, ulong? itemId)
        => NativePlanes(DecodePicture(ReadWithinLimits(file, limits, itemId)));

    private static AvifItemReader.Image ReadWithinLimits(ReadOnlySpan<byte> file, AvifNativeDecodeLimits limits,
        ulong? itemId = null, bool readGainMap = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limits.MaximumDimension, 1, nameof(limits));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limits.MaximumDimension, AvifNativeDecodeLimits.SupportedDimension, nameof(limits));
        ArgumentOutOfRangeException.ThrowIfLessThan(limits.MaximumDecodedPixels, 1, nameof(limits));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limits.MaximumDecodedPixels, AvifNativeDecodeLimits.SupportedPixels, nameof(limits));
        var image = AvifItemReader.Read(file, readGainMap, itemId, limits.MaximumDimension);
        long pixels = DecodedPixels(image.Primary) + (image.Alpha is { } alpha ? DecodedPixels(alpha) : 0);
        if (image.GainMap is { } gainMap) pixels += DecodedPixels(gainMap.Gain);
        if (pixels > limits.MaximumDecodedPixels)
            throw new InvalidDataException("AVIF image exceeds the requested decoded-pixel budget.");
        return image;

    }

    private static long DecodedPixels(AvifItemReader.DisplayItem item)
    {
        long output = (long)item.Width * item.Height;
        if (item.Composition is { } overlay)
            return output + overlay.Layers.Sum(layer => DecodedPixels(layer.Source.Primary) +
                (layer.Source.Alpha is { } alpha ? DecodedPixels(alpha) : 0));
        if (item.SampleTransform is not null)
            return output + item.Tiles.Sum(tile => (long)tile.Width * tile.Height);
        if (item.Tiles.Length == 1 && item.Width == item.Tiles[0].Width && item.Height == item.Tiles[0].Height)
            return output;
        return output + item.Tiles.Distinct().Sum(tile => (long)tile.Width * tile.Height);
    }

    public static DecodedAvifGainMap DecodeGainMap(ReadOnlySpan<byte> file)
        => DecodeGainMapImage(AvifItemReader.Read(file, readGainMap: true));

    public static DecodedAvifGainMap DecodeGainMap(ReadOnlySpan<byte> file, AvifNativeDecodeLimits limits)
        => DecodeGainMapImage(ReadWithinLimits(file, limits, readGainMap: true));

    private static DecodedAvifGainMap DecodeGainMapImage(AvifItemReader.Image image)
    {
        var gainMap = image.GainMap ?? throw new InvalidDataException("The AVIF file has no supported gain map for the primary image.");
        var baseImage = NativePlanes(DecodePicture(image));
        byte[] samples = DecodeDisplayItem(gainMap.Gain, out var color);
        var gain = NativePlanes(new(gainMap.Gain.Width, gainMap.Gain.Height, samples, color, gainMap.Gain.Metadata, null, false));
        return new(baseImage, gain, gainMap.Parameters, gainMap.Alternate);
    }

    public static DecodedAvifPlanes DecodeNativeLayer(ReadOnlySpan<byte> file, int spatialId)
    {
        if ((uint)spatialId > 3) throw new ArgumentOutOfRangeException(nameof(spatialId));
        var image = AvifItemReader.Read(file);
        Require(image.Primary is { Tiles.Length: 1, SampleTransform: null } &&
            image.Primary.Tiles[0].Layers is { SelectedLayer: null or 65535 });
        var (samples, color, width, height) = DecodeLayeredItem(image.Primary.Tiles[0], spatialId);
        byte[]? alpha = null;
        if (image.Alpha is { } auxiliary)
        {
            Require(auxiliary is { Tiles.Length: 1, SampleTransform: null } &&
                auxiliary.Tiles[0].Layers is { SelectedLayer: null or 65535 });
            var (opacity, opacityColor, alphaWidth, alphaHeight) = DecodeLayeredItem(auxiliary.Tiles[0], spatialId);
            Require(alphaWidth == width && alphaHeight == height && opacityColor.Monochrome && opacityColor.FullRange &&
                opacityColor.BitDepth == color.BitDepth);
            alpha = opacity;
        }
        return NativePlanes(new(width, height, samples, color, image.Primary.Metadata, alpha, image.Premultiplied));
    }

    private static DecodedAvifPlanes NativePlanes(Picture image)
    {
        var color = image.Color;
        return new(image.Width, image.Height, color.BitDepth, color.SubsamplingX, color.SubsamplingY, color.ChromaSamplePosition,
            color.Primaries, color.Transfer, color.Matrix, color.FullRange, image.Samples)
            { Metadata = image.Metadata, Monochrome = color.Monochrome, Alpha = image.Alpha, Premultiplied = image.Premultiplied };
    }

    private static byte[] StraightRgb(byte[] rgb, byte[]? alpha, bool premultiplied)
    {
        if (!premultiplied || alpha is null) return rgb;
        for (int i = 0; i < alpha.Length; i++)
        {
            int opacity = alpha[i];
            for (int channel = 0; channel < 3; channel++)
            {
                int at = 3 * i + channel;
                rgb[at] = opacity == 0 ? (byte)0 : (byte)Math.Min(255, (rgb[at] * 255 + opacity / 2) / opacity);
            }
        }
        return rgb;
    }

    private static (int Width, int Height, T[] Pixels) Render<T>(T[] rgb, int width, int height, AvifImageMetadata metadata, int channels)
    {
        int angle = metadata.CounterClockwiseQuarterTurns;
        if (metadata.CleanAperture is null && angle == 0 && metadata.MirrorAxis is null)
            return (width, height, rgb);
        var crop = metadata.CleanAperture ?? new(0, 0, width, height);
        int outputWidth = (angle & 1) == 0 ? crop.Width : crop.Height;
        int outputHeight = (angle & 1) == 0 ? crop.Height : crop.Width;
        var pixels = new T[outputWidth * outputHeight * channels];
        for (int y = 0; y < crop.Height; y++)
            for (int x = 0; x < crop.Width; x++)
            {
                var (dx, dy) = angle switch
                {
                    1 => (y, crop.Width - 1 - x),
                    2 => (crop.Width - 1 - x, crop.Height - 1 - y),
                    3 => (crop.Height - 1 - y, x),
                    _ => (x, y)
                };
                if (metadata.MirrorAxis == AvifMirrorAxis.LeftToRight) dx = outputWidth - 1 - dx;
                if (metadata.MirrorAxis == AvifMirrorAxis.TopToBottom) dy = outputHeight - 1 - dy;
                rgb.AsSpan(((crop.Y + y) * width + crop.X + x) * channels, channels).CopyTo(
                    pixels.AsSpan((dy * outputWidth + dx) * channels, channels));
            }
        return (outputWidth, outputHeight, pixels);
    }

    private static byte Clip(double value) => (byte)Math.Clamp(Math.Round(value), 0, 255);

    private static (double Red, double GreenU, double GreenV, double Blue) MatrixCoefficients(int matrix) => matrix switch
    {
        1 => (1.5748, .187324, .468124, 1.8556),
        5 or 6 => (1.402, .344136, .714136, 1.772),
        9 => (1.4746, 2 * .0593 * (1 - .0593) / .6780, 2 * .2627 * (1 - .2627) / .6780, 1.8814),
        _ => throw new InvalidDataException("Unsupported AVIF colour matrix.")
    };

    private static double Interpolate(ReadOnlySpan<byte> plane, int stride, int x, int y, Av1ColorConfiguration color, int sampleBytes)
    {
        int position = color.ChromaSamplePosition;
        int col = color.SubsamplingX ? x / 2 : x, row = color.SubsamplingY ? y / 2 : y;
        int next = Math.Clamp(col + (x % 2 == 0 ? -1 : 1), 0, stride - 1);
        int other = Math.Clamp(row + (y % 2 == 0 ? -1 : 1), 0, plane.Length / (stride * sampleBytes) - 1);
        int sideWeight = !color.SubsamplingX ? 0 : position == 2 ? (x % 2) * 2 : 1;
        int otherRowWeight = !color.SubsamplingY ? 0 : position is 1 or 2 ? (y % 2) * 2 : 1;
        int top = (4 - sideWeight) * ReadSample(plane, row * stride + col, sampleBytes) +
            sideWeight * ReadSample(plane, row * stride + next, sampleBytes);
        int bottom = (4 - sideWeight) * ReadSample(plane, other * stride + col, sampleBytes) +
            sideWeight * ReadSample(plane, other * stride + next, sampleBytes);
        return ((4 - otherRowWeight) * top + otherRowWeight * bottom) / 16d;
    }

    internal static byte[] Decode(ReadOnlySpan<byte> file, out int width, out int height, out bool subsampled, out bool palette)
    {
        var image = DecodePicture(file);
        Require(image.Color.BitDepth == 8 && image.Color.SubsamplingX == image.Color.SubsamplingY);
        width = image.Width;
        height = image.Height;
        subsampled = image.Color.SubsamplingX && image.Color.SubsamplingY;
        palette = image.Color.Matrix == 0 && !image.Color.Monochrome;
        return palette ? PackIdentity(image.Samples, width * height) : image.Samples;
    }

    private static byte[] PackIdentity(byte[] planes, int area, int sampleBytes = 1, double fullScale = 1)
    {
        var pixels = new byte[area * 3];
        for (int i = 0; i < area; i++)
        {
            pixels[3 * i] = Clip(ReadSample(planes, 2 * area + i, sampleBytes) * fullScale);
            pixels[3 * i + 1] = Clip(ReadSample(planes, i, sampleBytes) * fullScale);
            pixels[3 * i + 2] = Clip(ReadSample(planes, area + i, sampleBytes) * fullScale);
        }
        return pixels;
    }

    private sealed record Picture(int Width, int Height, byte[] Samples, Av1ColorConfiguration Color, AvifImageMetadata Metadata,
        byte[]? Alpha, bool Premultiplied);

    private static Picture DecodePicture(ReadOnlySpan<byte> file) => DecodePicture(AvifItemReader.Read(file));

    private static Picture DecodePicture(AvifItemReader.Image image)
    {
        if (image.Primary.Composition is { } overlay)
        {
            Require(image.Alpha is null && !image.Premultiplied && DecodedPixels(image.Primary) <= AvifNativeDecodeLimits.SupportedPixels);
            return DecodeOverlay(image.Primary, overlay);
        }
        byte[] samples = DecodeDisplayItem(image.Primary, out var color);
        byte[]? alpha = null;
        if (image.Alpha is { } auxiliary)
        {
            var geometry = auxiliary.Metadata;
            var primaryGeometry = image.Primary.Metadata;
            Require((geometry.CleanAperture is null || geometry.CleanAperture == primaryGeometry.CleanAperture) &&
                (geometry.CounterClockwiseQuarterTurns == 0 || geometry.CounterClockwiseQuarterTurns == primaryGeometry.CounterClockwiseQuarterTurns) &&
                (geometry.MirrorAxis is null || geometry.MirrorAxis == primaryGeometry.MirrorAxis));
            alpha = DecodeDisplayItem(auxiliary, out var alphaColor);
            Require(alphaColor.Monochrome && alphaColor.FullRange && alphaColor.BitDepth == color.BitDepth);
        }
        return new(image.Primary.Width, image.Primary.Height, samples, color, image.Primary.Metadata, alpha, image.Premultiplied);
    }

    private static byte[] DecodeDisplayItem(AvifItemReader.DisplayItem image, out Av1ColorConfiguration color)
    {
        var firstTile = image.Tiles[0];
        byte[] first = DecodeItem(firstTile, out color);
        var tileColor = color;
        color = ApplyColor(color, image.Color);
        if (image.SampleTransform is { } transform)
        {
            var decodedInputs = new byte[image.Tiles.Length][];
            var depths = new int[decodedInputs.Length];
            decodedInputs[0] = first;
            depths[0] = tileColor.BitDepth;
            for (int i = 1; i < decodedInputs.Length; i++)
            {
                decodedInputs[i] = DecodeItem(image.Tiles[i], out var otherColor);
                Require(otherColor.Monochrome == tileColor.Monochrome && otherColor.SubsamplingX == tileColor.SubsamplingX &&
                    otherColor.SubsamplingY == tileColor.SubsamplingY &&
                    (image.Tiles[i].Color is null || image.Tiles[i].Color == (image.Color ?? firstTile.Color)));
                depths[i] = otherColor.BitDepth;
            }
            int count = Av1IntraPicture.SampleCount(image.Width, image.Height, tileColor.SubsamplingX ? 2 : 1, tileColor.Monochrome,
                tileColor.SubsamplingY ? 2 : 1);
            color = color with { BitDepth = image.OutputBitDepth };
            return transform.Apply(decodedInputs, depths, count, image.Width * image.Height, color.BitDepth, color.FullRange);
        }
        if (image.Tiles.Length == 1 && image.Width == firstTile.Width && image.Height == firstTile.Height) return first;
        int scale = color.SubsamplingX && !color.Monochrome ? 2 : 1;
        int scaleY = color.SubsamplingY && !color.Monochrome ? 2 : 1;
        Require(firstTile.Width % scale == 0 && firstTile.Height % scaleY == 0);
        int sampleBytes = color.BitDepth > 8 ? 2 : 1;
        var pixels = new byte[Av1IntraPicture.SampleCount(image.Width, image.Height, scale, color.Monochrome, scaleY) * sampleBytes];
        var decoded = new Dictionary<AvifItemReader.CodedItem, byte[]> { [firstTile] = first };
        for (int i = 0; i < image.Tiles.Length; i++)
        {
            var tile = image.Tiles[i];
            if (!decoded.TryGetValue(tile, out var samples))
            {
                samples = DecodeItem(tile, out var otherColor);
                Require(otherColor == tileColor);
                decoded.Add(tile, samples);
            }
            int x = i % image.Columns * tile.Width, y = i / image.Columns * tile.Height;
            CopyGridTile(samples, pixels, image.Width, image.Height, tile.Width, tile.Height, x, y, scale, scaleY, color.Monochrome, sampleBytes);
        }
        return pixels;
    }

    private static void CopyGridTile(ReadOnlySpan<byte> tile, Span<byte> image, int width, int height, int tileWidth, int tileHeight,
        int x, int y, int chromaScale, int chromaScaleY, bool monochrome, int sampleBytes)
    {
        for (int plane = 0; plane < (monochrome ? 1 : 3); plane++)
        {
            int scale = plane == 0 ? 1 : chromaScale;
            int scaleY = plane == 0 ? 1 : chromaScaleY;
            int stride = (width + scale - 1) / scale * sampleBytes, rows = (height + scaleY - 1) / scaleY;
            int tileStride = (tileWidth + scale - 1) / scale * sampleBytes, tileRows = (tileHeight + scaleY - 1) / scaleY;
            int colsToCopy = Math.Min(tileStride, stride - x / scale * sampleBytes), rowsToCopy = Math.Min(tileRows, rows - y / scaleY);
            int at = y / scaleY * stride + x / scale * sampleBytes;
            for (int row = 0; row < rowsToCopy; row++)
                tile.Slice(row * tileStride, colsToCopy).CopyTo(image.Slice(at + row * stride, colsToCopy));
            tile = tile[(tileRows * tileStride)..];
            image = image[(rows * stride)..];
        }
    }

    private static byte[] DecodeItem(AvifItemReader.CodedItem item, out Av1ColorConfiguration color)
    {
        if (item.Layers is not null)
        {
            var (samples, native, layeredWidth, layeredHeight) = DecodeLayeredItem(item);
            Require(layeredWidth == item.Width && layeredHeight == item.Height);
            color = native;
            return samples;
        }
        var frame = ReadPrimaryFrame(item.Data, out var sequence, out int groupOffset);
        color = sequence.Color;
        ValidateConfiguration(item, sequence);
        Require(sequence.OperatingPoints.Length == 1 && sequence.OperatingPoints[0].Idc == 0);
        bool subsampled = color.SubsamplingX;
        color = ApplyColor(color, item.Color);
        int width = item.Width, height = item.Height;
        Require(color.Monochrome || color.Matrix != 0 || (!subsampled && color.FullRange));

        var tile = Av1IntraHeader.Read(frame, sequence, out var syntax, standalone: groupOffset >= 0);
        Require(syntax.UpscaledWidth == width && syntax.Height == height);
        var planes = new byte[Av1IntraPicture.SampleCount(width, height, subsampled ? 2 : 1, color.Monochrome,
            color.SubsamplingY ? 2 : 1) * (color.BitDepth > 8 ? 2 : 1)];
        if (groupOffset < 0) Av1IntraPicture.Decode(tile, syntax, subsampled, planes);
        else Av1IntraPicture.DecodeGroups(item.Data.AsSpan(groupOffset), syntax, subsampled, planes, frameHeader: frame);
        syntax.FilmGrain?.Apply(planes, width, height, color);
        return planes;
    }

    private static (byte[] Samples, Av1ColorConfiguration Color, int Width, int Height) DecodeLayeredItem(
        AvifItemReader.CodedItem item, int? requested = null)
    {
        var properties = item.Layers!;
        int? target = requested ?? (properties.SelectedLayer == 65535 ? null : properties.SelectedLayer);
        var decoder = new Av1Decoder(preserveNativePrecision: true, applyFilmGrain: true, layered: true);
        using var normalized = new MemoryStream();
        int previousLayer = -1;
        byte[]? samples = null;
        Av1SequenceHeader? sequence = null;
        int operatingPoint = properties.OperatingPoint ?? 0;
        int pointIdc = 0;
        int position = 0;
        var ends = LayerBoundaries(item.Data, properties.Sizes);
        foreach (int end in ends)
        {
            ReadOnlySpan<byte> units = item.Data.AsSpan(position, end - position);
            position = end;
            int spatial = -1, temporal = -1;
            bool initializing = sequence is null;
            normalized.SetLength(0);
            while (!units.IsEmpty)
            {
                var obu = Av1Obu.Read(ref units);
                if (obu.Type is Av1ObuType.TemporalDelimiter or Av1ObuType.Padding or Av1ObuType.Metadata) continue;
                switch (obu.Type)
                {
                    case Av1ObuType.SequenceHeader:
                        Require(initializing && sequence is null && spatial < 0 && obu is { SpatialId: 0, TemporalId: 0 });
                        sequence = Av1SequenceHeader.Read(obu.Payload);
                        ValidateConfiguration(item, sequence);
                        Require(operatingPoint < sequence.OperatingPoints.Length);
                        pointIdc = sequence.OperatingPoints[operatingPoint].Idc;
                        break;
                    case Av1ObuType.Frame or Av1ObuType.FrameHeader:
                        Require(sequence is not null && spatial < 0);
                        spatial = obu.SpatialId;
                        temporal = obu.TemporalId;
                        break;
                    case Av1ObuType.TileGroup:
                        Require(spatial == obu.SpatialId && temporal == obu.TemporalId);
                        break;
                    default:
                        Require(false);
                        break;
                }
                obu.WriteLowOverhead(normalized);
            }
            Require(spatial > previousLayer && temporal >= 0);
            previousLayer = spatial;
            bool selected = pointIdc == 0 || ((pointIdc & (1 << temporal)) != 0 && (pointIdc & (1 << (8 + spatial))) != 0);
            if (!selected)
            {
                Require(!initializing && spatial != target);
                continue;
            }
            samples = decoder.DecodeFrame(normalized.GetBuffer().AsSpan(0, (int)normalized.Length));
            Require(decoder.Width <= AvifEncoder.MaximumDimension && decoder.Height <= AvifEncoder.MaximumDimension);
            if (target == spatial) break;
        }
        Require(samples is not null && (!target.HasValue || target == previousLayer));
        var color = ApplyColor(decoder.Color, item.Color);
        Require(color.Monochrome || color.Matrix != 0 || (!color.SubsamplingX && !color.SubsamplingY && color.FullRange));
        return (samples!, color, decoder.Width, decoder.Height);
    }

    private static int[] LayerBoundaries(byte[] data, int[]? prescribedLengths)
    {
        var boundaries = new List<int>(4);
        if (prescribedLengths is not null)
        {
            int position = 0;
            foreach (int length in prescribedLengths)
            {
                position += length;
                Require(position < data.Length);
                boundaries.Add(position);
            }
        }
        else
        {
            ReadOnlySpan<byte> units = data;
            bool first = true;
            while (!units.IsEmpty)
            {
                int position = data.Length - units.Length;
                var obu = Av1Obu.Read(ref units);
                if (obu.Type is not (Av1ObuType.Frame or Av1ObuType.FrameHeader)) continue;
                if (!first)
                {
                    Require(boundaries.Count < 3);
                    boundaries.Add(position);
                }
                first = false;
            }
        }
        boundaries.Add(data.Length);
        return boundaries.ToArray();
    }

    private static Av1ColorConfiguration ApplyColor(Av1ColorConfiguration color, AvifItemReader.Cicp? overrideColor) =>
        overrideColor is { } cicp
            ? color with { Primaries = cicp.Primaries, Transfer = cicp.Transfer, Matrix = cicp.Matrix, FullRange = cicp.FullRange }
            : color;

    private static ReadOnlySpan<byte> ReadPrimaryFrame(ReadOnlySpan<byte> data, out Av1SequenceHeader sequence, out int groupOffset)
    {
        Av1SequenceHeader? parsed = null;
        var units = data;
        ReadOnlySpan<byte> frame = default;
        groupOffset = -1;
        while (!units.IsEmpty)
        {
            var obu = Av1Obu.Read(ref units);
            Require(obu.TemporalId == 0 && obu.SpatialId == 0);
            switch (obu.Type)
            {
                case Av1ObuType.SequenceHeader:
                    Require(parsed is null && frame.IsEmpty);
                    parsed = Av1SequenceHeader.Read(obu.Payload);
                    break;
                case Av1ObuType.Frame:
                    Require(parsed is not null && frame.IsEmpty && !obu.Payload.IsEmpty);
                    frame = data.Slice(data.Length - units.Length - obu.Payload.Length, obu.Payload.Length);
                    break;
                case Av1ObuType.FrameHeader:
                    if (parsed is null || !frame.IsEmpty || obu.Payload.IsEmpty)
                        throw new InvalidDataException("Invalid standalone AV1 image frame header.");
                    sequence = parsed;
                    groupOffset = data.Length - units.Length;
                    return data.Slice(groupOffset - obu.Payload.Length, obu.Payload.Length);
                case Av1ObuType.TemporalDelimiter:
                case Av1ObuType.Metadata:
                case Av1ObuType.Padding:
                    break;
                default:
                    throw new InvalidDataException("Unsupported AV1 image item OBU.");
            }
        }
        sequence = parsed ?? throw new InvalidDataException("Missing AV1 image sequence header.");
        Require(!frame.IsEmpty);
        return frame;
    }

    private static void ValidateConfiguration(AvifItemReader.CodedItem item, Av1SequenceHeader sequence)
    {
        var color = sequence.Color;
        ValidateConfiguration(item.Configuration, sequence);
        if (item.PlaneDepths is { } depths)
            Require(depths.Length == (color.Monochrome ? 1 : 3) && depths.All(depth => depth == color.BitDepth));
    }

    private static void ValidateConfiguration(ReadOnlySpan<byte> configuration, Av1SequenceHeader sequence)
    {
        var color = sequence.Color;
        var operatingPoint = sequence.OperatingPoints[0];
        int flags = (operatingPoint.HighTier ? 128 : 0) | (color.BitDepth > 8 ? 64 : 0) | (color.BitDepth == 12 ? 32 : 0) |
            (color.Monochrome ? 16 : 0) | (color.SubsamplingX ? 8 : 0) | (color.SubsamplingY ? 4 : 0);
        int position = configuration[2] & 3;
        // Some muxers write chroma siting even when the sequence has no subsampled chroma in both axes.
        bool hasChromaPosition = !color.Monochrome && color.SubsamplingX && color.SubsamplingY;
        Require(configuration[1] == (sequence.Profile << 5 | operatingPoint.Level) && (configuration[2] & 252) == flags &&
            (hasChromaPosition ? position == color.ChromaSamplePosition : position < 3));
    }

    internal static void Require(bool valid)
    {
        if (!valid) throw new InvalidDataException("Invalid or unsupported AV1 or AVIF stream.");
    }

    internal static ReadOnlySpan<byte> Obu(ref ReadOnlySpan<byte> input, byte tag)
    {
        Require(!input.IsEmpty && input[0] == tag);
        var obu = Av1Obu.Read(ref input);
        Require(!obu.Payload.IsEmpty);
        return obu.Payload;
    }

    internal ref struct Bits(ReadOnlySpan<byte> input)
    {
        private readonly ReadOnlySpan<byte> data = input;
        private int index;
        internal int Remaining => data.Length * 8 - index;
        public int Take(int count)
        {
            Require(count is >= 0 and <= 32 && count <= Remaining);
            int value = 0;
            while (count-- > 0)
            {
                value = value * 2 + ((data[index / 8] >> (7 - index % 8)) & 1);
                index++;
            }
            return value;
        }
        public void Expect(int count, int value = 0) => Require(Take(count) == value);
        public bool Flag() => Take(1) != 0;
        internal uint Unsigned(int count) => unchecked((uint)Take(count));
        internal int NonSymmetric(int count)
        {
            Require(count > 0);
            int width = System.Numerics.BitOperations.Log2((uint)count) + 1;
            int shortCodes = (1 << width) - count;
            int value = Take(width - 1);
            return value < shortCodes ? value : (value << 1) - shortCodes + Take(1);
        }
        internal uint Uvlc()
        {
            int zeroes = 0;
            while (!Flag()) zeroes++;
            return zeroes >= 32 ? uint.MaxValue : ((1u << zeroes) - 1) + Unsigned(zeroes);
        }
        internal void ExpectTrailingBits()
        {
            Expect(1, 1);
            while (Remaining > 0) Expect(Math.Min(32, Remaining));
        }
        public int Signed(int count) => Take(count) << (32 - count) >> (32 - count);
        public int Delta() => Flag() ? Signed(7) : 0;
        public ReadOnlySpan<byte> Tile()
        {
            Expect((8 - index % 8) % 8);
            return data[(index / 8)..];
        }
    }
}
