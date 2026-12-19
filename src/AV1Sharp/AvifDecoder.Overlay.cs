namespace AV1Sharp;

public static partial class AvifDecoder
{
    private static Picture DecodeOverlay(AvifItemReader.DisplayItem item, AvifItemReader.Overlay overlay)
    {
        int width = item.Width, height = item.Height, area = width * height;
        var first = ForOverlay(DecodePicture(overlay.Layers[0].Source));
        var color = first.Color;
        Require(item.OutputBitDepth == 0 || item.OutputBitDepth == color.BitDepth);
        var transfer = AvifTransferFunction.Create(color.Transfer);
        var srgb = new AvifTransferFunction(13);
        Span<float> background = [srgb.Linear(overlay.Background.Red / 65535d),
            srgb.Linear(overlay.Background.Green / 65535d), srgb.Linear(overlay.Background.Blue / 65535d)];
        AvifColorPrimaries.ConvertLinear(background, 1, color.Primaries);
        float opacity = overlay.Background.Alpha / 65535f;
        float white = transfer.Scale == AvifLinearRgbScale.CandelasPerSquareMetre ? 203 : 1;
        var canvas = new float[area * 4];
        for (int i = 0; i < canvas.Length; i += 4)
        {
            canvas[i] = background[0] * opacity * white;
            canvas[i + 1] = background[1] * opacity * white;
            canvas[i + 2] = background[2] * opacity * white;
            canvas[i + 3] = opacity;
        }
        for (int i = 0; i < overlay.Layers.Length; i++)
        {
            var layer = overlay.Layers[i];
            var picture = i == 0 ? first : ForOverlay(DecodePicture(layer.Source));
            Require(picture.Color.BitDepth == color.BitDepth && picture.Color.Primaries == color.Primaries &&
                picture.Color.Transfer == color.Transfer);
            var input = LinearRgb(picture, transfer);
            int left = Math.Max(0, layer.X), top = Math.Max(0, layer.Y);
            int right = (int)Math.Min(width, (long)layer.X + input.Width), bottom = (int)Math.Min(height, (long)layer.Y + input.Height);
            for (int y = top; y < bottom; y++)
                for (int x = left; x < right; x++)
                {
                    int source = (y - layer.Y) * input.Width + x - layer.X, destination = 4 * (y * width + x);
                    float alpha = input.Alpha is null ? 1 : input.Alpha[source];
                    float remaining = 1 - alpha;
                    canvas[destination] = input.Pixels[3 * source] * alpha + canvas[destination] * remaining;
                    canvas[destination + 1] = input.Pixels[3 * source + 1] * alpha + canvas[destination + 1] * remaining;
                    canvas[destination + 2] = input.Pixels[3 * source + 2] * alpha + canvas[destination + 2] * remaining;
                    canvas[destination + 3] = alpha + canvas[destination + 3] * remaining;
                }
        }
        int sampleBytes = color.BitDepth > 8 ? 2 : 1, maximum = (1 << color.BitDepth) - 1;
        var samples = new byte[area * sampleBytes * 3];
        var alphaSamples = new byte[area * sampleBytes];
        bool opaque = true;
        for (int i = 0; i < area; i++)
        {
            int source = 4 * i;
            float alpha = canvas[source + 3];
            double red = alpha > 0 ? canvas[source] / alpha : 0;
            double green = alpha > 0 ? canvas[source + 1] / alpha : 0;
            double blue = alpha > 0 ? canvas[source + 2] / alpha : 0;
            Set(samples, i, transfer.Encoded(green));
            Set(samples, area + i, transfer.Encoded(blue));
            Set(samples, area * 2 + i, transfer.Encoded(red));
            Set(alphaSamples, i, alpha);
            opaque &= alpha == 1;
        }
        return new(width, height, samples, color with
        {
            Monochrome = false, Matrix = 0, FullRange = true, SubsamplingX = false, SubsamplingY = false, ChromaSamplePosition = 0
        }, item.Metadata, opaque ? null : alphaSamples, false);

        void Set(byte[] plane, int index, double value)
        {
            int sample = (int)Math.Round(Math.Clamp(value, 0, 1) * maximum);
            plane[index * sampleBytes] = (byte)sample;
            if (sampleBytes == 2) plane[index * 2 + 1] = (byte)(sample >> 8);
        }

        static Picture ForOverlay(Picture picture)
        {
            var color = picture.Color;
            return picture with { Color = color with
            {
                Primaries = color.Primaries == 2 ? 1 : color.Primaries,
                Transfer = color.Transfer == 2 ? 13 : color.Transfer,
                Matrix = color.Matrix == 2 ? 6 : color.Matrix
            } };
        }
    }
}
