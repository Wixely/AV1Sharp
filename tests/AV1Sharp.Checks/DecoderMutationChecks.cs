using System.Diagnostics;
using AV1Sharp;

internal static class DecoderMutationChecks
{
    internal static void Run(string[] paths)
    {
        const int trials = 512, maximumSeedBytes = 256 * 1024;
        var watch = Stopwatch.StartNew();
        foreach (string path in paths)
        {
            long length = new FileInfo(path).Length;
            if (length is < 12 or > maximumSeedBytes) throw new InvalidDataException("A mutation seed must contain a header and fit in 256 KiB.");
            byte[] seed = File.ReadAllBytes(path);
            byte[] buffer = new byte[seed.Length];
            var random = new Random(2178);
            bool video = Path.GetExtension(path).Equals(".ivf", StringComparison.OrdinalIgnoreCase);
            bool sequence = !video && seed.AsSpan(8, 4).SequenceEqual("avis"u8);
            bool groups = !video && !sequence && AvifDecoder.ReadItemDirectory(seed).Groups.Count > 0;
            Decode(seed, seed.Length);
            int decoded = 0, rejected = 0;
            long maximumAllocation = 0;
            for (int trial = 0; trial < trials; trial++)
            {
                if (watch.Elapsed > TimeSpan.FromMinutes(2)) throw new TimeoutException("Decoder mutation checks exceeded two minutes.");
                seed.CopyTo(buffer, 0);
                int mutatedLength = buffer.Length;
                if (trial % 8 == 0) mutatedLength = random.Next(buffer.Length);
                else
                {
                    int mutations = 1 + trial % 4;
                    for (int j = 0; j < mutations; j++)
                        buffer[random.Next(buffer.Length)] ^= (byte)(1 << random.Next(8));
                }

                long allocated = GC.GetAllocatedBytesForCurrentThread();
                try
                {
                    Decode(buffer, mutatedLength);
                    decoded++;
                }
                catch (Exception exception) when (exception is InvalidDataException or EndOfStreamException)
                {
                    rejected++;
                }
                maximumAllocation = Math.Max(maximumAllocation, GC.GetAllocatedBytesForCurrentThread() - allocated);
            }
            if (maximumAllocation > 128L * 1024 * 1024)
                throw new InvalidDataException("A decoder mutation allocated more than 128 MiB.");
            Console.WriteLine(FormattableString.Invariant(
                $"{Path.GetFileName(path)}: {decoded} decoded, {rejected} rejected, {maximumAllocation} maximum bytes allocated."));

            void Decode(byte[] data, int bytes)
            {
                if (video)
                {
                    using var stream = new MemoryStream(data, 0, bytes, writable: false);
                    foreach (var _ in Av1Ivf.DecodeScalableTimedFrames(stream)) { }
                }
                else if (sequence) AvifDecoder.DecodeSequence(data.AsSpan(0, bytes));
                else
                {
                    if (groups) AvifDecoder.ReadItemDirectory(data.AsSpan(0, bytes));
                    AvifDecoder.DecodeNative(data.AsSpan(0, bytes));
                }
            }
        }
    }
}
