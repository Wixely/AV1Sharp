namespace AV1Sharp;

internal static class VideoAnchorImportance
{
    internal static double[] Measure(byte[][] pictures, byte[] anchor, int width, int height, int selected,
        int first, int last)
    {
        int columns = (width + 63) / 64;
        var importance = new double[columns * ((height + 63) / 64)];
        for (int i = Math.Max(first, selected - 3); i <= Math.Min(last, selected + 3); i++)
            if (i != selected)
                AddReferenceSupport(anchor, pictures[i], width, height, Math.Abs(i - selected), importance);
        return importance;
    }

    private static void AddReferenceSupport(byte[] anchor, byte[] picture, int width, int height,
        int distance, double[] importance)
    {
        int columns = (width + 63) / 64;
        for (int y = 0; y < height; y += 32)
            for (int x = 0; x < width; x += 32)
                OfferBlock(x, y);

        void OfferBlock(int left, int top)
        {
            int blockWidth = Math.Min(32, width - left), blockHeight = Math.Min(32, height - top);
            int bestError = int.MaxValue;
            int moveX = 0, moveY = 0;
            int radius = 4 * (distance + 1);
            int samples = ((blockWidth + 3) / 4) * ((blockHeight + 3) / 4);
            Search(0, 0, radius, 4);
            Search(moveX, moveY, 2, 1);
            int x = Math.Clamp(left + blockWidth / 2 + moveX, 0, width - 1);
            int y = Math.Clamp(top + blockHeight / 2 + moveY, 0, height - 1);
            double area = blockWidth * blockHeight / 1024d;
            double error = bestError / (double)samples;
            importance[y / 64 * columns + x / 64] += area / ((1 + error / 32) * distance);

            void Search(int centerX, int centerY, int extent, int step)
            {
                for (int dy = centerY - extent; dy <= centerY + extent; dy += step)
                    for (int dx = centerX - extent; dx <= centerX + extent; dx += step)
                    {
                        if (left + dx < 0 || top + dy < 0 || left + dx + blockWidth > width ||
                            top + dy + blockHeight > height) continue;
                        int error = 0;
                        int offset = dy * width + dx;
                        for (int row = 1; row < blockHeight; row += 4)
                            for (int col = 1; col < blockWidth; col += 4)
                            {
                                int index = (top + row) * width + left + col;
                                int difference = picture[index] - anchor[index + offset];
                                error += difference * difference;
                            }
                        if (error > bestError || error == bestError &&
                            Math.Abs(dx) + Math.Abs(dy) >= Math.Abs(moveX) + Math.Abs(moveY)) continue;
                        bestError = error;
                        moveX = dx;
                        moveY = dy;
                    }
            }
        }
    }
}
