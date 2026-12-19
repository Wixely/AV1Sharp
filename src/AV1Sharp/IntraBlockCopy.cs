using static AV1Sharp.AvifDecoder;

namespace AV1Sharp;

internal sealed partial class ResidualTile
{
    private void ReadBlockCopy(SymbolReader reader, int x, int y, int unitsX, int unitsY, bool skipped, int segment, VideoMotion motion,
        bool lossless)
    {
        int dx = motion.EighthX / 8, dy = motion.EighthY / 8;
        int left = x * 4, top = y * 4, blockWidth = unitsX * 4, blockHeight = unitsY * 4;
        int sourceX = left + dx, sourceY = top + dy;
        int scaleX = subsampled ? 2 : 1, scaleY = subsampledY ? 2 : 1;
        bool monochrome = intraHeader!.Monochrome;
        bool signalTransformType = intraHeader.SignalsTransformType(segment);
        bool hasChroma = !monochrome && (scaleX == 1 || unitsX > 1 || (x & 1) != 0) &&
            (scaleY == 1 || unitsY > 1 || (y & 1) != 0);
        Require(motion.EighthX % 8 == 0 && motion.EighthY % 8 == 0 && sourceX >= 0 && sourceY >= 0 &&
            sourceX + blockWidth <= strides[0] && sourceY + blockHeight <= heights[0]);
        var blocks = intraBlocks!;
        for (int row = sourceY / 4; row <= (sourceY + blockHeight - 1) / 4; row++)
            for (int col = sourceX / 4; col <= (sourceX + blockWidth - 1) / 4; col++)
                Require(blocks[row, col].Width != 0);

        var maximumLuma = new Av1TransformSize(Math.Min(64, blockWidth), Math.Min(64, blockHeight));
        if (!lossless)
            for (int row = top; row < Math.Min(top + blockHeight, heights[0]); row += maximumLuma.Height)
                for (int col = left; col < Math.Min(left + blockWidth, strides[0]); col += maximumLuma.Width)
                    ReadSizes(col / 4, row / 4, maximumLuma, 0);

        for (int chunkY = 0; chunkY < blockHeight; chunkY += 64)
            for (int chunkX = 0; chunkX < blockWidth; chunkX += 64)
                for (int plane = 0; plane < (hasChroma ? 3 : 1); plane++)
                {
                    int sx = plane == 0 ? 1 : scaleX, sy = plane == 0 ? 1 : scaleY;
                    int px = ((x & ~(sx - 1)) * 4 + chunkX) / sx, py = ((y & ~(sy - 1)) * 4 + chunkY) / sy;
                    int w = Math.Max(4, Math.Min(64, blockWidth - chunkX) / sx);
                    int h = Math.Max(4, Math.Min(64, blockHeight - chunkY) / sy);
                    int endX = Math.Min(strides[plane], px + w), endY = Math.Min(heights[plane], py + h);
                    int offsetX = sx == 2 ? dx >> 1 : dx, offsetY = sy == 2 ? dy >> 1 : dy;
                    int stepX = sx == 2 ? dx & 1 : 0, stepY = sy == 2 ? dy & 1 : 0;
                    int fromX = px + offsetX, fromY = py + offsetY;
                    int right = fromX + w + stepX, bottom = fromY + h + stepY;
                    Require(fromX >= 0 && fromY >= 0 && right <= strides[plane] && bottom <= heights[plane]);
                    if (plane != 0)
                        for (int row = fromY * sy / 4; row <= (bottom * sy - 1) / 4; row++)
                            for (int col = fromX * sx / 4; col <= (right * sx - 1) / 4; col++)
                                Require(blocks[row, col].Width != 0);
                    var tx = lossless ? new Av1TransformSize(4, 4) : plane == 0 ? maximumLuma :
                        new(Math.Min(32, w), Math.Min(32, h));
                    for (int row = py; row < endY; row += tx.Height)
                        for (int col = px; col < endX; col += tx.Width)
                            ReadTransform(col, row, tx);

                    void ReadTransform(int col, int row, Av1TransformSize size)
                    {
                        if (col >= endX || row >= endY) return;
                        if (!lossless && plane == 0 && blockCopySizes![row / 4, col / 4] != size)
                        {
                            var child = size.Split();
                            for (int j = row; j < row + size.Height; j += child.Height)
                                for (int i = col; i < col + size.Width; i += child.Width)
                                    ReadTransform(i, j, child);
                            return;
                        }
                        int? lumaType = lossless || plane == 0 ? null : blockCopyTypes![Math.Max(y, row * sy / 4), Math.Max(x, col * sx / 4)];
                        if (size.MaxLog >= 3 && lumaType is > 1) lumaType = 1;
                        int transform = ReadIntraTransform(reader, plane, col, row, size, 0, 0, 0, skipped, lossless,
                            predictorBounds: (px, py, Math.Max(4, blockWidth / sx), Math.Max(4, blockHeight / sy)),
                            copyFrom: (col + offsetX, row + offsetY, stepX, stepY), inheritedTransform: lumaType,
                            signalTransformType: signalTransformType);
                        if (!lossless && plane == 0)
                            for (int j = row / 4; j < Math.Min(row + size.Height, endY) / 4; j++)
                                for (int i = col / 4; i < Math.Min(col + size.Width, endX) / 4; i++)
                                    blockCopyTypes![j, i] = (byte)transform;
                    }
                }

        for (int row = y; row < Math.Min(y + unitsY, blocks.GetLength(0)); row++)
            for (int col = x; col < Math.Min(x + unitsX, blocks.GetLength(1)); col++)
            {
                var size = lossless ? new Av1TransformSize(4, 4) : blockCopySizes![row, col];
                if (lossless && blockCopySizes is not null) blockCopySizes[row, col] = size;
                blocks[row, col] = new((byte)unitsX, (byte)unitsY, 0, 0, (byte)segment, (byte)size.Width, (byte)size.Height, skipped);
            }

        void ReadSizes(int col, int row, Av1TransformSize size, int depth)
        {
            if (row >= blocks.GetLength(0) || col >= blocks.GetLength(1)) return;
            var sizes = blockCopySizes!;
            bool split = false;
            if (!skipped && intraHeader.SelectTransformSize && size.Area != 16 && depth < 2)
            {
                int above = row == 0 ? 64 : PreviousSize(col, row - 1, horizontal: true);
                int leftSize = col == 0 ? 64 : PreviousSize(col - 1, row, horizontal: false);
                int context = (4 - maximumLuma.MaxLog) * 6 + (size.MaxLog == maximumLuma.MaxLog ? 0 : 3) +
                    (above < size.Width ? 1 : 0) + (leftSize < size.Height ? 1 : 0);
                split = reader.Read(blockCopySplit![context]) != 0;
            }
            if (split)
            {
                var child = size.Split();
                for (int j = row; j < row + size.Height / 4; j += child.Height / 4)
                    for (int i = col; i < col + size.Width / 4; i += child.Width / 4)
                        ReadSizes(i, j, child, depth + 1);
            }
            else
                for (int j = row; j < Math.Min(row + size.Height / 4, blocks.GetLength(0)); j++)
                    for (int i = col; i < Math.Min(col + size.Width / 4, blocks.GetLength(1)); i++)
                        sizes[j, i] = size;
        }

        int PreviousSize(int col, int row, bool horizontal)
        {
            var previous = blocks[row, col];
            bool skippedCopy = previous.Skipped && blockCopyMotion!.At(col, row).References.First != 0;
            var size = blockCopySizes![row, col];
            return horizontal ? skippedCopy ? previous.Width * 4 : size.Width : skippedCopy ? previous.Height * 4 : size.Height;
        }
    }
}
