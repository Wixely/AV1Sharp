namespace AV1Sharp;

internal sealed class IntraFrameReconstruction
{
    private readonly Av1IntraHeader header;
    private readonly int scale;
    private readonly int scaleY;
    private readonly int[][] planes;
    private readonly int[] strides;
    private readonly int[] heights;
    private readonly IntraBlock[,] blocks;
    private readonly Av1TransformSize[,]? transformSizes;
    private readonly byte[,]? cdefPresets;

    internal IntraFrameReconstruction(Av1IntraHeader header, bool subsampled, bool inter = false)
    {
        this.header = header;
        scale = subsampled ? 2 : 1;
        scaleY = header.SubsamplingY ? 2 : 1;
        int width = (header.Width + 7) & ~7, height = (header.Height + 7) & ~7;
        strides = [width, width / scale, width / scale];
        heights = [height, height / scaleY, height / scaleY];
        planes = header.Monochrome ? [new int[width * height]] :
            [new int[width * height], new int[width / scale * (height / scaleY)], new int[width / scale * (height / scaleY)]];
        blocks = new IntraBlock[height / 4, width / 4];
        if (inter) transformSizes = new Av1TransformSize[height / 4, width / 4];
        if (header.Cdef.Length != 0) cdefPresets = new byte[(height + 63) / 64, (width + 63) / 64];
    }

    internal void AddTile(int x, int y, int[][] tile, int[] tileStrides, int[] tileHeights, IntraBlock[,] tileBlocks,
        byte[,]? tilePresets, Av1TransformSize[,]? tileTransforms = null)
    {
        for (int plane = 0; plane < planes.Length; plane++)
        {
            int divisor = plane == 0 ? 1 : scale;
            int divisorY = plane == 0 ? 1 : scaleY;
            int offset = y / divisorY * strides[plane] + x / divisor;
            for (int row = 0; row < tileHeights[plane]; row++)
                tile[plane].AsSpan(row * tileStrides[plane], tileStrides[plane]).CopyTo(
                    planes[plane].AsSpan(offset + row * strides[plane], tileStrides[plane]));
        }
        for (int row = 0; row < tileBlocks.GetLength(0); row++)
            for (int col = 0; col < tileBlocks.GetLength(1); col++)
            {
                blocks[y / 4 + row, x / 4 + col] = tileBlocks[row, col];
                if (tileTransforms is not null) transformSizes![y / 4 + row, x / 4 + col] = tileTransforms[row, col];
            }
        if (tilePresets is not null)
            for (int row = 0; row < tilePresets.GetLength(0); row++)
                for (int col = 0; col < tilePresets.GetLength(1); col++)
                    cdefPresets![y / 64 + row, x / 64 + col] = tilePresets[row, col];
    }

    internal void Finish(Span<byte> picture)
    {
        var deblocked = LoopFilters.ApplyIntra(planes, strides, heights, header.Width, header.Height, scale == 2, blocks, header, cdefPresets, transformSizes);
        if (header.SuperResolutionDenominator != 8)
        {
            for (int plane = 0; plane < planes.Length; plane++)
            {
                int divisor = plane == 0 ? 1 : scale, divisorY = plane == 0 ? 1 : scaleY;
                int width = (header.Width + divisor - 1) / divisor, height = (header.Height + divisorY - 1) / divisorY;
                int upscaled = (header.UpscaledWidth + divisor - 1) / divisor;
                planes[plane] = Av1SuperResolution.Upscale(planes[plane], strides[plane], width, height, upscaled, header.BitDepth);
                if (deblocked is not null && deblocked[plane].Length != 0)
                    deblocked[plane] = Av1SuperResolution.Upscale(deblocked[plane], strides[plane], width, height, upscaled, header.BitDepth);
                strides[plane] = upscaled;
            }
            if (deblocked is not null) header.Restoration!.Apply(planes, strides, deblocked);
        }
        int sampleBytes = header.BitDepth > 8 ? 2 : 1;
        for (int plane = 0; plane < planes.Length; plane++)
        {
            int divisor = plane == 0 ? 1 : scale;
            int divisorY = plane == 0 ? 1 : scaleY;
            int width = (header.UpscaledWidth + divisor - 1) / divisor, height = (header.Height + divisorY - 1) / divisorY;
            for (int row = 0; row < height; row++)
                for (int col = 0; col < width; col++)
                {
                    int sample = planes[plane][row * strides[plane] + col], at = (row * width + col) * sampleBytes;
                    picture[at] = (byte)sample;
                    if (sampleBytes == 2) picture[at + 1] = (byte)(sample >> 8);
                }
            picture = picture[(width * height * sampleBytes)..];
        }
    }
}
