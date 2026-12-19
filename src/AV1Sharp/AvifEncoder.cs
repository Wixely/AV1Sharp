using System.Numerics;

namespace AV1Sharp;

public enum AvifCollectionRelationship
{
    None,
    Thumbnail,
    Depth
}

public sealed record AvifCollectionItem(DecodedAvifPlanes Image, AvifCollectionRelationship Relationship = AvifCollectionRelationship.None,
    int? RelatedImageIndex = null);

public static class AvifEncoder
{
    public const int MaximumDimension = 512;

    // The single CDEF strength set needs no tile symbols. All variants share the same unfiltered predictions.
    public static byte[][] EncodeFilterVariants(ReadOnlySpan<byte> pixels, int width, int height, AvifEncoderOptions options,
        params ReadOnlySpan<(int Deblocking, int Cdef)> strengths)
    {
        ArgumentNullException.ThrowIfNull(options);
        foreach (var (deblocking, cdef) in strengths)
        {
            if (deblocking is < -1 or > 63 || cdef is < -1 or > 15) throw new ArgumentOutOfRangeException(nameof(strengths));
        }
        var files = new byte[strengths.Length + 1][];
        byte[] tile = EncodeTile(pixels, width, height, options, out _);
        files[0] = Pack(tile, width, height, options with { EnableFilters = false });
        for (int i = 0; i < strengths.Length; i++)
        {
            var (deblocking, cdef) = strengths[i];
            files[i + 1] = Pack(tile, width, height, options with
            {
                EnableFilters = true,
                DeblockingStrength = deblocking,
                CdefStrength = cdef
            });
        }
        return files;
    }

    public static byte[] EncodeRgb(ReadOnlySpan<byte> pixels, int width, int height, AvifEncoderOptions options)
        => EncodeRgbTransform(pixels, width, height, options, out _);

    public static byte[] EncodeRgbGrid(ReadOnlySpan<byte> pixels, int width, int height, int columns, int rows, AvifEncoderOptions? options = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(width, MaximumDimension);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(height, MaximumDimension);
        if (columns is < 1 or > 8 || rows is < 1 or > 8) throw new ArgumentOutOfRangeException(nameof(columns));
        if (pixels.Length != width * height * 3) throw new ArgumentException("Expected packed RGB24 pixels.", nameof(pixels));
        options ??= new();
        ValidateMetadata(options, width, height);
        var tileOptions = options with { Metadata = null };
        int tileWidth = Math.Max(64, ((width + columns - 1) / columns + 1) & ~1);
        int tileHeight = Math.Max(64, ((height + rows - 1) / rows + 1) & ~1);
        if ((columns - 1) * tileWidth >= width || (rows - 1) * tileHeight >= height)
            throw new ArgumentOutOfRangeException(nameof(columns), "The requested grid leaves an empty tile.");
        var streams = new byte[columns * rows][];
        var tile = new byte[tileWidth * tileHeight * 3];
        for (int row = 0; row < rows; row++)
            for (int col = 0; col < columns; col++)
            {
                for (int y = 0; y < tileHeight; y++)
                    for (int x = 0; x < tileWidth; x++)
                    {
                        int source = Math.Min(row * tileHeight + y, height - 1) * width + Math.Min(col * tileWidth + x, width - 1);
                        pixels.Slice(source * 3, 3).CopyTo(tile.AsSpan((y * tileWidth + x) * 3, 3));
                    }
                streams[row * columns + col] = BuildBitstream(EncodeTile(tile, tileWidth, tileHeight, tileOptions, out _),
                    tileWidth, tileHeight, tileOptions);
            }
        return AvifContainer.WriteGrid(streams, width, height, tileWidth, tileHeight, columns, rows, options.ChromaSubsampling, options.Metadata);
    }

    public static byte[] EncodeRgba(ReadOnlySpan<byte> pixels, int width, int height, AvifEncoderOptions? options = null,
        bool premultiply = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(width, MaximumDimension);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(height, MaximumDimension);
        int count = width * height;
        if (pixels.Length != count * 4) throw new ArgumentException("Expected packed RGBA8 pixels.", nameof(pixels));
        var rgb = new byte[count * 3];
        var alpha = new byte[count];
        for (int i = 0; i < count; i++)
        {
            int opacity = pixels[i * 4 + 3];
            alpha[i] = (byte)opacity;
            for (int channel = 0; channel < 3; channel++)
            {
                int value = pixels[i * 4 + channel];
                rgb[i * 3 + channel] = (byte)(premultiply ? (value * opacity + 127) / 255 : value);
            }
        }
        options ??= new();
        byte[] tile = EncodeTile(rgb, width, height, options, out _);
        return Pack(tile, width, height, options, new NativePictureEncoder(alpha, width, height, Av1ColorConfiguration.Alpha(8)).Encode(), premultiply);
    }

    public static byte[] EncodeLossless(DecodedAvifPlanes image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (image.BitDepth == 16) return EncodeLossless16Bit(image);
        var (color, coded, alpha) = EncodeNativeSamples(image, sequenceSample: false);
        return AvifContainer.Write(coded, image.Width, image.Height, transforms: image.Metadata, alpha: alpha,
            premultiplied: image.Premultiplied, nativeFormat: color);
    }

    public static byte[] EncodeLosslessIdentity(DecodedAvifPlanes image)
    {
        var (color, coded, alpha) = EncodeNativeSamples(image, sequenceSample: false);
        return AvifContainer.WriteIdentity(coded, image.Width, image.Height, color, image.Metadata, alpha, image.Premultiplied);
    }

    public static byte[] EncodeLosslessIdentity(DecodedAvifPlanes source, AvifImageMetadata presentation)
    {
        ArgumentNullException.ThrowIfNull(presentation);
        var (color, coded, alpha) = EncodeNativeSamples(source, sequenceSample: false);
        var crop = source.Metadata?.CleanAperture ?? new(0, 0, source.Width, source.Height);
        var size = ((source.Metadata?.CounterClockwiseQuarterTurns ?? 0) & 1) == 0 ? (crop.Width, crop.Height) : (crop.Height, crop.Width);
        ValidateMetadata(new() { Metadata = presentation }, size.Item1, size.Item2);
        return AvifContainer.WriteIdentity(coded, source.Width, source.Height, color, presentation, alpha, source.Premultiplied,
            source.Metadata, size);
    }

    public static byte[] EncodeLossless(DecodedAvifPlanes image, Av1LosslessTileLayout tiles)
    {
        var (color, coded, alpha) = EncodeNativeSamples(image, sequenceSample: false, tiles: tiles);
        byte[] file = AvifContainer.Write(coded, image.Width, image.Height, transforms: image.Metadata, alpha: alpha,
            premultiplied: image.Premultiplied, nativeFormat: color, useCodedLevel: true);
        if (file.Length > AvifDecoder.MaximumFileBytes)
            throw new InvalidDataException("The lossless AVIF exceeds the encoded file size limit.");
        return file;
    }

    public static byte[] EncodeLossyNative(DecodedAvifPlanes image, int quantizer) =>
        EncodeLossyNativeCore(image, quantizer, null);

    public static byte[] EncodeLossyNative(DecodedAvifPlanes image, int quantizer, Av1LosslessTileLayout tiles) =>
        EncodeLossyNativeCore(image, quantizer, tiles);

    private static byte[] EncodeLossyNativeCore(DecodedAvifPlanes image, int quantizer, Av1LosslessTileLayout? tiles)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(quantizer, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(quantizer, 255);
        var (color, coded, alpha) = EncodeNativeSamples(image, sequenceSample: false, tiles: tiles, quantizer: quantizer);
        byte[] file = AvifContainer.Write(coded, image.Width, image.Height, transforms: image.Metadata, alpha: alpha,
            premultiplied: image.Premultiplied, nativeFormat: color, useCodedLevel: tiles.HasValue);
        if (file.Length > AvifDecoder.MaximumFileBytes)
            throw new InvalidDataException("The lossy native AVIF exceeds the encoded file size limit.");
        return file;
    }

    public static byte[] EncodeLosslessCollection(IReadOnlyList<AvifCollectionItem> images, int primaryIndex = 0) =>
        EncodeLosslessCollection(images, primaryIndex, groups: null);

    public static byte[] EncodeLosslessStereoPair(DecodedAvifPlanes left, DecodedAvifPlanes right, bool rightIsPrimary = false)
    {
        byte[] group = AvifContainer.Box("grpl", AvifContainer.FullBox("ster", 0,
            AvifContainer.U32(100), AvifContainer.U32(2), AvifContainer.U32(1), AvifContainer.U32(2)));
        return EncodeLosslessCollection([new(left), new(right)], rightIsPrimary ? 1 : 0, group);
    }

    public static byte[] EncodeLosslessOverlay(int width, int height, IReadOnlyList<AvifOverlayLayer> layers,
        AvifOverlayBackground background, AvifImageMetadata? metadata = null)
    {
        ArgumentNullException.ThrowIfNull(layers);
        if (width is < 1 or > MaximumDimension) throw new ArgumentOutOfRangeException(nameof(width));
        if (height is < 1 or > MaximumDimension) throw new ArgumentOutOfRangeException(nameof(height));
        if (layers.Count is < 1 or > 8) throw new ArgumentOutOfRangeException(nameof(layers));
        ValidateMetadata(new() { Metadata = metadata }, width, height);
        var images = new AvifCollectionItem[layers.Count];
        var offsets = new (int X, int Y)[layers.Count];
        long pixels = (long)width * height;
        for (int i = 0; i < layers.Count; i++)
        {
            var layer = layers[i] ?? throw new ArgumentException("Overlay layers are required.", nameof(layers));
            ArgumentNullException.ThrowIfNull(layer.Image);
            var image = layer.Image;
            if (image.Width is < 1 or > MaximumDimension || image.Height is < 1 or > MaximumDimension)
                throw new ArgumentOutOfRangeException(nameof(layers), "Overlay layer dimensions exceed the image size limit.");
            var first = i == 0 ? image : images[0].Image;
            var profile = image.Metadata?.IccProfile;
            if (image.BitDepth != first.BitDepth || image.ColorPrimaries != first.ColorPrimaries ||
                image.TransferCharacteristics != first.TransferCharacteristics || image.MatrixCoefficients != first.MatrixCoefficients ||
                image.FullRange != first.FullRange || !AvifPixelAspectRatio.Match(image.Metadata, metadata) ||
                (profile is null ? metadata?.IccProfile is not null : metadata?.IccProfile is not { } expected ||
                 image.Metadata!.RestrictedIccProfile != metadata.RestrictedIccProfile || !profile.AsSpan().SequenceEqual(expected)))
                throw new ArgumentException("Overlay layers and canvas require matching colour information, bit depth and pixel aspect ratio.", nameof(layers));
            images[i] = new(image);
            offsets[i] = (layer.X, layer.Y);
            pixels += (long)image.Width * image.Height * (image.Alpha is null ? 1 : 2);
        }
        if (pixels > AvifNativeDecodeLimits.SupportedPixels)
            throw new ArgumentOutOfRangeException(nameof(layers), "The overlay exceeds the decoded-pixel budget.");
        return EncodeLosslessCollection(images, 0, groups: null, new(width, height, background, offsets, metadata));
    }

    private static byte[] EncodeLosslessCollection(IReadOnlyList<AvifCollectionItem> images, int primaryIndex, byte[]? groups,
        AvifOverlayLayout? overlay = null)
    {
        ArgumentNullException.ThrowIfNull(images);
        if (images.Count is < 1 or > 8) throw new ArgumentOutOfRangeException(nameof(images));
        if ((uint)primaryIndex >= (uint)images.Count) throw new ArgumentOutOfRangeException(nameof(primaryIndex));
        var coded = new (Av1ColorConfiguration Color, byte[] Samples, byte[]? Alpha)[images.Count];
        for (int i = 0; i < images.Count; i++)
        {
            var item = images[i] ?? throw new ArgumentException("Collection items are required.", nameof(images));
            ArgumentNullException.ThrowIfNull(item.Image);
            if (item.Relationship == AvifCollectionRelationship.None)
            {
                if (item.RelatedImageIndex.HasValue) throw new ArgumentException("A related index requires a thumbnail or depth relationship.", nameof(images));
            }
            else
            {
                if (i == primaryIndex || item.RelatedImageIndex is not { } target || target == i || (uint)target >= (uint)images.Count ||
                    images[target]?.Relationship != AvifCollectionRelationship.None)
                    throw new ArgumentException("A thumbnail or depth item must reference a display image.", nameof(images));
                if (item.Relationship == AvifCollectionRelationship.Depth &&
                    (!item.Image.Monochrome || !item.Image.FullRange || item.Image.Alpha is not null))
                    throw new ArgumentException("A depth item requires full-range monochrome samples.", nameof(images));
                if (item.Relationship is not (AvifCollectionRelationship.Thumbnail or AvifCollectionRelationship.Depth))
                    throw new ArgumentException("Unknown AVIF collection relationship.", nameof(images));
            }
            coded[i] = EncodeNativeSamples(item.Image, sequenceSample: false);
        }
        return AvifContainer.WriteCollection(images, coded, primaryIndex, groups, overlay);
    }

    private static byte[] EncodeLossless16Bit(DecodedAvifPlanes image)
    {
        if (image.Samples is null || (image.Samples.Length & 1) != 0 || (image.Alpha?.Length & 1) == 1)
            throw new ArgumentException("Sixteen-bit AVIF requires little-endian 16-bit samples.", nameof(image));
        if (!image.FullRange || image.Metadata is { } metadata &&
            (metadata.CleanAperture is not null || metadata.CounterClockwiseQuarterTurns != 0 || metadata.MirrorAxis is not null))
            throw new ArgumentException("Sixteen-bit output requires full range and geometry applied to the input planes.", nameof(image));
        if (image.Samples.Length > MaximumDimension * MaximumDimension * 6 || image.Alpha?.Length > MaximumDimension * MaximumDimension * 2)
            throw new ArgumentOutOfRangeException(nameof(image), "The sixteen-bit AVIF exceeds the image size limit.");
        var (color, high, highAlpha) = EncodeNativeSamples(Split(1), sequenceSample: false);
        var (_, low, lowAlpha) = EncodeNativeSamples(Split(0), sequenceSample: false);
        return AvifContainer.WriteSampleTransform(high, low, highAlpha, lowAlpha, image.Width, image.Height, color, image.Metadata,
            image.Premultiplied);

        DecodedAvifPlanes Split(int octet) => image with
        {
            BitDepth = 8,
            Samples = Bytes(image.Samples, octet),
            Alpha = image.Alpha is { } opacity ? Bytes(opacity, octet) : null
        };

        static byte[] Bytes(byte[] samples, int octet)
        {
            var result = new byte[samples.Length / 2];
            for (int i = 0; i < result.Length; i++) result[i] = samples[i * 2 + octet];
            return result;
        }
    }

    public static byte[] EncodeLosslessSequence(DecodedAvifSequence sequence) =>
        EncodeSequence(sequence, null, 0, 1);

    public static byte[] EncodeLosslessSequence(DecodedAvifSequence sequence, Av1LosslessTileLayout tiles) =>
        EncodeSequence(sequence, tiles, 0, 1);

    public static byte[] EncodeLossySequence(DecodedAvifSequence sequence, int quantizer, int keyFrameInterval = 30)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(quantizer, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(quantizer, 255);
        ArgumentOutOfRangeException.ThrowIfLessThan(keyFrameInterval, 1);
        return EncodeSequence(sequence, null, quantizer, keyFrameInterval);
    }

    public static byte[] EncodeLossySequence(DecodedAvifSequence sequence, int quantizer, Av1LosslessTileLayout tiles) =>
        EncodeLossySequence(sequence, quantizer, tiles, 1);

    public static byte[] EncodeLossySequence(DecodedAvifSequence sequence, int quantizer, Av1LosslessTileLayout tiles, int keyFrameInterval)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(quantizer, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(quantizer, 255);
        ArgumentOutOfRangeException.ThrowIfLessThan(keyFrameInterval, 1);
        return EncodeSequence(sequence, tiles, quantizer, keyFrameInterval);
    }

    private static byte[] EncodeSequence(DecodedAvifSequence sequence, Av1LosslessTileLayout? tiles,
        int quantizer, int keyFrameInterval)
    {
        ArgumentNullException.ThrowIfNull(sequence);
        ArgumentNullException.ThrowIfNull(sequence.Frames);
        if (sequence.Frames.Count is < 1 or > AvifSequenceReader.MaximumFrames || sequence.Timescale == 0 ||
            sequence.RepetitionCount < 0)
            throw new ArgumentOutOfRangeException(nameof(sequence), "Invalid AVIF sequence count, time scale or repetition count.");
        var first = sequence.Frames[0].Image;
        if (tiles.HasValue && !Av1Syntax.ValidNativeSize(first.Width, first.Height))
            throw new ArgumentOutOfRangeException(nameof(sequence), "AVIF sequence dimensions exceed the video size limit.");
        if (first.Metadata?.CleanAperture is { } crop && !first.Monochrome &&
            ((first.SubsamplingX && (crop.X & 1) != 0) || (first.SubsamplingY && (crop.Y & 1) != 0)))
            throw new ArgumentException("The clean aperture must align with the sequence's chroma samples.", nameof(sequence));
        byte[][] colorSamples = new byte[sequence.Frames.Count][];
        byte[][]? alphaSamples = first.Alpha is null ? null : new byte[colorSamples.Length][];
        var durations = new uint[colorSamples.Length];
        long timestamp = 0;
        long nativeBytes = 0;
        int encodedBytes = 0;
        Av1ColorConfiguration format = default;
        int[][]? previous = null;
        for (int i = 0; i < colorSamples.Length; i++)
        {
            var frame = sequence.Frames[i];
            var image = frame.Image;
            if (frame.Timestamp != timestamp || frame.Duration == 0 || image.Width != first.Width || image.Height != first.Height ||
                (image.Alpha is null) != (alphaSamples is null) || image.Premultiplied != first.Premultiplied ||
                (image.Metadata is not null && image.Metadata != first.Metadata))
                throw new ArgumentException("Sequence frames must be contiguous and share geometry, alpha and metadata.", nameof(sequence));
            timestamp += frame.Duration;
            nativeBytes += (long)image.Samples.Length + (image.Alpha?.Length ?? 0);
            if (nativeBytes > AvifDecoder.MaximumDecodedSequenceBytes)
                throw new ArgumentOutOfRangeException(nameof(sequence), "The native AVIF sequence exceeds the decoded size limit.");
            durations[i] = frame.Duration;
            bool key = i % keyFrameInterval == 0;
            var (color, coded, alpha) = EncodeNativeSamples(image, true, out int[][]? reconstruction, tiles: tiles,
                quantizer: quantizer, previous: key ? null : previous, retainReconstruction: keyFrameInterval > 1);
            previous = reconstruction;
            if (i == 0) format = color;
            else if (format != color) throw new ArgumentException("Sequence frames must share a sample format.", nameof(sequence));
            encodedBytes += coded.Length + (alpha?.Length ?? 0);
            if (encodedBytes > AvifDecoder.MaximumSequenceFileBytes)
                throw new ArgumentOutOfRangeException(nameof(sequence), "The encoded AVIF sequence exceeds the size limit.");
            colorSamples[i] = coded;
            if (alphaSamples is not null) alphaSamples[i] = alpha!;
        }
        (int Level, bool HighTier) colorOperatingPoint = (4, false), alphaOperatingPoint = (4, false);
        if (tiles.HasValue || quantizer > 0)
        {
            var layout = tiles.GetValueOrDefault().Create(first.Width, first.Height);
            var info = new Av1IvfInfo(first.Width, first.Height, durations.Min(), sequence.Timescale, (uint)durations.Length);
            colorOperatingPoint = SignalOperatingPoint(colorSamples, format, info, layout, keyFrameInterval);
            if (alphaSamples is not null)
                alphaOperatingPoint = SignalOperatingPoint(alphaSamples, Av1ColorConfiguration.Alpha(format.BitDepth), info, layout);
        }
        return AvifContainer.WriteSequence(colorSamples, alphaSamples, first.Width, first.Height, format, durations, sequence.Timescale,
            sequence.RepetitionCount, first.Metadata, first.Premultiplied, colorOperatingPoint, alphaOperatingPoint, keyFrameInterval);
    }

    private static (int Level, bool HighTier) SignalOperatingPoint(byte[][] samples, Av1ColorConfiguration format, Av1IvfInfo info,
        Av1TileLayout layout, int keyFrameInterval = 1)
    {
        int packetBudget = Math.Max(129, samples.Max(sample => sample.Length) + 32);
        var operatingPoint = Av1LosslessLevel.Select(info, format.Profile, packetBudget, layout);
        byte[] header = Obu(1, Sequence(info.Width, info.Height, format, stillPicture: false,
            level: operatingPoint.Level, highTier: operatingPoint.HighTier));
        for (long at = 0; at < samples.Length; at += keyFrameInterval)
        {
            int i = (int)at;
            ReadOnlySpan<byte> picture = samples[i];
            AvifDecoder.Require(Av1Obu.Read(ref picture).Type == Av1ObuType.SequenceHeader);
            samples[i] = [.. header, .. picture];
        }
        return operatingPoint;
    }

    public static byte[] EncodeLosslessLayers(IReadOnlyList<DecodedAvifPlanes> layers) => EncodeLayers(layers, 0);

    public static byte[] EncodeLossyLayers(IReadOnlyList<DecodedAvifPlanes> layers, int quantizer) =>
        EncodeLossyLayers(layers, quantizer, predictEnhancementLayers: false);

    public static byte[] EncodeLossyLayers(IReadOnlyList<DecodedAvifPlanes> layers, int quantizer, bool predictEnhancementLayers)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(quantizer, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(quantizer, 255);
        return EncodeLayers(layers, quantizer, predictEnhancementLayers);
    }

    private static byte[] EncodeLayers(IReadOnlyList<DecodedAvifPlanes> layers, int quantizer, bool predictEnhancementLayers = false)
    {
        ArgumentNullException.ThrowIfNull(layers);
        if (layers.Count is < 2 or > 4)
            throw new ArgumentOutOfRangeException(nameof(layers), "An AVIF image can carry two to four spatial layers.");
        var largest = layers[^1];
        ArgumentNullException.ThrowIfNull(largest);
        var color = new byte[layers.Count][];
        byte[][]? alpha = largest.Alpha is null ? null : new byte[layers.Count][];
        Av1ColorConfiguration format = default;
        NativePictureEncoder.LayerReference? lowerLayer = null;
        int width = 0, height = 0;
        for (int i = 0; i < layers.Count; i++)
        {
            var layer = layers[i];
            ArgumentNullException.ThrowIfNull(layer);
            if (layer.Width < width || layer.Height < height || layer.Width > largest.Width || layer.Height > largest.Height ||
                (layer.Alpha is null) != (alpha is null) || layer.Premultiplied != largest.Premultiplied ||
                (i != layers.Count - 1 && layer.Metadata is not null))
                throw new ArgumentException("AVIF layer dimensions must be nondecreasing. All layers share alpha and display metadata.", nameof(layers));
            width = layer.Width;
            height = layer.Height;
            bool retain = predictEnhancementLayers && i < layers.Count - 1;
            var (decodedFormat, samples, opacity) = EncodeNativeSamples(layer, true, out int[][]? reconstruction,
                layer: new(i, largest.Width, largest.Height), quantizer: quantizer, retainReconstruction: retain, lowerLayer: lowerLayer);
            if (i == 0) format = decodedFormat;
            else if (format != decodedFormat) throw new ArgumentException("All AVIF layers must share a sample format.", nameof(layers));
            if (retain) lowerLayer = NativePictureEncoder.LayerReference.Pack(reconstruction!, width, height, format);
            color[i] = samples;
            if (alpha is not null) alpha[i] = opacity!;
        }
        byte[] file = AvifContainer.WriteLayered(color, alpha, largest.Width, largest.Height, format, largest.Metadata, largest.Premultiplied);
        if (file.Length > AvifDecoder.MaximumFileBytes)
            throw new InvalidDataException("The layered AVIF exceeds the encoded file size limit.");
        return file;
    }

    public static byte[] EncodeLosslessWithGainMap(DecodedAvifGainMap image)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(image.BaseImage);
        ArgumentNullException.ThrowIfNull(image.GainImage);
        ArgumentNullException.ThrowIfNull(image.Alternate);
        ArgumentNullException.ThrowIfNull(image.Parameters);
        var alternate = image.Alternate;
        if (image.GainImage.Alpha is not null || image.GainImage.Metadata is { ExifTiff: not null } or { Xmp: not null } ||
            alternate.BitDepth is < 8 or > 16 || alternate.ColorPrimaries is < 0 or > 255 ||
            alternate.TransferCharacteristics is < 0 or > 255 || alternate.MatrixCoefficients is < 0 or > 255)
            throw new ArgumentException("Invalid gain image or alternate colour information.", nameof(image));
        if (alternate.Metadata is { } metadata)
        {
            if (metadata is { ExifTiff: not null } or { Xmp: not null })
                throw new ArgumentException("Associate descriptive metadata with the base image.", nameof(image));
            ValidateMetadata(new() { Metadata = metadata }, image.BaseImage.Width, image.BaseImage.Height);
        }
        byte[] parameters = AvifGainMap.Write(image.Parameters);
        var (baseColor, baseStream, alpha) = EncodeNativeSamples(image.BaseImage, sequenceSample: false);
        var (gainColor, gainStream, _) = EncodeNativeSamples(image.GainImage, sequenceSample: false);
        return AvifContainer.WriteGainMap(image, baseColor, baseStream, alpha, gainColor, gainStream, parameters);
    }

    private static (Av1ColorConfiguration Color, byte[] Coded, byte[]? Alpha) EncodeNativeSamples(DecodedAvifPlanes image, bool sequenceSample,
        NativePictureEncoder.Layer? layer = null, Av1LosslessTileLayout? tiles = null, int quantizer = 0) =>
        EncodeNativeSamples(image, sequenceSample, out _, layer, tiles, quantizer);

    private static (Av1ColorConfiguration Color, byte[] Coded, byte[]? Alpha) EncodeNativeSamples(DecodedAvifPlanes image, bool sequenceSample,
        out int[][]? reconstruction, NativePictureEncoder.Layer? layer = null, Av1LosslessTileLayout? tiles = null, int quantizer = 0,
        int[][]? previous = null, bool retainReconstruction = false, NativePictureEncoder.LayerReference? lowerLayer = null)
    {
        ArgumentNullException.ThrowIfNull(image);
        int width = image.Width, height = image.Height, depth = image.BitDepth;
        int maximumDimension = tiles.HasValue ? AvifNativeDecodeLimits.SupportedDimension : MaximumDimension;
        if (width < 1 || height < 1 || width > maximumDimension || height > maximumDimension)
            throw new ArgumentOutOfRangeException(nameof(image), "AVIF dimensions exceed the image size limit.");
        if (tiles.HasValue && (long)width * height * (image.Alpha is null ? 1 : 2) > AvifNativeDecodeLimits.SupportedPixels)
            throw new ArgumentOutOfRangeException(nameof(image), "The native AVIF exceeds the decoded-pixel budget.");
        if (depth is not (8 or 10 or 12) || image.ChromaSamplePosition is < 0 or > 2 ||
            image.ColorPrimaries is < 0 or > 255 || image.TransferCharacteristics is < 0 or > 255 ||
            image.MatrixCoefficients is < 0 or > 255)
            throw new ArgumentOutOfRangeException(nameof(image), "Invalid AV1 sample depth or colour metadata.");
        bool subX = image.Monochrome || image.SubsamplingX, subY = image.Monochrome || image.SubsamplingY;
        if ((!subX && subY) || (image.ChromaSamplePosition != 0 && (!subY || image.Monochrome)) ||
            (!image.Monochrome && image.MatrixCoefficients == 0 && (subX || !image.FullRange)))
            throw new ArgumentException("The chroma layout and colour metadata are incompatible.", nameof(image));
        if (image.Premultiplied && image.Alpha is null) throw new ArgumentException("Premultiplied colour requires alpha.", nameof(image));
        int sampleBytes = depth > 8 ? 2 : 1, count = Av1IntraPicture.SampleCount(width, height, subX ? 2 : 1, image.Monochrome, subY ? 2 : 1);
        ValidateSamples(image.Samples, count);
        ValidateMetadata(new() { Metadata = image.Metadata }, width, height);
        var color = new Av1ColorConfiguration(depth, image.Monochrome, image.ColorPrimaries, image.TransferCharacteristics,
            image.MatrixCoefficients, image.FullRange, subX, subY, image.ChromaSamplePosition, false);
        if (lowerLayer is { } reference && (width > 16 * reference.Width || height > 16 * reference.Height || color != reference.Color))
            throw new ArgumentException("Predicted AVIF layers must share a sample format and scale each dimension by at most sixteen.", nameof(image));
        var layout = tiles?.Create(width, height);
        byte[]? alpha = null;
        if (image.Alpha is { } opacity)
        {
            ValidateSamples(opacity, width * height);
            alpha = EncodePlaneItem(new NativePictureEncoder(opacity, width, height, Av1ColorConfiguration.Alpha(depth)));
        }
        var encoder = new NativePictureEncoder(image.Samples, width, height, color, quantizer, previous, lowerLayer);
        byte[] coded = previous is null && lowerLayer is null ? EncodePlaneItem(encoder, retainReconstruction)
            : encoder.EncodeInter(layout, tiles?.ColumnLog2 ?? 0, tiles?.RowLog2 ?? 0, layer);
        reconstruction = retainReconstruction ? encoder.Reconstruction : null;
        return (color, coded, alpha);

        byte[] EncodePlaneItem(NativePictureEncoder encoder, bool retain = false) =>
            encoder.Encode(sequenceSample, layer: layer, layout: layout,
                columnLog2: tiles?.ColumnLog2 ?? 0, rowLog2: tiles?.RowLog2 ?? 0, selectStillLevel: tiles.HasValue && !sequenceSample,
                retainReconstruction: retain);

        void ValidateSamples(byte[] samples, int length)
        {
            if (samples is null || samples.Length != length * sampleBytes)
                throw new ArgumentException("The native AVIF plane length does not match the image format.", nameof(image));
            if (sampleBytes == 2)
                for (int i = 1; i < samples.Length; i += 2)
                    if (samples[i] >= (1 << (depth - 8)))
                        throw new ArgumentException("A native AVIF sample exceeds the declared bit depth.", nameof(image));
        }
    }

    public static byte[] EncodeRgb(ReadOnlySpan<byte> pixels, int width, int height, int quantizer, bool subsampled = true, bool enableFilters = false, int chromaQuantizerDelta = 0)
        => EncodeRgb(pixels, width, height, new AvifEncoderOptions
        {
            Quantizer = quantizer,
            ChromaSubsampling = subsampled,
            EnableFilters = enableFilters,
            ChromaQuantizerDelta = chromaQuantizerDelta,
            CdefStrength = -1,
            EnableAlternativeTransforms = false,
            EnableAngleRefinement = false
        });

    internal static byte[] EncodeRgbTransform(ReadOnlySpan<byte> pixels, int width, int height, AvifEncoderOptions options, out byte[] reconstruction)
        => Pack(EncodeTile(pixels, width, height, options, out reconstruction), width, height, options);

    private static byte[] Pack(byte[] tile, int width, int height, AvifEncoderOptions options,
        byte[]? alpha = null, bool premultiplied = false) =>
        AvifContainer.Write(BuildBitstream(tile, width, height, options), width, height, options.ChromaSubsampling, true,
            options.Metadata, alpha, premultiplied);

    private static byte[] BuildBitstream(byte[] tile, int width, int height, AvifEncoderOptions options)
    {
        int? vDelta = options.VChromaQuantizerDelta == options.ChromaQuantizerDelta ? null : options.VChromaQuantizerDelta;
        byte[] sequence = Sequence(width, height, options.ChromaSubsampling, true, options.EnableFilters, vDelta.HasValue);
        byte[] header = TransformHeader(width, height, options.Quantizer, options.EnableFilters, options.ChromaQuantizerDelta,
            options.AdaptiveQuantization, options.DeblockingStrength, options.CdefStrength, vDelta, options.LumaDcQuantizerDelta);
        return [.. Obu(1, sequence), .. Obu(6, [.. header, .. tile])];
    }

    private static byte[] EncodeTile(ReadOnlySpan<byte> pixels, int width, int height, AvifEncoderOptions options, out byte[] reconstruction)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(width, MaximumDimension);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(height, MaximumDimension);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.Quantizer, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.Quantizer, 255);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.ChromaQuantizerDelta, -63);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.ChromaQuantizerDelta, 63);
        if (options.VChromaQuantizerDelta is < -63 or > 63) throw new ArgumentOutOfRangeException(nameof(options), nameof(options.VChromaQuantizerDelta));
        ArgumentOutOfRangeException.ThrowIfLessThan(options.LumaDcQuantizerDelta, -63);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.LumaDcQuantizerDelta, 63);
        if (!double.IsFinite(options.RateDistortionStrength) || options.RateDistortionStrength < 0 || options.RateDistortionStrength > 2) throw new ArgumentOutOfRangeException(nameof(options), nameof(options.RateDistortionStrength));
        ArgumentOutOfRangeException.ThrowIfLessThan(options.AdaptiveQuantization, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.AdaptiveQuantization, 32);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.DeblockingStrength, -1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.DeblockingStrength, 63);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.CdefStrength, -1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.CdefStrength, 15);
        if (pixels.Length != checked(width * height * 3)) throw new ArgumentException("Expected packed RGB24 pixels.", nameof(pixels));
        if (!double.IsFinite(options.ChromaRateScale) || options.ChromaRateScale is < 0 or > 8) throw new ArgumentOutOfRangeException(nameof(options), nameof(options.ChromaRateScale));
        ValidateMetadata(options, width, height);
        return new ResidualTile(pixels.ToArray(), width, height, options).Encode(out reconstruction);
    }

    private static void ValidateMetadata(AvifEncoderOptions options, int width, int height)
    {
        if (options.Metadata is { } metadata)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(metadata.CounterClockwiseQuarterTurns);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(metadata.CounterClockwiseQuarterTurns, 3);
            if (metadata.MirrorAxis is not (null or AvifMirrorAxis.TopToBottom or AvifMirrorAxis.LeftToRight))
                throw new ArgumentOutOfRangeException(nameof(options), nameof(metadata.MirrorAxis));
            if (metadata.CleanAperture is { } crop && (crop.X < 0 || crop.Y < 0 || crop.Width < 1 || crop.Height < 1 ||
                crop.X > width - crop.Width || crop.Y > height - crop.Height))
                throw new ArgumentOutOfRangeException(nameof(options), "The clean aperture must fit within the image.");
            if (metadata.PixelAspectRatio is { HorizontalSpacing: 0 } or { VerticalSpacing: 0 })
                throw new ArgumentOutOfRangeException(nameof(options), nameof(metadata.PixelAspectRatio));
            if (metadata.IccProfile is { Length: 0 or >= AvifDecoder.MaximumFileBytes })
                throw new ArgumentOutOfRangeException(nameof(options), nameof(metadata.IccProfile));
            if (metadata.ExifTiff is { } exif && (exif.Length >= AvifDecoder.MaximumFileBytes || !AvifItemReader.IsTiff(exif)))
                throw new ArgumentOutOfRangeException(nameof(options), nameof(metadata.ExifTiff));
            if (metadata.Xmp is { Length: 0 or >= AvifDecoder.MaximumFileBytes })
                throw new ArgumentOutOfRangeException(nameof(options), nameof(metadata.Xmp));
        }
    }

    public static byte[] EncodeRgb(ReadOnlySpan<byte> pixels, int width, int height)
        => EncodeRgb(pixels, width, height, new AvifEncoderOptions());

    public static byte[] EncodeRgbPalette(ReadOnlySpan<byte> pixels, int width, int height)
        => EncodeRgbPalette(pixels, width, height, out _);

    internal static byte[] EncodeRgbPalette(ReadOnlySpan<byte> pixels, int width, int height, out byte[] reconstruction)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(width, MaximumDimension);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(height, MaximumDimension);
        if (pixels.Length != checked(width * height * 3)) throw new ArgumentException("Expected packed RGB24 pixels.", nameof(pixels));

        byte[] sequence = Sequence(width, height);
        byte[] header = FrameHeader(width, height);
        reconstruction = new byte[pixels.Length];
        byte[] tile = new PaletteTile(pixels.ToArray(), width, height, reconstruction).Encode();
        byte[] bitstream = [.. Obu(1, sequence), .. Obu(6, [.. header, .. tile])];
        return AvifContainer.Write(bitstream, width, height);
    }

    internal static byte[] Sequence(int width, int height, bool subsampled = false, bool transform = false, bool enableFilters = false,
        bool separateUv = false, bool monochrome = false) =>
        Sequence(width, height, monochrome ? Av1ColorConfiguration.Alpha(8) :
            new(8, false, 1, 13, transform ? 6 : 0, true, subsampled, subsampled, 0, separateUv), enableFilters);

    internal static byte[] Sequence(int width, int height, Av1ColorConfiguration color, bool enableFilters = false,
        bool stillPicture = true, int level = 4, bool highTier = false)
    {
        var bits = new BitWriter();
        int profile = color.Profile;
        bits.Write((uint)profile, 3);
        bits.Write(stillPicture ? 1u : 0u, 1);
        bits.Write(stillPicture ? 1u : 0u, 1);
        if (!stillPicture) bits.Write(0, 19);
        bits.Write((uint)level, 5);
        if (!stillPicture && level > 7) bits.Write(highTier ? 1u : 0u, 1);
        int widthBits = FrameDimensionBits(width), heightBits = FrameDimensionBits(height);
        bits.Write((uint)(widthBits - 1), 4);
        bits.Write((uint)(heightBits - 1), 4);
        bits.Write((uint)(width - 1), widthBits);
        bits.Write((uint)(height - 1), heightBits);
        if (!stillPicture) bits.Write(0, 1); // No frame identifiers.
        bits.Write(0, 3); // 64-pixel superblocks; no filter-intra or edge filtering.
        if (!stillPicture) bits.Write(0, 7); // Disable inter tools, order hints and screen-content tools.
        bits.Write(0, 1);
        bits.Write(enableFilters ? 1u : 0u, 1);
        bits.Write(0, 1);
        bits.Write(color.BitDepth > 8 ? 1u : 0u, 1);
        if (profile == 2 && color.BitDepth > 8) bits.Write(color.BitDepth == 12 ? 1u : 0u, 1);
        if (profile != 1) bits.Write(color.Monochrome ? 1u : 0u, 1);
        bool description = color is not { Primaries: 2, Transfer: 2, Matrix: 2 };
        bits.Write(description ? 1u : 0u, 1);
        if (description)
        {
            bits.Write((uint)color.Primaries, 8);
            bits.Write((uint)color.Transfer, 8);
            bits.Write((uint)color.Matrix, 8);
        }
        if (color.Monochrome) bits.Write(color.FullRange ? 1u : 0u, 1);
        else
        {
            if (color is not { Primaries: 1, Transfer: 13, Matrix: 0 })
            {
                bits.Write(color.FullRange ? 1u : 0u, 1);
                if (profile == 2 && color.BitDepth == 12)
                {
                    bits.Write(color.SubsamplingX ? 1u : 0u, 1);
                    if (color.SubsamplingX) bits.Write(color.SubsamplingY ? 1u : 0u, 1);
                }
                if (color.SubsamplingX && color.SubsamplingY) bits.Write((uint)color.ChromaSamplePosition, 2);
            }
            bits.Write(color.SeparateUvDeltaQ ? 1u : 0u, 1);
        }
        bits.Write(0, 1); // No film grain.
        return bits.Finish(trailingOne: true);
    }

    private static byte[] FrameHeader(int width, int height)
    {
        var bits = new BitWriter();
        bits.Write(0, 1); // Adapt symbol probabilities within the tile.
        bits.Write(1, 1); // Screen-content tools permit palette prediction.
        bits.Write(0, 1); // Integer motion selection, unused for intra frames.
        bits.Write(0, 1); // Render size equals frame size.
        bits.Write(0, 1); // No intra block copy.
        bits.Write(1, 1); // One uniformly spaced tile.
        if (width > 64) bits.Write(0, 1);
        if (height > 64) bits.Write(0, 1);
        bits.Write(0, 8); // No quantized residuals; palette selection itself may lose colour detail.
        bits.Write(0, 3); // No Y DC, U DC or U AC delta.
        bits.Write(0, 1); // No quantization matrix.
        bits.Write(0, 1); // No segmentation.
        bits.Write(1, 1); // Reduced transform set; every residual is skipped.
        return bits.Finish(trailingOne: false);
    }

    private static byte[] TransformHeader(int width, int height, int quantizer, bool enableFilters, int chromaQuantizerDelta, int adaptiveQuantization, int deblockingStrength, int cdefStrength, int? vChromaQuantizerDelta, int lumaDcQuantizerDelta)
    {
        var bits = new BitWriter();
        bits.Write(0, 3); // Adapt CDFs; screen tools off; render size unchanged.
        bits.Write(1, 1);
        if (width > 64) bits.Write(0, 1);
        if (height > 64) bits.Write(0, 1);
        bits.Write((uint)quantizer, 8);
        bits.Write(lumaDcQuantizerDelta == 0 ? 0u : 1u, 1);
        if (lumaDcQuantizerDelta != 0) bits.Write((uint)(lumaDcQuantizerDelta & 127), 7);
        if (vChromaQuantizerDelta.HasValue) bits.Write(1, 1);
        for (int component = 0; component < 2; component++)
        {
            bits.Write(chromaQuantizerDelta == 0 ? 0u : 1u, 1);
            if (chromaQuantizerDelta != 0) bits.Write((uint)(chromaQuantizerDelta & 127), 7);
        }
        if (vChromaQuantizerDelta.HasValue)
            for (int component = 0; component < 2; component++)
            {
                int delta = vChromaQuantizerDelta.Value;
                bits.Write(delta == 0 ? 0u : 1u, 1);
                if (delta != 0) bits.Write((uint)(delta & 127), 7);
            }
        bits.Write(0, 1); // No quantization matrix.
        Av1Syntax.WriteQuantizerSegments(bits, quantizer, adaptiveQuantization);
        bits.Write(0, 1); // No delta-Q.
        int loopStrength = enableFilters ? deblockingStrength < 0 ? Math.Min(32, (quantizer + 8) / 8) : deblockingStrength : 0;
        bits.Write((uint)loopStrength, 6);
        bits.Write((uint)loopStrength, 6);
        if (loopStrength > 0) bits.Write(0, 12); // Preserve chroma edges.
        bits.Write(0, 4); // No sharpness or filter deltas.
        if (enableFilters)
        {
            int primary = cdefStrength < 0 ? Math.Min(15, (quantizer + 12) / 24) : cdefStrength;
            bits.Write(0, 2); // Damping three.
            bits.Write(0, 2); // One CDEF strength set, with no tile symbols.
            bits.Write((uint)primary, 4);
            bits.Write(primary > 0 ? 1u : 0u, 2);
            bits.Write(0, 6); // Chroma CDEF disabled.
        }
        bits.Write(0, 1); // Largest transform per block.
        bits.Write(1, 1); // Reduced transform set.
        return bits.Finish(trailingOne: false);
    }

    internal static int FrameDimensionBits(int dimension) => Math.Max(1, BitOperations.Log2((uint)(dimension - 1)) + 1);

    internal static byte[] Obu(int type, byte[] payload, int? spatialId = null)
    {
        var bytes = new List<byte> { (byte)((type << 3) | (spatialId.HasValue ? 6 : 2)) };
        if (spatialId is { } layer) bytes.Add((byte)(layer << 3));
        uint length = (uint)payload.Length;
        do
        {
            byte part = (byte)(length & 127);
            length >>= 7;
            bytes.Add((byte)(part | (length == 0 ? 0 : 128)));
        } while (length != 0);
        bytes.AddRange(payload);
        return [.. bytes];
    }
}
