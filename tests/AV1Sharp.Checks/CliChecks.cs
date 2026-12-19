using System.Diagnostics;
using System.IO.Compression;
using AV1Sharp;
using static System.Buffers.Binary.BinaryPrimitives;

internal static class CliChecks
{
    internal static void Run(string executable, string? ffmpeg)
    {
        string cli = Path.GetFullPath(executable);
        using var temp = new TemporaryDirectory();
        string PathOf(string name) => Path.Combine(temp.Directory.FullName, name);
        byte[] Read(string name) => File.ReadAllBytes(PathOf(name));
        void Write(string name, byte[] bytes) => File.WriteAllBytes(PathOf(name), bytes);
        string Command(int expected, params string[] args) => Invoke(cli, expected, args);
        string Invoke(string program, int expected, params string[] args)
        {
            var start = new ProcessStartInfo(program)
            {
                WorkingDirectory = temp.Directory.FullName, CreateNoWindow = true,
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
            };
            foreach (string arg in args) start.ArgumentList.Add(arg);
            using var process = Process.Start(start)!;
            var errors = process.StandardError.ReadToEndAsync();
            string output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode != expected)
                throw new InvalidDataException($"{string.Join(' ', args)} returned {process.ExitCode}. {errors.GetAwaiter().GetResult()}");
            return output;
        }

        byte[] raw = new byte[3 * 384];
        for (int i = 0; i < 3; i++)
        {
            raw.AsSpan(i * 384, 256).Fill((byte)(16 + i * 108));
            raw.AsSpan(i * 384 + 256, 128).Fill(128);
        }
        Write("input.yuv", raw);
        Command(0, "encode", "input.yuv", "movie.ivf", "--size", "16x16", "--frames", "3", "--fps", "5");
        byte[] ivf = Read("movie.ivf");
        Equal(ivf, Av1Ivf.Encode(raw, new(16, 16, 5, 3)));
        Command(0, "encode", "input.yuv", "all.ivf", "--size", "16x16", "--frames", "all", "--fps", "5");
        Equal(ivf, Read("all.ivf"));
        Write("truncated.ivf", ivf[..^1]);
        Command(3, "decode", "truncated.ivf", "partial.yuv");
        if (File.Exists(PathOf("partial.yuv"))) throw new InvalidDataException("A failed decode left partial output.");
        byte[] unknown = (byte[])ivf.Clone();
        WriteUInt32LittleEndian(unknown.AsSpan(24), 0);
        WriteUInt32LittleEndian(unknown.AsSpan(16), 30000);
        WriteUInt32LittleEndian(unknown.AsSpan(20), 1001);
        using (var variable = Av1Media.Open(unknown))
        {
            using var iterator = variable.DecodeFrames().GetEnumerator();
            if (!iterator.MoveNext() || variable.FrameCount != 3 || variable.DurationSeconds != 0.1001m ||
                !iterator.MoveNext() || iterator.Current.TimeSeconds != 1001m / 30000)
                throw new InvalidDataException("Scanning rational IVF timing interrupted decoding.");
        }
        using var media = Av1Media.Open(ivf);
        var frames = media.DecodeFrames().ToArray();
        if (frames.Length != 3 || media.DurationSeconds != 0.6m || frames[1].TimeSeconds != 0.2m ||
            !Command(0, "--info", "movie.ivf").Contains("frames: 3", StringComparison.Ordinal))
            throw new InvalidDataException("IVF timing or frame count changed.");
        Command(0, "encode", "input.yuv", "one.ivf", "--size", "16x16");
        using (var single = Av1Media.Open(PathOf("one.ivf")))
            if (single.FrameCount != 1) throw new InvalidDataException("Expected one frame by default.");
        Command(0, "decode", "movie.ivf", "decoded.yuv");
        Command(0, "movie.ivf", "first.yuv");
        Equal(Read("first.yuv"), Read("decoded.yuv")[..384]);
        Command(0, "movie.ivf", "batch", "--frames", "0,1-2,2");
        Command(0, "movie.ivf", "second.png", "--at", "0:00.2");
        Equal(Read("second.png"), Read("batch/frame_00001.png"));
        Command(0, "movie.ivf", "last.png", "--at-pct", "1");
        Equal(Read("last.png"), Read("batch/frame_00002.png"));
        CheckPng(Read("batch/frame_00000.png"), frames[0].ToRgba());
        CheckPng(Read("last.png"), frames[2].ToRgba());
        if (frames[0].ToRgba().Pixels[0] > 4 || frames[2].ToRgba().Pixels[0] < 245)
            throw new InvalidDataException("Limited-range luma conversion failed.");
        Command(3, "movie.ivf", "first.yuv");
        Equal(Read("first.yuv"), frames[0].Image.Samples);
        Command(4, "movie.ivf", "invalid", "--frames", "2-1");
        Command(3, "encode", "input.yuv", "short.ivf", "--size", "16x16", "--frames", "4");
        Command(1, "--unknown", "bad.png");
        if (Directory.Exists(PathOf("invalid")) || File.Exists(PathOf("short.ivf")) || File.Exists(PathOf("bad.png")))
            throw new InvalidDataException("Invalid arguments created output.");

        var black = new DecodedAvifPlanes(16, 16, 8, true, true, 0, 1, 1, 1, true, raw[..384])
            { Alpha = new byte[256] };
        var white = black with { Samples = raw[768..], Alpha = Enumerable.Repeat((byte)255, 256).ToArray() };
        byte[] still = AvifEncoder.EncodeRgba(Enumerable.Repeat((byte)128, 16 * 16 * 4).ToArray(), 16, 16);
        Write("still.avif", still);
        Command(0, "still.avif", "still.png");
        CheckPng(Read("still.png"), AvifDecoder.DecodeRgba(still));
        byte[] animation = AvifEncoder.EncodeLosslessSequence(new(10, 0,
            [new(black, 0, 8, true), new(white, 8, 2, true)]));
        Write("movie.avif", animation);
        Command(0, "movie.avif", "early.png", "--at-pct", "0.7");
        Command(0, "movie.avif", "late.png", "--at", "0.8");
        using var sequence = Av1Media.Open(animation);
        var pictures = sequence.DecodeFrames().Select(f => f.ToRgba()).ToArray();
        if (pictures[0].Pixels[3] != 0 || pictures[1].Pixels[3] != 255 || pictures[1].Pixels[0] != 232)
            throw new InvalidDataException("Full-range colour or alpha changed.");
        CheckPng(Read("early.png"), pictures[0]);
        CheckPng(Read("late.png"), pictures[1]);

        if (ffmpeg != null)
        {
            foreach (string ext in new[] { "mp4", "webm" })
            {
                Invoke(ffmpeg, 0, "-v", "error", "-i", "movie.ivf", "-c:v", "copy", "movie." + ext);
                Command(0, "decode", "movie." + ext, ext + ".yuv");
                Equal(Read(ext + ".yuv"), Read("decoded.yuv"));
                Command(0, "movie." + ext, ext + ".png", "--at-pct", "0.5");
                Equal(Read(ext + ".png"), Read("second.png"));
            }
            Invoke(ffmpeg, 0, "-v", "error", "-xerror", "-i", "late.png", "-f", "rawvideo", "-pix_fmt", "rgba", "late.rgba");
            Equal(Read("late.rgba"), pictures[1].Pixels);
        }
        Console.WriteLine("CLI and in-memory media checks passed.");
    }

    private static void Equal(byte[] actual, byte[] expected)
    {
        if (!actual.AsSpan().SequenceEqual(expected)) throw new InvalidDataException("Unexpected media bytes.");
    }

    private static void CheckPng(byte[] bytes, DecodedRgbaImage expected)
    {
        if (ReadInt32BigEndian(bytes.AsSpan(16)) != expected.Width || ReadInt32BigEndian(bytes.AsSpan(20)) != expected.Height)
            throw new InvalidDataException("PNG dimensions changed.");
        using var input = new MemoryStream(bytes, 41, ReadInt32BigEndian(bytes.AsSpan(33)));
        using var zlib = new ZLibStream(input, CompressionMode.Decompress);
        byte[] row = new byte[expected.Width * 4];
        for (int i = 0; i < expected.Height; i++)
        {
            if (zlib.ReadByte() != 0) throw new InvalidDataException("Expected unfiltered PNG rows.");
            zlib.ReadExactly(row);
            Equal(row, expected.Pixels.AsSpan(i * row.Length, row.Length).ToArray());
        }
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        internal DirectoryInfo Directory { get; } = System.IO.Directory.CreateTempSubdirectory("AV1Sharp-");
        public void Dispose() => Directory.Delete(recursive: true);
    }
}
