using System.Globalization;
using static System.Globalization.CultureInfo;

namespace AV1Sharp.Cli;

public static class Commands
{
    private const string Usage = """
        av1sharp --info <input>
        av1sharp encode <input.yuv> <output.ivf> --size WxH [--frames N|all] [--fps N] [--qp Q] [--keyint N]
        av1sharp decode <input> <all.yuv>
        av1sharp <input> <poster.png|frame.yuv> [--at seconds|mm:ss | --at-pct 0..1]
        av1sharp <input> <directory> --frames all|5,10-15,20
        Input formats include IVF, MP4, WebM and AVIF. Encoding defaults to one I420 frame at 30 fps and Q60.
        """;

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);
        try
        {
            switch (args)
            {
                case ["--help" or "-h"]: stdout.WriteLine(Usage); break;
                case ["--info", var input]:
                    using (var media = Av1Media.Open(input)) Info(media, stdout);
                    break;
                case ["encode", var raw, var ivf, .. var options]:
                    Encode(raw, ivf, options);
                    break;
                case ["decode", var source, var output]:
                    RequireExtension(output, ".yuv");
                    using (var media = Av1Media.Open(source))
                        WriteOutput(output, destination =>
                        {
                            foreach (var frame in media.DecodeFrames()) destination.Write(frame.Image.Samples);
                        });
                    break;
                case [var path, var target, .. var selection] when !path.StartsWith('-') && path is not ("encode" or "decode"):
                    Extract(path, target, selection);
                    break;
                default: stderr.WriteLine(Usage); return 1;
            }
            return 0;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
            or NotSupportedException or ArgumentException or OverflowException or FormatException or InvalidOperationException)
        {
            stderr.WriteLine(Environment.GetEnvironmentVariable("AV1_VERBOSE") == "1" ? ex.ToString() : ex.Message);
            return ex switch
            {
                FileNotFoundException or DirectoryNotFoundException => 2,
                ArgumentException or FormatException or OverflowException => 4,
                _ => 3
            };
        }
    }

    private static void Info(Av1Media media, TextWriter output)
    {
        var first = media.DecodeFirstFrame();
        var image = first.Image;
        int count = media.FrameCount;
        decimal duration = media.DurationSeconds;
        string rate = duration > 0 ? FormattableString.Invariant($" ({count / duration:0.##} fps average)") : "";
        output.WriteLine($"AV1 {media.Format}");
        output.WriteLine(FormattableString.Invariant($"resolution: {image.Width}x{image.Height}"));
        output.WriteLine(FormattableString.Invariant($"frames: {count}{rate}"));
        output.WriteLine(FormattableString.Invariant($"duration: {duration:0.######} s"));
        if (first.Profile is int profile)
            output.WriteLine("profile: " + (profile switch { 0 => "Main", 1 => "High", _ => "Professional" }));
        output.WriteLine(FormattableString.Invariant($"bit depth: {image.BitDepth}"));
        if (media.TimeBase is { } time)
            output.WriteLine(FormattableString.Invariant($"time base: {time.Numerator}/{time.Denominator} s"));
    }

    private static void WriteOutput(string path, Action<Stream> write)
    {
        if (File.Exists(path)) throw new IOException($"Output already exists: {path}");
        string temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, Path.GetRandomFileName());
        var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write);
        try
        {
            using (file) write(file);
            File.Move(temporary, path);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    private static void RequireExtension(string path, string extension)
    {
        if (!path.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Expected a {extension} output path.");
    }

    private static int Number(string value) => int.Parse(value, NumberStyles.None, InvariantCulture);

    private static void Encode(string raw, string ivf, string[] options)
    {
        RequireExtension(ivf, ".ivf");
        int width = 0, height = 0, fps = 30, qp = 60, key = 30;
        int? frames = 1;
        HashSet<string> seen = [];
        for (int i = 0; i < options.Length; i += 2)
        {
            if (i + 1 == options.Length || !seen.Add(options[i])) throw new ArgumentException(Usage);
            string value = options[i + 1];
            switch (options[i])
            {
                case "--size" when value.Split('x', 'X') is [var w, var h]: width = Number(w); height = Number(h); break;
                case "--frames": frames = value == "all" ? null : Number(value); break;
                case "--fps": fps = Number(value); break;
                case "--qp": qp = Number(value); break;
                case "--keyint": key = Number(value); break;
                default: throw new ArgumentException(Usage);
            }
        }
        if (fps is < 1 or > 60 || frames is <= 0) throw new ArgumentException("Use 1–60 fps and a positive frame count.");
        int size = new Av1Encoder(width, height, qp, key).FrameBytes;
        using var source = File.OpenRead(raw);
        if (frames is null && source.Length % size != 0) throw new InvalidDataException("Incomplete final I420 frame.");
        int count = frames ?? checked((int)(source.Length / size));
        if (count == 0 || source.Length < (long)size * count) throw new InvalidDataException("Too few I420 frames.");
        WriteOutput(ivf, destination => Av1Ivf.Encode(source, destination, new(width, height, fps, count), qp, key));
    }

    private static decimal Value(string s) => decimal.Parse(s, NumberStyles.AllowDecimalPoint, InvariantCulture);

    private static decimal Seconds(string text) => text.Split(':') switch
    {
        [var seconds] => Value(seconds),
        [var minutes, var seconds] when Value(seconds) < 60 => Number(minutes) * 60m + Value(seconds),
        _ => throw new ArgumentException("Use seconds or mm:ss.")
    };

    private static void Extract(string input, string target, string[] selection)
    {
        if (selection is ["--frames", var spec])
        {
            ExtractBatch(input, target, spec);
            return;
        }
        bool png = target.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
        if (!png) RequireExtension(target, ".yuv");
        using var media = Av1Media.Open(input);
        decimal time = selection switch
        {
            [] => 0,
            ["--at", var at] => Seconds(at),
            ["--at-pct", var pct] when Value(pct) <= 1 => media.DurationSeconds * Value(pct),
            _ => throw new ArgumentException(Usage)
        };
        Av1MediaFrame? selected = null;
        foreach (var frame in media.DecodeFrames())
        {
            if (frame.TimeSeconds > time) break;
            selected = frame;
            if (frame.TimeSeconds == time) break;
        }
        if (selected is null) throw new InvalidDataException("No displayed picture.");
        Save(selected, target, png);
    }

    private static void ExtractBatch(string input, string target, string spec)
    {
        List<(int First, int Last)> ranges = [];
        if (spec != "all")
        {
            foreach (string part in spec.Split(','))
            {
                var ends = part.Split('-');
                int first = Number(ends[0]), last = Number(ends[^1]);
                if (ends.Length > 2 || last < first) throw new ArgumentException("Invalid frame range.");
                ranges.Add((first, last));
            }
        }
        int end = ranges.Count == 0 ? -1 : ranges.Max(r => r.Last);
        using var media = Av1Media.Open(input);
        int index = 0;
        foreach (var frame in media.DecodeFrames())
        {
            if (end < 0 || ranges.Exists(r => index >= r.First && index <= r.Last))
            {
                Directory.CreateDirectory(target);
                Save(frame, Path.Combine(target, FormattableString.Invariant($"frame_{index:D5}.png")), true);
            }
            if (index++ == end) return;
        }
        if (end >= 0 || index == 0) throw new InvalidDataException("Frame index outside the input.");
    }

    private static void Save(Av1MediaFrame frame, string path, bool png)
    {
        WriteOutput(path, file =>
        {
            if (png) frame.WritePng(file);
            else file.Write(frame.Image.Samples);
        });
    }
}
