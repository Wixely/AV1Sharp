using System.Numerics;

namespace AV1Sharp;

internal sealed partial class ResidualTile
{
    internal double[]? AnchorImportance { get; init; }

    private void PrepareVideoQuantizer(int shift)
    {
        videoDeltaQuantizer = new(ProbabilityTables.DeltaQuantizer);
        videoQuantizerShift = shift;
        previousVideoQuantizer = baseQuantizer;
    }

    private void SetVideoQuantizer(int value)
    {
        quantizer = value;
        chromaQuantizer = Math.Clamp(value + chromaQuantizerDelta, 0, 255);
    }

    private void TransferVideoQuantizer(SymbolReader? reader, int units, bool skipped)
    {
        if (!videoQuantizerPending) return;
        videoQuantizerPending = false;
        if (units == 8 && skipped)
        {
            SetVideoQuantizer(previousVideoQuantizer);
            return;
        }
        var cdf = videoDeltaQuantizer!;
        if (reader is not null)
            SetVideoQuantizer(Math.Clamp(previousVideoQuantizer + (ReadSignedDelta(reader, cdf) << videoQuantizerShift), 1, 255));
        else
        {
            int delta = (quantizer - previousVideoQuantizer) >> videoQuantizerShift;
            int magnitude = Math.Abs(delta);
            writer.Write(Math.Min(magnitude, 3), cdf);
            if (magnitude >= 3)
            {
                int bits = BitOperations.Log2((uint)(magnitude - 1));
                writer.Literal((uint)(bits - 1), 3);
                writer.Literal((uint)(magnitude - (1 << bits) - 1), bits);
            }
            if (magnitude != 0) writer.Literal(delta < 0 ? 1u : 0u, 1);
        }
        previousVideoQuantizer = quantizer;
    }

    private int[] VideoQuantizers(ReadOnlySpan<byte> pixels)
    {
        int columns = (width + 63) / 64;
        int[] activity = new int[columns * ((height + 63) / 64)];
        if (AnchorImportance is { } importance)
        {
            double meanImportance = importance.Average();
            return QuantizerOffsets(activity, importance, meanImportance, Math.Max(.25, meanImportance));
        }
        for (int top = 0; top < height; top += 64)
            for (int left = 0; left < width; left += 64)
            {
                int energy = 0, count = 0;
                int bottom = Math.Min(top + 64, height - 1), right = Math.Min(left + 64, width - 1);
                for (int y = top + 1; y < bottom; y += 4)
                    for (int x = left + 1; x < right; x += 4)
                    {
                        int position = y * width + x;
                        energy += Math.Abs(4 * pixels[position] - pixels[position - 1] - pixels[position + 1] -
                            pixels[position - width] - pixels[position + width]);
                        count++;
                    }
                activity[top / 64 * columns + left / 64] = energy / count;
            }
        double mean = activity.Average();
        return QuantizerOffsets(activity, null, mean, Math.Max(16, mean));
    }

    private int[] QuantizerOffsets(int[] quantizers, double[]? importance, double mean, double denominator)
    {
        int step = 1 << videoQuantizerShift;
        double scale = InterAdaptiveQuantization / (step * denominator);
        int maximumDelta = InterAdaptiveQuantization / step;
        int minimum = Math.Max((1 - baseQuantizer) / step, -maximumDelta);
        int maximum = Math.Min((255 - baseQuantizer) / step, maximumDelta);
        for (int i = 0; i < quantizers.Length; i++)
        {
            double value = importance?[i] ?? quantizers[i];
            int delta = Math.Clamp((int)Math.Round((mean - value) * scale), minimum, maximum);
            quantizers[i] = baseQuantizer + delta * step;
        }
        return quantizers;
    }
}
