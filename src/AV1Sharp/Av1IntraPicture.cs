using static AV1Sharp.AvifDecoder;

namespace AV1Sharp;

internal static class Av1IntraPicture
{
    internal static int PlaneLength(int width, int height, int scale) =>
        PlaneLength(width, height, scale, scale);

    internal static int PlaneLength(int width, int height, int scaleX, int scaleY) =>
        ((width + scaleX - 1) / scaleX) * ((height + scaleY - 1) / scaleY);

    internal static int SampleCount(int width, int height, int scale, bool monochrome, int? scaleY = null) =>
        width * height + (monochrome ? 0 : 2 * PlaneLength(width, height, scale, scaleY ?? scale));

    internal static void Decode(ReadOnlySpan<byte> payload, Av1IntraHeader header, bool subsampled, Span<byte> picture,
        VideoDecodeBuffers? buffers = null, Av1FrameCdfs? saveCdfs = null, byte[,]? savedSegments = null)
    {
        int next = 0;
        var frame = FilteredFrame(header, subsampled);
        DecodeGroup(payload, header, subsampled, picture, ref next, buffers, frame, saveCdfs, savedSegments);
        Require(next == header.Tiles.Count);
        frame?.Finish(picture);
    }

    internal static void DecodeGroups(ReadOnlySpan<byte> units, Av1IntraHeader header, bool subsampled, Span<byte> picture,
        VideoDecodeBuffers? buffers = null, Av1FrameCdfs? saveCdfs = null, int temporalId = 0, int spatialId = 0,
        byte[,]? savedSegments = null, ReadOnlySpan<byte> frameHeader = default)
    {
        DecodeGroups(ref units, header, subsampled, picture, buffers, saveCdfs, temporalId, spatialId, savedSegments, frameHeader);
        while (!units.IsEmpty)
        {
            var trailing = Av1Obu.Read(ref units);
            Require(Av1Obu.IsAncillary(trailing.Type));
        }
    }

    internal static void DecodeGroups(ref ReadOnlySpan<byte> units, Av1IntraHeader header, bool subsampled, scoped Span<byte> picture,
        VideoDecodeBuffers? buffers, Av1FrameCdfs? saveCdfs, int temporalId, int spatialId, byte[,]? savedSegments = null,
        scoped ReadOnlySpan<byte> frameHeader = default)
    {
        int next = 0;
        var frame = FilteredFrame(header, subsampled);
        while (next < header.Tiles.Count)
        {
            var obu = Av1Obu.ReadTileGroup(ref units, temporalId, spatialId, frameHeader);
            DecodeGroup(obu.Payload, header, subsampled, picture, ref next, buffers, frame, saveCdfs, savedSegments);
        }
        frame?.Finish(picture);
    }

    private static IntraFrameReconstruction? FilteredFrame(Av1IntraHeader header, bool subsampled) =>
        header.SuperResolutionDenominator != 8 ||
        header.Tiles.Count > 1 && (header.Deblocking.Enabled || header.Cdef.Any(strength => strength.Enabled) || header.Restoration is not null)
            ? new(header, subsampled) : null;

    private static void DecodeGroup(ReadOnlySpan<byte> payload, Av1IntraHeader header, bool subsampled, Span<byte> picture,
        ref int next, VideoDecodeBuffers? buffers, IntraFrameReconstruction? frame, Av1FrameCdfs? saveCdfs, byte[,]? savedSegments)
    {
        var tiles = header.Tiles;
        if (tiles.Count == 1)
        {
            var codec = new ResidualTile(null, header.Width, header.Height, header.DecoderOptions(subsampled),
                decodeVideo: true, videoBuffers: buffers, chromaSubsamplingY: header.SubsamplingY);
            codec.DecodeVideoIntra(payload, picture, 0, 0, header, frame, saveCdfs: saveCdfs, savedSegments: savedSegments);
            next++;
            return;
        }

        var group = new Av1TileGroup(payload, tiles, next);
        int scale = subsampled ? 2 : 1;
        int scaleY = header.SubsamplingY ? 2 : 1;
        while (group.MoveNext(out int i, out var data))
        {
            var (x, y, width, height) = tiles.Bounds(i);
            var codec = new ResidualTile(null, width, height, header.DecoderOptions(subsampled), decodeVideo: true,
                chromaSubsamplingY: header.SubsamplingY);
            var tileCdfs = i == tiles.ContextUpdateTile ? saveCdfs : null;
            if (frame is not null) codec.DecodeVideoIntra(data, [], 0, 0, header, frame, x, y, tileCdfs, savedSegments);
            else
            {
                var tile = new byte[SampleCount(width, height, scale, header.Monochrome, scaleY) * (header.BitDepth > 8 ? 2 : 1)];
                codec.DecodeVideoIntra(data, tile, 0, 0, header, tileX: x, tileY: y, saveCdfs: tileCdfs, savedSegments: savedSegments);
                CopyTile(tile, picture, header, x, y, width, height, scale);
            }
            next++;
        }
    }

    private static void CopyTile(ReadOnlySpan<byte> tile, Span<byte> image, Av1IntraHeader header, int x, int y,
        int tileWidth, int tileHeight, int chromaScale)
    {
        int width = header.Width, height = header.Height;
        int planes = header.Monochrome ? 1 : 3;
        int sampleBytes = header.BitDepth > 8 ? 2 : 1;
        for (int plane = 0; plane < planes; plane++)
        {
            int scale = plane == 0 ? 1 : chromaScale;
            int scaleY = plane == 0 || !header.SubsamplingY ? 1 : 2;
            int stride = (width + scale - 1) / scale * sampleBytes;
            int tileStride = (tileWidth + scale - 1) / scale * sampleBytes;
            int rows = (tileHeight + scaleY - 1) / scaleY;
            int offset = y / scaleY * stride + x / scale * sampleBytes;
            for (int row = 0; row < rows; row++)
                tile.Slice(row * tileStride, tileStride).CopyTo(image.Slice(offset + row * stride, tileStride));
            tile = tile[(rows * tileStride)..];
            image = image[(PlaneLength(width, height, scale, scaleY) * sampleBytes)..];
        }
    }
}
