using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AV1Sharp;

if (args is ["--cli-checks", _] or ["--cli-checks", _, _])
{
    CliChecks.Run(args[1], args.Length == 3 ? args[2] : null);
    return 0;
}

if (args is ["--check-decoder-mutations", ..] && args.Length > 1)
{
    DecoderMutationChecks.Run(args[1..]);
    return 0;
}

if (args is ["--write-native-advanced-boundary", var advancedAvifPath])
{
    const int width = 16384, height = 2176, area = width * height;
    var samples = new byte[area * 6];
    for (int plane = 0; plane < 3; plane++)
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                BinaryPrimitives.WriteUInt16LittleEndian(samples.AsSpan(2 * (plane * area + y * width + x)),
                    (ushort)(260 + 91 * plane + x / 1024 + y / 128));
    var image = new DecodedAvifPlanes(width, height, 10, false, false, 0, 1, 13, 6, false, samples);
    byte[] data = AvifEncoder.EncodeLossless(image, new Av1LosslessTileLayout(2, 0));
    using var advancedFile = new FileStream(advancedAvifPath, FileMode.CreateNew, FileAccess.Write);
    advancedFile.Write(data);
    Console.WriteLine($"SHA256={Convert.ToHexString(SHA256.HashData(samples)).ToLowerInvariant()}");
    return 0;
}

if (args is ["--write-native-video-level6", var levelSixVideo])
{
    const int width = 16384, height = 2176, area = width * height, frameBytes = area * 6;
    var samples = new byte[2 * frameBytes];
    for (int frame = 0; frame < 2; frame++)
        for (int plane = 0; plane < 3; plane++)
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    BinaryPrimitives.WriteUInt16LittleEndian(samples.AsSpan(frame * frameBytes + 2 * (plane * area + y * width + x)),
                        (ushort)(260 + 91 * plane + ((x + 2 * frame) / 8 & 15) + y / 128));
    using var source = new MemoryStream(samples);
    using var file = new FileStream(levelSixVideo, FileMode.CreateNew, FileAccess.Write);
    Av1Ivf.EncodeNativeInter(source, file, new(width, height, 1, 15, 2), 96, new Av1LosslessTileLayout(2, 0),
        bitDepth: 10, subsamplingX: false, subsamplingY: false, maximumPacketBytes: 1 << 20);
    return 0;
}

if (args is ["--benchmark-thumbnails", ..] && args.Length > 1)
{
    var inputs = args.Skip(1).Select(ReadPpm).ToArray();
    long EncodeBatch()
    {
        long bytes = 0;
        foreach (var (pixels, width, height) in inputs)
            bytes += AvifEncoder.EncodeRgb(pixels, width, height, AvifEncoderOptions.Fast).Length;
        return bytes;
    }
    long expected = EncodeBatch();
    var times = new double[7];
    for (int i = 0; i < times.Length; i++)
    {
        long start = Stopwatch.GetTimestamp();
        long bytes = EncodeBatch();
        times[i] = Stopwatch.GetElapsedTime(start).TotalSeconds;
        if (bytes != expected) throw new InvalidOperationException("Encoded size changed between runs.");
    }
    Array.Sort(times);
    Console.WriteLine(FormattableString.Invariant($"{inputs.Length} thumbnails, {expected} bytes, {inputs.Length / times[3]:F2} images/s"));
    return 0;
}
if (args is ["--thumbnail-fast", var sourcePpm, var destinationAvif, var fastQuantizer])
{
    var (rgb, width, height) = ReadPpm(sourcePpm);
    var settings = AvifEncoderOptions.Fast with { Quantizer = int.Parse(fastQuantizer, CultureInfo.InvariantCulture) };
    byte[] encoded = AvifEncoder.EncodeRgb(rgb, width, height, settings);
    using var file = new FileStream(destinationAvif, FileMode.CreateNew, FileAccess.Write);
    file.Write(encoded);
    return 0;
}
if (args is ["--hash-decode", var hashPath])
{
    using var input = File.OpenRead(hashPath);
    using var hash = SHA256.Create();
    using var digest = new CryptoStream(Stream.Null, hash, CryptoStreamMode.Write);
    var info = Av1Ivf.Decode(input, digest);
    digest.FlushFinalBlock();
    Console.WriteLine(FormattableString.Invariant($"{info.FrameCount} SHA256={Convert.ToHexString(hash.Hash!)}"));
    return 0;
}
if (args is ["--hash-first-keyframe", var keyframePath])
{
    using var input = File.OpenRead(keyframePath);
    var picture = Av1Ivf.DecodeFirstKeyFrame(input);
    Console.WriteLine($"SHA256={Convert.ToHexString(SHA256.HashData(picture.Pixels)).ToLowerInvariant()}");
    return 0;
}
if (args is ["--hash-native-video", _] or ["--hash-native-video-large" or "--hash-scalable-video-large", _, _, _, ..])
{
    if (args.Length > 5) throw new ArgumentException("Expected a path, width, height and optional pixel budget.");
    using var input = File.OpenRead(args[1]);
    var limits = args.Length >= 4 ? new Av1VideoDecodeLimits(int.Parse(args[2], CultureInfo.InvariantCulture),
        int.Parse(args[3], CultureInfo.InvariantCulture)) : Av1VideoDecodeLimits.Default;
    if (args.Length == 5) limits = limits with { MaximumDecodedPixels = int.Parse(args[4], CultureInfo.InvariantCulture) };
    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    long allocated = GC.GetAllocatedBytesForCurrentThread();
    var pictures = args[0] == "--hash-scalable-video-large" ? Av1Ivf.DecodeScalableTimedFrames(input, limits) :
        Av1Ivf.DecodeNativeTimedFrames(input, limits);
    int count = 0;
    foreach (var frame in pictures)
    {
        hash.AppendData(frame.Picture.Pixels);
        count++;
    }
    Console.WriteLine(FormattableString.Invariant($"{count} SHA256={Convert.ToHexString(hash.GetHashAndReset())}"));
    if (args.Length >= 4)
    {
        using var process = Process.GetCurrentProcess();
        Console.WriteLine(FormattableString.Invariant(
            $"Peak working set {process.PeakWorkingSet64}, decoding thread allocations {GC.GetAllocatedBytesForCurrentThread() - allocated} bytes"));
    }
    return 0;
}
if (args is ["--hash-scalable-video", var scalableVideoPath, var operatingPoint])
{
    using var input = File.OpenRead(scalableVideoPath);
    int point = int.Parse(operatingPoint, CultureInfo.InvariantCulture);
#pragma warning disable CA5351 // AOM's published conformance vectors specify per-frame MD5 digests.
    foreach (var frame in Av1Ivf.DecodeScalableTimedFrames(input, point))
        Console.WriteLine(FormattableString.Invariant(
            $"{frame.Timestamp},{frame.Picture.TemporalId},{frame.Picture.SpatialId},{Convert.ToHexString(MD5.HashData(frame.Picture.Pixels))}"));
#pragma warning restore CA5351
    return 0;
}
if (args is ["--hash-av1-elementary" or "--hash-av1-elementary-frames", var elementaryPath, var framing,
    var elementaryPoint, var grainSetting, ..])
{
    if (args.Length != 5 && args.Length != 8)
        throw new ArgumentException("Expected input, framing, operating point, grain setting and optional width, height and pixel budget.");
    using var input = File.OpenRead(elementaryPath);
    var format = framing switch
    {
        "annexb" => Av1ElementaryFormat.AnnexB,
        "obu" => Av1ElementaryFormat.LowOverhead,
        _ => throw new ArgumentException("Expected annexb or obu for framing.")
    };
    var limits = args.Length == 5 ? Av1VideoDecodeLimits.Default :
        new Av1VideoDecodeLimits(int.Parse(args[5], CultureInfo.InvariantCulture), int.Parse(args[6], CultureInfo.InvariantCulture))
        {
            MaximumDecodedPixels = int.Parse(args[7], CultureInfo.InvariantCulture)
        };
    int point = int.Parse(elementaryPoint, CultureInfo.InvariantCulture);
#pragma warning disable CA5351 // Argon Streams supplies MD5 digests of the native output planes.
    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
    bool perPicture = args[0] == "--hash-av1-elementary-frames";
    int frames = 0;
    foreach (var picture in Av1Elementary.DecodePictures(input, format, limits, point, bool.Parse(grainSetting)))
    {
        if (perPicture)
            Console.WriteLine(FormattableString.Invariant(
                $"{frames},{picture.Width},{picture.Height},{picture.TemporalId},{picture.SpatialId},{Convert.ToHexString(MD5.HashData(picture.Pixels))}"));
        else
            hash.AppendData(picture.Pixels);
        frames++;
    }
#pragma warning restore CA5351
    if (!perPicture) Console.WriteLine(FormattableString.Invariant($"{frames} MD5={Convert.ToHexString(hash.GetHashAndReset())}"));
    return 0;
}
if (args is ["--hash-annexb-video", var annexBPath])
{
    using var file = File.OpenRead(annexBPath);
    if (file.Length > Av1Syntax.MaximumPacket) throw new InvalidDataException("Annex B fixture exceeds the test limit.");
    byte[] data = new byte[file.Length];
    file.ReadExactly(data);
    ReadOnlySpan<byte> remaining = data;
    var decoder = new Av1Decoder(preserveNativePrecision: true);
    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    int pictures = 0;
    while (!remaining.IsEmpty)
    {
        var first = remaining;
        Av1Obu.ReadAnnexBUnit(ref remaining);
        foreach (var picture in decoder.DecodeAnnexBPictures(first[..(first.Length - remaining.Length)]))
        {
            hash.AppendData(picture.Pixels);
            pictures++;
        }
    }
    Console.WriteLine(FormattableString.Invariant($"{pictures} SHA256={Convert.ToHexString(hash.GetHashAndReset())}"));
    return 0;
}
if (args is ["--hash-avif-planes", var avifPath])
{
    var image = AvifDecoder.DecodeNative(File.ReadAllBytes(avifPath));
    Console.WriteLine($"SHA256={Convert.ToHexString(SHA256.HashData(image.Samples)).ToLowerInvariant()}");
    return 0;
}
if (args is ["--decode-avif-icc", var iccAvifPath, var xyzPath])
{
    var image = AvifDecoder.DecodeIccXyz(File.ReadAllBytes(iccAvifPath));
    using var file = new FileStream(xyzPath, FileMode.CreateNew, FileAccess.Write);
    file.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(image.Pixels.AsSpan()));
    Console.WriteLine(FormattableString.Invariant(
        $"{image.Width}x{image.Height}, ICC SHA256={Convert.ToHexString(SHA256.HashData(image.Metadata.IccProfile!))}"));
    return 0;
}
if (args is ["--write-avif-icc-fixture", var iccPath, var managedIccAvifPath, var fixtureY4mPath])
{
    const int width = 17, height = 13, area = width * height, maximum = 4095;
    var planes = new byte[area * 6];
    for (int i = 0; i < area; i++)
    {
        int x = i % width, y = i / width;
        WriteSample(i, maximum * y / (height - 1));
        WriteSample(i + area, maximum * (x + y) / (width + height - 2));
        WriteSample(i + area * 2, maximum * x / (width - 1));
    }
    var metadata = new AvifImageMetadata { IccProfile = File.ReadAllBytes(iccPath) };
    var image = new DecodedAvifPlanes(width, height, 12, false, false, 0, 2, 2, 0, true, planes) { Metadata = metadata };
    File.WriteAllBytes(managedIccAvifPath, AvifEncoder.EncodeLossless(image));
    using var y4m = new FileStream(fixtureY4mPath, FileMode.CreateNew, FileAccess.Write);
    y4m.Write("YUV4MPEG2 W17 H13 F1:1 Ip A1:1 C444p12 XYSCSS=444P12 XCOLORRANGE=FULL\nFRAME\n"u8);
    y4m.Write(planes);
    return 0;

    void WriteSample(int position, int value) =>
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(planes.AsSpan(2 * position), (ushort)value);
}
if (args is ["--hash-avif-native-large", var largeAvifPath, var dimensionLimit, var pixelBudget])
{
    var file = File.ReadAllBytes(largeAvifPath);
    var limits = new AvifNativeDecodeLimits(int.Parse(dimensionLimit, CultureInfo.InvariantCulture),
        int.Parse(pixelBudget, CultureInfo.InvariantCulture));
    long before = GC.GetTotalAllocatedBytes(precise: true);
    var image = AvifDecoder.DecodeNative(file, limits);
    long allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
    using var process = Process.GetCurrentProcess();
    Console.WriteLine(FormattableString.Invariant(
        $"{image.Width}x{image.Height}, {image.BitDepth} bits SHA256={Convert.ToHexString(SHA256.HashData(image.Samples)).ToLowerInvariant()}"));
    Console.WriteLine(FormattableString.Invariant($"Peak working set {process.PeakWorkingSet64} bytes, decoded allocation {allocated} bytes"));
    return 0;
}
if (args is ["--inspect-avif-items", var itemDirectoryPath])
{
    var directory = AvifDecoder.ReadItemDirectory(File.ReadAllBytes(itemDirectoryPath));
    Console.WriteLine(FormattableString.Invariant($"Primary {directory.PrimaryItemId}"));
    foreach (var item in directory.Items)
        Console.WriteLine(FormattableString.Invariant($"Item {item.Id} {item.Type} hidden={item.Hidden} protected={item.Protected}"));
    foreach (var link in directory.Relationships)
        Console.WriteLine(FormattableString.Invariant($"{link.Type} {link.From} {link.To}"));
    foreach (var group in directory.Groups)
        Console.WriteLine(FormattableString.Invariant($"Group {group.Type} {group.Id} {string.Join(',', group.EntityIds)}"));
    return 0;
}
if (args is ["--hash-avif-item", var itemAvifPath, var avifItemId])
{
    var image = AvifDecoder.DecodeNativeItem(File.ReadAllBytes(itemAvifPath), ulong.Parse(avifItemId, CultureInfo.InvariantCulture));
    Console.WriteLine(FormattableString.Invariant($"{image.Width}x{image.Height} SHA256={Convert.ToHexString(SHA256.HashData(image.Samples))}"));
    return 0;
}
if (args is ["--hash-avif-native-with-alpha", var alphaAvifPath])
{
    var image = AvifDecoder.DecodeNative(File.ReadAllBytes(alphaAvifPath));
    if (image.Alpha is not { } alpha) throw new InvalidDataException("Expected a native alpha plane.");
    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    hash.AppendData(image.Samples);
    hash.AppendData(alpha);
    Console.WriteLine(FormattableString.Invariant($"{image.BitDepth} bits SHA256={Convert.ToHexString(hash.GetHashAndReset())}"));
    return 0;
}
if (args is ["--hash-avif-layer", var layeredAvifPath, var layerValue])
{
    var file = File.ReadAllBytes(layeredAvifPath);
    var layer = layerValue == "default" ? AvifDecoder.DecodeNative(file) :
        AvifDecoder.DecodeNativeLayer(file, int.Parse(layerValue, CultureInfo.InvariantCulture));
    Console.WriteLine(FormattableString.Invariant(
        $"{layer.Width}x{layer.Height} SHA256={Convert.ToHexString(SHA256.HashData(layer.Samples))}"));
    if (layer.Alpha is { } alpha) Console.WriteLine($"Alpha SHA256={Convert.ToHexString(SHA256.HashData(alpha))}");
    return 0;
}
if (args is ["--export-avif-linear-rgb", var hdrAvifPath, var floatOutput])
{
    var image = AvifDecoder.DecodeLinearRgb(File.ReadAllBytes(hdrAvifPath));
    using var file = new FileStream(floatOutput, FileMode.CreateNew, FileAccess.Write);
    file.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(image.Pixels.AsSpan()));
    Console.WriteLine(FormattableString.Invariant(
        $"{image.Width}x{image.Height}, primaries {image.ColorPrimaries}, {image.Scale}, content light {image.Metadata.ContentLightLevel}"));
    return 0;
}
if (args is ["--export-avif-gain-linear", var hdrMapPath, var headroomValue, var gainOutput])
{
    var image = AvifDecoder.DecodeGainMappedRgb(File.ReadAllBytes(hdrMapPath), double.Parse(headroomValue, CultureInfo.InvariantCulture));
    using var file = new FileStream(gainOutput, FileMode.CreateNew, FileAccess.Write);
    file.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(image.Pixels.AsSpan()));
    Console.WriteLine(FormattableString.Invariant($"{image.Width}x{image.Height}, primaries {image.ColorPrimaries}, {image.Scale}"));
    return 0;
}
if (args.Length is 2 or 4 && args[0] == "--inspect-avif-gain-map")
{
    byte[] file = File.ReadAllBytes(args[1]);
    var image = args.Length == 2 ? AvifDecoder.DecodeGainMap(file)
        : AvifDecoder.DecodeGainMap(file, new(int.Parse(args[2], CultureInfo.InvariantCulture),
            int.Parse(args[3], CultureInfo.InvariantCulture)));
    var gain = image.GainImage;
    Console.WriteLine(FormattableString.Invariant(
        $"{gain.Width}x{gain.Height}, {gain.BitDepth} bits SHA256={Convert.ToHexString(SHA256.HashData(gain.Samples))}"));
    var parameters = image.Parameters;
    Console.WriteLine(FormattableString.Invariant(
        $"Base {parameters.BaseHeadroom.Value}, alternate {parameters.AlternateHeadroom.Value}, use base colour {parameters.UseBaseColourSpace}"));
    foreach (var channel in new[] { parameters.Red, parameters.Green, parameters.Blue })
        Console.WriteLine(FormattableString.Invariant(
            $"min {channel.Minimum.Value:F9}, max {channel.Maximum.Value:F9}, gamma {channel.Gamma.Value:F9}, offsets {channel.BaseOffset.Value:F9}/{channel.AlternateOffset.Value:F9}"));
    Console.WriteLine(FormattableString.Invariant(
        $"Alternate CICP {image.Alternate.ColorPrimaries}/{image.Alternate.TransferCharacteristics}/{image.Alternate.MatrixCoefficients}"));
    if (args.Length == 4)
    {
        Console.WriteLine($"Base SHA256={Convert.ToHexString(SHA256.HashData(image.BaseImage.Samples))}");
        if (image.BaseImage.Alpha is { } alpha) Console.WriteLine($"Alpha SHA256={Convert.ToHexString(SHA256.HashData(alpha))}");
    }
    return 0;
}
if (args is ["--roundtrip-avif-gain-map", var originalGainMapPath, var outputGainMapPath])
{
    var original = AvifDecoder.DecodeGainMap(File.ReadAllBytes(originalGainMapPath));
    byte[] bytes = AvifEncoder.EncodeLosslessWithGainMap(original);
    var decoded = AvifDecoder.DecodeGainMap(bytes);
    if (decoded.Parameters != original.Parameters || decoded.Alternate != original.Alternate ||
        !decoded.BaseImage.Samples.AsSpan().SequenceEqual(original.BaseImage.Samples) ||
        !decoded.GainImage.Samples.AsSpan().SequenceEqual(original.GainImage.Samples) ||
        !decoded.BaseImage.Alpha.AsSpan().SequenceEqual(original.BaseImage.Alpha))
        throw new InvalidDataException("Gain map round trip changed its samples or metadata.");
    using var file = new FileStream(outputGainMapPath, FileMode.CreateNew, FileAccess.Write);
    file.Write(bytes);
    return 0;
}
if (args is ["--hash-avif-sequence-stream", var streamedPath, var widthLimit, var heightLimit])
{
    byte[] data = File.ReadAllBytes(streamedPath);
    var limits = new Av1VideoDecodeLimits(int.Parse(widthLimit, CultureInfo.InvariantCulture),
        int.Parse(heightLimit, CultureInfo.InvariantCulture));
    var info = AvifDecoder.ReadSequenceInfo(data, limits);
    using var colorHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    using var alphaHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    var timestamps = new List<string>();
    foreach (var frame in AvifDecoder.DecodeSequenceSamples(data, limits))
    {
        colorHash.AppendData(frame.Image.Samples);
        if (frame.Image.Alpha is { } alpha) alphaHash.AppendData(alpha);
        timestamps.Add(FormattableString.Invariant($"{frame.Timestamp}/{frame.Duration}/{(frame.IsKeyFrame ? 1 : 0)}"));
    }
    if (timestamps.Count != info.FrameCount) throw new InvalidDataException("Streamed AVIF sample count differs from the track.");
    string repeat = info.RepetitionCount?.ToString(CultureInfo.InvariantCulture) ?? "infinite";
    Console.WriteLine(FormattableString.Invariant(
        $"{info.FrameCount} frames at {info.Timescale} ticks/s, repetitions={repeat}, SHA256={Convert.ToHexString(colorHash.GetHashAndReset())}"));
    if (info.HasAlpha) Console.WriteLine($"Alpha SHA256={Convert.ToHexString(alphaHash.GetHashAndReset())}");
    Console.WriteLine("Timing: " + string.Join(",", timestamps));
    return 0;
}
if (args is ["--hash-avif-sequence", _] or ["--hash-avif-sequence-large", _, _, _])
{
    byte[] file = File.ReadAllBytes(args[1]);
    var limits = args.Length == 4 ? new Av1VideoDecodeLimits(int.Parse(args[2], CultureInfo.InvariantCulture),
        int.Parse(args[3], CultureInfo.InvariantCulture)) : (Av1VideoDecodeLimits?)null;
    var sequence = limits is { } sequenceLimits ? AvifDecoder.DecodeSequence(file, sequenceLimits) : AvifDecoder.DecodeSequence(file);
    using var colorHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    using var alphaHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    for (int i = 0; i < sequence.Frames.Count; i++)
    {
        var frame = sequence.Frames[i];
        var seek = limits is { } bounds ? AvifDecoder.DecodeSequenceFrame(file, i, bounds) : AvifDecoder.DecodeSequenceFrame(file, i);
        if (seek.Timestamp != frame.Timestamp || seek.Duration != frame.Duration || seek.IsKeyFrame != frame.IsKeyFrame ||
            !seek.Image.Samples.AsSpan().SequenceEqual(frame.Image.Samples) ||
            !seek.Image.Alpha.AsSpan().SequenceEqual(frame.Image.Alpha))
            throw new InvalidDataException("Random access changed AVIF sequence samples or timing.");
        colorHash.AppendData(frame.Image.Samples);
        if (frame.Image.Alpha is { } alpha) alphaHash.AppendData(alpha);
    }
    string repeat = sequence.RepetitionCount?.ToString(CultureInfo.InvariantCulture) ?? "infinite";
    Console.WriteLine(FormattableString.Invariant(
        $"{sequence.Frames.Count} frames at {sequence.Timescale} ticks/s, repetitions={repeat}, SHA256={Convert.ToHexString(colorHash.GetHashAndReset())}"));
    if (sequence.Frames[0].Image.Alpha is not null) Console.WriteLine($"Alpha SHA256={Convert.ToHexString(alphaHash.GetHashAndReset())}");
    Console.WriteLine("Timing: " + string.Join(",",
        sequence.Frames.Select(frame => FormattableString.Invariant($"{frame.Timestamp}/{frame.Duration}/{(frame.IsKeyFrame ? 1 : 0)}"))));
    return 0;
}
if (args is ["--hash-avif-rgba", var rgbaAvifPath])
{
    var image = AvifDecoder.DecodeRgba(File.ReadAllBytes(rgbaAvifPath));
    Console.WriteLine($"SHA256={Convert.ToHexString(SHA256.HashData(image.Pixels)).ToLowerInvariant()}");
    return 0;
}
if (args is ["--inspect-compound", var compoundPath])
{
    using var stream = File.OpenRead(compoundPath);
    Console.WriteLine("Frame,CompoundSkipBlocks,CompoundResidualBlocks,CompoundTranslatedBlocks,CompoundLocalBlocks,SingleLocalBlocks,LocalVectorBits");
    Av1Ivf.Decode(stream, Stream.Null, (frame, skipped, residual, translated, local, single, vectorBits) =>
        Console.WriteLine(FormattableString.Invariant($"{frame},{skipped},{residual},{translated},{local},{single},{vectorBits:F3}")));
    return 0;
}
if (args is ["--motion-study", var studySource, var studyDecoded, var studySize, var studyQuantizer])
{
    MotionStudy.Run(studySource, studyDecoded, studySize, int.Parse(studyQuantizer, CultureInfo.InvariantCulture));
    return 0;
}
if (args is ["--motion-study", var sampledSource, var sampledDecoded, var sampledSize, var sampledQuantizer,
    "--first-picture", var firstSampledPicture, "--picture-step", var sampledPictureStep])
{
    MotionStudy.Run(sampledSource, sampledDecoded, sampledSize, int.Parse(sampledQuantizer, CultureInfo.InvariantCulture),
        int.Parse(firstSampledPicture, CultureInfo.InvariantCulture), int.Parse(sampledPictureStep, CultureInfo.InvariantCulture));
    return 0;
}
if (args is ["--buffered-reference-study", var bufferedStudySource, var bufferedStudyDecoded, var bufferedStudySize,
    var bufferedStudyQuantizer, var bufferedStudyGroup, var bufferedStudyInterval])
{
    MotionStudy.CompareBufferedReferences(bufferedStudySource, bufferedStudyDecoded, bufferedStudySize,
        int.Parse(bufferedStudyQuantizer, CultureInfo.InvariantCulture), int.Parse(bufferedStudyGroup, CultureInfo.InvariantCulture),
        int.Parse(bufferedStudyInterval, CultureInfo.InvariantCulture));
    return 0;
}
if (args is ["--rectangular-motion-study", var rectangleStudySource, var rectangleStudyDecoded, var rectangleStudySize,
    var rectangleStudyQuantizer, var rectangleStudyKeyInterval])
{
    MotionStudy.CompareRectangularPartitions(rectangleStudySource, rectangleStudyDecoded, rectangleStudySize,
        int.Parse(rectangleStudyQuantizer, CultureInfo.InvariantCulture),
        int.Parse(rectangleStudyKeyInterval, CultureInfo.InvariantCulture));
    return 0;
}
if (args is ["--encode-superres", var superresSource, var superresOutput, var displaySize,
    var denominatorText, var quantizerText, var keyQuantizerText, var intervalText, ..])
{
    int referenceFrames = 1;
    int firstOption = 8;
    if (args.Length > firstOption && int.TryParse(args[firstOption], CultureInfo.InvariantCulture, out int requestedReferences))
    {
        referenceFrames = requestedReferences;
        firstOption++;
    }
    bool enableCdef = false;
    bool intraBlockRefresh = false;
    bool reuseSuperresCdfs = false;
    foreach (string option in args.AsSpan(firstOption))
    {
        switch (option)
        {
            case "--cdef" when !enableCdef: enableCdef = true; break;
            case "--intra-block-refresh" when !intraBlockRefresh: intraBlockRefresh = true; break;
            case "--reuse-video-cdfs" when !reuseSuperresCdfs: reuseSuperresCdfs = true; break;
            default: throw new ArgumentException($"Unexpected super-resolution option {option}.");
        }
    }
    if (referenceFrames is < 1 or > 2)
        throw new ArgumentException("Expected a reference count of one or two.");
    string[] dimensions = displaySize.Split('x');
    if (dimensions.Length != 2 || !int.TryParse(dimensions[0], out int displayWidth) ||
        !int.TryParse(dimensions[1], out int displayHeight) || !Av1Syntax.ValidSize(displayWidth, displayHeight))
        throw new ArgumentException("Expected a supported display WIDTHxHEIGHT.");
    int denominator = int.Parse(denominatorText, CultureInfo.InvariantCulture);
    if (denominator is < 9 or > 16) throw new ArgumentException("Expected a super-resolution denominator from 9 to 16.");
    int codedWidth = (displayWidth * 8 + denominator / 2) / denominator;
    int frameBytes = codedWidth * displayHeight * 3 / 2;
    using var coded = File.OpenRead(superresSource);
    if (coded.Length == 0 || coded.Length % frameBytes != 0)
        throw new InvalidDataException("Expected complete coded-width I420 pictures.");
    using var destination = new FileStream(superresOutput, FileMode.CreateNew);
    Av1Ivf.EncodeSuperResolution(coded, destination, new(displayWidth, displayHeight, 30, checked((int)(coded.Length / frameBytes))),
        denominator, int.Parse(quantizerText, CultureInfo.InvariantCulture), int.Parse(intervalText, CultureInfo.InvariantCulture),
        keyQuantizer: int.Parse(keyQuantizerText, CultureInfo.InvariantCulture),
        referenceFrames: referenceFrames, enableCdef: enableCdef, intraBlockRefresh: intraBlockRefresh,
        reuseVideoEntropy: reuseSuperresCdfs);
    return 0;
}
if (args is ["--video-detail", var originalVideo, var reconstructedVideo, var detailSize])
{
    VideoQualityMetrics.Report(originalVideo, reconstructedVideo, detailSize);
    return 0;
}
if (args is ["--video-detail", var originalMotionVideo, var reconstructedMotionVideo, var motionSize, "--motion-minimum-delta", var motionDelta])
{
    VideoQualityMetrics.Report(originalMotionVideo, reconstructedMotionVideo, motionSize, int.Parse(motionDelta, CultureInfo.InvariantCulture));
    return 0;
}
if (args is ["--thumbnail-pair", var thumbnailSource, var prefix])
{
    var (rgb, width, height) = ReadPpm(thumbnailSource);
    foreach (var (name, settings) in new[] { ("fast", AvifEncoderOptions.Fast), ("default", new AvifEncoderOptions()) })
    {
        using var file = new FileStream($"{prefix}-{name}.avif", FileMode.CreateNew, FileAccess.Write);
        file.Write(AvifEncoder.EncodeRgb(rgb, width, height, settings));
    }
    return 0;
}
if (args is ["--texture", var originalPath, var reconstructedPath])
{
    var (original, width, height) = ReadPpm(originalPath);
    var (reconstructed, w, h) = ReadPpm(reconstructedPath);
    if (w != width || h != height) throw new InvalidDataException("Thumbnail dimensions differ.");
    ThumbnailMetrics.Report(original, reconstructed, width, height);
    return 0;
}
if (args is ["--benchmark-decode", ..] && args.Length > 1)
{
    foreach (string file in args.Skip(1)) VideoChecks.BenchmarkDecode(file);
    return 0;
}
if (args is ["--video-checks", var videoDirectory, var ffmpegPath])
{
    await VideoChecks.Run(videoDirectory, ffmpegPath);
    return 0;
}
if (args is ["--info", var videoPath])
{
    using var video = File.OpenRead(videoPath);
    var info = Av1Ivf.ReadHeader(video);
    Console.WriteLine(FormattableString.Invariant($"AV1 {info.Width}x{info.Height} {info.FramesPerSecond} fps, {info.FrameCount} frames"));
    return 0;
}
if (args is ["encode", var rawPath, var ivfPath, "--size", var size, ..])
{
    var dimensions = size.Split('x');
    if (dimensions.Length != 2 || args.Length % 2 != 1) throw new ArgumentException("Expected --size WIDTHxHEIGHT and option pairs.");
    int width = int.Parse(dimensions[0], CultureInfo.InvariantCulture);
    int height = int.Parse(dimensions[1], CultureInfo.InvariantCulture);
    int fps = 30, q = 60, interval = 30, references = 1, bufferedGroup = 0;
    CompoundEncodingMode compoundMode = CompoundEncodingMode.None;
    bool singleLocal = false;
    VideoFilterMode filterMode = default;
    bool reuseRepeats = false;
    bool optimizeInter = false;
    bool optimizeInterTails = false;
    bool optimizeInterChroma = false;
    bool expandedTransforms = false;
    int deblockingStrength = 0;
    int cdefStrength = 0;
    bool allowTransformSplit = false;
    bool splitMediumTransforms = false;
    bool wideLocalMotion = false;
    bool extendedLocalMotion = false;
    bool farLocalMotion = false;
    bool rateDistortionSkip = false;
    bool intraBlockRefresh = false;
    int chromaDeblocking = 0;
    int chromaCdef = 0;
    bool wienerRestoration = false;
    bool reuseSimilarPictures = false;
    bool highPrecision = false;
    int keyQuantizerDelta = 0;
    int keyAdaptiveQuantization = 0;
    int interAdaptiveQuantization = 0;
    int anchorAdaptiveQuantization = 0;
    bool anchorReuseLookahead = false;
    bool refineHiddenAnchors = false;
    bool reuseBufferedPictures = false;
    int? bufferedPictureLoss = null;
    bool alignBufferedGroups = false;
    int motionAnchorFilter = 0;
    bool refineLargeMotion = false;
    bool overlapMotion = false;
    bool refineRegularMotion = false;
    bool localWarp = false;
    bool globalWarp = false;
    bool temporalSeeds = false;
    bool compareLocalWarp = false;
    bool directionalKey = false;
    bool searchKeyFrameModes = false;
    bool reuseVideoEntropy = false;
    bool intraOnlyRefresh = false;
    bool fastIntraRefresh = false;
    bool cadenceQuantization = false;
    bool searchBothPartitionReferences = false;
    bool fullResolutionMotionCost = false;
    bool widerFineMotionSearch = false;
    bool adaptInterCoefficientRates = false;
    int interDeadZone = 70;
    int chromaDelta = 0;
    int retainedReferenceInterval = 0;
    bool retainAnchors = false;
    bool rollingLeafReferences = false;
    int bufferedReferenceQuantizer = 0;
    bool hierarchicalAnchors = false;
    int anchorQuantizerDelta = 0;
    int? alternateAnchorDelta = null;
    int anchorNoiseFilter = 0;
    bool textureLookahead = false;
    int compareLookahead = 0;
    bool compareMixedLookahead = false;
    int parallelGops = 1;
    int anchorDisplayTolerance = 0;
    int leafReferenceSpan = 0;
    int adaptiveLookaheadQuantizerDelta = 0;
    int localPartitionUnits = 1;
    string? statisticsPath = null;
    string? guardReportPath = null;
    for (int i = 5; i < args.Length; i += 2)
    {
        if (args[i] == "--statistics")
        {
            statisticsPath = args[i + 1];
            continue;
        }
        if (args[i] == "--guard-report")
        {
            guardReportPath = args[i + 1];
            continue;
        }
        int value = int.Parse(args[i + 1], CultureInfo.InvariantCulture);
        switch (args[i])
        {
            case "--fps": fps = value; break;
            case "--qp": q = value; break;
            case "--keyint": interval = value; break;
            case "--key-quantizer-delta" when value is >= -63 and <= 63: keyQuantizerDelta = value; break;
            case "--key-adaptive-quantization" when value is >= 0 and <= 32: keyAdaptiveQuantization = value; break;
            case "--inter-adaptive-quantization" when value is >= 0 and <= 32: interAdaptiveQuantization = value; break;
            case "--anchor-adaptive-quantization" when value is >= 0 and <= 32: anchorAdaptiveQuantization = value; break;
            case "--anchor-reuse-lookahead" when value == 1: anchorReuseLookahead = true; break;
            case "--refine-hidden-anchors" when value == 1: refineHiddenAnchors = true; break;
            case "--reuse-buffered-pictures" when value == 1: reuseBufferedPictures = true; break;
            case "--buffered-picture-loss" when value is >= 0 and <= 45: bufferedPictureLoss = value; break;
            case "--align-buffered-groups" when value == 1: alignBufferedGroups = true; break;
            case "--motion-anchor-filter" when value is >= 0 and <= 8: motionAnchorFilter = value; break;
            case "--references": references = value; break;
            case "--buffered-group": bufferedGroup = value; break;
            case "--adaptive-lookahead" when value is >= 1 and <= 16: adaptiveLookaheadQuantizerDelta = value; break;
            case "--texture-lookahead" when value == 1: textureLookahead = true; break;
            case "--compare-lookahead" when value is 1 or 2: compareLookahead = value; break;
            case "--compare-mixed-lookahead" when value == 1: compareMixedLookahead = true; break;
            case "--parallel-gops" when value is >= 1 and <= 8: parallelGops = value; break;
            case "--compound-skip" when value == 1: compoundMode = CompoundEncodingMode.Skip; break;
            case "--compound-residual" when value == 1: compoundMode = CompoundEncodingMode.Residual; break;
            case "--compound-residual" when value == 2: compoundMode = CompoundEncodingMode.RateDistortion; break;
            case "--compound-residual" when value == 3: compoundMode = CompoundEncodingMode.FractionalRateDistortion; break;
            case "--compound-residual" when value == 4: compoundMode = CompoundEncodingMode.LocalRateDistortion; break;
            case "--compound-residual" when value == 5: compoundMode = CompoundEncodingMode.DistanceWeighted; break;
            case "--compound-residual" when value == 6: compoundMode = CompoundEncodingMode.DifferenceWeighted; break;
            case "--single-local" when value is >= 1 and <= 4:
                singleLocal = true;
                localPartitionUnits = 1 << (value - 1);
                break;
            case "--regular-filter" when value is >= 1 and <= 5: filterMode = (VideoFilterMode)value; break;
            case "--reuse-repeats" when value == 1: reuseRepeats = true; break;
            case "--reuse-video-cdfs" when value == 1: reuseVideoEntropy = true; break;
            case "--optimize-inter" when value is >= 1 and <= 5:
                optimizeInter = true;
                optimizeInterTails = value == 2;
                adaptInterCoefficientRates = value is 3 or 5;
                optimizeInterChroma = value is 4 or 5;
                break;
            case "--directional-inter" when value == 1: expandedTransforms = true; break;
            case "--deblock" when value is >= -1 and <= 63: deblockingStrength = value; break;
            case "--chroma-deblock" when value is >= 0 and <= 63: chromaDeblocking = value; break;
            case "--cdef" when value is >= -2 and <= 15: cdefStrength = value; break;
            case "--chroma-cdef" when value is >= 0 and <= 15: chromaCdef = value; break;
            case "--wiener-restoration" when value is 0 or 1: wienerRestoration = value != 0; break;
            case "--reuse-similar-pictures" when value is 0 or 1: reuseSimilarPictures = value != 0; break;
            case "--split-transforms" when value is 1 or 2:
                allowTransformSplit = true;
                splitMediumTransforms = value == 2;
                break;
            case "--wide-local-motion" when value is >= 1 and <= 3:
                wideLocalMotion = true;
                extendedLocalMotion = value >= 2;
                farLocalMotion = value == 3;
                break;
            case "--refine-regular-motion" when value == 1: refineRegularMotion = true; break;
            case "--intra-block-refresh" when value == 1: intraBlockRefresh = true; break;
            case "--rate-distortion-skip" when value == 1: rateDistortionSkip = true; break;
            case "--eighth-pel" when value is 1 or 2:
                highPrecision = true;
                refineLargeMotion = value == 2;
                break;
            case "--overlap-motion" when value == 1: overlapMotion = true; localWarp = true; break;
            case "--local-warp" when value is 1 or 2:
                localWarp = true;
                compareLocalWarp = value == 2;
                break;
            case "--global-warp" when value == 1: globalWarp = true; break;
            case "--temporal-seeds" when value == 1: temporalSeeds = true; break;
            case "--directional-key" when value is 1 or 2:
                directionalKey = true;
                searchKeyFrameModes = value == 2;
                break;
            case "--intra-only-refresh" when value is 1 or 2:
                intraOnlyRefresh = true;
                fastIntraRefresh = value == 2;
                break;
            case "--cadence-quantization" when value == 1: cadenceQuantization = true; break;
            case "--both-partition-references" when value == 1: searchBothPartitionReferences = true; break;
            case "--full-resolution-motion-cost" when value is 1 or 2:
                fullResolutionMotionCost = true;
                widerFineMotionSearch = value == 2;
                break;
            case "--inter-deadzone" when value is >= 50 and <= 100: interDeadZone = value; break;
            case "--video-chroma-delta" when value is >= -63 and <= 63: chromaDelta = value; break;
            case "--reference-retain" when value >= 1: retainedReferenceInterval = value; break;
            case "--retain-anchors" when value == 1: retainAnchors = true; break;
            case "--rolling-leaf-references" when value == 1: rollingLeafReferences = true; break;
            case "--buffered-reference-qp" when value is >= 1 and <= 255: bufferedReferenceQuantizer = value; break;
            case "--hierarchical-anchors" when value == 1: hierarchicalAnchors = true; break;
            case "--anchor-quantizer-delta" when value is >= -63 and <= 63: anchorQuantizerDelta = value; break;
            case "--alternate-anchor-delta" when value is >= -63 and <= 63: alternateAnchorDelta = value; break;
            case "--anchor-noise-filter" when value is >= 0 and <= 32: anchorNoiseFilter = value; break;
            case "--anchor-display-tolerance" when value is >= 0 and <= 50: anchorDisplayTolerance = value; break;
            case "--leaf-reference-span" when value is >= 4 and <= 16: leafReferenceSpan = value; break;
            default: throw new ArgumentException("Unknown encode option.");
        }
    }
    var encoder = new Av1Encoder(width, height, q, interval, references);
    using var raw = File.OpenRead(rawPath);
    if (raw.Length == 0 || raw.Length % encoder.FrameBytes != 0 || fps is < 1 or > 60)
        throw new InvalidDataException("Invalid raw video length or frame rate.");
    int count = checked((int)(raw.Length / encoder.FrameBytes));
    bool adaptiveLookahead = adaptiveLookaheadQuantizerDelta != 0;
    if (adaptiveLookahead && (bufferedGroup < 2 || references != 2 || compoundMode != CompoundEncodingMode.None))
        throw new ArgumentException("Adaptive lookahead requires a buffered group, two low-delay references and single-reference blocks.");
    if (textureLookahead && (!adaptiveLookahead || !hierarchicalAnchors))
        throw new ArgumentException("Texture-based lookahead requires adaptive GOP selection and hierarchical anchors.");
    if (compareLookahead != 0 && !textureLookahead)
        throw new ArgumentException("Comparing prediction structures requires --texture-lookahead.");
    if (compareMixedLookahead && (!adaptiveLookahead || !hierarchicalAnchors || interAdaptiveQuantization != 0 ||
        anchorAdaptiveQuantization != 0 || expandedTransforms))
        throw new ArgumentException("Comparing mixed prediction requires adaptive hierarchical encoding with default inter transform and quantizer modes.");
    bool bufferedOnly = bufferedGroup != 0 && !adaptiveLookahead;
    if (intraBlockRefresh && bufferedGroup != 0)
        throw new ArgumentException("Intra block refresh is supported for low-delay prediction.");
    if (farLocalMotion && bufferedGroup != 0)
        throw new ArgumentException("The 128-pixel search requires low-delay prediction.");
    bool guardedBuffered = bufferedReferenceQuantizer != 0;
    if (rateDistortionSkip && bufferedGroup != 0 && !guardedBuffered)
        throw new ArgumentException("Rate-distortion skip requires low-delay or guarded buffered prediction.");
    if (guardReportPath is not null && !guardedBuffered)
        throw new ArgumentException("A guard report requires a buffered reference quantizer.");
    if (alternateAnchorDelta is int alternateDelta && (!guardedBuffered || alternateDelta == anchorQuantizerDelta))
        throw new ArgumentException("An alternate anchor offset requires guarded buffering and a different offset.");
    if (refineHiddenAnchors && !guardedBuffered)
        throw new ArgumentException("Refining hidden anchors requires a buffered reference quantizer.");
    if (reuseBufferedPictures && !guardedBuffered)
        throw new ArgumentException("Reusing buffered pictures requires a buffered reference quantizer.");
    if (bufferedPictureLoss is not null && !guardedBuffered)
        throw new ArgumentException("A buffered picture loss target requires a buffered reference quantizer.");
    if (alignBufferedGroups && !rollingLeafReferences)
        throw new ArgumentException("Aligning buffered groups requires rolling leaf references.");
    if (parallelGops > 1 && !adaptiveLookahead && !guardedBuffered)
        throw new ArgumentException("Parallel GOP encoding requires adaptive lookahead or a buffered reference quantizer.");
    int bufferedKeyQ = Math.Clamp(q + keyQuantizerDelta, 1, 255);
    if (guardedBuffered && (!rollingLeafReferences || interval is < 2 or > 120 ||
        Math.Abs(bufferedKeyQ - bufferedReferenceQuantizer) > 63))
        throw new ArgumentException("A buffered reference quantizer requires rolling leaf references, a key interval of 2 to 120 and a shared keyframe quantizer.");
    if (compoundMode != CompoundEncodingMode.None && bufferedGroup == 0)
        throw new ArgumentException("Compound prediction requires --buffered-group.");
    if (rollingLeafReferences && (!bufferedOnly || !retainAnchors || hierarchicalAnchors || bufferedGroup < 2 ||
        compoundMode != CompoundEncodingMode.DifferenceWeighted))
        throw new ArgumentException("Rolling leaf references require non-hierarchical buffered groups, retained anchors and difference-weighted compound prediction.");
    highPrecision |= fullResolutionMotionCost;
    bool compoundRegularFilter = compoundMode != CompoundEncodingMode.None && filterMode == VideoFilterMode.Regular;
    singleLocal |= (filterMode != VideoFilterMode.Bilinear && !compoundRegularFilter) || wideLocalMotion || highPrecision || overlapMotion ||
        searchBothPartitionReferences;
    if (searchBothPartitionReferences && bufferedGroup == 0 && references != 2)
        throw new ArgumentException("Searching both partition references requires --buffered-group or --references 2.");
    if ((reuseRepeats || reuseSimilarPictures) && bufferedOnly && !guardedBuffered)
        throw new ArgumentException("Frame reuse requires a low-delay encode.");
    if (optimizeInterChroma && bufferedOnly && !guardedBuffered)
        throw new ArgumentException("Chroma coefficient optimization requires a low-delay encode.");
    if (reuseVideoEntropy && bufferedOnly && !guardedBuffered)
        throw new ArgumentException("CDF reuse requires a low-delay encode.");
    if (compoundMode != CompoundEncodingMode.None)
    {
        bool mixed = compoundMode == CompoundEncodingMode.DifferenceWeighted && singleLocal;
        if (globalWarp && !guardedBuffered)
            throw new ArgumentException("Compound encoding does not support global warp.");
        if (!mixed && (singleLocal || localWarp || cdefStrength != 0 || chromaCdef != 0))
            throw new ArgumentException("Combining local vectors and CDEF with compound prediction requires the difference-weighted mode.");
    }
    if (compoundMode != CompoundEncodingMode.None &&
        (expandedTransforms || compoundMode != CompoundEncodingMode.DifferenceWeighted && (intraOnlyRefresh || allowTransformSplit)))
        throw new ArgumentException("This compound mode does not support intra-only refresh or the selected transforms.");
    if (compoundMode != CompoundEncodingMode.None && interAdaptiveQuantization != 0)
        throw new ArgumentException("Adaptive quantization for predicted pictures requires single-reference blocks.");
    if (compoundMode != CompoundEncodingMode.None && anchorAdaptiveQuantization != 0 &&
        !rollingLeafReferences && !(hierarchicalAnchors && compoundMode == CompoundEncodingMode.DifferenceWeighted))
        throw new ArgumentException("Adaptive anchor quantization requires single-reference blocks, rolling leaf references or hierarchical difference-weighted prediction.");
    if (anchorReuseLookahead && (!rollingLeafReferences || anchorAdaptiveQuantization == 0))
        throw new ArgumentException("Anchor reuse lookahead requires adaptive quantization with rolling leaf references.");
    if ((retainAnchors || hierarchicalAnchors || anchorQuantizerDelta != 0 || anchorNoiseFilter != 0 ||
        anchorAdaptiveQuantization != 0 || motionAnchorFilter != 0) && bufferedGroup == 0)
        throw new ArgumentException("Reference anchors require --buffered-group.");
    if (anchorDisplayTolerance != 0 && !hierarchicalAnchors)
        throw new ArgumentException("Approximate anchor display requires --hierarchical-anchors.");
    if (leafReferenceSpan != 0 && (!hierarchicalAnchors || anchorDisplayTolerance != 0))
        throw new ArgumentException("Rolling leaf references require --hierarchical-anchors and exact picture display.");
    if (retainedReferenceInterval > 1 && bufferedOnly)
        throw new ArgumentException("Retaining an older reference interval requires low-delay encoding.");
    if (temporalSeeds && bufferedOnly)
        throw new ArgumentException("Previous-picture motion seeds require low-delay encoding.");
    if ((bufferedOnly && !guardedBuffered && references != 1) || (bufferedGroup != 0 && statisticsPath is not null))
        throw new ArgumentException("Buffered encoding uses its own reference selection and does not report tile statistics.");
    if (cadenceQuantization && (bufferedGroup != 0 || statisticsPath is not null || interval is < 2 or > 120))
        throw new ArgumentException("Cadence quantization requires low-delay prediction, a key interval of 2 to 120 and no tile statistics.");
    using var video = new FileStream(ivfPath, FileMode.CreateNew, FileAccess.Write);
    var info = new Av1VideoInfo(width, height, fps, count);
    var guardRows = guardReportPath is null ? null : new System.Collections.Concurrent.ConcurrentQueue<Av1Ivf.GuardedGopResult>();
    if (cadenceQuantization)
    {
        int keyQ = Math.Clamp(q + keyQuantizerDelta, 1, 255);
        Av1Ivf.EncodeWithCadenceQuantization(raw, video, info, interval, (output, group, phase, offset) =>
        {
            int interQ = Math.Clamp(q + offset, Math.Max(1, keyQ - 63), Math.Min(255, keyQ + 63));
            EncodeLowDelay(raw, output, group, interQ, null, phase, keyQ - interQ);
        });
        return 0;
    }
    if (adaptiveLookahead)
    {
        if (parallelGops == 1) EncodeAdaptive(raw, video, info);
        else Av1Ivf.EncodeParallelGops(() => File.OpenRead(rawPath), video, info, interval, parallelGops, EncodeAdaptive);
        return 0;
    }
    if (bufferedOnly)
    {
        if (guardedBuffered)
        {
            if (parallelGops == 1) EncodeGuarded(raw, video, info);
            else Av1Ivf.EncodeParallelGops(() => File.OpenRead(rawPath), video, info, interval, parallelGops, EncodeGuarded);
            if (guardRows is not null)
            {
                using var report = new StreamWriter(new FileStream(guardReportPath!, FileMode.CreateNew));
                report.WriteLine("GopStart,Picture,BaselineBytes,BufferedBytes,BaselineSse,BufferedSse,Decision,Trial,Selected");
                foreach (var row in guardRows.OrderBy(row => row.Start).ThenBy(row => row.Trial))
                    for (int i = 0; i < row.Frames; i++)
                        report.WriteLine(FormattableString.Invariant(
                            $"{row.Start},{row.Start + i},{row.BaselineBytes},{row.CandidateBytes},{row.BaselineErrors?[i]},{row.CandidateErrors?[i]},{row.Decision},{row.Trial},{row.Selected}"));
            }
        }
        else EncodeBuffered(raw, video, info, q);
        return 0;
    }
    void EncodeGuarded(Stream input, Stream output, Av1VideoInfo segment) =>
        Av1Ivf.EncodeGuardedBufferedGops(input, output, segment, interval,
            (source, encoded, group) => EncodeLowDelay(source, encoded, group, bufferedReferenceQuantizer, null,
                trialKeyDelta: bufferedKeyQ - bufferedReferenceQuantizer),
            (source, encoded, group, reference) => EncodeBuffered(source, encoded, group, q, qualityReference: reference),
            guardRows is null ? null : guardRows.Enqueue,
            alternateAnchorDelta is int delta
                ? (source, encoded, group, reference) => EncodeBuffered(source, encoded, group, q,
                    qualityReference: reference, trialAnchorDelta: delta)
                : null);

    void EncodeAdaptive(Stream input, Stream output, Av1VideoInfo segment)
    {
        Av1Ivf.EncodeAdaptiveGops(input, output, segment, interval, (encoded, gop, prediction, offset) =>
        {
            int quantizer = Math.Clamp(q + offset, 1, 255);
            switch (prediction)
            {
                case Av1Ivf.GopPrediction.QuietLookahead:
                    EncodeBuffered(input, encoded, gop, Math.Min(255, quantizer + adaptiveLookaheadQuantizerDelta));
                    break;
                case Av1Ivf.GopPrediction.TexturedLookahead:
                    EncodeBuffered(input, encoded, gop, Math.Min(255, quantizer + 2), textured: true);
                    break;
                case Av1Ivf.GopPrediction.MixedLookahead:
                    EncodeBuffered(input, encoded, gop, quantizer, mixed: true);
                    break;
                default:
                    EncodeLowDelay(input, encoded, gop, quantizer, null);
                    break;
            }
        }, detectTexture: textureLookahead, comparePrediction: compareLookahead != 0, adjustAlternateQuantizer: compareLookahead == 2,
            compareMixed: compareMixedLookahead);
    }

    void EncodeBuffered(Stream input, Stream output, Av1VideoInfo segment, int quantizer, bool textured = false, bool mixed = false,
        IReadOnlyList<long>? qualityReference = null, int? trialAnchorDelta = null) =>
        Av1Ivf.EncodeBuffered(input, output, segment, quantizer, interval, textured ? 10 : bufferedGroup,
            mixed ? CompoundEncodingMode.DifferenceWeighted : compoundMode,
            singleLocal || mixed, localPartitionUnits, mixed ? VideoFilterMode.Switchable : filterMode,
            optimizeInter, deblockingStrength, cdefStrength, wideLocalMotion,
            localWarp, directionalKey || textured, chromaDelta, retainAnchors,
            mixed ? -42 : textured ? -48 : trialAnchorDelta ?? anchorQuantizerDelta,
            hierarchicalAnchors, refineRegularMotion, compareLocalWarp, optimizeInterTails, globalWarp && !mixed && !guardedBuffered, highPrecision,
            overlapMotion, refineLargeMotion, textured ? -24 : keyQuantizerDelta,
            intraOnlyRefresh || textured || mixed, expandedTransforms, allowTransformSplit, splitMediumTransforms, searchBothPartitionReferences,
            fullResolutionMotionCost, interDeadZone, extendedLocalMotion, chromaDeblocking, widerFineMotionSearch,
            adaptInterCoefficientRates, chromaCdef, anchorNoiseFilter, keyAdaptiveQuantization, searchKeyFrameModes && !textured,
            anchorDisplayTolerance, interAdaptiveQuantization, leafReferenceSpan, wienerRestoration,
            anchorAdaptiveQuantization, motionAnchorFilter, fastIntraRefresh, rollingLeafReferences, qualityReference,
            anchorReuseLookahead, refineHiddenAnchors, reuseBufferedPictures, bufferedPictureLoss, alignBufferedGroups,
            rateDistortionSkip: rateDistortionSkip);

    using var statistics = statisticsPath is null ? null :
        new StreamWriter(new FileStream(statisticsPath, FileMode.CreateNew, FileAccess.Write));
    statistics?.WriteLine("Frame,KeyFrame,PacketBytes,TileBytes,PartitionBits,MotionBits,SkipBits,IntraModeBits,YBits,UBits,VBits,YLevels,ULevels,VLevels,Blocks8,Blocks16,Skipped,ZeroResidual,Identity,Segment0,Segment1,Segment2,Segment3,Segment4,Segment5,Segment6,Segment7,Local16Blocks,Local32Blocks,RegularFilter,RepeatedFrame,OptimizedDct8,OptimizedDct16,OptimizedDct32,OlderLocalBlocks,DirectionalTransformBlocks,DeblockingLevel,CdefLevel,SplitTransformBlocks,WideLocalBlocks,WarpedBlocks,AlternateInterpolationBlocks,LargeSkippedBlocks,GlobalWarpBlocks,EighthPelBlocks,OverlappedBlocks,IntraOnlyFrame,ExtendedLocalBlocks");
    int frame = 0;
    void ReportStatistics(VideoEncodingStatistics s)
    {
        string prefix = FormattableString.Invariant(
            $"{frame++},{s.KeyFrame},{s.PacketBytes},{s.TileBytes},{s.PartitionBits:F3},{s.MotionBits:F3},{s.SkipBits:F3},{s.IntraModeBits:F3}");
        string residual = string.Join(',', s.ResidualBits.Select(bits => bits.ToString("F3", CultureInfo.InvariantCulture)));
        statistics!.WriteLine(FormattableString.Invariant(
            $"{prefix},{residual},{string.Join(',', s.NonzeroLevels)},{string.Join(',', s.BlocksBySize)},{s.SkippedBlocks},{s.ZeroResidualBlocks},{s.IdentityBlocks},{string.Join(',', s.MotionBlocks)},{s.Local16Blocks},{s.Local32Blocks},{s.RegularFilter},{s.RepeatedFrame},{string.Join(',', s.OptimizedDctBlocks)},{s.OlderLocalBlocks},{s.DirectionalTransformBlocks},{s.DeblockingLevel},{s.CdefLevel},{s.SplitTransformBlocks},{s.WideLocalBlocks},{s.WarpedBlocks},{s.AlternateInterpolationBlocks},{s.LargeSkippedBlocks},{s.GlobalWarpBlocks},{s.EighthPelBlocks},{s.OverlappedBlocks},{s.IntraOnlyFrame},{s.ExtendedLocalBlocks}"));
    }
    EncodeLowDelay(raw, video, info, q, statistics is null ? null : ReportStatistics);
    return 0;

    void EncodeLowDelay(Stream input, Stream output, Av1VideoInfo segment, int quantizer,
        Action<VideoEncodingStatistics>? reportStatistics, int cadencePhase = -1, int? trialKeyDelta = null) =>
        Av1Ivf.Encode(input, output, segment, quantizer, interval, references,
        reportStatistics, singleLocal, localPartitionUnits, filterMode, reuseRepeats, optimizeInter,
        expandedTransforms, deblockingStrength, cdefStrength, allowTransformSplit, wideLocalMotion, localWarp, directionalKey,
        chromaDelta, refineRegularMotion, retainedReferenceInterval, compareLocalWarp, optimizeInterTails,
        globalWarp, splitMediumTransforms, temporalSeeds, highPrecision, overlapMotion, refineLargeMotion, trialKeyDelta ?? keyQuantizerDelta,
        intraOnlyRefresh, fullResolutionMotionCost, interDeadZone, searchBothPartitionReferences, extendedLocalMotion,
        chromaDeblocking, widerFineMotionSearch, adaptInterCoefficientRates, chromaCdef, optimizeInterChroma, searchKeyFrameModes,
        reuseVideoEntropy, keyAdaptiveQuantization, interAdaptiveQuantization, wienerRestoration, reuseSimilarPictures,
        fastIntraRefresh, cadencePhase, farLocalMotion, rateDistortionSkip && !guardedBuffered, intraBlockRefresh);
}
if (args is ["decode", var sourceVideo, var destinationYuv])
{
    using var video = File.OpenRead(sourceVideo);
    using var raw = new FileStream(destinationYuv, FileMode.CreateNew, FileAccess.Write);
    Av1Ivf.Decode(video, raw);
    return 0;
}
if (args is ["--decode", var inputPath, var outputPath])
{
    using var input = File.OpenRead(inputPath);
    if (input.Length > AvifDecoder.MaximumFileBytes) throw new InvalidDataException("Input exceeds the decoder limit.");
    byte[] encoded = new byte[input.Length];
    input.ReadExactly(encoded);
    var image = AvifDecoder.DecodeRgb(encoded);
    using var destination = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write);
    destination.Write(Encoding.ASCII.GetBytes(FormattableString.Invariant($"P6\n{image.Width} {image.Height}\n255\n")));
    destination.Write(image.Pixels);
    return 0;
}
if (args.Length < 2 || args[0].StartsWith('-') || args[0] is "encode" or "decode" ||
    args.Length == 3 && args[2].StartsWith('-') && args[2] != "--transforms" ||
    args.Length > 3 && args is not [_, _, "--verify-directory" or "--verify-sources", _])
{
    Console.Error.WriteLine("Usage: AV1Sharp.Checks <output-directory> <ffmpeg-path> [input.ppm]");
    Console.Error.WriteLine("       AV1Sharp.Checks --decode <input.avif> <new-output.ppm>");
    Console.Error.WriteLine("       AV1Sharp.Checks encode <input.yuv> <new.ivf> --size WIDTHxHEIGHT [--fps N] [--qp N] [--keyint N] [--references N] [--statistics new.csv] [--buffered-group N] [--compound-skip 1] [--compound-residual 1|2|3|4|5|6]");
    Console.Error.WriteLine("       AV1Sharp.Checks decode <input.ivf> <new.yuv> | --info <input.ivf>");
    return 2;
}

string output = Path.GetFullPath(args[0]);
Directory.CreateDirectory(output);
string ffmpeg = args[1];
if (args.Length == 4 && args[2] == "--verify-directory")
{
    string[] files = Directory.GetFiles(Path.GetFullPath(args[3]), "*.avif").Order(StringComparer.Ordinal).ToArray();
    if (files.Length == 0) throw new ArgumentException("No AVIF files found.");
    int completed = 0;
    await Parallel.ForEachAsync(files, new ParallelOptions { MaxDegreeOfParallelism = 4 }, async (file, token) =>
    {
        byte[] managed = AvifDecoder.Decode(await File.ReadAllBytesAsync(file, token), out int width, out int height, out bool sub, out bool palette);
        if (palette) throw new InvalidDataException("Expected a transform fixture.");
        byte[] first = await DecodePlanes(file, "libdav1d", token, sub);
        byte[] second = await DecodePlanes(file, "libaom-av1", token, sub);
        Compare(file, width, height, first, managed);
        if (!first.AsSpan().SequenceEqual(second)) throw new InvalidOperationException("Independent decoders disagree.");
        int count = Interlocked.Increment(ref completed);
        if (count % 20 == 0 || count == files.Length) Console.WriteLine(FormattableString.Invariant($"Verified {count}/{files.Length} files with all three decoders."));
    });
    await File.WriteAllTextAsync(Path.Combine(output, "decoder-agreement.txt"), FormattableString.Invariant($"Verified {files.Length} AVIF files: managed, dav1d and libaom decoded identical planes.\n"));
    return 0;
}
if (args.Length == 4 && args[2] == "--verify-sources")
{
    string[] files = Directory.GetFiles(Path.GetFullPath(args[3]), "*.ppm").Order(StringComparer.Ordinal).ToArray();
    if (files.Length == 0) throw new ArgumentException("No PPM fixtures found.");
    foreach (string file in files)
    {
        (byte[] rgb, int width, int height) = ReadPpm(file);
        foreach (int quantizer in new[] { 40, 80 })
            await CheckTransform(Path.GetFileNameWithoutExtension(file) + $"-{quantizer}", rgb, width, height, quantizer, true, alternative: true, adaptation: 8, adaptiveRates: true, angles: true);
    }
    return 0;
}
ExpectRejected(() => AvifEncoder.EncodeRgb([], 0, 1));
ExpectRejected(() => AvifEncoder.EncodeRgb([], 1, -1));
ExpectRejected(() => AvifEncoder.EncodeRgb([], 513, 1));
ExpectRejected(() => AvifEncoder.EncodeRgb([], 1, 513));
ExpectRejected(() => AvifEncoder.EncodeRgb([], 1, 1));
ExpectRejected(() => AvifEncoder.EncodeRgb(new byte[3], 1, 1, new AvifEncoderOptions { Quantizer = 0 }));
ExpectRejected(() => AvifEncoder.EncodeRgb(new byte[3], 1, 1, new AvifEncoderOptions { Quantizer = 256 }));
ExpectRejected(() => AvifEncoder.EncodeRgb(new byte[3], 1, 1, new AvifEncoderOptions { ChromaQuantizerDelta = 64 }));
ExpectRejected(() => AvifEncoder.EncodeRgb(new byte[3], 1, 1, new AvifEncoderOptions { VChromaQuantizerDelta = -64 }));
ExpectRejected(() => AvifEncoder.EncodeRgb(new byte[3], 1, 1, new AvifEncoderOptions { RateDistortionStrength = double.NaN }));
ExpectRejected(() => AvifEncoder.EncodeRgb(new byte[3], 1, 1, new AvifEncoderOptions { AdaptiveQuantization = 33 }));
ExpectRejected(() => AvifEncoder.EncodeRgb(new byte[3], 1, 1, new AvifEncoderOptions { CdefStrength = 16 }));
ExpectRejected(() => AvifEncoder.EncodeRgb(new byte[3], 1, 1, new AvifEncoderOptions { DeblockingStrength = 64 }));
ExpectRejected(() => AvifEncoder.EncodeRgb(new byte[3], 1, 1, new AvifEncoderOptions { LumaDcQuantizerDelta = 64 }));
ExpectRejected(() => AvifEncoder.EncodeRgb(new byte[3], 1, 1, new AvifEncoderOptions { ChromaRateScale = double.NaN }));
ExpectRejected(() => AvifEncoder.EncodeFilterVariants(new byte[3], 1, 1, new(), (64, 0)));
CheckDecoderInputs();
if (args.Contains("--transforms", StringComparer.Ordinal))
{
    CheckMetadataAndAlpha(output);
    CheckGrid(output);
    CheckItemRelativeExtents(output);
    await CheckNativeLossless(output);
    await CheckLosslessSequence(output);
    await CheckLossySequence(output);
    await CheckTiledLosslessSequence(output);
    await CheckCompactSampleSizes(output);
    CheckSampleTransforms(output);
    await CheckNativeLayers(output);
    CheckLosslessCollection(output);
    CheckLosslessOverlay(output);
    CheckHdrMetadataAndLinearOutput(output);
    foreach (bool subsampled in new[] { false, true })
    {
        byte[] rgb = new byte[49 * 47 * 3];
        new Random(72).NextBytes(rgb);
        var options = new AvifEncoderOptions
        {
            ExtendedSearch = true,
            AdaptiveQuantization = 8,
            ChromaSubsampling = subsampled,
            VChromaQuantizerDelta = 12,
            ChromaRateScale = .65,
            EnableAdaptiveRateEstimation = true
        };
        (int Deblocking, int Cdef)[] filters = [(0, 2), (-1, 0), (16, 2)];
        byte[][] variants = AvifEncoder.EncodeFilterVariants(rgb, 49, 47, options, filters);
        for (int i = 0; i <= filters.Length; i++)
        {
            var settings = i == 0 ? options with { EnableFilters = false } :
                options with { DeblockingStrength = filters[i - 1].Deblocking, CdefStrength = filters[i - 1].Cdef };
            if (!variants[i].AsSpan().SequenceEqual(AvifEncoder.EncodeRgb(rgb, 49, 47, settings)))
                throw new InvalidOperationException("Reusing the tile changed the filtered output.");
        }
    }
    foreach ((int width, int height) in new[] { (1, 1), (8, 8), (9, 17), (24, 24), (31, 25), (64, 64), (65, 63), (127, 131) })
        foreach (bool subsampled in new[] { false, true })
        {
            var rgb = new byte[width * height * 3];
            for (int i = 0; i < rgb.Length; i += 3) { rgb[i] = 220; rgb[i + 1] = 90; rgb[i + 2] = 35; }
            await CheckTransform($"dct-flat-{width}x{height}-{subsampled}", rgb, width, height, 60, subsampled);
            var random = new Random(20261212);
            random.NextBytes(rgb);
            await CheckTransform($"dct-noise-{width}x{height}-{subsampled}", rgb, width, height, 60, subsampled);
        }
    foreach ((int width, int height) in new[] { (68, 84), (83, 67), (81, 69), (71, 74) })
    {
        byte[] rgb = new byte[width * height * 3];
        for (int i = 0; i < width * height; i++)
            rgb.AsSpan(i * 3, 3).Fill((byte)(80 + (i % width) / 3 + (i / width) / 4 + (i * 13 % 7)));
        await CheckTransform($"partial-{width}x{height}", rgb, width, height, 45, true, filtered: true, cdef: 5);
        foreach (bool sub in new[] { true, false })
            await CheckTransform($"fast-{width}x{height}-{sub}", rgb, width, height, 60, sub, filtered: true, fast: true);
        await CheckTransform($"strong-{width}x{height}", rgb, width, height, 55, false, filtered: true, cdef: 15, deblock: 63);
    }
    foreach (int quantizer in new[] { 1, 20, 120, 255 })
        foreach (int delta in new[] { -12, 12 })
        {
            byte[] rgb = new byte[48 * 40 * 3]; new Random(20261212).NextBytes(rgb);
            await CheckTransform($"dct-extremes-{quantizer}-{delta}", rgb, 48, 40, quantizer, true, chromaDelta: delta);
        }
    // Exercise smooth, grainy and high-contrast regions, including a partial superblock.
    {
        const int width = 131, height = 99;
        var rgb = new byte[width * height * 3];
        var random = new Random(85);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int value = x < 36 ? 85 : x < 79 ? 128 + random.Next(-9, 10) : ((x + y) % 8 < 4 ? 40 : 200);
                rgb.AsSpan((y * width + x) * 3, 3).Fill((byte)value);
            }
        foreach (int q in new[] { 1, 60, 255 })
            await CheckTransform($"fast-texture-{q}", rgb, width, height, q, true, filtered: true, fast: true);
    }
    foreach (bool alternative in new[] { false, true })
    {
        byte[] rgb = new byte[95 * 47 * 3]; new Random(20261212).NextBytes(rgb);
        await CheckTransform($"dct-filtered-{alternative}", rgb, 95, 47, 60, true, filtered: true, alternative: alternative);
        await CheckTransform($"dct-transforms-{alternative}", rgb, 95, 47, 60, false, alternative: alternative);
    }
    foreach (int adaptation in new[] { 4, 12, 32 })
        foreach (bool subsampled in new[] { false, true })
        {
            byte[] rgb = new byte[127 * 131 * 3];
            for (int y = 0; y < 131; y++)
                for (int x = 0; x < 127; x++)
                    for (int c = 0; c < 3; c++) rgb[(y * 127 + x) * 3 + c] = (byte)((x * (c + 1) + y + (x / 20 % 2 == 0 ? (x * y % 13) : 0)) % 256);
            await CheckTransform($"adaptive-{adaptation}-{subsampled}", rgb, 127, 131, 60, subsampled, alternative: true, adaptation: adaptation);
        }
    foreach (int vDelta in new[] { -63, 63 })
        foreach (bool filtered in new[] { false, true })
        {
            byte[] rgb = new byte[65 * 63 * 3]; new Random(20261212).NextBytes(rgb);
            await CheckTransform($"uv-{vDelta}-{filtered}", rgb, 65, 63, 60, true, filtered: filtered, chromaDelta: -8, alternative: true, adaptation: 8, vDelta: vDelta, cdef: 0, dcDelta: vDelta, adaptiveRates: true);
        }
    {
        byte[] rgb = new byte[512 * 509 * 3];
        for (int y = 0; y < 509; y++)
            for (int x = 0; x < 512; x++)
                for (int c = 0; c < 3; c++) rgb[(y * 512 + x) * 3 + c] = (byte)((x + y * (c + 1) + (x * y % 7)) % 256);
        await CheckTransform("maximum-texture", rgb, 512, 509, 80, true, alternative: true, adaptation: 12, adaptiveRates: true, angles: true);
    }
    {
        byte[] rgb = new byte[95 * 47 * 3]; new Random(20261212).NextBytes(rgb);
        await CheckTransform("public-defaults", rgb, 95, 47, 60, true, filtered: true, publicApi: true);
    }
    return 0;
}
if (args.Length > 2)
{
    string source = Path.GetFullPath(args[2]);
    if (new[] { Path.Combine(output, "input.avif"), Path.Combine(output, "input.rgb") }.Contains(source, StringComparer.OrdinalIgnoreCase))
        throw new ArgumentException("Input must be separate from generated output files.");
    (byte[] pixels, int width, int height) = ReadPpm(args[2]);
    await CheckTransform("input", pixels, width, height, 60, true, filtered: true);
}
else
{
    foreach ((int width, int height) in new[] { (1, 1), (7, 5), (8, 8), (9, 17), (16, 16), (63, 65), (64, 64), (65, 63), (127, 131), (400, 300), (512, 512) })
    {
        var rgb = new byte[width * height * 3];
        for (int i = 0; i < rgb.Length; i += 3) { rgb[i] = 220; rgb[i + 1] = 90; rgb[i + 2] = 35; }
        await Check($"flat-{width}x{height}", rgb, width, height, flat: true);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int i = (y * width + x) * 3;
                rgb[i] = (byte)(x * 255 / Math.Max(1, width - 1));
                rgb[i + 1] = (byte)(y * 255 / Math.Max(1, height - 1));
                rgb[i + 2] = (byte)((x + y) * 255 / Math.Max(1, width + height - 2));
            }
        await Check($"gradient-{width}x{height}", rgb, width, height, flat: false);
    }
    var random = new Random(20261212);
    foreach ((int width, int height) in new[] { (3, 509), (509, 3), (95, 47), (128, 129), (256, 256), (511, 509) })
    {
        var rgb = new byte[width * height * 3];
        random.NextBytes(rgb);
        await Check($"noise-{width}x{height}", rgb, width, height, flat: false);
    }
}
return 0;

async Task Check(string name, byte[] rgb, int width, int height, bool flat)
{
    string file = Path.Combine(output, name + ".avif");
    string decoded = Path.Combine(output, name + ".rgb");
    var timer = Stopwatch.StartNew();
    byte[] avif = AvifEncoder.EncodeRgbPalette(rgb, width, height, out byte[] reconstruction);
    Compare(name, width, height, reconstruction, AvifDecoder.DecodeRgb(avif).Pixels);
    double encodeMs = timer.Elapsed.TotalMilliseconds;
    await File.WriteAllBytesAsync(file, avif);
    byte[] actual = [];
    foreach (string decoder in new[] { "libdav1d", "libaom-av1" })
    {
        var start = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (string arg in new[] { "-nostdin", "-hide_banner", "-loglevel", "error", "-y", "-c:v", decoder, "-i", file, "-frames:v", "1", "-pix_fmt", "rgb24", "-f", "rawvideo", decoded }) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Decoder did not start.");
        Task<string> errors = process.StandardError.ReadToEndAsync();
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(entireProcessTree: true); throw; }
        string diagnostics = await errors;
        _ = await stdout;
        if (process.ExitCode != 0 || diagnostics.Length > 0) throw new InvalidOperationException($"{name}, {decoder}: {diagnostics}");
        actual = await File.ReadAllBytesAsync(decoded);
        if (actual.Length != rgb.Length) throw new InvalidOperationException("Decoded dimensions differ.");
        if (!reconstruction.AsSpan().SequenceEqual(actual)) throw new InvalidOperationException($"{decoder} differs from the selected palette pixels.");
        if (flat && !rgb.AsSpan().SequenceEqual(actual)) throw new InvalidOperationException("Flat colour did not round-trip exactly.");
    }
    double mse = rgb.Select((value, i) => (double)(value - actual[i]) * (value - actual[i])).Average();
    double psnr = mse == 0 ? 100 : 10 * Math.Log10(255 * 255 / mse);
    Console.WriteLine(FormattableString.Invariant($"{name}: {avif.Length} bytes, {encodeMs:F1} ms, RGB PSNR {psnr:F2} dB"));
}

static (byte[], int, int) ReadPpm(string path)
{
    if (new FileInfo(path).Length > 4 * 1024 * 1024) throw new InvalidDataException("PPM fixture exceeds four MiB.");
    byte[] data = File.ReadAllBytes(path);
    int position = 0;
    string Token()
    {
        while (position < data.Length)
        {
            if (data[position] == '#') { while (position < data.Length && data[position] != '\n') position++; }
            else if (char.IsWhiteSpace((char)data[position])) position++;
            else break;
        }
        int start = position;
        while (position < data.Length && !char.IsWhiteSpace((char)data[position])) position++;
        return System.Text.Encoding.ASCII.GetString(data.AsSpan(start, position - start));
    }
    if (Token() != "P6") throw new InvalidDataException("Expected binary RGB PPM (P6).");
    int width = int.Parse(Token(), CultureInfo.InvariantCulture);
    int height = int.Parse(Token(), CultureInfo.InvariantCulture);
    if (width is < 1 or > AvifEncoder.MaximumDimension || height is < 1 or > AvifEncoder.MaximumDimension)
        throw new InvalidDataException("Dimensions exceed the prototype limit.");
    if (Token() != "255") throw new InvalidDataException("Expected eight-bit components.");
    if (position == data.Length || !char.IsWhiteSpace((char)data[position])) throw new InvalidDataException("Missing pixel separator.");
    if (data[position++] == '\r' && position < data.Length && data[position] == '\n') position++;
    if (data.Length - position != checked(width * height * 3)) throw new InvalidDataException("Invalid pixel length.");
    return (data[position..], width, height);
}

static void ExpectRejected(Action action)
{
    try { action(); }
    catch (ArgumentException) { return; }
    throw new InvalidOperationException("An invalid image was accepted.");
}

async Task<byte[]> DecodePlanes(string path, string decoder, CancellationToken cancellationToken, bool sub)
    => await DecodeNativePlanes(path, decoder, cancellationToken, sub ? "yuv420p" : "yuv444p");

async Task<byte[]> DecodeNativePlanes(string path, string decoder, CancellationToken cancellationToken, string format,
    int videoStream = 0, int frameCount = 1, int? maximumBytes = null, bool nativeDimensions = false)
{
    var start = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
    string[] command = ["-nostdin", "-hide_banner", "-loglevel", "error", "-threads", "2", "-c:v", decoder,
        "-i", path, "-map", FormattableString.Invariant($"0:v:{videoStream}"), "-frames:v", frameCount.ToString(CultureInfo.InvariantCulture),
        "-fps_mode", "passthrough", "-pix_fmt", format, .. nativeDimensions ? new[] { "-noautoscale" } : [],
        "-f", "rawvideo", "pipe:1"];
    foreach (string argument in command) start.ArgumentList.Add(argument);
    using var process = Process.Start(start) ?? throw new InvalidOperationException("Decoder did not start.");
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
    timeout.CancelAfter(TimeSpan.FromSeconds(30));
    using var pixels = new MemoryStream();
    Task<string> errors = process.StandardError.ReadToEndAsync(timeout.Token);
    try
    {
        await process.StandardOutput.BaseStream.CopyToAsync(pixels, timeout.Token);
        await process.WaitForExitAsync(timeout.Token);
    }
    catch (OperationCanceledException) { process.Kill(entireProcessTree: true); throw; }
    string diagnostics = await errors;
    if (process.ExitCode != 0 || diagnostics.Length > 0) throw new InvalidOperationException("Independent AVIF decode failed: " + diagnostics);
    if (pixels.Length == 0 || pixels.Length > (maximumBytes ?? AvifEncoder.MaximumDimension * AvifEncoder.MaximumDimension * 6L * frameCount))
        throw new InvalidOperationException("Decoded dimensions exceed the experiment's bounds.");
    return pixels.ToArray();
}

async Task CheckLosslessSequence(string directory)
{
    const int width = 25, height = 17;
    var metadata = new AvifImageMetadata { PixelAspectRatio = new(4, 3) };
    var frames = new DecodedAvifFrame[3];
    long timestamp = 0;
    for (int i = 0; i < frames.Length; i++)
    {
        var samples = new byte[width * height * 3];
        var alpha = new byte[width * height];
        for (int j = 0; j < samples.Length; j++) samples[j] = (byte)((j * 17 + j / width + 18 * i) & 255);
        for (int j = 0; j < alpha.Length; j++) alpha[j] = (byte)((j * 13 + 19 * i) & 255);
        uint duration = (uint)(6 + i * 5);
        var image = new DecodedAvifPlanes(width, height, 8, false, false, 0, 1, 13, 6, true, samples) { Alpha = alpha, Metadata = metadata };
        frames[i] = new(image, timestamp, duration, true);
        timestamp += duration;
    }
    byte[] data = AvifEncoder.EncodeLosslessSequence(new(120, 2, frames));
    var decoded = AvifDecoder.DecodeSequence(data);
    if (decoded.Timescale != 120 || decoded.RepetitionCount != 2 || decoded.Frames.Count != frames.Length)
        throw new InvalidDataException("AVIF sequence timing did not round-trip.");
    for (int i = 0; i < frames.Length; i++)
    {
        var expected = frames[i];
        var actual = decoded.Frames[i];
        var seek = AvifDecoder.DecodeSequenceFrame(data, i);
        if (actual.Timestamp != expected.Timestamp || actual.Duration != expected.Duration || !actual.IsKeyFrame ||
            actual.Image.Metadata?.PixelAspectRatio != metadata.PixelAspectRatio ||
            seek.Image.Metadata?.PixelAspectRatio != metadata.PixelAspectRatio ||
            !actual.Image.Samples.AsSpan().SequenceEqual(expected.Image.Samples) ||
            !actual.Image.Alpha.AsSpan().SequenceEqual(expected.Image.Alpha) || seek.Timestamp != actual.Timestamp ||
            !seek.Image.Samples.AsSpan().SequenceEqual(actual.Image.Samples) || !seek.Image.Alpha.AsSpan().SequenceEqual(actual.Image.Alpha))
            throw new InvalidDataException("A lossless AVIF sequence frame changed during decoding.");
    }
    var still = AvifDecoder.DecodeNative(data);
    if (!still.Samples.AsSpan().SequenceEqual(frames[0].Image.Samples) || still.Metadata?.PixelAspectRatio != metadata.PixelAspectRatio)
        throw new InvalidDataException("The AVIF sequence cover changed.");
    string file = Path.Combine(directory, "lossless-sequence.avif");
    await File.WriteAllBytesAsync(file, data);
    foreach (string decoder in new[] { "libdav1d", "libaom-av1" })
    {
        byte[] allColor = await DecodeNativePlanes(file, decoder, CancellationToken.None, "yuv444p", 2, frames.Length);
        byte[] allAlpha = await DecodeNativePlanes(file, decoder, CancellationToken.None, "gray", 3, frames.Length);
        Compare(file, width, height, allColor, frames.SelectMany(frame => frame.Image.Samples).ToArray());
        Compare(file, width, height, allAlpha, frames.SelectMany(frame => frame.Image.Alpha!).ToArray());
    }
    var aperture = new AvifCrop(2, 4, 20, 12);
    var croppedFrames = frames.Select(frame => frame with
    {
        Image = frame.Image with { Metadata = metadata with { CleanAperture = aperture } }
    }).ToArray();
    byte[] cropped = AvifEncoder.EncodeLosslessSequence(new(120, 2, croppedFrames));
    var croppedCover = AvifDecoder.DecodeRgba(cropped);
    var croppedFrame = AvifDecoder.DecodeSequenceFrame(cropped, 2);
    if (croppedCover.Width != aperture.Width || croppedCover.Height != aperture.Height ||
        croppedFrame.Image.Metadata?.CleanAperture != aperture ||
        !croppedFrame.Image.Samples.AsSpan().SequenceEqual(frames[2].Image.Samples) ||
        !croppedFrame.Image.Alpha.AsSpan().SequenceEqual(frames[2].Image.Alpha))
        throw new InvalidDataException("AVIF sequence clean aperture or native planes changed.");
    string croppedFile = Path.Combine(directory, "lossless-sequence-aperture.avif");
    await File.WriteAllBytesAsync(croppedFile, cropped);
    byte[] cropColors = frames.SelectMany(frame => Crop(frame.Image.Samples, 3)).ToArray();
    byte[] cropAlpha = frames.SelectMany(frame => Crop(frame.Image.Alpha!, 1)).ToArray();
    foreach (string decoder in new[] { "libdav1d", "libaom-av1" })
    {
        byte[] allColor = await DecodeNativePlanes(croppedFile, decoder, CancellationToken.None, "yuv444p", 4, frames.Length);
        byte[] allAlpha = await DecodeNativePlanes(croppedFile, decoder, CancellationToken.None, "gray", 5, frames.Length);
        Compare(croppedFile, aperture.Width, aperture.Height, allColor, cropColors);
        Compare(croppedFile, aperture.Width, aperture.Height, allAlpha, cropAlpha);
    }
    foreach (var mirror in new AvifMirrorAxis?[] { null, AvifMirrorAxis.TopToBottom })
    {
        var orientedMetadata = metadata with
        {
            CleanAperture = aperture, CounterClockwiseQuarterTurns = 1, MirrorAxis = mirror, PixelAspectRatio = null
        };
        var orientedFrames = frames.Select(frame => frame with
        {
            Image = frame.Image with { Metadata = orientedMetadata }
        }).ToArray();
        byte[] oriented = AvifEncoder.EncodeLosslessSequence(new(120, 0, orientedFrames));
        var cover = AvifDecoder.DecodeRgba(oriented);
        var seek = AvifDecoder.DecodeSequenceFrame(oriented, 2).Image;
        if (cover.Width != aperture.Height || cover.Height != aperture.Width ||
            seek.Metadata?.CleanAperture != aperture ||
            seek.Metadata.CounterClockwiseQuarterTurns != (mirror is null ? 1 : 3) ||
            seek.Metadata.MirrorAxis != (mirror is null ? null : AvifMirrorAxis.LeftToRight) ||
            !seek.Samples.AsSpan().SequenceEqual(frames[2].Image.Samples) ||
            !seek.Alpha.AsSpan().SequenceEqual(frames[2].Image.Alpha))
            throw new InvalidDataException("AVIF sequence orientation or native planes changed.");
        string orientedFile = Path.Combine(directory, mirror is null ? "lossless-sequence-rotated.avif" : "lossless-sequence-mirrored.avif");
        await File.WriteAllBytesAsync(orientedFile, oriented);
        byte[] orientedColor = frames.SelectMany(frame => Rotate(frame.Image.Samples, 3, mirror.HasValue)).ToArray();
        byte[] orientedAlpha = frames.SelectMany(frame => Rotate(frame.Image.Alpha!, 1, mirror.HasValue)).ToArray();
        foreach (string decoder in new[] { "libdav1d", "libaom-av1" })
        {
            byte[] color = await DecodeNativePlanes(orientedFile, decoder, CancellationToken.None, "yuv444p", 4, frames.Length);
            byte[] alpha = await DecodeNativePlanes(orientedFile, decoder, CancellationToken.None, "gray", 5, frames.Length);
            Compare(orientedFile, aperture.Height, aperture.Width, color, orientedColor);
            Compare(orientedFile, aperture.Height, aperture.Width, alpha, orientedAlpha);
        }
    }
    string externalVideo = Path.Combine(directory, "external-sequence-source.ivf");
    string externalFile = Path.Combine(directory, "external-sequence-rotated.avif");
    await VideoChecks.GenerateIndependentVideo(ffmpeg, Path.GetFileName(externalVideo),
        ["-nostdin", "-v", "error", "-y", "-f", "lavfi", "-i", "testsrc=size=32x20:rate=5", "-frames:v", "3",
            "-pix_fmt", "yuv444p", "-c:v", "libaom-av1", "-threads", "1", "-cpu-used", "8", "-crf", "0", "-b:v", "0", "-g", "1",
            "-f", "ivf", externalVideo]);
    await VideoChecks.GenerateIndependentVideo(ffmpeg, Path.GetFileName(externalFile),
        ["-nostdin", "-v", "error", "-y", "-display_rotation", "90", "-i", externalVideo,
            "-map", "0:v:0", "-c:v", "copy", "-f", "avif", externalFile]);
    var external = AvifDecoder.DecodeSequence(await File.ReadAllBytesAsync(externalFile));
    if (external.Frames.Count != 3 || external.Frames.Any(frame => frame.Image.Width != 32 || frame.Image.Height != 20 ||
        frame.Image.Metadata?.CounterClockwiseQuarterTurns != 1 || frame.Image.Metadata.MirrorAxis is not null))
        throw new InvalidDataException("Independent AVIF sequence lost its track rotation.");
    byte[] externalSamples = external.Frames.SelectMany(frame => frame.Image.Samples).ToArray();
    foreach (string decoder in new[] { "libdav1d", "libaom-av1" })
        Compare(externalFile, 32, 20, await DecodeNativePlanes(externalVideo, decoder, CancellationToken.None, "yuv444p", frameCount: 3),
            externalSamples);
    Console.WriteLine("AVIF lossless sequence frame timing, colour and alpha matched.");

    IEnumerable<byte> Crop(byte[] samples, int planes)
    {
        for (int plane = 0; plane < planes; plane++)
            for (int row = aperture.Y; row < aperture.Y + aperture.Height; row++)
                for (int x = aperture.X; x < aperture.X + aperture.Width; x++)
                    yield return samples[plane * width * height + row * width + x];
    }

    IEnumerable<byte> Rotate(byte[] samples, int planes, bool mirror)
    {
        for (int plane = 0; plane < planes; plane++)
            for (int row = 0; row < aperture.Width; row++)
                for (int x = 0; x < aperture.Height; x++)
                    yield return samples[plane * width * height + (aperture.Y + x) * width +
                        aperture.X + (mirror ? row : aperture.Width - 1 - row)];
    }
}

async Task CheckLossySequence(string directory)
{
    const int width = 73, height = 65, depth = 10, keyInterval = 3;
    var frames = new DecodedAvifFrame[5];
    long timestamp = 0;
    int chroma = (width + 1) / 2 * ((height + 1) / 2);
    for (int i = 0; i < frames.Length; i++)
    {
        var samples = new byte[2 * (width * height + 2 * chroma)];
        var alpha = new byte[2 * width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int shifted = Math.Max(0, x - 2 * i);
                int sample = (shifted * 11 + y * 17 + (shifted / 8 + y / 8) * 90) & 1023;
                int offset = 2 * (y * width + x);
                System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(samples.AsSpan(offset), (ushort)sample);
                System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(alpha.AsSpan(offset), (ushort)((3 * x + 5 * y + 15 * i) & 1023));
            }
        for (int j = width * height; j < samples.Length / 2; j++) samples[2 * j + 1] = 2;
        var image = new DecodedAvifPlanes(width, height, depth, true, true, 0, 1, 13, 6, true, samples) { Alpha = alpha };
        uint duration = (uint)(4 + i);
        frames[i] = new(image, timestamp, duration, true);
        timestamp += duration;
    }
    byte[] data = AvifEncoder.EncodeLossySequence(new(120, 1, frames), 84, keyInterval);
    var decoded = AvifDecoder.DecodeSequence(data);
    if (decoded.Timescale != 120 || decoded.RepetitionCount != 1 || decoded.Frames.Count != frames.Length)
        throw new InvalidDataException("A lossy AVIF sequence changed its timeline.");
    for (int i = 0; i < frames.Length; i++)
    {
        var actual = decoded.Frames[i];
        var seek = AvifDecoder.DecodeSequenceFrame(data, i);
        if (actual.Timestamp != frames[i].Timestamp || actual.Duration != frames[i].Duration ||
            actual.IsKeyFrame != (i % keyInterval == 0) || actual.Image.BitDepth != depth ||
            !actual.Image.Alpha.AsSpan().SequenceEqual(frames[i].Image.Alpha) ||
            !seek.Image.Samples.AsSpan().SequenceEqual(actual.Image.Samples) ||
            !seek.Image.Alpha.AsSpan().SequenceEqual(actual.Image.Alpha))
            throw new InvalidDataException("A lossy AVIF sequence changed its sample format, alpha or seek result.");
    }
    var still = AvifDecoder.DecodeNative(data);
    if (!still.Samples.AsSpan().SequenceEqual(decoded.Frames[0].Image.Samples) ||
        still.Samples.AsSpan().SequenceEqual(frames[0].Image.Samples))
        throw new InvalidDataException("The lossy AVIF sequence cover differs from its first coded sample.");
    string file = Path.Combine(directory, "lossy-native-sequence.avif");
    await File.WriteAllBytesAsync(file, data);
    byte[] color = decoded.Frames.SelectMany(frame => frame.Image.Samples).ToArray();
    byte[] opacity = frames.SelectMany(frame => frame.Image.Alpha!).ToArray();
    foreach (string decoder in new[] { "libdav1d", "libaom-av1" })
    {
        Compare(file, width, height, await DecodeNativePlanes(file, decoder, CancellationToken.None, "yuv420p10le", 2, frames.Length), color);
        Compare(file, width, height, await DecodeNativePlanes(file, decoder, CancellationToken.None, "gray10le", 3, frames.Length), opacity);
    }
    Console.WriteLine($"AVIF native lossy sequence matched both decoders and retained lossless alpha. {data.Length} bytes.");
}

async Task CheckTiledLosslessSequence(string directory)
{
    const int width = 736, height = 416;
    int chroma = width * height / 4;
    var frames = new DecodedAvifFrame[3];
    long timestamp = 0;
    for (int i = 0; i < frames.Length; i++)
    {
        byte[] samples = new byte[(width * height + 2 * chroma) * 2];
        byte[] alpha = new byte[width * height * 2];
        for (int j = 0; j < samples.Length / 2; j++)
            BinaryPrimitives.WriteUInt16LittleEndian(samples.AsSpan(j * 2), (ushort)((j / 952 + j % 32 + 11 * i) % 1024));
        for (int j = 0; j < alpha.Length / 2; j++)
            BinaryPrimitives.WriteUInt16LittleEndian(alpha.AsSpan(j * 2), (ushort)(1023 - (j / 64 + 7 * i) % 256));
        uint duration = (uint)(4 + 2 * i);
        frames[i] = new(new(width, height, 10, true, true, 0, 1, 13, 6, true, samples) { Alpha = alpha },
            timestamp, duration, true);
        timestamp += duration;
    }

    var sequence = new DecodedAvifSequence(120, 1, frames);
    byte[] data = AvifEncoder.EncodeLosslessSequence(sequence, new Av1LosslessTileLayout(1, 1));
    byte[] uneven = AvifEncoder.EncodeLosslessSequence(sequence, new Av1LosslessTileLayout([4, 8], [3, 4]));
    var limits = new Av1VideoDecodeLimits(width, height);
    var decoded = AvifDecoder.DecodeSequence(data, limits);
    var cover = AvifDecoder.DecodeNative(data, new AvifNativeDecodeLimits(width, 2 * width * height));
    if (!cover.Samples.AsSpan().SequenceEqual(frames[0].Image.Samples) ||
        !cover.Alpha.AsSpan().SequenceEqual(frames[0].Image.Alpha))
        throw new InvalidDataException("The tiled AVIF sequence cover changed.");
    if (decoded.Timescale != sequence.Timescale || decoded.RepetitionCount != sequence.RepetitionCount ||
        decoded.Frames.Count != frames.Length)
        throw new InvalidDataException("Tiled AVIF sequence timing did not round-trip.");
    for (int i = 0; i < frames.Length; i++)
    {
        var actual = decoded.Frames[i];
        var seek = AvifDecoder.DecodeSequenceFrame(data, i, limits);
        if (actual.Timestamp != frames[i].Timestamp || actual.Duration != frames[i].Duration || !actual.IsKeyFrame ||
            actual.Image.BitDepth != 10 || seek.Timestamp != actual.Timestamp ||
            !actual.Image.Samples.AsSpan().SequenceEqual(frames[i].Image.Samples) ||
            !actual.Image.Alpha.AsSpan().SequenceEqual(frames[i].Image.Alpha) ||
            !seek.Image.Samples.AsSpan().SequenceEqual(actual.Image.Samples) ||
            !seek.Image.Alpha.AsSpan().SequenceEqual(actual.Image.Alpha))
            throw new InvalidDataException("Tiled AVIF sequence samples changed.");
    }

    string file = Path.Combine(directory, "lossless-tiled-sequence.avif");
    await File.WriteAllBytesAsync(file, data);
    foreach (string decoder in new[] { "libdav1d", "libaom-av1" })
    {
        byte[] color = await DecodeNativePlanes(file, decoder, CancellationToken.None, "yuv420p10le", 2, frames.Length);
        byte[] alpha = await DecodeNativePlanes(file, decoder, CancellationToken.None, "gray10le", 3, frames.Length);
        Compare(file, width, height, color, frames.SelectMany(frame => frame.Image.Samples).ToArray());
        Compare(file, width, height, alpha, frames.SelectMany(frame => frame.Image.Alpha!).ToArray());
    }
    if (!AvifDecoder.DecodeSequence(uneven, limits).Frames.SelectMany(frame => frame.Image.Samples)
        .SequenceEqual(frames.SelectMany(frame => frame.Image.Samples)))
        throw new InvalidDataException("Non-uniform tile spacing changed AVIF sequence samples.");
    Console.WriteLine("Tiled AVIF lossless sequence timing and native 10-bit colour and alpha matched.");

    byte[] lossy = AvifEncoder.EncodeLossySequence(sequence, 84, new Av1LosslessTileLayout([4, 8], [3, 4]));
    var reconstruction = AvifDecoder.DecodeSequence(lossy, limits);
    if (reconstruction.Frames.Any(frame => !frame.IsKeyFrame) ||
        !reconstruction.Frames.SelectMany(frame => frame.Image.Alpha!).SequenceEqual(frames.SelectMany(frame => frame.Image.Alpha!)))
        throw new InvalidDataException("The tiled lossy sequence changed its alpha or sync samples.");
    string lossyFile = Path.Combine(directory, "lossy-native-tiled-sequence.avif");
    await File.WriteAllBytesAsync(lossyFile, lossy);
    byte[] lossyColor = reconstruction.Frames.SelectMany(frame => frame.Image.Samples).ToArray();
    foreach (string decoder in new[] { "libdav1d", "libaom-av1" })
        Compare(lossyFile, width, height,
            await DecodeNativePlanes(lossyFile, decoder, CancellationToken.None, "yuv420p10le", 2, frames.Length), lossyColor);
    Console.WriteLine($"Tiled native lossy AVIF sequence matched both decoders. {lossy.Length} bytes.");

    byte[] predicted = AvifEncoder.EncodeLossySequence(sequence, 84, new Av1LosslessTileLayout([4, 8], [3, 4]), 2);
    var predictedFrames = AvifDecoder.DecodeSequence(predicted, limits).Frames;
    for (int i = 0; i < frames.Length; i++)
    {
        var actual = predictedFrames[i];
        var seek = AvifDecoder.DecodeSequenceFrame(predicted, i, limits);
        if (actual.Timestamp != frames[i].Timestamp || actual.Duration != frames[i].Duration || actual.IsKeyFrame != (i % 2 == 0) ||
            !actual.Image.Alpha.AsSpan().SequenceEqual(frames[i].Image.Alpha) ||
            !seek.Image.Samples.AsSpan().SequenceEqual(actual.Image.Samples))
            throw new InvalidDataException("Tiled predicted AVIF sequence timing or samples changed.");
    }
    string predictedFile = Path.Combine(directory, "lossy-native-tiled-inter-sequence.avif");
    await File.WriteAllBytesAsync(predictedFile, predicted);
    byte[] predictedColor = predictedFrames.SelectMany(frame => frame.Image.Samples).ToArray();
    foreach (string decoder in new[] { "libdav1d", "libaom-av1" })
    {
        Compare(predictedFile, width, height,
            await DecodeNativePlanes(predictedFile, decoder, CancellationToken.None, "yuv420p10le", 2, frames.Length), predictedColor);
        Compare(predictedFile, width, height,
            await DecodeNativePlanes(predictedFile, decoder, CancellationToken.None, "gray10le", 3, frames.Length),
            frames.SelectMany(frame => frame.Image.Alpha!).ToArray());
    }
    Console.WriteLine($"Tiled predicted AVIF sequence matched both decoders. {predicted.Length} bytes.");
}

async Task CheckCompactSampleSizes(string directory)
{
    const int width = 8, height = 8;
    var frames = Enumerable.Range(0, 5).Select(i =>
    {
        byte[] color = new byte[width * height * 3 / 2];
        byte[] opacity = new byte[width * height];
        Array.Fill(color, (byte)(100 + i));
        Array.Fill(opacity, (byte)(210 - i));
        return new DecodedAvifFrame(new(width, height, 8, true, true, 0, 1, 13, 6, true, color) { Alpha = opacity },
            i, 1, true);
    }).ToArray();
    var original = AvifEncoder.EncodeLosslessSequence(new(30, 0, frames));
    foreach (int bits in new[] { 8, 16 })
    {
        byte[] compact = ReplaceSampleSizes(original, bits);
        var decoded = AvifDecoder.DecodeSequence(compact);
        for (int i = 0; i < frames.Length; i++)
        {
            if (decoded.Frames[i].Timestamp != i || decoded.Frames[i].Duration != 1 ||
                !decoded.Frames[i].Image.Samples.AsSpan().SequenceEqual(frames[i].Image.Samples) ||
                !decoded.Frames[i].Image.Alpha.AsSpan().SequenceEqual(frames[i].Image.Alpha) ||
                !AvifDecoder.DecodeSequenceFrame(compact, i).Image.Samples.AsSpan().SequenceEqual(frames[i].Image.Samples))
                throw new InvalidDataException("A compact AVIF sample table changed timing or samples.");
        }
        string file = Path.Combine(directory, $"compact-sample-sizes-{bits}.avif");
        await File.WriteAllBytesAsync(file, compact);
        foreach (string decoder in new[] { "libdav1d", "libaom-av1" })
        {
            byte[] color = await DecodeNativePlanes(file, decoder, CancellationToken.None, "yuv420p", 2, frames.Length);
            byte[] alpha = await DecodeNativePlanes(file, decoder, CancellationToken.None, "gray", 3, frames.Length);
            Compare(file, width, height, color, frames.SelectMany(frame => frame.Image.Samples).ToArray());
            Compare(file, width, height, alpha, frames.SelectMany(frame => frame.Image.Alpha!).ToArray());
        }
    }

    byte[] nibbles = ReplaceSampleSizes(original, 4);
    var limits = new Av1VideoDecodeLimits(width, height);
    var directoryOnly = AvifSequenceReader.Read(nibbles, limits);
    if (!directoryOnly.Color.Samples.Select(sample => sample.Data.Length).SequenceEqual(Enumerable.Range(1, frames.Length)))
        throw new InvalidDataException("The compact nibble pairs were unpacked incorrectly.");
    var malformed = ReplaceSampleSizes(original, 4, badPadding: true);
    try { _ = AvifSequenceReader.Read(malformed, limits); }
    catch (InvalidDataException)
    {
        Console.WriteLine("Compact AVIF sample tables retained timing, colour and alpha. Invalid nibble padding was rejected.");
        return;
    }
    throw new InvalidDataException("A compact sample table with nonzero padding was accepted.");

    static byte[] ReplaceSampleSizes(byte[] source, int fieldBits, bool badPadding = false)
    {
        byte[] output = (byte[])source.Clone();
        Rewrite(new(0, output.Length));
        return output;

        void Rewrite(AvifItemReader.Range range)
        {
            var boxes = new AvifItemReader.Reader(output, range);
            while (!boxes.Empty)
            {
                var box = boxes.Box();
                if (box.Type is "moov" or "trak" or "mdia" or "minf" or "stbl")
                    Rewrite(box.Content);
                else if (box.Type == "stsz")
                {
                    Span<byte> data = output.AsSpan(box.Content.Start - 8, box.Content.Length + 8);
                    int count = BinaryPrimitives.ReadInt32BigEndian(data[16..]);
                    int[] lengths = new int[count];
                    for (int i = 0; i < count; i++) lengths[i] = fieldBits == 4 ? i + 1 :
                        BinaryPrimitives.ReadInt32BigEndian(data[(20 + 4 * i)..]);
                    int boxSize = 20 + (count * fieldBits + 7) / 8;
                    data.Clear();
                    BinaryPrimitives.WriteInt32BigEndian(data, boxSize);
                    "stz2"u8.CopyTo(data[4..]);
                    data[15] = (byte)fieldBits;
                    BinaryPrimitives.WriteInt32BigEndian(data[16..], count);
                    for (int i = 0; i < count; i++)
                    {
                        if (fieldBits == 4) data[20 + i / 2] |= (byte)(lengths[i] << (i % 2 == 0 ? 4 : 0));
                        else if (fieldBits == 8) data[20 + i] = checked((byte)lengths[i]);
                        else BinaryPrimitives.WriteUInt16BigEndian(data[(20 + i * 2)..], checked((ushort)lengths[i]));
                    }
                    if (badPadding) data[boxSize - 1] |= 1;
                    BinaryPrimitives.WriteInt32BigEndian(data[boxSize..], data.Length - boxSize);
                    "free"u8.CopyTo(data[(boxSize + 4)..]);
                }
            }
        }
    }
}

static void CheckHdrMetadataAndLinearOutput(string directory)
{
    var metadata = new AvifImageMetadata
    {
        ContentLightLevel = new(1000, 400),
        MasteringDisplay = new(new(8500, 39850), new(6550, 2300), new(35400, 14600), new(15635, 16450), 10_000_000, 50)
    };
    byte[] samples = [0, 0, 0, 2, 255, 3];
    var native = new DecodedAvifPlanes(3, 1, 10, true, true, 0, 9, 16, 9, true, samples) { Monochrome = true, Metadata = metadata };
    byte[] pq = AvifEncoder.EncodeLossless(native);
    File.WriteAllBytes(Path.Combine(directory, "pq-hdr-metadata.avif"), pq);
    var linear = AvifDecoder.DecodeLinearRgb(pq);
    if (linear.Scale != AvifLinearRgbScale.CandelasPerSquareMetre || linear.ColorPrimaries != 9 ||
        linear.Metadata.ContentLightLevel != metadata.ContentLightLevel || linear.Metadata.MasteringDisplay != metadata.MasteringDisplay ||
        linear.Pixels[0] != 0 || Math.Abs(linear.Pixels[3] - 92.6985) > .005 || linear.Pixels[6] != 10000)
        throw new InvalidDataException("PQ transfer or HDR metadata changed.");
    var hlg = AvifDecoder.DecodeLinearRgb(AvifEncoder.EncodeLossless(native with { TransferCharacteristics = 18 }));
    if (hlg.Scale != AvifLinearRgbScale.Relative || hlg.Pixels[0] != 0 ||
        Math.Abs(hlg.Pixels[3] - .0834964) > .00001 || Math.Abs(hlg.Pixels[6] - 1) > .00001)
        throw new InvalidDataException("HLG transfer changed.");
}

static void CheckLosslessOverlay(string directory)
{
    const int width = 8, height = 6;
    var blue = Color(5, 3, 0, 0, 255);
    var red = Color(4, 3, 255, 0, 0) with { Alpha = [255, 0, 255, 0, 255, 0, 0, 255, 255, 0, 255, 255] };
    byte[] overlay = AvifEncoder.EncodeLosslessOverlay(width, height, [new(blue, -1, 1), new(red, 2, 2)],
        new(0, ushort.MaxValue, 0, ushort.MaxValue));
    File.WriteAllBytes(Path.Combine(directory, "lossless-overlay.avif"), overlay);
    var display = AvifDecoder.DecodeRgba(overlay);
    var items = AvifDecoder.ReadItemDirectory(overlay);
    if (display.Width != width || display.Height != height || !items.Items.Any(item => item.Id == items.PrimaryItemId && item.Type == "iovl") ||
        !items.Relationships.Contains(new("dimg", items.PrimaryItemId, 1)) || !items.Relationships.Contains(new("dimg", items.PrimaryItemId, 2)))
        throw new InvalidDataException("AVIF overlay geometry or item links changed.");
    for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            byte[] expected = (x, y) switch
            {
                (>= 2 and <= 5, >= 2 and <= 4) when red.Alpha![(y - 2) * 4 + x - 2] == 255 => [255, 0, 0, 255],
                (< 4, >= 1 and <= 3) => [0, 0, 255, 255],
                _ => [0, 255, 0, 255]
            };
            if (!display.Pixels.AsSpan((y * width + x) * 4, 4).SequenceEqual(expected))
                throw new InvalidDataException("AVIF overlay clipping, fill or transparency changed.");
        }

    var half = Color(1, 1, 255, 0, 0) with { Alpha = [128] };
    byte[] wide = AvifEncoder.EncodeLosslessOverlay(2, 1, [new(half, 0, 0), new(red, 40000, -50000)],
        AvifOverlayBackground.Transparent);
    File.WriteAllBytes(Path.Combine(directory, "lossless-overlay-wide.avif"), wide);
    if (!AvifDecoder.DecodeRgba(wide).Pixels.AsSpan().SequenceEqual(new byte[] { 255, 0, 0, 128, 0, 0, 0, 0 }) ||
        AvifDecoder.DecodeNative(wide, new(8, 28)).Alpha is not [128, 0])
        throw new InvalidDataException("AVIF overlay partial alpha or wide offsets changed.");
    bool budgetRejected = false;
    try { AvifDecoder.DecodeNative(wide, new(8, 27)); }
    catch (InvalidDataException) { budgetRejected = true; }
    if (!budgetRejected) throw new InvalidDataException("AVIF overlay exceeded the decoded-pixel budget.");
    ExpectRejected(() => AvifEncoder.EncodeLosslessOverlay(2, 1, [new(half, 0, 0), new(blue with { ColorPrimaries = 9 }, 0, 0)],
        AvifOverlayBackground.Transparent));
    var layerMetadata = new AvifImageMetadata { PixelAspectRatio = new(6, 4), CounterClockwiseQuarterTurns = 1 };
    var canvasMetadata = new AvifImageMetadata { PixelAspectRatio = new(3, 2), MirrorAxis = AvifMirrorAxis.LeftToRight };
    byte[] oriented = AvifEncoder.EncodeLosslessOverlay(4, 5, [new(blue with { Metadata = layerMetadata }, 0, 0)],
        AvifOverlayBackground.Transparent, canvasMetadata);
    var orientedImage = AvifDecoder.DecodeRgba(oriented);
    if (orientedImage.Metadata.PixelAspectRatio != canvasMetadata.PixelAspectRatio ||
        !orientedImage.Pixels.AsSpan(0, 8).SequenceEqual(new byte[] { 0, 0, 0, 0, 0, 0, 255, 255 }))
        throw new InvalidDataException("AVIF overlay layer and canvas geometry or pixel aspect ratio changed.");
    ExpectRejected(() => AvifEncoder.EncodeLosslessOverlay(4, 5, [new(blue, 0, 0)],
        AvifOverlayBackground.Transparent, canvasMetadata));
    Console.WriteLine("AVIF overlay item links, signed offsets, clipping and alpha compositing matched.");

    static DecodedAvifPlanes Color(int width, int height, byte red, byte green, byte blue) =>
        new(width, height, 8, false, false, 0, 1, 13, 0, true,
            [.. Enumerable.Repeat(green, width * height), .. Enumerable.Repeat(blue, width * height),
                .. Enumerable.Repeat(red, width * height)]);
}

static void CheckLosslessCollection(string directory)
{
    var cover = Mono(41, 31, 17) with
    {
        Alpha = Enumerable.Range(0, 41 * 31).Select(i => (byte)(13 * i / 5)).ToArray()
    };
    var alternate = Mono(43, 35, 29);
    var thumbnail = Mono(17, 15, 41);
    var depth = Mono(41, 31, 53) with
    {
        Metadata = new() { Xmp = Encoding.UTF8.GetBytes("<depth/>") }
    };
    byte[] encoded = AvifEncoder.EncodeLosslessCollection(
        [new(alternate), new(cover), new(thumbnail, AvifCollectionRelationship.Thumbnail, 1),
            new(depth, AvifCollectionRelationship.Depth, 1)], primaryIndex: 1);
    File.WriteAllBytes(Path.Combine(directory, "lossless-collection.avif"), encoded);
    var items = AvifDecoder.ReadItemDirectory(encoded);
    if (items.PrimaryItemId != 2 || !items.Relationships.Contains(new("thmb", 3, 2)) ||
        !items.Relationships.Contains(new("auxl", 4, 2)) ||
        !items.Items.Any(item => item.Id == 3 && item.Hidden) || !items.Items.Any(item => item.Id == 4 && item.Hidden))
        throw new InvalidDataException("AVIF collection links or primary item changed.");
    Verify(cover, AvifDecoder.DecodeNative(encoded));
    Verify(alternate, AvifDecoder.DecodeNativeItem(encoded, 1));
    Verify(thumbnail, AvifDecoder.DecodeNativeItem(encoded, 3));
    Verify(depth, AvifDecoder.DecodeNativeItem(encoded, 4));
    Console.WriteLine("AVIF lossless collection item links, alpha and metadata matched.");

    var left = cover;
    var right = Mono(left.Width, left.Height, 71);
    byte[] stereo = AvifEncoder.EncodeLosslessStereoPair(left, right, rightIsPrimary: true);
    var directoryInfo = AvifDecoder.ReadItemDirectory(stereo);
    if (directoryInfo.PrimaryItemId != 2 || directoryInfo.Groups is not [{ Type: "ster", EntityIds: [1, 2] }] ||
        directoryInfo.Items.Count(item => !item.Hidden) != 2)
        throw new InvalidDataException("AVIF stereo grouping or left-to-right order changed.");
    Verify(left, AvifDecoder.DecodeNativeItem(stereo, 1));
    Verify(right, AvifDecoder.DecodeNativeItem(stereo, 2));
    Verify(right, AvifDecoder.DecodeNative(stereo));
    File.WriteAllBytes(Path.Combine(directory, "lossless-stereo.avif"), stereo);

    static DecodedAvifPlanes Mono(int width, int height, int seed) =>
        new(width, height, 8, true, true, 0, 2, 2, 2, true,
            Enumerable.Range(0, width * height).Select(i => (byte)(seed + i * 7 / 4)).ToArray()) { Monochrome = true };

    static void Verify(DecodedAvifPlanes expected, DecodedAvifPlanes actual)
    {
        if (actual.Width != expected.Width || actual.Height != expected.Height ||
            !actual.Samples.AsSpan().SequenceEqual(expected.Samples) || !actual.Alpha.AsSpan().SequenceEqual(expected.Alpha) ||
            !(actual.Metadata?.Xmp).AsSpan().SequenceEqual(expected.Metadata?.Xmp))
            throw new InvalidDataException("A managed AVIF collection item changed its samples or metadata.");
    }
}

async Task CheckNativeLayers(string directory)
{
    var low = Layer(31, 23);
    var high = Layer(65, 53);
    byte[] encoded = AvifEncoder.EncodeLosslessLayers([low, high]);
    File.WriteAllBytes(Path.Combine(directory, "lossless-layers.avif"), encoded);
    Verify(low, AvifDecoder.DecodeNativeLayer(encoded, 0));
    Verify(high, AvifDecoder.DecodeNativeLayer(encoded, 1));
    Verify(high, AvifDecoder.DecodeNative(encoded));

    byte[] lossy = AvifEncoder.EncodeLossyLayers([low, high], 84);
    var lowReconstruction = AvifDecoder.DecodeNativeLayer(lossy, 0);
    var highReconstruction = AvifDecoder.DecodeNativeLayer(lossy, 1);
    if (lowReconstruction.Width != low.Width || lowReconstruction.Height != low.Height ||
        !lowReconstruction.Alpha.AsSpan().SequenceEqual(low.Alpha) || !highReconstruction.Alpha.AsSpan().SequenceEqual(high.Alpha) ||
        highReconstruction.Samples.AsSpan().SequenceEqual(high.Samples))
        throw new InvalidDataException("Native lossy AVIF layers changed display geometry or alpha.");
    Verify(highReconstruction, AvifDecoder.DecodeNative(lossy));
    string file = Path.Combine(directory, "lossy-native-layers.avif");
    await File.WriteAllBytesAsync(file, lossy);
    var items = AvifItemReader.Read(lossy);
    string first = Path.Combine(directory, "lossy-native-first-layer.ivf");
    WriteIndependentPicture(first, items.Primary.Tiles.Single().Data, low.Width, low.Height, highest: false);
    string highest = Path.Combine(directory, "lossy-native-highest-layer.ivf");
    WriteIndependentPicture(highest, items.Primary.Tiles.Single().Data, high.Width, high.Height);
    string highestAlpha = Path.Combine(directory, "lossy-native-highest-layer-alpha.ivf");
    WriteIndependentPicture(highestAlpha, items.Alpha!.Tiles.Single().Data, high.Width, high.Height);
    foreach (string decoder in new[] { "libdav1d", "libaom-av1" })
    {
        Compare(first, low.Width, low.Height, await DecodeNativePlanes(first, decoder, CancellationToken.None, "gbrp"),
            lowReconstruction.Samples);
        Compare(highest, high.Width, high.Height, await DecodeNativePlanes(highest, decoder, CancellationToken.None, "gbrp"),
            highReconstruction.Samples);
        Compare(highestAlpha, high.Width, high.Height, await DecodeNativePlanes(highestAlpha, decoder, CancellationToken.None, "gray"),
            high.Alpha!);
    }
    Console.WriteLine($"Native lossy AVIF layers preserved alpha. {lossy.Length} bytes.");

    var middle = Layer(49, 39);
    byte[] dependent = AvifEncoder.EncodeLossyLayers([low, middle, high], 84, predictEnhancementLayers: true);
    var layers = Enumerable.Range(0, 3).Select(i => AvifDecoder.DecodeNativeLayer(dependent, i)).ToArray();
    Verify(lowReconstruction, layers[0]);
    Verify(layers[2], AvifDecoder.DecodeNative(dependent));
    if (layers[1].Width != middle.Width || layers[1].Height != middle.Height ||
        !layers[1].Alpha.AsSpan().SequenceEqual(middle.Alpha) || !layers[2].Alpha.AsSpan().SequenceEqual(high.Alpha))
        throw new InvalidDataException("A dependent AVIF layer changed its geometry or alpha.");
    await File.WriteAllBytesAsync(Path.Combine(directory, "lossy-native-dependent-layers.avif"), dependent);
    var dependentItems = AvifItemReader.Read(dependent);
    string dependentVideo = Path.Combine(directory, "lossy-native-dependent-layers.ivf");
    WriteDependentPictures(dependentVideo, dependentItems.Primary.Tiles.Single().Data, high.Width, high.Height, layers.Length);
    byte[] expected = layers.SelectMany(layer => layer.Samples).ToArray();
    foreach (string decoder in new[] { "libdav1d", "libaom-av1" })
        Compare(dependentVideo, high.Width, high.Height,
            await DecodeNativePlanes(dependentVideo, decoder, CancellationToken.None, "gbrp", frameCount: 3, nativeDimensions: true), expected);
    Console.WriteLine($"Three dependent AVIF layers matched both decoders. {dependent.Length} bytes.");

    var lowerNative = HighPrecisionLayer(23, 15);
    var higherNative = HighPrecisionLayer(55, 37);
    byte[] professional = AvifEncoder.EncodeLossyLayers([lowerNative, higherNative], 92, predictEnhancementLayers: true);
    var nativeLayer = AvifDecoder.DecodeNativeLayer(professional, 1);
    if (nativeLayer.BitDepth != 12 || !nativeLayer.SubsamplingX || nativeLayer.SubsamplingY ||
        !nativeLayer.Alpha.AsSpan().SequenceEqual(higherNative.Alpha))
        throw new InvalidDataException("A dependent Professional AVIF changed its native depth or chroma layout.");
    await File.WriteAllBytesAsync(Path.Combine(directory, "lossy-dependent-layers-pro12.avif"), professional);
    string professionalVideo = Path.Combine(directory, "lossy-dependent-layers-pro12.ivf");
    WriteDependentPictures(professionalVideo, AvifItemReader.Read(professional).Primary.Tiles.Single().Data,
        higherNative.Width, higherNative.Height, 2);
    byte[] nativeExpected = [.. AvifDecoder.DecodeNativeLayer(professional, 0).Samples, .. nativeLayer.Samples];
    foreach (string decoder in new[] { "libdav1d", "libaom-av1" })
        Compare(professionalVideo, higherNative.Width, higherNative.Height,
            await DecodeNativePlanes(professionalVideo, decoder, CancellationToken.None, "yuv422p12le", frameCount: 2, nativeDimensions: true),
            nativeExpected);
    Console.WriteLine($"Dependent Professional 12-bit AVIF layers matched both decoders. {professional.Length} bytes.");

    static void WriteDependentPictures(string path, ReadOnlySpan<byte> payload, int width, int height, int count)
    {
        var sequence = Av1Obu.Read(ref payload);
        using var output = File.Create(path);
        Av1Ivf.WriteHeader(output, new Av1VideoInfo(width, height, 30, count));
        for (int i = 0; i < count; i++)
        {
            var frame = Av1Obu.Read(ref payload);
            if (frame.SpatialId != i || frame.Payload.IsEmpty || frame.Payload[0] >> 4 != (i == 0 ? 1 : 3))
                throw new InvalidDataException("The layered AVIF did not code the enhancement pictures as inter.");
            byte[] header = i == 0 ? AvifEncoder.Obu(1, sequence.Payload.ToArray()) : [];
            Av1Ivf.WritePacket(output, i, [0x12, 0, .. header, .. AvifEncoder.Obu(6, frame.Payload.ToArray())]);
        }
    }

    static DecodedAvifPlanes HighPrecisionLayer(int width, int height)
    {
        int area = width * height, chroma = (width + 1) / 2 * height;
        var color = new byte[2 * (area + 2 * chroma)];
        var opacity = new byte[2 * area];
        for (int i = 0; i < color.Length / 2; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(color.AsSpan(i * 2), (ushort)(1024 + (i * 11 + i / width * 19) % 2048));
        for (int i = 0; i < area; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(opacity.AsSpan(i * 2), (ushort)(64 + i * 19 % 4012));
        return new(width, height, 12, true, false, 0, 1, 13, 6, true, color) { Alpha = opacity };
    }

    static void WriteIndependentPicture(string path, ReadOnlySpan<byte> layers, int width, int height, bool highest = true)
    {
        var sequence = Av1Obu.Read(ref layers);
        var frame = Av1Obu.Read(ref layers);
        if (highest) frame = Av1Obu.Read(ref layers);
        using var output = File.Create(path);
        Av1Ivf.WriteHeader(output, new Av1VideoInfo(width, height, 30, 1));
        Av1Ivf.WritePacket(output, 0,
            [0x12, 0, .. AvifEncoder.Obu(1, sequence.Payload.ToArray()), .. AvifEncoder.Obu(6, frame.Payload.ToArray())]);
    }

    static DecodedAvifPlanes Layer(int width, int height)
    {
        int area = width * height;
        var color = new byte[area * 3];
        var alpha = new byte[area];
        for (int i = 0; i < area; i++)
        {
            color[i] = (byte)(115 + i % width / 2);
            color[i + area] = (byte)(80 + i % 53);
            color[i + area * 2] = (byte)(37 + i / width * 3);
            alpha[i] = (byte)(35 + i % width * 2 + i / width);
        }
        return new(width, height, 8, false, false, 0, 1, 13, 0, true, color) { Alpha = alpha };
    }

    static void Verify(DecodedAvifPlanes expected, DecodedAvifPlanes decoded)
    {
        if (decoded.Width != expected.Width || decoded.Height != expected.Height ||
            !decoded.Samples.AsSpan().SequenceEqual(expected.Samples) || !decoded.Alpha.AsSpan().SequenceEqual(expected.Alpha))
            throw new InvalidDataException("A managed lossless AVIF layer changed its geometry or samples.");
    }
}

static void CheckSampleTransforms(string directory)
{
    const int width = 32, height = 24;
    var samples = new byte[width * height * 6];
    var alpha = new byte[width * height * 2];
    for (int i = 0; i < samples.Length / 2; i++)
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(samples.AsSpan(2 * i), unchecked((ushort)(i * 197 + 2721)));
    for (int i = 0; i < alpha.Length / 2; i++)
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(alpha.AsSpan(2 * i), unchecked((ushort)(i * 131 + 106)));
    var image = new DecodedAvifPlanes(width, height, 16, false, false, 0, 1, 13, 0, true, samples) { Alpha = alpha };
    byte[] encoded = AvifEncoder.EncodeLossless(image);
    var decoded = AvifDecoder.DecodeNative(encoded);
    if (decoded.BitDepth != 16 || !decoded.Samples.AsSpan().SequenceEqual(samples) || !decoded.Alpha.AsSpan().SequenceEqual(alpha))
        throw new InvalidDataException("A sixteen-bit AVIF sample transform changed a source sample.");
    File.WriteAllBytes(Path.Combine(directory, "lossless-sample-transform.avif"), encoded);
    Console.WriteLine($"Sixteen-bit transform SHA256={Convert.ToHexString(SHA256.HashData([.. samples, .. alpha]))}");
}

async Task CheckNativeLossless(string directory)
{
    const int width = 39, height = 27;
    foreach (int depth in new[] { 8, 10, 12 })
        foreach (var (subX, subY, monochrome, sampling) in new[]
        {
            (true, true, true, "gray"), (true, true, false, "yuv420p"), (true, false, false, "yuv422p"), (false, false, false, "yuv444p")
        })
        {
            int bytes = depth == 8 ? 1 : 2;
            int chroma = (subX ? (width + 1) / 2 : width) * (subY ? (height + 1) / 2 : height);
            byte[] samples = GenerateSamples(width * height + (monochrome ? 0 : 2 * chroma), 5, depth);
            byte[]? alpha = monochrome || depth == 8 ? null : GenerateSamples(width * height, 17, depth);
            var source = new DecodedAvifPlanes(width, height, depth, subX, subY, 0, 1, 13, 6, false, samples)
                { Monochrome = monochrome, Alpha = alpha };
            byte[] encoded = AvifEncoder.EncodeLossless(source);
            var decoded = AvifDecoder.DecodeNative(encoded);
            if (decoded.Width != width || decoded.Height != height || decoded.BitDepth != depth ||
                decoded.SubsamplingX != subX || decoded.SubsamplingY != subY || decoded.Monochrome != monochrome || decoded.FullRange ||
                !decoded.Samples.AsSpan().SequenceEqual(samples) || !(decoded.Alpha ?? []).AsSpan().SequenceEqual(alpha ?? []))
                throw new InvalidDataException($"Native lossless {sampling} at {depth} bits changed samples or metadata.");
            var rgba = AvifDecoder.DecodeRgba(encoded);
            if (rgba is not { Width: width, Height: height } || rgba.Pixels.Length != 4 * width * height || samples.Length % bytes != 0)
                throw new InvalidDataException("Incorrect native lossless display geometry.");

            string format = depth == 8 ? sampling : FormattableString.Invariant($"{sampling}{depth}le");
            string file = Path.Combine(directory, $"lossless-{format}.avif");
            await File.WriteAllBytesAsync(file, encoded);
            foreach (string decoder in new[] { "libdav1d", "libaom-av1" })
                Compare(file, width, height, await DecodeNativePlanes(file, decoder, CancellationToken.None, format), samples);
            Console.WriteLine($"{format} lossless SHA256={Convert.ToHexString(SHA256.HashData(samples))}");
            byte[] lossy = AvifEncoder.EncodeLossyNative(source, 84);
            var reconstruction = AvifDecoder.DecodeNative(lossy);
            if (lossy.Length >= encoded.Length || reconstruction.Samples.AsSpan().SequenceEqual(samples) ||
                !(reconstruction.Alpha ?? []).AsSpan().SequenceEqual(alpha ?? []))
                throw new InvalidDataException($"Native lossy {format} failed to compress the colour while preserving alpha.");
            string lossyFile = Path.Combine(directory, $"lossy-native-{format}.avif");
            await File.WriteAllBytesAsync(lossyFile, lossy);
            foreach (string decoder in new[] { "libdav1d", "libaom-av1" })
                Compare(lossyFile, width, height, await DecodeNativePlanes(lossyFile, decoder, CancellationToken.None, format),
                    reconstruction.Samples);
            Console.WriteLine($"{format} lossy native {lossy.Length} vs {encoded.Length} bytes");
        }

    const int wideWidth = 4353, wideHeight = 129, wideDepth = 10;
    int luma = wideWidth * wideHeight;
    int wideChroma = ((wideWidth + 1) / 2) * ((wideHeight + 1) / 2);
    byte[] wideSamples = GenerateSamples(luma + 2 * wideChroma, 11, wideDepth);
    byte[] wideAlpha = GenerateSamples(luma, 17, wideDepth);
    var wide = new DecodedAvifPlanes(wideWidth, wideHeight, wideDepth, true, true, 0, 1, 13, 6, false, wideSamples)
        { Alpha = wideAlpha };
    byte[] wideFile = AvifEncoder.EncodeLossless(wide, new Av1LosslessTileLayout(1, 1));
    var limits = new AvifNativeDecodeLimits(wideWidth, luma * 2);
    var decodedWide = AvifDecoder.DecodeNative(wideFile, limits);
    if (decodedWide.Width != wideWidth || decodedWide.Height != wideHeight || decodedWide.BitDepth != wideDepth ||
        !decodedWide.Samples.AsSpan().SequenceEqual(wideSamples) || !decodedWide.Alpha.AsSpan().SequenceEqual(wideAlpha))
        throw new InvalidDataException("A wide tiled lossless AVIF changed the colour or alpha planes.");
    string widePath = Path.Combine(directory, "lossless-wide-tiled-main10.avif");
    await File.WriteAllBytesAsync(widePath, wideFile);
    foreach (string decoder in new[] { "libdav1d", "libaom-av1" })
    {
        Compare(widePath, wideWidth, wideHeight,
            await DecodeNativePlanes(widePath, decoder, CancellationToken.None, "yuv420p10le", maximumBytes: wideSamples.Length), wideSamples);
        Compare(widePath, wideWidth, wideHeight,
            await DecodeNativePlanes(widePath, decoder, CancellationToken.None, "gray10le", videoStream: 1, maximumBytes: wideAlpha.Length),
            wideAlpha);
    }
    Console.WriteLine($"Wide tiled AVIF {wideWidth}x{wideHeight}, {wideFile.Length} bytes, SHA256={Convert.ToHexString(SHA256.HashData(wideSamples))}");

    const int unevenWidth = 319, unevenHeight = 177;
    int unevenPixels = unevenWidth * unevenHeight;
    int unevenChroma = ((unevenWidth + 1) / 2) * unevenHeight;
    byte[] unevenSamples = GenerateSamples(unevenPixels + 2 * unevenChroma, 13, 12);
    var uneven = new DecodedAvifPlanes(unevenWidth, unevenHeight, 12, true, false, 0, 1, 13, 6, false, unevenSamples);
    byte[] unevenFile = AvifEncoder.EncodeLossless(uneven, new Av1LosslessTileLayout([1, 3, 1], [2, 1]));
    if (!AvifDecoder.DecodeNative(unevenFile).Samples.AsSpan().SequenceEqual(unevenSamples))
        throw new InvalidDataException("A non-uniform tiled AVIF changed the colour planes.");
    string unevenPath = Path.Combine(directory, "lossless-uneven-tiled-pro12.avif");
    await File.WriteAllBytesAsync(unevenPath, unevenFile);
    foreach (string decoder in new[] { "libdav1d", "libaom-av1" })
        Compare(unevenPath, unevenWidth, unevenHeight,
            await DecodeNativePlanes(unevenPath, decoder, CancellationToken.None, "yuv422p12le"), unevenSamples);
    Console.WriteLine($"Non-uniform tiled AVIF {unevenWidth}x{unevenHeight}, SHA256={Convert.ToHexString(SHA256.HashData(unevenSamples))}");
    byte[] lossyTiles = AvifEncoder.EncodeLossyNative(uneven, 84, new Av1LosslessTileLayout([1, 3, 1], [2, 1]));
    var lossyReconstruction = AvifDecoder.DecodeNative(lossyTiles);
    string lossyPath = Path.Combine(directory, "lossy-native-uneven-tiled-pro12.avif");
    await File.WriteAllBytesAsync(lossyPath, lossyTiles);
    foreach (string decoder in new[] { "libdav1d", "libaom-av1" })
        Compare(lossyPath, unevenWidth, unevenHeight,
            await DecodeNativePlanes(lossyPath, decoder, CancellationToken.None, "yuv422p12le"), lossyReconstruction.Samples);
    Console.WriteLine($"Non-uniform tiled native lossy AVIF matched both decoders. {lossyTiles.Length} bytes.");

    static byte[] GenerateSamples(int count, int seed, int depth)
    {
        int bytes = depth == 8 ? 1 : 2, mask = (1 << depth) - 1;
        var result = new byte[count * bytes];
        for (int i = 0; i < count; i++)
        {
            int value = (seed * (i ^ (i / 19)) + i * 19) & mask;
            result[i * bytes] = (byte)value;
            if (bytes == 2) result[i * bytes + 1] = (byte)(value >> 8);
        }
        return result;
    }
}

async Task CheckTransform(string name, byte[] rgb, int width, int height, int quantizer, bool subsampled, bool filtered = false, int chromaDelta = 0, bool alternative = false, int adaptation = 0, int? vDelta = null, int cdef = -1, int dcDelta = 0, bool adaptiveRates = false, bool angles = false, bool publicApi = false, int deblock = -1, bool fast = false)
{
    var options = new AvifEncoderOptions
    {
        Quantizer = quantizer,
        ChromaSubsampling = subsampled,
        EnableFilters = filtered,
        ChromaQuantizerDelta = chromaDelta,
        EnableAlternativeTransforms = alternative,
        AdaptiveQuantization = adaptation,
        CdefStrength = cdef,
        DeblockingStrength = deblock,
        VChromaQuantizerDelta = vDelta,
        LumaDcQuantizerDelta = dcDelta,
        EnableAdaptiveRateEstimation = adaptiveRates,
        EnableAngleRefinement = angles,
        ExtendedSearch = angles,
        ChromaRateScale = angles ? 1.6 : 1
    };
    if (fast) options = AvifEncoderOptions.Fast with { ChromaSubsampling = subsampled, Quantizer = quantizer };
    byte[] avif = AvifEncoder.EncodeRgbTransform(rgb, width, height, options, out byte[] expected);
    if (publicApi) avif = AvifEncoder.EncodeRgb(rgb, width, height);
    string file = Path.Combine(output, name + ".avif"), decoded = Path.Combine(output, name + ".yuv");
    await File.WriteAllBytesAsync(file, avif);
    byte[] managed = AvifDecoder.Decode(avif, out int w, out int h, out bool sub, out bool palette);
    if (w != width || h != height || sub != subsampled || palette) throw new InvalidDataException("Wrong image format.");
    byte[]? firstDecode = null;
    foreach (string decoder in new[] { "libdav1d", "libaom-av1" })
    {
        var start = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (string arg in new[] { "-nostdin", "-hide_banner", "-loglevel", "error", "-y", "-c:v", decoder, "-i", file, "-frames:v", "1", "-pix_fmt", subsampled ? "yuv420p" : "yuv444p", "-f", "rawvideo", decoded }) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        Task<string> errorTask = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(entireProcessTree: true); throw; }
        string errors = await errorTask;
        if (process.ExitCode != 0 || errors.Length > 0) throw new InvalidOperationException($"{name} / {decoder}: {errors}");
        byte[] actual = await File.ReadAllBytesAsync(decoded);
        if (actual.Length != expected.Length) throw new InvalidOperationException("Decoded plane dimensions differ.");
        Compare(name, width, height, actual, managed);
        byte[] comparison = filtered ? (firstDecode ?? actual) : expected;
        if (!comparison.AsSpan().SequenceEqual(actual))
        {
            int mismatch = Enumerable.Range(0, Math.Min(actual.Length, expected.Length)).FirstOrDefault(index => actual[index] != expected[index], -1);
            throw new InvalidOperationException($"{name} / {decoder}: reconstruction mismatch at {mismatch}, actual {actual.ElementAtOrDefault(mismatch)} expected {expected.ElementAtOrDefault(mismatch)}; lengths {actual.Length}/{expected.Length}.");
        }
        firstDecode = actual;
    }
    Console.WriteLine($"{name}: {avif.Length} bytes, {(filtered ? "all three decoders agree after filters" : "all three decoders match reconstructed planes")}.");
}

static void Compare(string name, int width, int height, byte[] expected, byte[] actual)
{
    if (expected.AsSpan().SequenceEqual(actual)) return;
    int i = 0;
    while (i < Math.Min(expected.Length, actual.Length) && expected[i] == actual[i]) i++;
    throw new InvalidOperationException($"{Path.GetFileName(name)} {width}x{height} at {i % width},{i / width} index {i} expected {expected.ElementAtOrDefault(i)} managed {actual.ElementAtOrDefault(i)} ({expected.Length}/{actual.Length}).");
}

static void CheckDecoderInputs()
{
    static void Reject(ReadOnlySpan<byte> file)
    {
        try { AvifDecoder.DecodeRgb(file); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Accepted a malformed AVIF fixture.");
    }
    byte[] rgb = new byte[17 * 19 * 3];
    for (int i = 0; i < rgb.Length; i += 3)
    {
        rgb[i] = 220;
        rgb[i + 1] = 90;
        rgb[i + 2] = 35;
    }
    foreach (bool sub in new[] { false, true })
    {
        byte[] file = AvifEncoder.EncodeRgb(rgb, 17, 19, 1, sub);
        var decoded = AvifDecoder.DecodeRgb(file);
        if (decoded.Width != 17 || decoded.Height != 19 || decoded.Pixels.Length != rgb.Length)
            throw new InvalidOperationException("Wrong RGB dimensions.");
        for (int i = 0; i < rgb.Length; i++)
            if (Math.Abs(decoded.Pixels[i] - rgb[i]) > 2) throw new InvalidOperationException("Incorrect RGB conversion.");
        for (int i = 0; i < file.Length; i++) Reject(file.AsSpan(0, i));
        Reject([.. file, 0]);
        byte[] bad = (byte[])file.Clone();
        bad[^1] = 0;
        Reject(bad);
        int start = file.AsSpan().IndexOf("mdat"u8) + 4;
        foreach (int index in new[] { 0, 4, 42, start, start + 1, start + 2 })
        {
            bad = (byte[])file.Clone();
            bad[index] ^= 128;
            Reject(bad);
        }
        bad = (byte[])file.Clone();
        bad[12] ^= 128; // The file type's minor version is independent of the compatible brands.
        if (!AvifDecoder.DecodeRgb(bad).Pixels.AsSpan().SequenceEqual(decoded.Pixels))
            throw new InvalidOperationException("The file type's minor version changed decoding.");
    }
}

static void CheckMetadataAndAlpha(string output)
{
    const int width = 73, height = 67, cropWidth = 62, cropHeight = 58;
    var rgba = new byte[width * height * 4];
    for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int i = (y * width + x) * 4;
            rgba[i] = (byte)(20 + 2 * x);
            rgba[i + 1] = (byte)(40 + 2 * y);
            rgba[i + 2] = (byte)(90 + (x + y) / 3);
            rgba[i + 3] = (byte)((7 * x + 5 * y) & 255);
        }
    byte[] exif = [0x49, 0x49, 0x2a, 0, 8, 0, 0, 0, 0, 0, 0, 0, 0, 0];
    byte[] xmp = "<rdf:RDF xmlns:rdf='http://www.w3.org/1999/02/22-rdf-syntax-ns#'/>"u8.ToArray();
    var metadata = new AvifImageMetadata
    {
        CleanAperture = new(0, 0, cropWidth, cropHeight),
        CounterClockwiseQuarterTurns = 1,
        MirrorAxis = AvifMirrorAxis.LeftToRight,
        ExifTiff = exif,
        Xmp = xmp
    };
    var options = new AvifEncoderOptions { ChromaSubsampling = false };
    var baseFile = AvifEncoder.EncodeRgba(rgba, width, height, options);
    byte[] file = AvifEncoder.EncodeRgba(rgba, width, height, options with { Metadata = metadata });
    var native = AvifDecoder.DecodeNative(file);
    if (native.Width != width || native.Height != height || native.Premultiplied ||
        native.Metadata?.CleanAperture != metadata.CleanAperture || native.Metadata.CounterClockwiseQuarterTurns != 1 ||
        native.Metadata.MirrorAxis != metadata.MirrorAxis || !native.Metadata.ExifTiff.AsSpan().SequenceEqual(exif) ||
        !native.Metadata.Xmp.AsSpan().SequenceEqual(xmp) || native.Alpha is null)
        throw new InvalidDataException("AVIF metadata or alpha did not round-trip.");
    for (int i = 0; i < native.Alpha.Length; i++)
        if (native.Alpha[i] != rgba[i * 4 + 3]) throw new InvalidDataException("AVIF alpha was not lossless.");
    var standard = AvifDecoder.DecodeRgba(baseFile);
    var oriented = AvifDecoder.DecodeRgba(file);
    if (oriented.Width != cropHeight || oriented.Height != cropWidth)
        throw new InvalidDataException("The AVIF crop or orientation has the wrong dimensions.");
    for (int y = 0; y < oriented.Height; y++)
        for (int x = 0; x < oriented.Width; x++)
        {
            int from = ((cropHeight - 1 - x) * width + cropWidth - 1 - y) * 4;
            if (!oriented.Pixels.AsSpan((y * oriented.Width + x) * 4, 4).SequenceEqual(standard.Pixels.AsSpan(from, 4)))
                throw new InvalidDataException("The AVIF transformation did not move color and alpha together.");
        }
    var prem = AvifEncoder.EncodeRgba(rgba, width, height, options, premultiply: true);
    if (!AvifDecoder.DecodeNative(prem).Premultiplied || !AvifDecoder.DecodeRgba(prem).Pixels.AsSpan(0, 4).SequenceEqual(new byte[4]))
        throw new InvalidDataException("The AVIF premultiplication association did not round-trip.");
    File.WriteAllBytes(Path.Combine(output, "oriented-alpha.avif"), file);
    File.WriteAllBytes(Path.Combine(output, "premultiplied-alpha.avif"), prem);

    var window = new AvifCrop(7, 3, cropWidth, cropHeight);
    byte[] offset = AvifEncoder.EncodeRgba(rgba, width, height, options with
    {
        Metadata = metadata with { CleanAperture = window }
    });
    var positioned = AvifDecoder.DecodeRgba(offset);
    if (AvifDecoder.DecodeNative(offset).Metadata?.CleanAperture != window ||
        positioned.Width != cropHeight || positioned.Height != cropWidth)
        throw new InvalidDataException("The offset AVIF crop did not round-trip.");
    var directory = AvifDecoder.ReadItemDirectory(offset);
    var fullItem = directory.Items.Single(item => item.Id != directory.PrimaryItemId && !item.Hidden && item.Type == "av01");
    var full = AvifDecoder.DecodeNativeItem(offset, fullItem.Id);
    var original = AvifDecoder.DecodeNative(offset);
    if (full.Width != width || full.Height != height || full.Metadata?.CleanAperture is not null ||
        !full.Samples.AsSpan().SequenceEqual(original.Samples) || !full.Alpha.AsSpan().SequenceEqual(original.Alpha))
        throw new InvalidDataException("The offset AVIF crop needs a visible item with the full source planes.");
    for (int y = 0; y < positioned.Height; y++)
        for (int x = 0; x < positioned.Width; x++)
        {
            int from = ((window.Y + cropHeight - 1 - x) * width + window.X + cropWidth - 1 - y) * 4;
            if (!positioned.Pixels.AsSpan((y * positioned.Width + x) * 4, 4).SequenceEqual(standard.Pixels.AsSpan(from, 4)))
                throw new InvalidDataException("The offset AVIF crop did not move colour and alpha together.");
        }
    File.WriteAllBytes(Path.Combine(output, "offset-oriented-alpha.avif"), offset);

    byte[] identity = AvifEncoder.EncodeLosslessIdentity(original);
    var identityInfo = AvifDecoder.ReadItemDirectory(identity);
    var nativeIdentity = AvifDecoder.DecodeNative(identity);
    if (!identityInfo.Items.Any(item => item.Id == identityInfo.PrimaryItemId && item.Type == "iden") ||
        nativeIdentity.Metadata?.CleanAperture != window || !nativeIdentity.Samples.AsSpan().SequenceEqual(original.Samples) ||
        !nativeIdentity.Alpha.AsSpan().SequenceEqual(original.Alpha) ||
        !AvifDecoder.DecodeRgba(identity).Pixels.AsSpan().SequenceEqual(positioned.Pixels))
        throw new InvalidDataException("A derived identity item changed the source planes or transformed display.");
    File.WriteAllBytes(Path.Combine(output, "identity-offset-alpha.avif"), identity);

    var intermediate = original with
    {
        Metadata = new() { CounterClockwiseQuarterTurns = 1, MirrorAxis = AvifMirrorAxis.LeftToRight }
    };
    byte[] composed = AvifEncoder.EncodeLosslessIdentity(intermediate, new()
    {
        CleanAperture = new(5, 6, 40, 44),
        CounterClockwiseQuarterTurns = 3,
        MirrorAxis = AvifMirrorAxis.TopToBottom
    });
    var composedDisplay = AvifDecoder.DecodeRgba(composed);
    if (composedDisplay.Width != 44 || composedDisplay.Height != 40)
        throw new InvalidDataException("The composed AVIF identity geometry has the wrong dimensions.");
    for (int y = 0; y < composedDisplay.Height; y++)
    {
        int source = ((22 + y) * width + 23) * 4;
        if (!composedDisplay.Pixels.AsSpan(y * 44 * 4, 44 * 4).SequenceEqual(standard.Pixels.AsSpan(source, 44 * 4)))
            throw new InvalidDataException("The AVIF identity item applied the crop in the wrong coordinate system.");
    }
    File.WriteAllBytes(Path.Combine(output, "identity-composed-alpha.avif"), composed);
}

static void CheckItemRelativeExtents(string output)
{
    const int width = 19, height = 17;
    byte[] pixels = new byte[width * height * 3];
    new Random(2178).NextBytes(pixels);
    byte[] original = AvifEncoder.EncodeRgb(pixels, width, height);
    byte[] color = [];
    byte[] brands = [];
    var preserved = new List<byte[]>();
    var boxes = new AvifItemReader.Reader(original, new(0, original.Length));
    while (!boxes.Empty)
    {
        var box = boxes.Box();
        if (box.Type == "ftyp") brands = AvifContainer.Box("ftyp", box.Content.In(original).ToArray());
        if (box.Type == "mdat") color = box.Content.In(original).ToArray();
        if (box.Type != "meta") continue;
        var children = new AvifItemReader.Reader(original, box.Content);
        children.FullBox(0);
        while (!children.Empty)
        {
            var child = children.Box();
            if (child.Type is "hdlr" or "pitm" or "iprp")
                preserved.Add(AvifContainer.Box(child.Type, child.Content.In(original).ToArray()));
        }
    }

    int half = color.Length / 2;
    byte[] inline = AvifContainer.Box("idat", [9, 8, .. color.AsSpan(0, half), 7, 6, 5, .. color.AsSpan(half)]);
    byte[] catalog = AvifContainer.FullBox("iinf", 0, AvifContainer.U16(3), Entry(1, "av01"), Entry(2, "mime"), Entry(3, "mime"));
    var expected = AvifDecoder.DecodeNative(original);
    File.WriteAllBytes(Path.Combine(output, "item-relative-extent-source.avif"), original);
    foreach (bool explicitIndex in new[] { false, true })
    {
        byte[] file = Build(explicitIndex, 1, 3);
        Match(file);
        File.WriteAllBytes(Path.Combine(output, $"item-relative-extents-{explicitIndex}.avif"), file);
    }
    Match(Build(true, 1, 3, implyLength: true));
    Reject(Build(true, 2, 3));
    Reject(Build(true, 1, 1));

    void Match(byte[] file)
    {
        var image = AvifDecoder.DecodeNative(file);
        if (image.Width != width || image.Height != height || !image.Samples.AsSpan().SequenceEqual(expected.Samples))
            throw new InvalidDataException("Item-relative AVIF extents did not preserve the original samples.");
    }

    byte[] Build(bool explicitIndex, uint primaryExtentIndex, ushort inputItem, bool implyLength = false)
    {
        byte[] locations = AvifContainer.FullBox("iloc", 1u << 24, [0x44, explicitIndex ? (byte)4 : (byte)0],
            AvifContainer.U16(3), Location(1, 2, Extent(primaryExtentIndex, 0, implyLength ? 0u : (uint)color.Length)),
            Location(2, 2, Extent(1, 1, (uint)color.Length)),
            Location(3, 1, Extent(0, 1, (uint)(half + 1)), Extent(0, (uint)(half + 5), (uint)(color.Length - half))));
        byte[] references = AvifContainer.FullBox("iref", 0, Reference(1, 2), Reference(2, inputItem));
        return [.. brands, .. AvifContainer.FullBox("meta", 0, [.. preserved, catalog, locations, references, inline])];

        byte[] Extent(uint index, uint offset, uint length) =>
            [.. explicitIndex ? AvifContainer.U32(index) : [], .. AvifContainer.U32(offset), .. AvifContainer.U32(length)];
    }

    static byte[] Entry(ushort id, string type) =>
        AvifContainer.FullBox("infe", (2u << 24) | (id == 1 ? 0u : 1u), AvifContainer.U16(id), AvifContainer.U16(0),
            AvifContainer.Text(type), [0], type == "mime" ? "application/octet-stream\0\0"u8.ToArray() : []);

    static byte[] Reference(ushort from, ushort to) =>
        AvifContainer.Box("iloc", AvifContainer.U16(from), AvifContainer.U16(1), AvifContainer.U16(to));

    static byte[] Location(ushort id, ushort method, params byte[][] extents) =>
        [.. AvifContainer.U16(id), .. AvifContainer.U16(method), 0, 0, .. AvifContainer.U16((ushort)extents.Length),
            .. extents.SelectMany(extent => extent)];

    static void Reject(byte[] file)
    {
        try { AvifDecoder.DecodeNative(file); }
        catch (InvalidDataException) { return; }
        throw new InvalidDataException("Accepted an invalid item-relative AVIF extent.");
    }
}

static void CheckGrid(string output)
{
    const int width = 129, height = 127, tileWidth = 66, tileHeight = 64;
    var rgb = new byte[width * height * 3];
    for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int i = (y * width + x) * 3;
            rgb[i] = (byte)(44 + x + x / tileWidth * 47);
            rgb[i + 1] = (byte)(33 + y + y / tileHeight * 38);
            rgb[i + 2] = (byte)(115 + (x + y) / 4);
        }
    byte[] file = AvifEncoder.EncodeRgbGrid(rgb, width, height, 2, 2, new AvifEncoderOptions { ChromaSubsampling = false });
    var grid = AvifDecoder.DecodeRgb(file);
    if (grid.Width != width || grid.Height != height) throw new InvalidDataException("Incorrect AVIF grid dimensions.");
    var options = new AvifEncoderOptions { ChromaSubsampling = false };
    var tile = new byte[tileWidth * tileHeight * 3];
    for (int row = 0; row < 2; row++)
        for (int col = 0; col < 2; col++)
        {
            for (int y = 0; y < tileHeight; y++)
                for (int x = 0; x < tileWidth; x++)
                {
                    int from = Math.Min(row * tileHeight + y, height - 1) * width + Math.Min(col * tileWidth + x, width - 1);
                    rgb.AsSpan(from * 3, 3).CopyTo(tile.AsSpan((y * tileWidth + x) * 3, 3));
                }
            var reference = AvifDecoder.DecodeRgb(AvifEncoder.EncodeRgb(tile, tileWidth, tileHeight, options));
            int visibleWidth = Math.Min(tileWidth, width - col * tileWidth), visibleHeight = Math.Min(tileHeight, height - row * tileHeight);
            for (int y = 0; y < visibleHeight; y++)
            {
                int at = ((row * tileHeight + y) * width + col * tileWidth) * 3;
                if (!grid.Pixels.AsSpan(at, visibleWidth * 3).SequenceEqual(reference.Pixels.AsSpan(y * tileWidth * 3, visibleWidth * 3)))
                    throw new InvalidDataException("An AVIF grid tile lost samples near a seam.");
            }
        }
    File.WriteAllBytes(Path.Combine(output, "public-grid.avif"), file);
}
