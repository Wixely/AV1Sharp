using System.Globalization;

internal static class VideoQualityMetrics
{
    internal static void Report(string originalPath, string decodedPath, string size, int? motionMinimumDelta = null)
    {
        string[] dimensions = size.Split('x');
        if (dimensions.Length != 2) throw new ArgumentException("Expected WIDTHxHEIGHT.", nameof(size));
        int width = int.Parse(dimensions[0], CultureInfo.InvariantCulture);
        int height = int.Parse(dimensions[1], CultureInfo.InvariantCulture);
        if (width is < 2 or > 1920 || height is < 2 or > 1080 || ((width | height) & 1) != 0)
            throw new ArgumentException("Expected even I420 dimensions up to 1920x1080.", nameof(size));
        if (motionMinimumDelta is < 1 or > 255)
            throw new ArgumentOutOfRangeException(nameof(motionMinimumDelta));
        int luma = width * height;
        byte[] source = new byte[luma * 3 / 2], decoded = new byte[source.Length];
        short[] previousError = new short[luma];
        byte[]? previousSource = motionMinimumDelta.HasValue ? new byte[luma] : null;
        using var original = File.OpenRead(originalPath);
        using var reconstruction = File.OpenRead(decodedPath);
        if (original.Length == 0 || original.Length % source.Length != 0 || original.Length != reconstruction.Length)
            throw new InvalidDataException("Inputs must contain the same number of complete I420 frames.");
        const string header = "Frame,Gradient_RMSE,Temporal_Error_RMSE";
        Console.WriteLine(previousSource is null ? header : header + ",Motion_Temporal_Error_RMSE,Motion_Pixels");
        long edges = (long)height * (width - 1) + (long)width * (height - 1);
        for (long frame = 0; original.Position != original.Length; frame++)
        {
            original.ReadExactly(source);
            reconstruction.ReadExactly(decoded);
            long spatialError = 0, temporalError = 0, motionTemporalError = 0;
            int motionPixels = 0;
            for (int y = 0, i = 0; y < height; y++)
                for (int x = 0; x < width; x++, i++)
                {
                    int error = decoded[i] - source[i];
                    if (x != 0)
                    {
                        int dx = error - (decoded[i - 1] - source[i - 1]);
                        spatialError += dx * dx;
                    }
                    if (y != 0)
                    {
                        int dy = error - (decoded[i - width] - source[i - width]);
                        spatialError += dy * dy;
                    }
                    int dt = error - previousError[i];
                    temporalError += dt * dt;
                    if (previousSource is not null && frame != 0 &&
                        Math.Abs(source[i] - previousSource[i]) >= motionMinimumDelta.GetValueOrDefault())
                    {
                        motionTemporalError += dt * dt;
                        motionPixels++;
                    }
                    previousError[i] = (short)error;
                }
            double gradient = Math.Sqrt((double)spatialError / edges);
            string temporal = frame == 0 ? "" : Math.Sqrt((double)temporalError / luma).ToString("F6", CultureInfo.InvariantCulture);
            string row = FormattableString.Invariant($"{frame},{gradient:F6},{temporal}");
            if (previousSource is not null)
            {
                string motion = motionPixels == 0 ? "" :
                    Math.Sqrt((double)motionTemporalError / motionPixels).ToString("F6", CultureInfo.InvariantCulture);
                row += FormattableString.Invariant($",{motion},{motionPixels}");
                source.AsSpan(0, luma).CopyTo(previousSource);
            }
            Console.WriteLine(row);
        }
    }
}
