using System.Buffers.Binary;
using System.Text;

namespace AV1Sharp;

internal static class AvifContainer
{
    private sealed record Item(ushort Id, string Type, byte[] Data, bool Hidden = false, string? MimeType = null,
        ushort? StoredWith = null);

    public static byte[] Write(byte[] bitstream, int width, int height, bool subsampled = false, bool transform = false,
        AvifImageMetadata? transforms = null, byte[]? alpha = null, bool premultiplied = false, Av1ColorConfiguration? nativeFormat = null,
        bool useCodedLevel = false)
    {
        var items = new List<Item> { new(1, "av01", bitstream) };
        var references = new List<byte[]>();
        ushort id = 2;
        if (alpha is not null)
        {
            items.Add(new(id, "av01", alpha, Hidden: true));
            references.Add(Reference("auxl", id, 1));
            if (premultiplied) references.Add(Reference("prem", 1, id));
            id++;
        }
        AddDescriptions(items, references, transforms, id);
        int length = items.Sum(item => item.Data.Length);
        var color = nativeFormat ?? new(8, false, 1, 13, transform ? 6 : 0, true, subsampled, subsampled, 0, false);
        int level = useCodedLevel ? ReadLevel(bitstream) : 4;
        int alphaLevel = useCodedLevel && alpha is not null ? ReadLevel(alpha) : 4;
        byte[] header = Header(length, width, height, color, transforms, items, references, alpha is not null,
            level: level, alphaLevel: alphaLevel);
        return Assemble(header, items, length);

        static int ReadLevel(ReadOnlySpan<byte> sample)
        {
            var sequence = Av1Obu.Read(ref sample);
            return Av1SequenceHeader.Read(sequence.Payload).OperatingPoints[0].Level;
        }
    }

    internal static byte[] WriteCollection(IReadOnlyList<AvifCollectionItem> images,
        (Av1ColorConfiguration Color, byte[] Samples, byte[]? Alpha)[] coded, int primaryIndex, byte[]? groups, AvifOverlayLayout? overlay)
    {
        var items = new List<Item>();
        var references = new List<byte[]>();
        var properties = new List<byte[]>();
        var associations = new List<byte[]>();
        ushort nextId = (ushort)(images.Count + 1);
        for (int i = 0; i < images.Count; i++)
        {
            ushort id = (ushort)(i + 1);
            var item = images[i];
            var image = item.Image;
            var (color, samples, alpha) = coded[i];
            items.Add(new(id, "av01", samples, Hidden: overlay is not null || item.Relationship != AvifCollectionRelationship.None));
            int width = image.Width, height = image.Height;
            byte spatial = Add(FullBox("ispe", 0, U32((uint)width), U32((uint)height)), essential: true);
            var links = new List<byte>
            {
                spatial, Add(PixelInformation(color)), Add(Configuration(color), essential: true), Add(ColorInformation(color))
            };
            if (item.RelatedImageIndex is { } target)
            {
                bool depth = item.Relationship == AvifCollectionRelationship.Depth;
                references.Add(Reference(depth ? "auxl" : "thmb", id, (ushort)(target + 1)));
                if (depth) links.Add(Add(FullBox("auxC", 0, Text(AvifItemReader.DepthType), [0]), essential: true));
            }
            var geometry = new List<byte>();
            AddMetadataProperties(properties, links, geometry, image.Metadata, width, height);
            associations.Add([.. U16(id), (byte)links.Count, .. links]);
            ushort? uncropped = null;
            if (NeedsUncroppedItem(image.Metadata))
            {
                uncropped = nextId++;
                items.Add(new(uncropped.Value, "av01", [], StoredWith: id));
                associations.Add(WithoutGeometry(uncropped.Value, links, geometry));
            }
            if (alpha is not null)
            {
                ushort alphaId = nextId++;
                items.Add(new(alphaId, "av01", alpha, Hidden: true));
                references.Add(Reference("auxl", alphaId, id));
                if (image.Premultiplied) references.Add(Reference("prem", id, alphaId));
                var alphaColor = Av1ColorConfiguration.Alpha(image.BitDepth);
                byte alphaPixi = Add(PixelInformation(alphaColor));
                byte alphaConfig = Add(Configuration(alphaColor), essential: true);
                byte alphaType = Add(FullBox("auxC", 0, Text(AvifItemReader.AlphaType), [0]), essential: true);
                associations.Add([.. U16(alphaId), (byte)(4 + geometry.Count), spatial, alphaPixi, alphaConfig, alphaType, .. geometry]);
                if (uncropped is { } fullImage)
                {
                    ushort fullAlpha = nextId++;
                    items.Add(new(fullAlpha, "av01", [], Hidden: true, StoredWith: alphaId));
                    references.Add(Reference("auxl", fullAlpha, fullImage));
                    if (image.Premultiplied) references.Add(Reference("prem", fullImage, fullAlpha));
                    associations.Add([.. U16(fullAlpha), 4, spatial, alphaPixi, alphaConfig, alphaType]);
                }
            }
            int descriptions = items.Count;
            AddDescriptions(items, references, image.Metadata, nextId, id);
            nextId += (ushort)(items.Count - descriptions);
        }
        var primary = coded[primaryIndex].Color;
        ushort primaryId = (ushort)(primaryIndex + 1);
        if (overlay is not null)
        {
            primaryId = nextId++;
            bool wide = overlay.Width > ushort.MaxValue || overlay.Height > ushort.MaxValue ||
                overlay.Offsets.Any(offset => offset.X is < short.MinValue or > short.MaxValue ||
                    offset.Y is < short.MinValue or > short.MaxValue);
            var fill = overlay.Background;
            List<byte> payload =
            [
                0, (byte)(wide ? 1 : 0), .. U16(fill.Red), .. U16(fill.Green), .. U16(fill.Blue), .. U16(fill.Alpha)
            ];
            payload.AddRange(Number(overlay.Width));
            payload.AddRange(Number(overlay.Height));
            foreach (var (x, y) in overlay.Offsets)
            {
                payload.AddRange(Number(x));
                payload.AddRange(Number(y));
            }
            items.Add(new(primaryId, "iovl", payload.ToArray()));
            byte[][] targets = Enumerable.Range(1, images.Count).Select(id => U16((ushort)id)).ToArray();
            references.Add(Box("dimg", [U16(primaryId), U16((ushort)targets.Length), .. targets]));
            var links = new List<byte>
            {
                Add(FullBox("ispe", 0, U32((uint)overlay.Width), U32((uint)overlay.Height)), essential: true),
                Add(PixelInformation(primary with { Monochrome = false })), Add(ColorInformation(primary))
            };
            AddMetadataProperties(properties, links, [], overlay.Metadata, overlay.Width, overlay.Height);
            associations.Add([.. U16(primaryId), (byte)links.Count, .. links]);
            AddDescriptions(items, references, overlay.Metadata, nextId, primaryId);

            byte[] Number(int value) => wide ? U32(unchecked((uint)value)) : U16(unchecked((ushort)value));
        }
        byte[] propertyBox = Box("iprp", Box("ipco", properties.ToArray()),
            FullBox("ipma", 0, [U32((uint)associations.Count), .. associations]));
        int length = items.Sum(item => item.Data.Length);
        byte[] header = BuildHeader(length, primary.Profile == 0, propertyBox, items, references,
            professional: primary.Profile == 2 || coded.Any(image => image.Color.Profile != primary.Profile),
            groups: groups, primaryId: primaryId);
        if (header.Length + length > AvifDecoder.MaximumFileBytes)
            throw new InvalidDataException("The encoded AVIF collection exceeds the file size limit.");
        return Assemble(header, items, length);

        byte Add(byte[] property, bool essential = false)
        {
            if (properties.Count == 127) throw new InvalidDataException("Too many AVIF collection properties.");
            properties.Add(property);
            return (byte)(properties.Count | (essential ? 128 : 0));
        }
    }

    internal static byte[] WriteIdentity(byte[] bitstream, int width, int height, Av1ColorConfiguration color,
        AvifImageMetadata? metadata, byte[]? alpha, bool premultiplied, AvifImageMetadata? sourceMetadata = null,
        (int Width, int Height)? identitySize = null)
    {
        var items = new List<Item> { new(1, "iden", []), new(2, "av01", bitstream, Hidden: alpha is not null) };
        var references = new List<byte[]> { Reference("dimg", 1, 2) };
        var boxes = new List<byte[]>
        {
            FullBox("ispe", 0, U32((uint)width), U32((uint)height)),
            PixelInformation(color), Configuration(color), ColorInformation(color)
        };
        var sourceLinks = new List<byte> { 0x81, 2, 0x83, 4 };
        var sourceGeometry = new List<byte>();
        AddMetadataProperties(boxes, sourceLinks, sourceGeometry, sourceMetadata, width, height);
        var size = identitySize ?? (width, height);
        byte spatial = 1;
        if (size != (width, height))
        {
            boxes.Add(FullBox("ispe", 0, U32((uint)size.Width), U32((uint)size.Height)));
            spatial = (byte)boxes.Count;
        }
        var rootLinks = new List<byte> { spatial, 2, 4 };
        AddMetadataProperties(boxes, rootLinks, [], metadata, size.Width, size.Height);
        List<byte[]> associations =
        [
            [.. U16(1), (byte)rootLinks.Count, .. rootLinks],
            [.. U16(2), (byte)sourceLinks.Count, .. sourceLinks]
        ];
        ushort descriptionId = 3, visibleSource = 2;
        if (alpha is not null)
        {
            ushort alphaId = descriptionId++;
            visibleSource = descriptionId++;
            ushort sourceAlpha = descriptionId++;
            items.Add(new(alphaId, "av01", alpha, Hidden: true));
            items.Add(new(visibleSource, "av01", [], StoredWith: 2));
            items.Add(new(sourceAlpha, "av01", [], Hidden: true, StoredWith: alphaId));
            references.Add(Reference("auxl", alphaId, 1));
            references.Add(Reference("auxl", sourceAlpha, visibleSource));
            if (premultiplied)
            {
                references.Add(Reference("prem", 1, alphaId));
                references.Add(Reference("prem", visibleSource, sourceAlpha));
            }
            var geometry = AvifItemReader.IdentityGeometry(width, height, sourceMetadata, metadata);
            var alphaGeometry = new List<byte>();
            if (geometry is not null)
                AddMetadataProperties(boxes, [], alphaGeometry, new()
                {
                    CleanAperture = geometry.CleanAperture,
                    CounterClockwiseQuarterTurns = geometry.CounterClockwiseQuarterTurns,
                    MirrorAxis = geometry.MirrorAxis
                }, width, height);
            associations.Add(AlphaProperties(boxes, alphaGeometry, color.BitDepth, id: alphaId));
            associations.Add([.. U16(visibleSource), (byte)sourceLinks.Count, .. sourceLinks]);
            associations.Add(AlphaProperties(boxes, sourceGeometry, color.BitDepth, id: sourceAlpha));
        }
        AddDescriptions(items, references, metadata, descriptionId);
        AddDescriptions(items, references, sourceMetadata, (ushort)(items[^1].Id + 1), described: visibleSource);
        byte[] properties = Box("iprp", Box("ipco", boxes.ToArray()), FullBox("ipma", 0, [U32((uint)associations.Count), .. associations]));
        int length = items.Sum(item => item.Data.Length);
        return Assemble(BuildHeader(length, color.Profile == 0, properties, items, references, professional: color.Profile == 2),
            items, length);
    }

    internal static byte[] WriteSampleTransform(byte[] high, byte[] low, byte[]? highAlpha, byte[]? lowAlpha,
        int width, int height, Av1ColorConfiguration color, AvifImageMetadata? metadata, bool premultiplied)
    {
        byte[] expression = [2, 5, 1, 0, 0, 0, 1, 0, 130, 2, 128]; // high × 256 + low, with a signed 32-bit stack.
        var items = new List<Item> { new(1, "av01", high), new(2, "av01", low, Hidden: true), new(3, "sato", expression) };
        var references = new List<byte[]> { Box("dimg", U16(3), U16(2), U16(1), U16(2)) };
        AddDescriptions(items, references, metadata, 6);
        var boxes = new List<byte[]>
        {
            FullBox("ispe", 0, U32((uint)width), U32((uint)height)),
            PixelInformation(color),
            Configuration(color),
            ColorInformation(color),
            PixelInformation(color with { BitDepth = 16 })
        };
        var baseLinks = new List<byte> { 0x81, 2, 0x83, 4 };
        AddMetadataProperties(boxes, baseLinks, [], metadata, width, height);
        var derivedLinks = baseLinks.ToArray();
        derivedLinks[1] = 5;
        derivedLinks = [.. derivedLinks.Take(2), .. derivedLinks.Skip(3)];
        List<byte[]> associations =
        [
            U32(highAlpha is null ? 3u : 5u),
            [.. U16(1), (byte)baseLinks.Count, .. baseLinks],
            [.. U16(2), (byte)baseLinks.Count, .. baseLinks],
            [.. U16(3), (byte)derivedLinks.Length, .. derivedLinks]
        ];
        if (highAlpha is not null && lowAlpha is not null)
        {
            items.Add(new(4, "av01", highAlpha, Hidden: true));
            items.Add(new(5, "av01", lowAlpha, Hidden: true));
            references.Add(Reference("auxl", 4, 1));
            references.Add(Reference("auxl", 5, 2));
            if (premultiplied)
            {
                references.Add(Reference("prem", 1, 4));
                references.Add(Reference("prem", 2, 5));
            }
            int first = boxes.Count + 1;
            var alpha = Av1ColorConfiguration.Alpha(8);
            boxes.Add(PixelInformation(alpha));
            boxes.Add(Configuration(alpha));
            boxes.Add(FullBox("auxC", 0, Text(AvifItemReader.AlphaType), [0]));
            byte[] alphaLinks = [4, 0x81, (byte)first, (byte)(0x80 | (first + 1)), (byte)(0x80 | (first + 2))];
            associations.Add([.. U16(4), .. alphaLinks]);
            associations.Add([.. U16(5), .. alphaLinks]);
        }
        byte[] properties = Box("iprp", Box("ipco", boxes.ToArray()), FullBox("ipma", 0, associations.ToArray()));
        byte[] group = Box("grpl", FullBox("altr", 0, U32(100), U32(2), U32(3), U32(1)));
        int length = items.Sum(item => item.Data.Length);
        return Assemble(BuildHeader(length, color.SubsamplingX, properties, items, references, professional: true, groups: group), items, length);
    }

    internal static byte[] WriteLayered(byte[][] color, byte[][]? alpha, int width, int height, Av1ColorConfiguration format,
        AvifImageMetadata? metadata, bool premultiplied)
    {
        var items = new List<Item> { new(1, "av01", color.SelectMany(layer => layer).ToArray()) };
        var references = new List<byte[]>();
        if (alpha is not null)
        {
            items.Add(new(2, "av01", alpha.SelectMany(layer => layer).ToArray(), Hidden: true));
            references.Add(Reference("auxl", 2, 1));
            if (premultiplied) references.Add(Reference("prem", 1, 2));
        }
        AddDescriptions(items, references, metadata, alpha is null ? (ushort)2 : (ushort)3);
        int length = items.Sum(item => item.Data.Length);
        return Assemble(Header(length, width, height, format, metadata, items, references, alpha is not null,
            layerIndex: LayerIndex(color), alphaLayerIndex: alpha is null ? null : LayerIndex(alpha)), items, length);

        static byte[] LayerIndex(byte[][] layers)
        {
            uint[] sizes = new uint[3];
            for (int i = 0; i < layers.Length - 1; i++) sizes[i] = (uint)layers[i].Length;
            return Box("a1lx", [1], U32(sizes[0]), U32(sizes[1]), U32(sizes[2]));
        }
    }

    internal static byte[] WriteGainMap(DecodedAvifGainMap image, Av1ColorConfiguration baseColor, byte[] baseStream, byte[]? alpha,
        Av1ColorConfiguration gainColor, byte[] gainStream, byte[] parameters)
    {
        int width = image.BaseImage.Width, height = image.BaseImage.Height;
        var alternate = image.Alternate;
        var alternateColor = new Av1ColorConfiguration(alternate.BitDepth ?? baseColor.BitDepth, alternate.Monochrome,
            alternate.ColorPrimaries, alternate.TransferCharacteristics, alternate.MatrixCoefficients, alternate.FullRange, false, false, 0, false);
        var items = new List<Item> { new(1, "av01", baseStream), new(3, "tmap", parameters), new(4, "av01", gainStream, Hidden: true) };
        var references = new List<byte[]> { Box("dimg", U16(3), U16(2), U16(1), U16(4)) };
        if (alpha is not null)
        {
            items.Add(new(2, "av01", alpha, Hidden: true));
            references.Add(Reference("auxl", 2, 1));
            if (image.BaseImage.Premultiplied) references.Add(Reference("prem", 1, 2));
        }
        AddDescriptions(items, references, image.BaseImage.Metadata, 5);
        var boxes = new List<byte[]>
        {
            FullBox("ispe", 0, U32((uint)width), U32((uint)height)),
            PixelInformation(baseColor), Configuration(baseColor), ColorInformation(baseColor),
            FullBox("ispe", 0, U32((uint)image.GainImage.Width), U32((uint)image.GainImage.Height)),
            PixelInformation(gainColor), Configuration(gainColor), ColorInformation(gainColor), ColorInformation(alternateColor)
        };
        var baseLinks = new List<byte> { 0x81, 2, 0x83, 4 };
        var geometry = new List<byte>();
        AddMetadataProperties(boxes, baseLinks, geometry, image.BaseImage.Metadata, width, height);
        var alternateLinks = new List<byte> { 0x81, 9 };
        if (alternate.BitDepth.HasValue)
        {
            boxes.Add(PixelInformation(alternateColor));
            alternateLinks.Add((byte)boxes.Count);
        }
        AddMetadataProperties(boxes, alternateLinks, [], alternate.Metadata, width, height);
        var gainLinks = new List<byte> { 0x85, 6, 0x87, 8 };
        AddMetadataProperties(boxes, gainLinks, [], image.GainImage.Metadata, image.GainImage.Width, image.GainImage.Height);
        List<byte[]> associations =
        [
            U32(alpha is null ? 3u : 4u),
            [.. U16(1), (byte)baseLinks.Count, .. baseLinks],
            [.. U16(3), (byte)alternateLinks.Count, .. alternateLinks],
            [.. U16(4), (byte)gainLinks.Count, .. gainLinks]
        ];
        if (alpha is not null) associations.Add(AlphaProperties(boxes, geometry, baseColor.BitDepth));
        byte[] properties = Box("iprp", Box("ipco", boxes.ToArray()), FullBox("ipma", 0, associations.ToArray()));
        byte[] group = Box("grpl", FullBox("altr", 0, U32(100), U32(2), U32(3), U32(1)));
        int length = items.Sum(item => item.Data.Length);
        return Assemble(BuildHeader(length, baseColor.Profile == 0, properties, items, references,
            professional: baseColor.Profile == 2 || gainColor.Profile == 2, groups: group, additionalBrand: "tmap"), items, length);
    }

    internal static byte[] WriteSequence(byte[][] color, byte[][]? alpha, int width, int height, Av1ColorConfiguration format,
        uint[] durations, uint timescale, int? repetitionCount, AvifImageMetadata? metadata, bool premultiplied,
        (int Level, bool HighTier) colorOperatingPoint, (int Level, bool HighTier) alphaOperatingPoint, int keyFrameInterval)
    {
        var covers = new List<Item> { new(1, "av01", color[0]) };
        var references = new List<byte[]>();
        if (alpha is not null)
        {
            covers.Add(new(2, "av01", alpha[0], Hidden: true));
            references.Add(Reference("auxl", 2, 1));
            if (premultiplied) references.Add(Reference("prem", 1, 2));
        }
        AddDescriptions(covers, references, metadata, alpha is null ? (ushort)2 : (ushort)3);
        var stored = covers.Select(item => item.Data).Concat(color.Skip(1)).Concat(alpha?.Skip(1) ?? []).ToArray();
        int length = stored.Sum(sample => sample.Length), coverLength = covers.Sum(item => item.Data.Length);
        byte[] header = Header(length, width, height, format, metadata, covers, references, alpha is not null, Movie,
            level: colorOperatingPoint.Level, alphaLevel: alphaOperatingPoint.Level,
            highTier: colorOperatingPoint.HighTier, alphaHighTier: alphaOperatingPoint.HighTier);
        if (length > AvifDecoder.MaximumSequenceFileBytes - header.Length)
            throw new ArgumentOutOfRangeException(nameof(color), "The AVIF sequence exceeds the file size limit.");
        var file = new byte[header.Length + length];
        header.CopyTo(file, 0);
        int offset = header.Length;
        foreach (var sample in stored)
        {
            sample.CopyTo(file, offset);
            offset += sample.Length;
        }
        return file;

        byte[] Movie(uint start)
        {
            var colorOffsets = new uint[color.Length];
            colorOffsets[0] = start;
            uint at = start + (uint)coverLength;
            for (int i = 1; i < color.Length; i++)
            {
                colorOffsets[i] = at;
                at += (uint)color[i].Length;
            }
            uint[]? alphaOffsets = null;
            if (alpha is not null)
            {
                alphaOffsets = new uint[alpha.Length];
                alphaOffsets[0] = start + (uint)color[0].Length;
                for (int i = 1; i < alpha.Length; i++)
                {
                    alphaOffsets[i] = at;
                    at += (uint)alpha[i].Length;
                }
            }
            return AvifSequenceWriter.Movie(width, height, format, metadata,
                durations, timescale, repetitionCount, premultiplied, color, colorOffsets, alpha, alphaOffsets,
                colorOperatingPoint, alphaOperatingPoint, keyFrameInterval);
        }
    }

    internal static byte[] WriteGrid(byte[][] tileStreams, int width, int height, int tileWidth, int tileHeight, int columns, int rows,
        bool subsampled, AvifImageMetadata? metadata)
    {
        var items = new List<Item> { new(1, "grid", [0, 0, (byte)(rows - 1), (byte)(columns - 1), .. U16((ushort)width), .. U16((ushort)height)]) };
        var sourceIds = new List<byte[]>();
        ushort id = 2;
        foreach (byte[] stream in tileStreams)
        {
            items.Add(new(id, "av01", stream, Hidden: true));
            sourceIds.Add(U16(id++));
        }
        var references = new List<byte[]> { Box("dimg", [U16(1), U16((ushort)tileStreams.Length), .. sourceIds]) };
        AddDescriptions(items, references, metadata, id);
        var boxes = new List<byte[]>
        {
            FullBox("ispe", 0, U32((uint)width), U32((uint)height)),
            FullBox("pixi", 0, [3, 8, 8, 8]),
            Box("colr", Text("nclx"), U16(1), U16(13), U16(6), [128]),
            FullBox("ispe", 0, U32((uint)tileWidth), U32((uint)tileHeight)),
            Box("av1C", [0x81, (byte)(subsampled ? 0x04 : 0x24), (byte)(subsampled ? 12 : 0), 0])
        };
        var rootLinks = new List<byte> { 0x81, 2, 3 };
        var geometry = new List<byte>();
        AddMetadataProperties(boxes, rootLinks, geometry, metadata, width, height);
        bool uncropped = NeedsUncroppedItem(metadata);
        List<byte[]> associations = [U32((uint)(tileStreams.Length + (uncropped ? 2 : 1))), [.. U16(1), (byte)rootLinks.Count, .. rootLinks]];
        for (int i = 0; i < tileStreams.Length; i++)
            associations.Add([.. U16((ushort)(i + 2)), 4, 0x84, 2, 0x85, 3]);
        if (uncropped)
        {
            ushort fullImage = (ushort)(items[^1].Id + 1);
            items.Add(new(fullImage, "grid", [], StoredWith: 1));
            references.Add(Box("dimg", [U16(fullImage), U16((ushort)tileStreams.Length), .. sourceIds]));
            associations.Add(WithoutGeometry(fullImage, rootLinks, geometry));
        }
        byte[] properties = Box("iprp", Box("ipco", boxes.ToArray()), FullBox("ipma", 0, associations.ToArray()));
        int length = items.Sum(item => item.Data.Length);
        return Assemble(BuildHeader(length, subsampled, properties, items, references), items, length);
    }

    private static byte[] Assemble(byte[] header, List<Item> items, int length)
    {
        if (length > AvifDecoder.MaximumFileBytes - header.Length)
            throw new ArgumentOutOfRangeException(nameof(length), "The AVIF file exceeds the thumbnail size limit.");
        var result = new byte[header.Length + length];
        header.CopyTo(result, 0);
        int at = header.Length;
        foreach (var item in items)
        {
            item.Data.CopyTo(result, at);
            at += item.Data.Length;
        }
        return result;
    }

    private static void AddDescriptions(List<Item> items, List<byte[]> references, AvifImageMetadata? description, ushort id, ushort described = 1)
    {
        if (description?.ExifTiff is { } exif)
        {
            items.Add(new(id, "Exif", [0, 0, 0, 0, .. exif]));
            references.Add(Reference("cdsc", id++, described));
        }
        if (description?.Xmp is { } xmp)
        {
            items.Add(new(id, "mime", xmp, MimeType: "application/rdf+xml"));
            references.Add(Reference("cdsc", id, described));
        }
    }

    private static byte[] Header(int length, int width, int height, Av1ColorConfiguration color, AvifImageMetadata? metadata,
        List<Item> items, List<byte[]> references, bool hasAlpha, Func<uint, byte[]>? movie = null,
        byte[]? layerIndex = null, byte[]? alphaLayerIndex = null, int level = 4, int alphaLevel = 4,
        bool highTier = false, bool alphaHighTier = false)
    {
        var boxes = new List<byte[]>
        {
            FullBox("ispe", 0, U32((uint)width), U32((uint)height)),
            PixelInformation(color),
            Configuration(color, level, highTier),
            ColorInformation(color)
        };
        var links = new List<byte> { 0x81, 2, 0x83, 4 };
        var geometry = new List<byte>();
        AddMetadataProperties(boxes, links, geometry, metadata, width, height);
        byte selectedLayer = 0;
        if (layerIndex is not null)
        {
            boxes.Add(layerIndex);
            links.Add((byte)boxes.Count);
            boxes.Add(Box("lsel", U16(65535)));
            selectedLayer = (byte)(boxes.Count | 128);
            links.Add(selectedLayer);
        }
        List<byte[]> associations = [[.. U16(1), (byte)links.Count, .. links]];
        byte[]? alphaAssociation = hasAlpha
            ? AlphaProperties(boxes, geometry, color.BitDepth, alphaLayerIndex, alphaLevel, alphaHighTier, selectedLayer)
            : null;
        if (alphaAssociation is not null) associations.Add(alphaAssociation);
        if (NeedsUncroppedItem(metadata))
        {
            ushort fullImage = (ushort)(items[^1].Id + 1);
            items.Add(new(fullImage, "av01", [], StoredWith: 1));
            associations.Add(WithoutGeometry(fullImage, links, geometry));
            if (alphaAssociation is not null)
            {
                ushort fullAlpha = (ushort)(fullImage + 1);
                items.Add(new(fullAlpha, "av01", [], Hidden: true, StoredWith: 2));
                references.Add(Reference("auxl", fullAlpha, fullImage));
                if (references.Any(reference => reference.AsSpan(4, 4).SequenceEqual("prem"u8)))
                    references.Add(Reference("prem", fullImage, fullAlpha));
                associations.Add(WithoutGeometry(fullAlpha, alphaAssociation[3..], geometry));
            }
        }
        byte[] properties = Box("iprp", Box("ipco", boxes.ToArray()), FullBox("ipma", 0, [U32((uint)associations.Count), .. associations]));
        bool profileBrand = level <= (color.Profile == 0 || movie is not null ? 13 : 16) && alphaLevel <= 13;
        return BuildHeader(length, color.Profile == 0, properties, items, references, professional: color.Profile == 2,
            movie: movie, includeProfileBrand: profileBrand);
    }

    private static byte[] PixelInformation(Av1ColorConfiguration color)
    {
        byte depth = (byte)color.BitDepth;
        return FullBox("pixi", 0, color.Monochrome ? [1, depth] : [3, depth, depth, depth]);
    }

    internal static byte[] Configuration(Av1ColorConfiguration color, int level = 4, bool highTier = false)
    {
        int flags = (highTier ? 128 : 0) | (color.BitDepth > 8 ? 64 : 0) | (color.BitDepth == 12 ? 32 : 0) |
            (color.Monochrome ? 16 : 0) |
            (color.SubsamplingX ? 8 : 0) | (color.SubsamplingY ? 4 : 0) | color.ChromaSamplePosition;
        return Box("av1C", [0x81, (byte)((color.Profile << 5) | level), (byte)flags, 0]);
    }

    internal static byte[] ColorInformation(Av1ColorConfiguration color) =>
        Box("colr", Text("nclx"), U16((ushort)color.Primaries), U16((ushort)color.Transfer), U16((ushort)color.Matrix),
            [color.FullRange ? (byte)128 : (byte)0]);

    private static void AddMetadataProperties(List<byte[]> boxes, List<byte> links, List<byte> geometry, AvifImageMetadata? metadata,
        int width, int height)
    {
        void AddProperty(byte[] property, bool essential, bool affectsGeometry = false)
        {
            if (boxes.Count == 127) throw new InvalidDataException("Too many AVIF item properties.");
            boxes.Add(property);
            byte link = (byte)(boxes.Count | (essential ? 128 : 0));
            links.Add(link);
            if (affectsGeometry) geometry.Add(link);
        }
        if (metadata?.PixelAspectRatio is { } aspectRatio)
            AddProperty(AspectRatio(aspectRatio), false);
        if (metadata?.IccProfile is { } profile)
            AddProperty(Box("colr", Text(metadata.RestrictedIccProfile ? "rICC" : "prof"), profile), false);
        if (metadata?.ContentLightLevel is { } lightLevel) AddProperty(AvifHdrMetadata.LightLevel(lightLevel), false);
        if (metadata?.MasteringDisplay is { } masteringDisplay) AddProperty(AvifHdrMetadata.MasteringDisplay(masteringDisplay), false);
        if (metadata?.CleanAperture is { } crop)
            AddProperty(CleanAperture(crop, width, height), true, true);
        if (metadata is { CounterClockwiseQuarterTurns: > 0 })
            AddProperty(Box("irot", [(byte)metadata.CounterClockwiseQuarterTurns]), true, true);
        if (metadata?.MirrorAxis is { } axis) AddProperty(Box("imir", [(byte)axis]), true, true);
    }

    internal static byte[] AspectRatio(AvifPixelAspectRatio value) =>
        Box("pasp", U32(value.HorizontalSpacing), U32(value.VerticalSpacing));

    internal static byte[] CleanAperture(AvifCrop crop, int width, int height) =>
        Box("clap", U32((uint)crop.Width), U32(1), U32((uint)crop.Height), U32(1),
            U32(unchecked((uint)(2 * crop.X + crop.Width - width))), U32(2),
            U32(unchecked((uint)(2 * crop.Y + crop.Height - height))), U32(2));

    private static bool NeedsUncroppedItem(AvifImageMetadata? metadata) =>
        metadata?.CleanAperture is { } crop && (crop.X != 0 || crop.Y != 0);

    private static byte[] WithoutGeometry(ushort id, IEnumerable<byte> links, List<byte> geometry)
    {
        byte[] fullImage = links.Where(link => !geometry.Contains(link)).ToArray();
        return [.. U16(id), (byte)fullImage.Length, .. fullImage];
    }

    private static byte[] BuildHeader(int length, bool subsampled, byte[] properties, List<Item> items, List<byte[]> references,
        bool professional = false, Func<uint, byte[]>? movie = null, byte[]? groups = null, string additionalBrand = "",
        ushort primaryId = 1, bool includeProfileBrand = true)
    {
        string brands = "avifmif1miaf";
        if (includeProfileBrand && !professional) brands += subsampled ? "MA1B" : "MA1A";
        brands += additionalBrand;
        byte[] fileType = Box("ftyp", Text(movie is null ? "avif" : "avis"), U32(0), Text(movie is null ? brands : "avismsf1iso8" + brands));
        byte[][] entries = items.Select(item => FullBox("infe", (2u << 24) | (item.Hidden ? 1u : 0),
            U16(item.Id), U16(0), Text(item.Type), [0], item.MimeType is null ? [] : [.. Text(item.MimeType), 0, 0])).ToArray();
        byte[] information = FullBox("iinf", 0, [U16((ushort)items.Count), .. entries]);
        byte[] handler = FullBox("hdlr", 0, U32(0), Text("pict"), new byte[12], [0]);
        byte[] primary = FullBox("pitm", 0, U16(primaryId));
        byte[] relations = references.Count == 0 ? [] : FullBox("iref", 0, references.ToArray());

        byte[] Meta(uint offset)
        {
            List<byte[]> locations = [[0x44, 0], U16((ushort)items.Count(item => item.Type != "iden"))];
            var stored = new Dictionary<ushort, (uint Offset, uint Length)>(items.Count);
            foreach (var item in items)
            {
                if (item.Type == "iden") continue;
                var location = item.StoredWith is { } duplicate ? stored[duplicate] : (offset, (uint)item.Data.Length);
                stored.Add(item.Id, location);
                locations.Add([.. U16(item.Id), .. U16(0), .. U16(1), .. U32(location.Item1), .. U32(location.Item2)]);
                offset += (uint)item.Data.Length;
            }
            return FullBox("meta", 0, handler, primary, FullBox("iloc", 0, locations.ToArray()), information, relations, properties, groups ?? []);
        }

        byte[] meta = Meta(0);
        int movieLength = movie?.Invoke(0).Length ?? 0;
        uint offset = (uint)(fileType.Length + meta.Length + movieLength + 8);
        meta = Meta(offset);
        return [.. fileType, .. meta, .. movie?.Invoke(offset) ?? [], .. U32((uint)length + 8), .. "mdat"u8];
    }

    private static byte[] AlphaProperties(List<byte[]> boxes, List<byte> geometry, int depth, byte[]? layerIndex = null,
        int level = 4, bool highTier = false, byte selectedLayer = 0, ushort id = 2)
    {
        int first = boxes.Count + 1;
        var color = Av1ColorConfiguration.Alpha(depth);
        boxes.Add(PixelInformation(color));
        boxes.Add(Configuration(color, level, highTier));
        boxes.Add(FullBox("auxC", 0, Text("urn:mpeg:mpegB:cicp:systems:auxiliary:alpha"), [0]));
        if (layerIndex is not null)
        {
            boxes.Add(layerIndex);
            geometry = [.. geometry, (byte)boxes.Count];
        }
        if (selectedLayer != 0) geometry = [.. geometry, selectedLayer];
        return [.. U16(id), (byte)(4 + geometry.Count), 0x81, (byte)first, (byte)(0x80 | (first + 1)),
            (byte)(0x80 | (first + 2)), .. geometry];
    }

    private static byte[] Reference(string type, ushort from, ushort to) => Box(type, U16(from), U16(1), U16(to));

    internal static byte[] FullBox(string type, uint versionAndFlags, params byte[][] contents) =>
        Box(type, [U32(versionAndFlags), .. contents]);

    internal static byte[] Box(string type, params byte[][] contents)
    {
        int length = checked(8 + contents.Sum(c => c.Length));
        var result = new byte[length];
        BinaryPrimitives.WriteUInt32BigEndian(result, (uint)length);
        Encoding.ASCII.GetBytes(type, result.AsSpan(4, 4));
        int offset = 8;
        foreach (byte[] part in contents) { part.CopyTo(result, offset); offset += part.Length; }
        return result;
    }

    internal static byte[] Text(string value) => Encoding.ASCII.GetBytes(value);
    internal static byte[] U16(ushort value) { var bytes = new byte[2]; BinaryPrimitives.WriteUInt16BigEndian(bytes, value); return bytes; }
    internal static byte[] U32(uint value) { var bytes = new byte[4]; BinaryPrimitives.WriteUInt32BigEndian(bytes, value); return bytes; }
}
