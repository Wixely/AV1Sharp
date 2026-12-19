using System.Buffers.Binary;
using System.Text;
using static AV1Sharp.AvifDecoder;

namespace AV1Sharp;

internal sealed class AvifItemReader
{
    private const int MaximumBoxes = 4096;
    private const int MaximumItems = 1024;
    private const int MaximumExtents = 256;
    private const int MaximumExtentDepth = 16;
    private const int MaximumReferences = 4096;
    private const int MaximumGridTiles = 64;
    internal const string AlphaType = "urn:mpeg:mpegB:cicp:systems:auxiliary:alpha";
    internal const string DepthType = "urn:mpeg:mpegB:cicp:systems:auxiliary:depth";

    internal readonly record struct Cicp(int Primaries, int Transfer, int Matrix, bool FullRange);
    internal sealed record LayerProperties(int? OperatingPoint, int? SelectedLayer, int[]? Sizes);
    internal sealed record CodedItem(byte[] Data, int Width, int Height, byte[] Configuration, byte[]? PlaneDepths, Cicp? Color,
        AvifImageMetadata Metadata, string? AuxiliaryType, LayerProperties? Layers);
    internal sealed record DisplayItem(int Width, int Height, CodedItem[] Tiles, int Columns, Cicp? Color, AvifImageMetadata Metadata,
        string? AuxiliaryType, AvifSampleTransform? SampleTransform = null, int OutputBitDepth = 0, Overlay? Composition = null);
    internal sealed record Overlay(AvifOverlayBackground Background, OverlayLayer[] Layers);
    internal sealed record OverlayLayer(int X, int Y, Image Source);
    private sealed class OverlayBudget
    {
        private int layers;
        private long bytes;
        internal void Visit() => Require(++layers <= MaximumGridTiles);

        internal void Charge(DisplayItem item)
        {
            foreach (var tile in item.Tiles.Distinct())
                bytes += tile.Data.Length;
            bytes += (item.Metadata.IccProfile?.Length ?? 0L) + (item.Metadata.ExifTiff?.Length ?? 0L) +
                (item.Metadata.Xmp?.Length ?? 0L);
            Require(bytes <= MaximumFileBytes);
        }
    }
    internal sealed record ToneMap(DisplayItem Gain, AvifGainMapParameters Parameters, AvifGainMapAlternate Alternate);
    internal sealed record Image(DisplayItem Primary, DisplayItem? Alpha, bool Premultiplied, ToneMap? GainMap);
    private readonly record struct ItemInfo(string Type, int Flags, ulong Protection, string? MimeType, string? ContentEncoding);
    private readonly record struct ItemReference(string Type, ulong From, ulong To);
    private sealed record FileLayout(ulong Primary, Dictionary<ulong, ItemInfo> Catalog, List<ItemReference> Links,
        List<Range> Media, ItemLocations Locations, Range Properties, Range? Inline, Range? Groups);
    private readonly record struct ItemExtentEntry(int Method, ulong DataReference, ulong BaseOffset, int Count, Range Extents);
    private sealed record ItemLocations(int OffsetBytes, int LengthBytes, int IndexBytes, Dictionary<ulong, ItemExtentEntry> Entries);
    internal readonly record struct Range(int Start, int Length)
    {
        internal int End => Start + Length;
        internal ReadOnlySpan<byte> In(ReadOnlySpan<byte> file) => file.Slice(Start, Length);
    }

    internal readonly record struct Box(string Type, Range Content);

    private static FileLayout ReadLayout(ReadOnlySpan<byte> file)
    {
        Require(file.Length <= MaximumFileBytes);
        Box? meta = null;
        var media = new List<Range>();
        var boxes = new Reader(file, new(0, file.Length));
        Require(boxes.Box() is { Type: "ftyp" } fileType && ReadBrands(fileType.Content.In(file)));
        while (!boxes.Empty)
        {
            var box = boxes.Box();
            if (box.Type == "meta") Set(ref meta, box);
            if (box.Type == "mdat") media.Add(box.Content);
        }

        var metadata = new Reader(file, Required(meta).Content);
        metadata.FullBox(0);
        Box? handler = null, primary = null, locations = null, information = null, properties = null, inline = null, groups = null;
        var references = new List<Box>();
        while (!metadata.Empty)
        {
            var box = metadata.Box();
            switch (box.Type)
            {
                case "hdlr": Set(ref handler, box); break;
                case "pitm": Set(ref primary, box); break;
                case "iloc": Set(ref locations, box); break;
                case "iinf": Set(ref information, box); break;
                case "iprp": Set(ref properties, box); break;
                case "idat": Set(ref inline, box); break;
                case "iref": references.Add(box); break;
                case "grpl": Set(ref groups, box); break;
            }
        }

        var kind = new Reader(file, Required(handler).Content);
        Require(kind.FullBox(0) == 0 && kind.Number(4) == 0 && kind.Text(4) == "pict");
        Require(kind.Number(8) == 0 && kind.Number(4) == 0);
        Require(kind.Rest().IndexOf((byte)0) >= 0);
        var selection = new Reader(file, Required(primary).Content);
        int version = selection.FullBox(1);
        ulong id = selection.Number(version == 0 ? 2 : 4);
        Require(id != 0 && selection.Empty);
        var catalog = ReadItems(file, Required(information).Content);
        var links = new List<ItemReference>();
        foreach (var reference in references) ReadReferences(file, reference.Content, links);
        foreach (var link in links) Require(catalog.ContainsKey(link.From) && catalog.ContainsKey(link.To));
        return new(id, catalog, links, media, ReadLocations(file, Required(locations).Content), Required(properties).Content,
            inline?.Content, groups?.Content);
    }

    internal static AvifItemDirectory ReadDirectory(ReadOnlySpan<byte> file)
    {
        var layout = ReadLayout(file);
        return new(layout.Primary, layout.Catalog.Select(item =>
            new AvifItemInfo(item.Key, item.Value.Type, (item.Value.Flags & 1) != 0, item.Value.Protection != 0)).ToArray(),
            layout.Links.Select(link => new AvifItemRelationship(link.Type, link.From, link.To)).ToArray())
        {
            Groups = layout.Groups is { } entries ? ReadEntityGroups(file, entries, layout.Catalog) : []
        };
    }

    internal static Image Read(ReadOnlySpan<byte> file, bool readGainMap = false, ulong? itemId = null,
        int maximumDimension = AvifEncoder.MaximumDimension)
    {
        var layout = ReadLayout(file);
        var (primary, catalog, links, _, _, _, _, groups) = layout;
        ulong id = itemId ?? primary;
        ulong fallback = id;
        if (itemId is null && groups is { } entries && ReadTransformAlternative(file, entries, catalog, id) is { } alternative)
        {
            int sources = links.Count(link => link is { Type: "dimg" } && link.From == alternative);
            if (AvifSampleTransform.Read(ReadExtents(file, layout, alternative), sources) is not null)
                id = alternative;
        }
        return ReadImage(file, layout, id, fallback, readGainMap, itemId.HasValue, maximumDimension, new(), 0);
    }

    private static Image ReadImage(ReadOnlySpan<byte> file, FileLayout layout, ulong id, ulong fallback, bool readGainMap,
        bool hiddenAllowed, int maximumDimension, OverlayBudget budget, int depth)
    {
        var (_, catalog, links, _, _, property, _, _) = layout;
        Require(depth < MaximumExtentDepth);
        Require(catalog.TryGetValue(id, out var itemInfo) && itemInfo.Type is "av01" or "grid" or "sato" or "iden" or "iovl" &&
            (itemInfo.Flags == 0 || hiddenAllowed && itemInfo.Flags == 1) && itemInfo.Protection == 0);
        var main = ReadDisplayItem(file, layout, id, maximumDimension, budget, depth);
        ulong sourceId = itemInfo.Type == "iden" ? IdentitySource(layout, id) : id;
        DisplayItem? alpha = null;
        ulong alphaId = 0;
        ulong alphaOwner = id;
        byte[]? exif = null, xmp = null;
        foreach (var link in links)
        {
            if (link.To != id && (link.Type != "cdsc" || link.To != fallback)) continue;
            var linked = catalog[link.From];
            if (link.Type == "auxl" && linked.Type is "av01" or "grid" or "sato" or "iden" && linked.Protection == 0)
                AddAlpha(ReadDisplayItem(file, layout, link.From, maximumDimension), link.From);
            if (link.Type != "cdsc" || linked.Protection != 0) continue;
            if (linked.Type == "Exif")
            {
                Require(exif is null);
                var data = ReadExtents(file, layout, link.From);
                Require(data.Length >= 4);
                uint skip = BinaryPrimitives.ReadUInt32BigEndian(data);
                Require(skip < data.Length - 4);
                exif = data.AsSpan(4 + (int)skip).ToArray();
                Require(IsTiff(exif));
            }
            else if (linked is { Type: "mime", MimeType: "application/rdf+xml", ContentEncoding: null or "" })
            {
                Require(xmp is null);
                xmp = ReadExtents(file, layout, link.From);
            }
        }
        bool inheritedAlpha = false, premultiplied = false;
        if (alpha is null && sourceId != id)
        {
            foreach (var link in links.Where(link => link.Type == "auxl" && link.To == sourceId))
            {
                var linked = catalog[link.From];
                if (linked.Type is "av01" or "grid" or "sato" or "iden" && linked.Protection == 0)
                    AddAlpha(ReadDisplayItem(file, layout, link.From, maximumDimension), link.From);
            }
            if (alpha is not null) alphaOwner = sourceId;
        }
        bool grid = catalog[sourceId].Type == "grid";
        if (alpha is null && (grid || main.SampleTransform is not null))
        {
            var alphaInputs = new List<CodedItem>();
            var loadedAlpha = new Dictionary<ulong, CodedItem>();
            int bytes = 0, premultipliedInputs = 0;
            int alphaWidth = grid ? main.Tiles[0].Width : main.Width;
            int alphaHeight = grid ? main.Tiles[0].Height : main.Height;
            foreach (var source in links.Where(link => link is { Type: "dimg" } && link.From == sourceId))
            {
                CodedItem? sourceAlpha = null;
                ulong sourceAlphaId = 0;
                foreach (var link in links.Where(link => link is { Type: "auxl" } && link.To == source.To))
                {
                    if (catalog[link.From] is not { Type: "av01", Protection: 0 }) continue;
                    if (!loadedAlpha.TryGetValue(link.From, out var input))
                    {
                        var (width, height, configuration, depths, color, itemMetadata, auxType, layers) =
                            ReadProperties(file, property, link.From, coded: true, maximumDimension);
                        if (auxType != AlphaType) continue;
                        Require(width == alphaWidth && height == alphaHeight &&
                            itemMetadata is { CleanAperture: null, CounterClockwiseQuarterTurns: 0, MirrorAxis: null });
                        byte[] payload = ReadExtents(file, layout, link.From);
                        bytes += payload.Length;
                        Require(bytes <= MaximumFileBytes);
                        input = new(payload, width, height, configuration!, depths, color, itemMetadata, auxType, layers);
                        loadedAlpha.Add(link.From, input);
                    }
                    Require(sourceAlpha is null);
                    sourceAlpha = input;
                    sourceAlphaId = link.From;
                    if (source.To == fallback) alphaId = link.From;
                }
                if (sourceAlpha is not null) alphaInputs.Add(sourceAlpha);
                if (grid)
                {
                    var prem = links.Where(link => link is { Type: "prem" } && link.From == source.To).ToArray();
                    Require(prem.Length <= 1 && (prem.Length == 0 || prem[0].To == sourceAlphaId));
                    premultipliedInputs += prem.Length;
                }
            }
            if (alphaInputs.Count != 0)
            {
                Require(alphaInputs.Count == main.Tiles.Length && (premultipliedInputs == 0 || premultipliedInputs == alphaInputs.Count));
                alpha = new(main.Width, main.Height, alphaInputs.ToArray(), main.Columns, null, new(), AlphaType, main.SampleTransform,
                    main.OutputBitDepth);
                inheritedAlpha = true;
                premultiplied = premultipliedInputs != 0;
            }
        }
        foreach (var link in links)
            if (link is { Type: "prem" } && (link.From == alphaOwner || (inheritedAlpha && link.From == fallback)))
            {
                Require(!premultiplied && alphaId != 0 && alphaId == link.To);
                premultiplied = true;
            }
        ToneMap? gainMap = null;
        if (readGainMap)
        {
            Require(id == fallback);
            foreach (var candidate in catalog)
            {
                if (candidate.Value is not { Type: "tmap", Protection: 0 }) continue;
                var inputs = links.Where(link => link is { Type: "dimg" } && link.From == candidate.Key).Select(link => link.To).ToArray();
                if (inputs.Length == 0 || inputs[0] != id) continue;
                Require(inputs.Length == 2 && gainMap is null && inputs[0] != inputs[1] &&
                    catalog[inputs[1]] is { Type: "av01" or "grid", Protection: 0 });
                var gain = ReadDisplayItem(file, layout, inputs[1], maximumDimension);
                var (width, height, _, depths, cicp, alternateMetadata, _, _) =
                    ReadProperties(file, property, candidate.Key, coded: false, maximumDimension);
                Require(width == main.Width && height == main.Height && (depths is null ||
                    (depths.Length is 1 or 3 && depths[0] is >= 8 and <= 16 && depths.All(depth => depth == depths[0]))));
                var alternate = cicp ?? new Cicp(2, 2, 2, true);
                var parameters = AvifGainMap.Read(ReadExtents(file, layout, candidate.Key));
                gainMap = new(gain, parameters, new(alternate.Primaries, alternate.Transfer, alternate.Matrix, alternate.FullRange,
                    depths?[0], depths?.Length == 1, alternateMetadata));
            }
        }
        return new(main with { Metadata = main.Metadata with { ExifTiff = exif, Xmp = xmp } }, alpha, premultiplied, gainMap);

        void AddAlpha(DisplayItem auxiliary, ulong auxiliaryId)
        {
            if (auxiliary.AuxiliaryType != AlphaType) return;
            Require(alpha is null && auxiliary.Width == main.Width && auxiliary.Height == main.Height);
            alpha = auxiliary;
            alphaId = auxiliaryId;
        }
    }

    internal static bool IsTiff(ReadOnlySpan<byte> data) =>
        data.Length >= 8 && (data[..4].SequenceEqual("II*\0"u8) || data[..4].SequenceEqual("MM\0*"u8));

    private static ulong? ReadTransformAlternative(ReadOnlySpan<byte> file, Range groups, Dictionary<ulong, ItemInfo> items, ulong primary)
    {
        var boxes = new Reader(file, groups);
        while (!boxes.Empty)
        {
            var group = boxes.Box();
            if (group.Type != "altr") continue;
            ulong? alternative = null;
            foreach (ulong candidate in ReadEntityGroup(file, group).EntityIds)
            {
                if (candidate == primary)
                {
                    if (alternative.HasValue) return alternative;
                    break;
                }
                if (items.TryGetValue(candidate, out var item) && item is { Type: "sato", Flags: 0, Protection: 0 })
                    alternative ??= candidate;
            }
        }
        return null;
    }

    private static AvifItemGroup[] ReadEntityGroups(ReadOnlySpan<byte> file, Range groups, Dictionary<ulong, ItemInfo> items)
    {
        var boxes = new Reader(file, groups);
        var groupIds = new HashSet<ulong>();
        var result = new List<AvifItemGroup>();
        while (!boxes.Empty)
        {
            var group = boxes.Box();
            if (group.Type is not ("altr" or "ster")) continue;
            Require(result.Count < MaximumItems);
            var value = ReadEntityGroup(file, group);
            Require(groupIds.Add(value.Id) && !items.ContainsKey(value.Id));
            if (group.Type == "ster")
                Require(value.EntityIds is [var left, var right] && left != right &&
                    items.ContainsKey(left) && items.ContainsKey(right));
            result.Add(value);
        }
        return result.ToArray();
    }

    private static AvifItemGroup ReadEntityGroup(ReadOnlySpan<byte> file, Box group)
    {
        var entities = new Reader(file, group.Content);
        entities.FullBox(0);
        ulong groupId = entities.Number(4);
        int count = entities.Count(4, MaximumItems);
        var ids = new ulong[count];
        for (int i = 0; i < ids.Length; i++) ids[i] = entities.Number(4);
        Require(entities.Empty);
        return new(group.Type, groupId, ids);
    }

    private static CodedItem ReadCodedItem(ReadOnlySpan<byte> file, FileLayout layout, ulong id, int maximumDimension)
    {
        var (width, height, configuration, depths, color, metadata, auxType, layers) =
            ReadProperties(file, layout.Properties, id, coded: true, maximumDimension);
        return new(ReadExtents(file, layout, id), width, height, configuration!, depths, color, metadata, auxType, layers);
    }

    private static DisplayItem ReadDisplayItem(ReadOnlySpan<byte> file, FileLayout layout, ulong id, int maximumDimension,
        OverlayBudget? overlayBudget = null, int depth = 0)
    {
        Require(depth < MaximumExtentDepth);
        var (_, catalog, links, _, _, properties, _, _) = layout;
        var sources = links.Where(link => link.Type == "dimg" && link.From == id).Select(link => link.To).ToArray();
        if (catalog[id].Type == "av01")
        {
            Require(sources.Length == 0);
            var image = ReadCodedItem(file, layout, id, maximumDimension);
            return new(image.Width, image.Height, [image], 1, image.Color, image.Metadata, image.AuxiliaryType);
        }
        if (catalog[id].Type == "iden")
        {
            ulong input = IdentitySource(layout, id);
            var source = ReadDisplayItem(file, layout, input, maximumDimension, overlayBudget, depth + 1);
            var prior = source.Metadata;
            var sourceCrop = prior.CleanAperture ?? new(0, 0, source.Width, source.Height);
            var inputSize = (prior.CounterClockwiseQuarterTurns & 1) == 0 ? (sourceCrop.Width, sourceCrop.Height) :
                (sourceCrop.Height, sourceCrop.Width);
            var (identityWidth, identityHeight, _, _, identityColor, identityMetadata, identityAuxiliary, _) =
                ReadProperties(file, properties, id, coded: false, maximumDimension, inputSize);
            Require((identityWidth, identityHeight) == inputSize);
            var geometry = IdentityGeometry(source.Width, source.Height, prior, identityMetadata)!;
            return source with
            {
                Color = identityColor ?? source.Color,
                AuxiliaryType = identityAuxiliary ?? source.AuxiliaryType,
                Metadata = geometry with
                {
                    IccProfile = identityMetadata.IccProfile ?? prior.IccProfile,
                    PixelAspectRatio = identityMetadata.PixelAspectRatio ?? prior.PixelAspectRatio,
                    RestrictedIccProfile = identityMetadata.IccProfile is null ? prior.RestrictedIccProfile : identityMetadata.RestrictedIccProfile,
                    ContentLightLevel = identityMetadata.ContentLightLevel ?? prior.ContentLightLevel,
                    MasteringDisplay = identityMetadata.MasteringDisplay ?? prior.MasteringDisplay
                }
            };
        }

        var (width, height, _, planeDepths, color, metadata, auxType, _) =
            ReadProperties(file, properties, id, coded: false, maximumDimension);
        var payload = ReadExtents(file, layout, id);
        if (catalog[id].Type == "iovl")
        {
            Require(auxType is null && sources.Length is >= 1 and <= MaximumGridTiles);
            var data = new Reader(payload, new(0, payload.Length));
            Require(data.Number(1) == 0);
            int bytes = data.Count(1, 1) == 0 ? 2 : 4;
            var fill = new AvifOverlayBackground((ushort)data.Number(2), (ushort)data.Number(2),
                (ushort)data.Number(2), (ushort)data.Number(2));
            Require(data.Number(bytes) == (ulong)width && data.Number(bytes) == (ulong)height);
            int bitDepth = 0;
            if (planeDepths is not null)
            {
                bitDepth = planeDepths[0];
                Require(bitDepth is >= 8 and <= 16 && planeDepths.All(value => value == bitDepth));
            }
            var layers = new OverlayLayer[sources.Length];
            var budget = overlayBudget ?? new();
            for (int i = 0; i < layers.Length; i++)
            {
                budget.Visit();
                int x = Offset(ref data, bytes), y = Offset(ref data, bytes);
                ulong source = sources[i];
                var input = ReadImage(file, layout, source, source, readGainMap: false,
                    hiddenAllowed: true, maximumDimension, budget, depth + 1);
                Require(input.Primary.AuxiliaryType is null && input.Primary.Color == color &&
                    SameProfile(input.Primary.Metadata.IccProfile, metadata.IccProfile) &&
                    input.Primary.Metadata.RestrictedIccProfile == metadata.RestrictedIccProfile &&
                    AvifPixelAspectRatio.Match(input.Primary.Metadata, metadata));
                budget.Charge(input.Primary);
                if (input.Alpha is { } alpha) budget.Charge(alpha);
                layers[i] = new(x, y, input);
            }
            Require(data.Empty);
            return new(width, height, [], 0, color, metadata, auxType, OutputBitDepth: bitDepth, Composition: new(fill, layers));

            static int Offset(ref Reader data, int bytes) => bytes == 2 ? unchecked((short)data.Number(2)) : unchecked((int)data.Number(4));
            static bool SameProfile(byte[]? a, byte[]? b) => a is null ? b is null : b is not null && a.AsSpan().SequenceEqual(b);
        }
        if (catalog[id].Type == "sato")
        {
            Require(sources.Length is >= 1 and <= 32 && planeDepths is { Length: 1 or 3 } &&
                planeDepths[0] is >= 8 and <= 16 && planeDepths.All(depth => depth == planeDepths[0]));
            var transform = AvifSampleTransform.Read(payload, sources.Length) ??
                throw new InvalidDataException("Unsupported AVIF sample transform version or operator.");
            var inputs = new CodedItem[sources.Length];
            var loadedInputs = new Dictionary<ulong, CodedItem>();
            int bytes = 0;
            for (int i = 0; i < inputs.Length; i++)
            {
                ulong source = sources[i];
                Require(catalog[source] is { Type: "av01", Protection: 0 } &&
                    !links.Any(link => link.Type == "dimg" && link.From == source));
                if (!loadedInputs.TryGetValue(source, out var input))
                {
                    input = ReadCodedItem(file, layout, source, maximumDimension);
                    bytes += input.Data.Length;
                    Require(bytes <= MaximumFileBytes);
                    loadedInputs.Add(source, input);
                }
                Require(input.Width == width && input.Height == height && input.PlaneDepths?.Length == planeDepths!.Length &&
                    input.Metadata is { CleanAperture: null, CounterClockwiseQuarterTurns: 0, MirrorAxis: null });
                inputs[i] = input;
            }
            return new(width, height, inputs, 1, color, metadata, auxType, transform, planeDepths![0]);
        }
        Require(catalog[id].Type == "grid");
        var grid = new Reader(payload, new(0, payload.Length));
        Require(grid.Number(1) == 0);
        int flags = grid.Count(1, 1);
        int rows = (int)grid.Number(1) + 1, columns = (int)grid.Number(1) + 1;
        Require(grid.Number(flags == 0 ? 2 : 4) == (ulong)width && grid.Number(flags == 0 ? 2 : 4) == (ulong)height &&
            grid.Empty && sources.Length == rows * columns && sources.Length <= MaximumGridTiles);
        var tiles = new CodedItem[sources.Length];
        var loaded = new Dictionary<ulong, CodedItem>();
        for (int i = 0; i < tiles.Length; i++)
        {
            ulong tileId = sources[i];
            Require(catalog[tileId] is { Type: "av01", Protection: 0 } &&
                !links.Any(link => link.Type == "dimg" && link.From == tileId));
            if (!loaded.TryGetValue(tileId, out var tile))
            {
                tile = ReadCodedItem(file, layout, tileId, maximumDimension);
                loaded.Add(tileId, tile);
            }
            Require(tile.Metadata is { CleanAperture: null, CounterClockwiseQuarterTurns: 0, MirrorAxis: null });
            tiles[i] = tile;
        }
        int tileWidth = tiles[0].Width, tileHeight = tiles[0].Height;
        Require(tileWidth >= 64 && tileHeight >= 64 && (columns - 1) * tileWidth < width && width <= columns * tileWidth &&
            (rows - 1) * tileHeight < height && height <= rows * tileHeight &&
            tiles.All(tile => tile.Width == tileWidth && tile.Height == tileHeight));
        return new(width, height, tiles, columns, color, metadata, auxType);
    }

    private static ulong IdentitySource(FileLayout layout, ulong id)
    {
        var sources = layout.Links.Where(link => link.Type == "dimg" && link.From == id).ToArray();
        Require(sources.Length == 1 && layout.Catalog[sources[0].To] is { Type: "av01" or "grid" or "sato" or "iovl", Protection: 0 });
        return sources[0].To;
    }

    private static bool HasGeometry(AvifImageMetadata metadata) =>
        metadata.CleanAperture is not null || metadata.CounterClockwiseQuarterTurns != 0 || metadata.MirrorAxis is not null;

    internal static AvifImageMetadata? IdentityGeometry(int width, int height, AvifImageMetadata? source, AvifImageMetadata? identity)
    {
        if (source is null || !HasGeometry(source)) return identity;
        if (identity is null || !HasGeometry(identity)) return source;
        var crop = source.CleanAperture ?? new(0, 0, width, height);
        var inputSize = (source.CounterClockwiseQuarterTurns & 1) == 0 ? (crop.Width, crop.Height) : (crop.Height, crop.Width);
        return CombineGeometry(crop, inputSize, source, identity);
    }

    private static AvifImageMetadata CombineGeometry(AvifCrop source, (int Width, int Height) inputSize,
        AvifImageMetadata prior, AvifImageMetadata next)
    {
        var window = next.CleanAperture ?? new(0, 0, inputSize.Width, inputSize.Height);
        var (left, top) = ToSource(window.X, window.Y);
        var (right, bottom) = ToSource(window.X + window.Width - 1, window.Y + window.Height - 1);
        var crop = new AvifCrop(source.X + Math.Min(left, right), source.Y + Math.Min(top, bottom),
            Math.Abs(right - left) + 1, Math.Abs(bottom - top) + 1);
        int first = NormalizeRotation(prior), second = NormalizeRotation(next);
        bool mirrored = (prior.MirrorAxis is not null) != (next.MirrorAxis is not null);
        return next with
        {
            CleanAperture = crop,
            CounterClockwiseQuarterTurns = (first + (prior.MirrorAxis is null ? second : -second)) & 3,
            MirrorAxis = mirrored ? AvifMirrorAxis.LeftToRight : null
        };

        (int X, int Y) ToSource(int x, int y)
        {
            if (prior.MirrorAxis == AvifMirrorAxis.LeftToRight) x = inputSize.Width - 1 - x;
            if (prior.MirrorAxis == AvifMirrorAxis.TopToBottom) y = inputSize.Height - 1 - y;
            return prior.CounterClockwiseQuarterTurns switch
            {
                1 => (source.Width - 1 - y, x),
                2 => (source.Width - 1 - x, source.Height - 1 - y),
                3 => (y, source.Height - 1 - x),
                _ => (x, y)
            };
        }

        static int NormalizeRotation(AvifImageMetadata metadata) =>
            metadata.CounterClockwiseQuarterTurns + (metadata.MirrorAxis == AvifMirrorAxis.TopToBottom ? 2 : 0);
    }

    private static bool ReadBrands(ReadOnlySpan<byte> data)
    {
        Require(data.Length >= 8 && data.Length % 4 == 0);
        if (data[..4].SequenceEqual("avif"u8)) return true;
        for (int i = 8; i < data.Length; i += 4)
            if (data.Slice(i, 4).SequenceEqual("avif"u8)) return true;
        return false;
    }

    private static Dictionary<ulong, ItemInfo> ReadItems(ReadOnlySpan<byte> file, Range range)
    {
        var info = new Reader(file, range);
        int version = info.FullBox(1);
        int count = info.Count(version == 0 ? 2 : 4, MaximumItems);
        var result = new Dictionary<ulong, ItemInfo>(count);
        for (int i = 0; i < count; i++)
        {
            var child = info.Box();
            Require(child.Type == "infe");
            var entry = new Reader(file, child.Content);
            int entryVersion = entry.FullBox(3, out int flags);
            ulong id = entry.Number(entryVersion == 3 ? 4 : 2);
            ulong protection = entry.Number(2);
            string type = entryVersion >= 2 ? entry.Text(4) : "mime";
            entry.ReadString();
            string? mimeType = null, encoding = null;
            if (type == "mime")
            {
                mimeType = entry.ReadString();
                if (!entry.Empty) encoding = entry.ReadString();
            }
            Require(id != 0 && result.TryAdd(id, new(type, flags, protection, mimeType, encoding)));
        }
        Require(info.Empty);
        return result;
    }

    private static void ReadReferences(ReadOnlySpan<byte> file, Range range, List<ItemReference> links)
    {
        var references = new Reader(file, range);
        int idBytes = references.FullBox(1) == 0 ? 2 : 4;
        while (!references.Empty)
        {
            var child = references.Box();
            var entry = new Reader(file, child.Content);
            ulong from = entry.Number(idBytes);
            int count = entry.Count(2, MaximumItems);
            for (int i = 0; i < count; i++)
            {
                ulong to = entry.Number(idBytes);
                Require(from != to && links.Count < MaximumReferences);
                links.Add(new(child.Type, from, to));
            }
            Require(entry.Empty);
        }
    }

    private static (int Width, int Height, byte[]? Configuration, byte[]? PlaneDepths, Cicp? Color, AvifImageMetadata Metadata,
        string? AuxType, LayerProperties? Layers)
        ReadProperties(ReadOnlySpan<byte> file, Range range, ulong primary, bool coded, int maximumDimension,
            (int Width, int Height)? identityExtent = null)
    {
        var properties = new Reader(file, range);
        Box? container = null;
        var associations = new List<Box>();
        while (!properties.Empty)
        {
            var box = properties.Box();
            if (box.Type == "ipco") Set(ref container, box);
            if (box.Type == "ipma") associations.Add(box);
        }
        var catalog = new Reader(file, Required(container).Content);
        var indexed = new List<Box> { default };
        while (!catalog.Empty) indexed.Add(catalog.Box());
        int width = 0, height = 0;
        byte[]? configuration = null, depths = null;
        Cicp? color = null;
        Range? aperture = null;
        AvifPixelAspectRatio? pixelAspectRatio = null;
        int? rotation = null;
        AvifMirrorAxis? mirror = null;
        byte[]? profile = null;
        bool restricted = false;
        AvifContentLightLevel? lightLevel = null;
        AvifMasteringDisplay? masteringDisplay = null;
        string? auxType = null;
        int? operatingPoint = null, selectedLayer = null;
        int[]? layerSizes = null;
        var associated = new HashSet<int>();
        foreach (var association in associations)
        {
            var table = new Reader(file, association.Content);
            int version = table.FullBox(1, out int flags);
            Require(flags is 0 or 1);
            int count = table.Count(4, MaximumItems);
            int numberBytes = flags == 0 ? 1 : 2, essential = flags == 0 ? 0x80 : 0x8000;
            for (int i = 0; i < count; i++)
            {
                ulong id = table.Number(version == 0 ? 2 : 4);
                int amount = table.Count(1, 255);
                for (int j = 0; j < amount; j++)
                {
                    int property = (int)table.Number(numberBytes);
                    int index = property & (essential - 1);
                    Require(index < indexed.Count);
                    if (index == 0 || id != primary) continue;
                    Require(associated.Add(index));
                    var box = indexed[index];
                    var value = new Reader(file, box.Content);
                    switch (box.Type)
                    {
                        case "ispe":
                            Require(width == 0 && value.FullBox(0) == 0);
                            width = value.Count(4, maximumDimension);
                            height = value.Count(4, maximumDimension);
                            Require(width != 0 && height != 0 && value.Empty);
                            break;
                        case "av1C":
                            Require(configuration is null && (property & essential) != 0);
                            configuration = value.Rest().ToArray();
                            Require(configuration.Length >= 4 && configuration[0] == 0x81);
                            break;
                        case "pixi":
                            Require(depths is null && value.FullBox(0) == 0);
                            int channels = value.Count(1, 3);
                            depths = value.Rest().ToArray();
                            Require(channels != 0 && depths.Length == channels);
                            break;
                        case "colr":
                            string type = value.Text(4);
                            if (type == "nclx")
                            {
                                Require(color is null);
                                int primaries = (int)value.Number(2), transfer = (int)value.Number(2), matrix = (int)value.Number(2);
                                ulong rangeFlag = value.Number(1);
                                Require((rangeFlag & 127) == 0 && value.Empty);
                                color = new(primaries, transfer, matrix, rangeFlag == 128);
                            }
                            else
                            {
                                Require(type is "prof" or "rICC" && profile is null && !value.Empty);
                                restricted = type == "rICC";
                                profile = value.Rest().ToArray();
                            }
                            break;
                        case "pasp":
                            Require(pixelAspectRatio is null);
                            pixelAspectRatio = AvifPixelAspectRatio.Read(value.Rest());
                            break;
                        case "clap":
                            Require(aperture is null && rotation is null && mirror is null);
                            aperture = value.Remaining;
                            break;
                        case "clli":
                            Require(lightLevel is null);
                            lightLevel = AvifHdrMetadata.ReadLightLevel(value.Rest());
                            break;
                        case "mdcv":
                            Require(masteringDisplay is null);
                            masteringDisplay = AvifHdrMetadata.ReadMasteringDisplay(value.Rest());
                            break;
                        case "irot":
                            Require(rotation is null && mirror is null);
                            rotation = value.Count(1, 3);
                            Require(value.Empty);
                            break;
                        case "imir":
                            Require(mirror is null);
                            mirror = (AvifMirrorAxis)value.Count(1, 1);
                            Require(value.Empty);
                            break;
                        case "auxC":
                            Require(auxType is null && value.FullBox(0) == 0);
                            auxType = value.ReadString();
                            Require(auxType.Length != 0);
                            break;
                        case "a1op":
                            Require(coded && operatingPoint is null && (property & essential) != 0);
                            operatingPoint = value.Count(1, 31);
                            Require(value.Empty);
                            break;
                        case "lsel":
                            Require(coded && selectedLayer is null);
                            selectedLayer = (int)value.Number(2);
                            Require((selectedLayer is >= 0 and <= 3 or 65535) && value.Empty);
                            break;
                        case "a1lx":
                            Require(coded && layerSizes is null && (property & essential) == 0);
                            int fieldBytes = value.Count(1, 1) == 0 ? 2 : 4;
                            var sizes = new List<int>(3);
                            for (int layer = 0; layer < 3; layer++)
                            {
                                int size = value.Count(fieldBytes, MaximumFileBytes);
                                if (size == 0) continue;
                                Require(layer == sizes.Count);
                                sizes.Add(size);
                            }
                            Require(value.Empty);
                            layerSizes = sizes.ToArray();
                            break;
                        default:
                            Require((property & essential) == 0);
                            break;
                    }
                }
            }
            Require(table.Empty);
        }
        if (width == 0 && height == 0 && identityExtent is { } extent) (width, height) = extent;
        if (width == 0 || height == 0 || (configuration is not null) != coded)
            throw new InvalidDataException("AVIF primary image properties are incomplete.");
        var metadata = new AvifImageMetadata
        {
            PixelAspectRatio = pixelAspectRatio,
            CleanAperture = aperture is { } crop ? ReadCrop(crop.In(file), width, height) : null,
            CounterClockwiseQuarterTurns = rotation ?? 0,
            MirrorAxis = mirror,
            IccProfile = profile,
            RestrictedIccProfile = restricted,
            ContentLightLevel = lightLevel,
            MasteringDisplay = masteringDisplay
        };
        var layers = operatingPoint is not null || selectedLayer is not null || layerSizes is not null
            ? new LayerProperties(operatingPoint, selectedLayer, layerSizes) : null;
        return (width, height, configuration, depths, color, metadata, auxType, layers);
    }

    internal static AvifCrop ReadCrop(ReadOnlySpan<byte> payload, int width, int height)
    {
        Require(payload.Length == 32);
        Span<uint> aperture = stackalloc uint[8];
        for (int i = 0; i < aperture.Length; i++)
            aperture[i] = BinaryPrimitives.ReadUInt32BigEndian(payload[(i * 4)..]);
        int cropWidth = ExactDimension(aperture[0], aperture[1], width);
        int cropHeight = ExactDimension(aperture[2], aperture[3], height);
        int left = ExactOrigin(unchecked((int)aperture[4]), aperture[5], width - cropWidth);
        int top = ExactOrigin(unchecked((int)aperture[6]), aperture[7], height - cropHeight);
        return new(left, top, cropWidth, cropHeight);
    }

    private static int ExactDimension(uint numerator, uint denominator, int limit)
    {
        Require(denominator != 0 && numerator != 0 && numerator % denominator == 0 && numerator / denominator <= limit);
        return (int)(numerator / denominator);
    }

    private static int ExactOrigin(int offset, uint denominator, int available)
    {
        long multiplier = 2L * denominator;
        long numerator = (long)available * denominator + 2L * offset;
        Require(multiplier != 0 && numerator >= 0 && numerator % multiplier == 0 && numerator / multiplier <= available);
        return (int)(numerator / multiplier);
    }

    private static ItemLocations ReadLocations(ReadOnlySpan<byte> file, Range locations)
    {
        var read = new Reader(file, locations);
        int version = read.FullBox(2), idBytes = version == 2 ? 4 : 2;
        int sizes = (int)read.Number(2);
        int offsetBytes = sizes >> 12, lengthBytes = (sizes >> 8) & 15, baseBytes = (sizes >> 4) & 15;
        int indexBytes = sizes & 15;
        Require(offsetBytes <= 8 && lengthBytes <= 8 && baseBytes <= 8 && indexBytes <= 8 && (version != 0 || indexBytes == 0));
        int items = read.Count(idBytes, MaximumItems);
        var entries = new Dictionary<ulong, ItemExtentEntry>(items);
        for (int i = 0; i < items; i++)
        {
            ulong id = read.Number(idBytes);
            int method = version > 0 ? (int)read.Number(2) : 0;
            ulong reference = read.Number(2);
            ulong baseOffset = read.Number(baseBytes);
            int count = read.Count(2, MaximumExtents);
            int bytes = count * (indexBytes + offsetBytes + lengthBytes);
            int start = read.Remaining.Start;
            read.Skip(bytes);
            Require(id != 0 && entries.TryAdd(id, new(method, reference, baseOffset, count, new(start, bytes))));
        }
        Require(read.Empty);
        return new(offsetBytes, lengthBytes, indexBytes, entries);
    }

    private static byte[] ReadExtents(ReadOnlySpan<byte> file, FileLayout layout, ulong id)
    {
        Require(layout.Locations.Entries.TryGetValue(id, out var item));
        Dictionary<ulong, (List<Range> Extents, int Total)>? cache = item.Method == 2 ? [] : null;
        Span<ulong> path = stackalloc ulong[MaximumExtentDepth];
        var (extents, total) = ResolveExtents(file, layout, id, path, 0, cache);
        var result = new byte[total];
        int position = 0;
        foreach (var extent in extents)
        {
            extent.In(file).CopyTo(result.AsSpan(position));
            position += extent.Length;
        }
        return result;
    }

    private static (List<Range> Extents, int Total) ResolveExtents(ReadOnlySpan<byte> file, FileLayout layout, ulong id,
        Span<ulong> path, int depth, Dictionary<ulong, (List<Range> Extents, int Total)>? cache)
    {
        Require(depth < path.Length && !path[..depth].Contains(id));
        if (cache is not null && cache.TryGetValue(id, out var resolved)) return resolved;
        path[depth] = id;
        var table = layout.Locations;
        Require(table.Entries.TryGetValue(id, out var item) &&
            item is { DataReference: 0, Method: >= 0 and <= 2, Count: > 0 } &&
            (item.Method != 1 || layout.Inline.HasValue));
        var reader = new Reader(file, item.Extents);
        var ranges = new List<Range>(item.Count);
        int total = 0;
        ulong[] targets = item.Method == 2 ? layout.Links.Where(link => link.Type == "iloc" && link.From == id)
            .Select(link => link.To).ToArray() : [];
        for (int i = 0; i < item.Count; i++)
        {
            ulong index = table.IndexBytes == 0 ? 1 : reader.Number(table.IndexBytes);
            ulong offset = reader.Number(table.OffsetBytes), length = reader.Number(table.LengthBytes);
            if (item.Method == 2)
            {
                Require(index > 0 && index <= (ulong)targets.Length);
                ulong source = targets[(int)index - 1];
                Require(layout.Catalog[source].Protection == 0);
                var (sourceRanges, sourceLength) = ResolveExtents(file, layout, source, path, depth + 1, cache);
                var (start, remaining) = Locate(offset, length, sourceLength);
                foreach (var range in sourceRanges)
                {
                    if (start >= range.Length) { start -= range.Length; continue; }
                    int count = Math.Min(remaining, range.Length - start);
                    Append(new(range.Start + start, count));
                    remaining -= count;
                    if (remaining == 0) break;
                    start = 0;
                }
                Require(remaining == 0);
            }
            else
            {
                var origin = item.Method == 1 ? layout.Inline!.Value : new(0, file.Length);
                var (start, count) = Locate(offset, length, origin.Length);
                var range = new Range(origin.Start + start, count);
                Require(item.Method == 1 || layout.Media.Exists(mdat => range.Start >= mdat.Start && range.End <= mdat.End));
                Append(range);
            }
        }
        cache?.Add(id, (ranges, total));
        return (ranges, total);

        (int Start, int Length) Locate(ulong offset, ulong length, int sourceLength)
        {
            ulong limit = (ulong)sourceLength;
            Require(item.BaseOffset <= limit && offset <= limit - item.BaseOffset);
            ulong first = item.BaseOffset + offset;
            if (length == 0)
            {
                Require(item.Count == 1 && first == 0);
                length = limit;
            }
            Require(length > 0 && length <= limit - first);
            return ((int)first, (int)length);
        }

        void Append(Range range)
        {
            Require(ranges.Count < MaximumExtents && range.Length <= MaximumFileBytes - total);
            ranges.Add(range);
            total += range.Length;
        }
    }

    private static Box Required(Box? box) => box ?? throw new InvalidDataException("Missing AVIF box.");

    private static void Set(ref Box? field, Box box)
    {
        Require(field is null);
        field = box;
    }

    internal ref struct Reader(ReadOnlySpan<byte> file, Range range)
    {
        private readonly ReadOnlySpan<byte> source = file;
        private readonly int end = range.End;
        private int position = range.Start;
        private int boxCount;
        internal readonly bool Empty => position == end;
        internal readonly Range Remaining => new(position, end - position);

        internal void Skip(int bytes)
        {
            Require(bytes >= 0 && bytes <= end - position);
            position += bytes;
        }

        internal ulong Number(int bytes)
        {
            Require(bytes is >= 0 and <= 8 && bytes <= end - position);
            ulong value = 0;
            for (int i = 0; i < bytes; i++) value = (value << 8) | source[position++];
            return value;
        }

        internal int Count(int bytes, int limit)
        {
            ulong value = Number(bytes);
            Require(value <= (ulong)limit);
            return (int)value;
        }

        internal int FullBox(int maxVersion)
        {
            int version = FullBox(maxVersion, out int flags);
            Require(flags == 0);
            return version;
        }

        internal int FullBox(int maxVersion, out int flags)
        {
            int version = (int)Number(1);
            Require(version <= maxVersion);
            flags = (int)Number(3);
            return version;
        }

        internal string Text(int bytes)
        {
            Require(bytes <= end - position);
            string value = Encoding.ASCII.GetString(source.Slice(position, bytes));
            position += bytes;
            return value;
        }

        internal readonly ReadOnlySpan<byte> Rest() => source[position..end];

        internal string ReadString()
        {
            int terminator = Rest().IndexOf((byte)0);
            Require(terminator >= 0);
            string value = Encoding.UTF8.GetString(source.Slice(position, terminator));
            position += terminator + 1;
            return value;
        }

        internal Box Box()
        {
            Require(++boxCount <= MaximumBoxes && end - position >= 8);
            int start = position;
            ulong size = BinaryPrimitives.ReadUInt32BigEndian(source[position..]);
            position += 4;
            string type = Text(4);
            if (size == 1) size = Number(8);
            if (size == 0) size = (ulong)(end - start);
            int header = position - start;
            Require(size >= (ulong)header && size <= (ulong)(end - start));
            var content = new Range(position, (int)size - header);
            position = content.End;
            return new(type, content);
        }
    }
}
