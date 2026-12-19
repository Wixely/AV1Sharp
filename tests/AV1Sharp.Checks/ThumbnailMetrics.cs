internal static class ThumbnailMetrics
{
    internal static void Report(byte[] original, byte[] decoded, int width, int height)
    {
        if (width < 8 || height < 8) throw new ArgumentException("Expected at least one 8 by 8 block.");
        double error = 0;
        for (int i = 0; i < original.Length; i++)
        {
            int diff = original[i] - decoded[i];
            error += diff * diff;
        }
        double psnr = 10 * Math.Log10(255d * 255 * original.Length / error);
        double[] a = Luma(original), b = Luma(decoded);
        int blocks = 0, pixels = 0;
        double ssim = 0, detailError = 0, sourceEnergy = 0, decodedEnergy = 0;
        for (int y = 0; y + 8 <= height; y += 8)
            for (int x = 0; x + 8 <= width; x += 8)
            {
                double sumA = 0, sumB = 0, aa = 0, bb = 0, ab = 0;
                for (int j = y; j < y + 8; j++)
                    for (int i = x; i < x + 8; i++)
                    {
                        int k = j * width + i;
                        sumA += a[k];
                        sumB += b[k];
                        aa += a[k] * a[k];
                        bb += b[k] * b[k];
                        ab += a[k] * b[k];
                    }
                double ma = sumA / 64, mb = sumB / 64;
                double va = aa / 64 - ma * ma, vb = bb / 64 - mb * mb, cov = ab / 64 - ma * mb;
                ssim += (2 * ma * mb + 6.5025) * (2 * cov + 58.5225)
                    / ((ma * ma + mb * mb + 6.5025) * (va + vb + 58.5225));
                blocks++;
                if (va is < 4 or > 625) continue;
                for (int j = Math.Max(1, y); j < Math.Min(height - 1, y + 8); j++)
                    for (int i = Math.Max(1, x); i < Math.Min(width - 1, x + 8); i++)
                    {
                        int k = j * width + i;
                        double da = Detail(a, k, width), db = Detail(b, k, width);
                        detailError += (da - db) * (da - db);
                        sourceEnergy += da * da;
                        decodedEnergy += db * db;
                        pixels++;
                    }
            }
        double ratio = sourceEnergy > 0 ? decodedEnergy / sourceEnergy : double.NaN;
        Console.WriteLine(FormattableString.Invariant(
            $"{psnr:F4},{ssim / blocks:F6},{pixels},{detailError / pixels:F4},{ratio:F5}"));
    }

    private static double Detail(double[] y, int i, int width) =>
        4 * y[i] - y[i - 1] - y[i + 1] - y[i - width] - y[i + width];

    private static double[] Luma(byte[] rgb)
    {
        var y = new double[rgb.Length / 3];
        for (int i = 0; i < y.Length; i++)
            y[i] = .299 * rgb[i * 3] + .587 * rgb[i * 3 + 1] + .114 * rgb[i * 3 + 2];
        return y;
    }
}
