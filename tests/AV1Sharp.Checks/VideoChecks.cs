using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using AV1Sharp;
using static System.Buffers.Binary.BinaryPrimitives;

internal static class VideoChecks
{
    private static void CheckCompoundPredictorClamping()
    {
        const int x = 3, y = 3, units = 2;
        var mode = new CompoundVideoMode(mixed: true, highPrecision: true);
        var pair = CompoundVideoMode.ReferencePair.Translated;
        VideoMotion past = VideoMotion.FromEighths(257, 259, false);
        VideoMotion future = VideoMotion.FromEighths(-449, -451, true);

        var edge = Find(5);
        if (edge.Past != VideoMotion.FromEighths(256, 256, false) ||
            edge.Future != VideoMotion.FromEighths(-448, -448, true))
            throw new InvalidDataException("Compound predictors did not stay inside the frame border.");

        var interior = Find(16);
        if (interior.Past != past || interior.Future != edge.Future)
            throw new InvalidDataException("Compound predictor clamping changed an in-bounds vector.");

        CompoundMvStack.Result Find(int size)
        {
            var segments = new int[size, size];
            var sizes = new int[size, size];
            var references = new CompoundMvStack.Prediction[size, size];
            segments[y - 1, x] = 7;
            sizes[y - 1, x] = units;
            references[y - 1, x] = new(pair, past, future, Local: true);
            return mode.FindMotionPredictor(segments, sizes, references, new VideoMotion[7], pair, x, y, units);
        }
    }

    internal static void BenchmarkDecode(string file)
    {
        using var input = new MemoryStream(File.ReadAllBytes(file), writable: false);
        var info = Av1Ivf.ReadHeader(input);
        var seconds = new double[5];
        var allocated = new long[5];
        for (int run = -1; run < seconds.Length; run++)
        {
            input.Position = 0;
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            Av1Ivf.Decode(input, Stream.Null);
            double elapsed = Stopwatch.GetElapsedTime(start).TotalSeconds;
            if (run < 0) continue;
            seconds[run] = elapsed;
            allocated[run] = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Array.Sort(seconds);
        Array.Sort(allocated);
        Console.WriteLine(FormattableString.Invariant(
            $"{Path.GetFileName(file)} {info.FrameCount / seconds[2]:F2} fps, {allocated[2] / info.FrameCount} allocated bytes/frame"));
    }

    internal static async Task Run(string directory, string ffmpeg)
    {
        Directory.CreateDirectory(directory);
        CheckDeferredBits();
        CheckRangeRefill();
        CheckTransformRates();
        CheckCoefficientSigns();
        CheckInterpolation();
        CheckLargeDcResidual();
        CheckInverseTransforms();
        CheckPackets();
        CheckObuFraming();
        CheckIvfTiming();
        CheckSharedIvfStream();
        await CheckIvfByteBudget(directory, ffmpeg);
        CheckReferenceSlots();
        CheckCompoundPredictorClamping();
        CheckLegacyAndSkippedBlocks();
        await CheckIndependentIntra(directory, ffmpeg);
        await CheckSegmentDeblocking(directory, ffmpeg);
        await CheckSeparateDeblockingDeltas(directory, ffmpeg);
        await CheckMixedLosslessSegments(directory, ffmpeg);
        await CheckIndependentInter(directory, ffmpeg);
        await CheckIndependentLookahead(directory, ffmpeg, "aom-compound-neighbor-stack", "512x288", "32", 12, []);
        await CheckSuperResolutionEncoding(directory, ffmpeg);
        await CheckSuperResolutionEncoding(directory, ffmpeg, twoReferences: true);
        await CheckSuperResolutionEncoding(directory, ffmpeg, twoReferences: true, enableCdef: true);
        await CheckSuperResolutionEncoding(directory, ffmpeg, twoReferences: true, enableCdef: true, intraBlockRefresh: true);
        await CheckSuperResolutionEncoding(directory, ffmpeg, reuseVideoEntropy: true);
        await CheckSuperResolutionEncoding(directory, ffmpeg, twoReferences: true, enableCdef: true, intraBlockRefresh: true,
            reuseVideoEntropy: true);
        await CheckIntraBlockRefresh(directory, ffmpeg);
        await CheckIndependentLookahead(directory, ffmpeg, "aom-delta-loop-filter", "384x256", "38", 24,
            ["-lag-in-frames", "16", "-aom-params", "deltaq-mode=1:delta-lf-mode=1:enable-tpl-model=1"]);
        await CheckInterAdaptiveQuantization(directory, ffmpeg);
        CheckTemporalUnitRetry(directory);
        await CheckIndependentGlobalMotion(directory, ffmpeg);
        await CheckIndependentRotZoom(directory, ffmpeg);
        await CheckShortReferenceSignalling(directory, ffmpeg);
        await CheckDelayedRandomAccess(directory, ffmpeg);
        await CheckIndependentTilesAndRestoration(directory, ffmpeg);
        await CheckManagedWienerRestoration(directory, ffmpeg);
        await CheckIndependentSuperResolution(directory, ffmpeg);
        await CheckIndependentFilmGrain(directory, ffmpeg);
        await CheckIndependentPrecision(directory, ffmpeg);
        await CheckLosslessNativeEncoding(directory, ffmpeg);
        await CheckBuffered(directory, ffmpeg);
        await CheckAdaptiveGops(directory, ffmpeg);
        await CheckCadenceQuantization(directory, ffmpeg);
        await CheckAnchorDisplayReuse(directory, ffmpeg);
        await CheckBufferedLocalMotion(directory, ffmpeg);
        await CheckCompoundSkip(directory, ffmpeg);
        await CheckCompoundResidual(directory, ffmpeg);
        await CheckHierarchicalCompound(directory, ffmpeg);
        await CheckRollingLeafReferences(directory, ffmpeg);
        CheckGuardedBufferedSelection();
        await CheckDistanceWeightedCompound(directory, ffmpeg);
        await CheckDifferenceWeightedCompound(directory, ffmpeg);
        await CheckFractionalCompoundResidual(directory, ffmpeg, local: false);
        await CheckFractionalCompoundResidual(directory, ffmpeg, local: true);
        await CheckFractionalCompoundResidual(directory, ffmpeg, local: true, regular: true);
        await CheckFractionalCompoundResidual(directory, ffmpeg, local: true, regular: true, mixed: true);
        await CheckFractionalCompoundResidual(directory, ffmpeg, local: true, regular: true, mixed: true, warp: true);
        await CheckFractionalCompoundResidual(directory, ffmpeg, local: true, regular: true, mixed: true, warp: true, switchable: true);
        await CheckSingleLocal(directory, ffmpeg);
        await CheckTwoPastLocal(directory, ffmpeg);
        await CheckWideLocalMotion(directory, ffmpeg);
        await CheckWideLocalMotion(directory, ffmpeg, extended: true);
        await CheckWideLocalMotion(directory, ffmpeg, extended: true, largePartitions: true);
        await CheckWideLocalMotion(directory, ffmpeg, extended: true, largePartitions: true, far: true);
        await CheckGlobalTranslationRange(directory, ffmpeg);
        await CheckGlobalAffineMotion(directory, ffmpeg);
        await CheckGlobalAffineMotion(directory, ffmpeg, reuseEntropy: true);
        await CheckGlobalAffineMotion(directory, ffmpeg, highPrecision: true);
        await CheckEighthPelMotion(directory, ffmpeg);
        await CheckEighthPelMotion(directory, ffmpeg, rateDistortionSkip: true);
        await CheckSkippedSuperblocks(directory, ffmpeg);
        await CheckLocalWarp(directory, ffmpeg);
        await CheckDirectionalKeyFrames(directory, ffmpeg);
        await CheckIntraOnlyRefresh(directory, ffmpeg);
        await CheckIntraOnlyRefresh(directory, ffmpeg, reuseEntropy: true);
        await CheckIntraOnlyRefresh(directory, ffmpeg, reuseEntropy: true, fastRefresh: true);
        await CheckBufferedIntraOnlyRefresh(directory, ffmpeg);
        await CheckBufferedIntraOnlyRefresh(directory, ffmpeg, fastRefresh: true);
        await CheckLowDelayRepeats(directory, ffmpeg);
        await CheckLowDelayRepeats(directory, ffmpeg, references: 2);
        await CheckSimilarPictureReuse(directory, ffmpeg);
        await CheckVideoCdfReuse(directory, ffmpeg);
        await CheckInterCoefficientOptimization(directory, ffmpeg);
        await CheckDirectionalInterTransforms(directory, ffmpeg);
        await CheckAdaptiveDeblocking(directory, ffmpeg);
        await CheckChromaDeblocking(directory, ffmpeg);
        await CheckVideoCdef(directory, ffmpeg);
        await CheckSplitVideoTransforms(directory, ffmpeg);
        foreach (var (w, h, count, q, interval) in new[] {
            (8, 8, 3, 1, 2), (40, 32, 4, 55, 4), (72, 56, 6, 255, 3), (160, 120, 12, 60, 5),
            (104, 88, 5, 24, 5),
            (96, 80, 5, 24, 5),
            (80, 64, 12, 48, 6),
            (320, 240, 15, 48, 15), (1920, 1080, 2, 80, 2) })
        {
            var info = new Av1VideoInfo(w, h, 24, count);
            string file = Path.Combine(directory, $"video-{w}x{h}.ivf");
            byte[] raw = w switch
            {
                80 => Alternating(info),
                40 => SparseChanges(info),
                104 => FractionalPan(info, 1),
                96 => FractionalPan(info, 4),
                _ => Pattern(info)
            };
            using var input = new MemoryStream(raw);
            using var encoded = new MemoryStream();
            if (w == 80)
            {
                using var baseline = new MemoryStream();
                Av1Ivf.Encode(input, baseline, info, q, interval);
                input.Position = 0;
                Av1Ivf.Encode(input, encoded, info, q, interval, referenceFrames: 2);
                if (encoded.Length >= baseline.Length / 2)
                    throw new InvalidDataException("Older pictures did not compress the alternating sequence.");
            }
            else Av1Ivf.Encode(input, encoded, info, q, interval);
            if (w is 96 or 104 && encoded.Length > raw.Length / 3)
                throw new InvalidDataException("Motion prediction did not compress the pan.");
            await File.WriteAllBytesAsync(file, encoded.ToArray());
            encoded.Position = 0;
            var first = Av1Ivf.DecodeFirstKeyFrame(encoded);
            if (!first.IsKeyFrame || first.Y.Length != w * h || first.U.Length != w * h / 4 || first.V.Length != w * h / 4)
                throw new InvalidDataException("Incorrect video planes.");
            encoded.Position = 0;
            using var output = new MemoryStream();
            if (Av1Ivf.Decode(encoded, output) != info || output.Length != input.Length)
                throw new InvalidDataException("IVF round trip changed the video format.");
            byte[] managed = output.ToArray();
            encoded.Position = 0;
            int index = 0;
            var returned = new HashSet<byte[]>();
            foreach (var picture in Av1Ivf.DecodeFrames(encoded))
            {
                if (!returned.Add(picture.Pixels))
                    throw new InvalidDataException("A caller-owned video buffer was reused.");
                if (picture.Index != index || picture.IsKeyFrame != (index % interval == 0) ||
                    !picture.Pixels.AsSpan().SequenceEqual(managed.AsSpan(index * picture.Pixels.Length, picture.Pixels.Length)))
                    throw new InvalidDataException("Incorrect frame order or reference state.");
                Array.Clear(picture.Pixels);
                index++;
            }
            if (index != count) throw new InvalidDataException("Wrong number of video frames.");
            foreach (string decoder in new[] { "libdav1d", "libaom-av1" })
                await Compare(ffmpeg, file, decoder, managed);
            long error = 0;
            for (int i = 0; i < raw.Length; i++)
            {
                int difference = raw[i] - managed[i];
                error += difference * difference;
            }
            double psnr = 10 * Math.Log10(255d * 255 * raw.Length / error);
            if (q <= 60 && psnr < 32) throw new InvalidDataException("Unexpected video distortion.");
            Console.WriteLine(FormattableString.Invariant($"{w}x{h}, {count} frames, {encoded.Length} bytes, {psnr:F2} dB. All three decoders agree."));
        }
    }

    private static async Task CheckShortReferenceSignalling(string directory, string ffmpeg)
    {
        var info = new Av1VideoInfo(96, 64, 30, 2);
        int frameBytes = info.Width * info.Height * 3 / 2;
        const int q = 55;
        byte[] source = FractionalPan(info, 4);
        byte[] hints = new byte[Av1Syntax.ReferenceSlots];
        byte[] key = Av1Encoder.EncodePicture(source.AsSpan(0, frameBytes), info.Width, info.Height, q,
            null, null, 0, 0, out byte[] earlier, referenceHints: hints);

        var motion = VideoMotion.Estimate(source.AsSpan(frameBytes), earlier, info.Width, info.Height, null);
        var tile = new ResidualTile(null, info.Width, info.Height, new AvifEncoderOptions { Quantizer = q });
        byte[] encoded = tile.EncodeVideo(source.AsSpan(frameBytes), earlier, motion, out byte[] shown, null);
        byte[] header = Av1Syntax.Header(info.Width, info.Height, q, false, motion, 0, 1, referenceHints: hints,
            orderHint: 1, shortReferences: (0, 3));
        string file = Path.Combine(directory, "short-reference-signalling.ivf");
        using (var output = File.Create(file))
        {
            Av1Ivf.WriteHeader(output, info);
            Av1Ivf.WritePacket(output, 0,
                [0x12, 0, .. AvifEncoder.Obu(1, Av1Syntax.Sequence(info.Width, info.Height, orderHints: true,
                    enableMaskedCompound: true)), .. key]);
            Av1Ivf.WritePacket(output, 1, [0x12, 0, .. AvifEncoder.Obu(6, [.. header, .. encoded])]);
        }

        byte[] expected = [.. earlier, .. shown];
        using var input = File.OpenRead(file);
        var decoded = Av1Ivf.DecodeScalableTimedFrames(input).ToArray();
        if (decoded.Length != 2 || decoded[0].Timestamp != 0 || decoded[1].Timestamp != 1 ||
            !decoded.SelectMany(frame => frame.Picture.Pixels).SequenceEqual(expected))
            throw new InvalidDataException("Short reference signalling changed the reconstructed frames.");
        await Compare(ffmpeg, file, "libdav1d", expected);
        await Compare(ffmpeg, file, "libaom-av1", expected);
        Console.WriteLine($"Short reference signalling SHA256={Convert.ToHexString(SHA256.HashData(expected))}");
    }

    private static async Task CheckBuffered(string directory, string ffmpeg)
    {
        var info = new Av1VideoInfo(32, 24, 24, 28);
        const int interval = 14;
        int luma = info.Width * info.Height, frameBytes = luma * 3 / 2;
        byte[] raw = new byte[frameBytes * info.FrameCount];
        for (int i = 0; i < info.FrameCount; i++)
        {
            raw.AsSpan(i * frameBytes, luma).Fill((byte)(24 + i * 7));
            raw.AsSpan(i * frameBytes + luma, luma / 2).Fill(128);
        }
        raw.AsSpan(frameBytes, frameBytes).CopyTo(raw.AsSpan(2 * frameBytes, frameBytes));

        foreach (int group in new[] { 2, 4, 8 })
        {
            using var input = new MemoryStream(raw);
            using var encoded = new MemoryStream();
            Av1Ivf.EncodeBuffered(input, encoded, info, quantizer: 3, keyFrameInterval: interval, groupSize: group);
            byte[] data = encoded.ToArray();
            string file = Path.Combine(directory, $"buffered-{group}.ivf");
            await File.WriteAllBytesAsync(file, data);
            encoded.Position = 0;
            using var output = new MemoryStream();
            if (Av1Ivf.Decode(encoded, output) != info || output.Length != raw.Length)
                throw new InvalidDataException("Buffered IVF changed the displayed frame count.");
            byte[] managed = output.ToArray();
            foreach (string decoder in new[] { "libdav1d", "libaom-av1" })
                await Compare(ffmpeg, file, decoder, managed);

            var packets = new Av1Decoder();
            int position = 32, shows = 0;
            for (int i = 0; i < info.FrameCount; i++)
            {
                int size = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(position, 4));
                position += 12;
                byte[] packet = data.AsSpan(position, size).ToArray();
                position += size;
                if (i % interval == 1) Reject(() => packets.DecodeFrame(packet.AsSpan(0, packet.Length - 1)));
                bool show = packet[2] == 26;
                if (show)
                {
                    shows++;
                    byte[] unsupportedSlot = (byte[])packet.Clone();
                    unsupportedSlot[^1] ^= 32;
                    Reject(() => packets.DecodeFrame(unsupportedSlot));
                }
                byte[] picture = packets.DecodeFrame(packet);
                if (show && !packets.DecodeFrame(packet).AsSpan().SequenceEqual(picture))
                    throw new InvalidDataException("A repeated display changed the stored pixels.");
                if (packets.IsKeyFrame != (i % interval == 0) || Math.Abs(picture[0] - raw[i * frameBytes]) > 2 ||
                    !picture.AsSpan().SequenceEqual(managed.AsSpan(i * frameBytes, frameBytes)))
                    throw new InvalidDataException("Buffered packets produced the wrong picture or display order.");
                Array.Clear(picture);
            }
            int groupsPerInterval = (interval - 1) / group;
            if ((interval - 1) % group >= 2) groupsPerInterval++;
            int extraRepeat = group > 2 ? 1 : 0;
            if (shows != 2 * groupsPerInterval + extraRepeat || position != data.Length)
                throw new InvalidDataException("Unexpected buffered packet count.");
        }

        var repeatInfo = new Av1VideoInfo(96, 80, 24, 31);
        const int repeatPlanes = 96 * 80 * 3 / 2;
        var repeated = new byte[repeatPlanes * repeatInfo.FrameCount];
        repeated.AsSpan().Fill(128);
        using var repeatInput = new MemoryStream(repeated);
        using var ordinary = new MemoryStream();
        using var compact = new MemoryStream();
        Av1Ivf.Encode(repeatInput, ordinary, repeatInfo, keyFrameInterval: 30);
        repeatInput.Position = 0;
        Av1Ivf.EncodeBuffered(repeatInput, compact, repeatInfo, keyFrameInterval: 30);
        if (compact.Length >= ordinary.Length) throw new InvalidDataException("Repeated displays did not save space.");
        compact.Position = 0;
        using var repeatedOutput = new MemoryStream();
        Av1Ivf.Decode(compact, repeatedOutput);
        if (!repeated.AsSpan().SequenceEqual(repeatedOutput.ToArray()))
            throw new InvalidDataException("Repeated displays changed the decoded frame count or samples.");
        string repeatFile = Path.Combine(directory, "buffered-repeated.ivf");
        await File.WriteAllBytesAsync(repeatFile, compact.ToArray());
        foreach (string decoder in new[] { "libdav1d", "libaom-av1" })
            await Compare(ffmpeg, repeatFile, decoder, repeated);
    }

    private static async Task CheckSegmentDeblocking(string directory, string ffmpeg)
    {
        const int width = 64, height = 64, quantizer = 55, strength = 6;
        var source = new byte[width * height * 3 / 2];
        for (int plane = 0, offset = 0; plane < 3; plane++)
        {
            int scale = plane == 0 ? 1 : 2;
            int stride = width / scale, rows = height / scale;
            for (int y = 0; y < rows; y++)
                for (int x = 0; x < stride; x++)
                    source[offset + y * stride + x] = (byte)(100 + 5 * ((x / 8 + y / 8) % 4) + (x + 2 * y) % 7);
            offset += stride * rows;
        }
        ReadOnlySpan<byte> original = Av1Encoder.EncodePicture(source, width, height, quantizer,
            null, null, 0, 0, out _, keyAdaptiveQuantization: strength, deblockingStrength: 12);
        var obu = Av1Obu.Read(ref original);
        byte[] sequence = Av1Syntax.Sequence(width, height);
        var tile = Av1IntraHeader.Read(obu.Payload, Av1SequenceHeader.Read(sequence), out _);
        var header = new BitWriter();
        header.Write(1, 4); // Shown keyframe.
        header.Write(0, 3); // Use the sequence geometry and disable screen content tools.
        header.Write(3, 2); // No end-of-frame CDF update and uniform tiles.
        header.Write(quantizer, 8);
        header.Write(1, 5); // No component deltas or matrices. Segmentation enabled.
        for (int segment = 0; segment < 8; segment++)
        {
            header.Write(1, 1);
            header.Write((uint)((segment - 3) * strength & 511), 9);
            for (int component = 0; component < 4; component++)
            {
                int delta = (segment - 3) * (component + 1);
                header.Write(1, 1);
                header.Write((uint)(delta & 127), 7);
            }
            header.Write(0, 3); // No reference, skipped blocks or forced global motion.
        }
        header.Write(0, 1); // No delta Q.
        header.Write(12, 6);
        header.Write(12, 6);
        header.Write(12, 6);
        header.Write(12, 6);
        header.Write(0, 5); // No sharpness, reference deltas or transform size selection.
        header.Write(1, 1); // Reduced transform set.
        byte[] frame = AvifEncoder.Obu(6, [.. header.Finish(false), .. tile]);
        string file = Path.Combine(directory, "segmented-deblocking.ivf");
        using (var output = File.Create(file))
        {
            Av1Ivf.WriteHeader(output, new Av1VideoInfo(width, height, 30, 1));
            Av1Ivf.WritePacket(output, 0, [0x12, 0, .. AvifEncoder.Obu(1, sequence), .. frame]);
        }
        using var input = File.OpenRead(file);
        byte[] expected = Av1Ivf.DecodeScalableTimedFrames(input, 0).Single().Picture.Pixels;
        await Compare(ffmpeg, file, "libdav1d", expected);
        await Compare(ffmpeg, file, "libaom-av1", expected);
        Console.WriteLine($"segmented-deblocking SHA256={Convert.ToHexString(SHA256.HashData(expected))}");
    }

    private static async Task CheckSeparateDeblockingDeltas(string directory, string ffmpeg)
    {
        const int size = 64, quantizer = 55;
        string file = Path.Combine(directory, "delta-loop-filter-components.ivf");
        byte[] encoded = Encode([4, -3, 3, -2]);
        byte[] expected = Decode(encoded);
        byte[] uniform = Decode(Encode([0, 0, 0, 0]));
        if (expected.AsSpan().SequenceEqual(uniform))
            throw new InvalidDataException("Per-component deblocking deltas did not change the decoded picture.");
        await File.WriteAllBytesAsync(file, encoded);
        await Compare(ffmpeg, file, "libdav1d", expected);
        await Compare(ffmpeg, file, "libaom-av1", expected);
        Console.WriteLine($"delta-loop-filter-components SHA256={Convert.ToHexString(SHA256.HashData(expected))}");

        static byte[] Decode(byte[] encoded)
        {
            using var input = new MemoryStream(encoded);
            return Av1Ivf.DecodeScalableTimedFrames(input).Single().Picture.Pixels;
        }

        static byte[] Encode(ReadOnlySpan<int> deltas)
        {
            var symbols = new SymbolWriter();
            var blocks = new AdaptiveCdf(ProbabilityTables.Partition[2][0]);
            var skip = new AdaptiveCdf([ProbabilityTables.Skip[0], 32768]);
            var luma = new AdaptiveCdf(CoefficientTables.LumaModes.AsSpan(0, 13).ToArray());
            var chroma = new AdaptiveCdf(CoefficientTables.ChromaModes.AsSpan(0, 14).ToArray());
            var coefficients = new CoefficientWriter(symbols, quantizer, [64, 32, 32], [64, 32, 32])
            {
                TrackTransformMagnitudes = true
            };
            symbols.Write(3, new AdaptiveCdf(ProbabilityTables.Partition[3][0]));
            var yLevels = new int[32 * 32];
            var uvLevels = new int[16 * 16];
            for (int y = 0; y < size; y += 32)
                for (int x = 0; x < size; x += 32)
                {
                    symbols.Write(0, blocks);
                    symbols.Write(0, skip);
                    if (x == 0 && y == 0)
                    {
                        symbols.Write(0, new AdaptiveCdf(ProbabilityTables.DeltaQuantizer));
                        foreach (int delta in deltas)
                        {
                            int magnitude = Math.Abs(delta);
                            symbols.Write(Math.Min(magnitude, 3), new AdaptiveCdf(ProbabilityTables.DeltaQuantizer));
                            if (magnitude >= 3)
                            {
                                symbols.Literal(0, 3);
                                symbols.Literal((uint)(magnitude - 3), 1);
                            }
                            if (magnitude != 0) symbols.Literal(delta < 0 ? 1u : 0u, 1);
                        }
                    }
                    symbols.Write(0, luma);
                    symbols.Write(0, chroma);
                    yLevels[0] = 32 + x / 4 - y / 4;
                    coefficients.Write(yLevels, 0, x, y, 32);
                    uvLevels[0] = 21;
                    coefficients.Write(uvLevels, 1, x / 2, y / 2, 16);
                    uvLevels[0] = -21;
                    coefficients.Write(uvLevels, 2, x / 2, y / 2, 16);
                }

            var header = new BitWriter();
            header.Write(1, 4);
            header.Write(0, 3);
            header.Write(3, 2);
            header.Write(quantizer, 8);
            header.Write(0, 5);
            header.Write(4, 3); // Per-superblock quantizer changes with unit resolution.
            header.Write(13, 4); // Per-component deblocking deltas with four-level resolution.
            for (int component = 0; component < 4; component++) header.Write(12, 6);
            header.Write(0, 5);
            header.Write(1, 1);
            byte[] frame = AvifEncoder.Obu(6, [.. header.Finish(false), .. symbols.Finish()]);
            using var output = new MemoryStream();
            Av1Ivf.WriteHeader(output, new Av1VideoInfo(size, size, 30, 1));
            Av1Ivf.WritePacket(output, 0, [0x12, 0, .. AvifEncoder.Obu(1, Av1Syntax.Sequence(size, size)), .. frame]);
            return output.ToArray();
        }
    }

    private static async Task CheckMixedLosslessSegments(string directory, string ffmpeg)
    {
        const int size = 16, quantizer = 55;
        var symbols = new SymbolWriter();
        var blocks = new AdaptiveCdf(ProbabilityTables.Partition[0][0]);
        var skip = new AdaptiveCdf([ProbabilityTables.Skip[0], 32768]);
        var luma = new AdaptiveCdf(CoefficientTables.LumaModes.AsSpan(0, 13).ToArray());
        var chroma = new AdaptiveCdf(CoefficientTables.ChromaModes.AsSpan(0, 14).ToArray());
        var segments = new AdaptiveCdf(CoefficientTables.SegmentId.AsSpan(0, 8).ToArray());
        var bottomRightSegment = new AdaptiveCdf(CoefficientTables.SegmentId.AsSpan(9, 8).ToArray());
        var coefficients = new CoefficientWriter(symbols, quantizer, [16, 8, 8], [16, 8, 8])
        {
            TrackTransformMagnitudes = true
        };
        symbols.Write(3, new AdaptiveCdf(ProbabilityTables.Partition[1][0]));
        var dc8 = new int[64];
        var dc4 = new int[16];
        dc8[0] = 9;
        dc4[0] = 8;
        for (int y = 0; y < size; y += 8)
            for (int x = 0; x < size; x += 8)
            {
                bool lossless = x != 0;
                symbols.Write(0, blocks);
                symbols.Write(0, skip);
                symbols.Write(lossless ? 1 : 0, lossless && y != 0 ? bottomRightSegment : segments);
                symbols.Write(0, luma);
                symbols.Write(0, chroma);
                if (!lossless) coefficients.Write(dc8, 0, x, y, 8);
                else
                    for (int row = y; row < y + 8; row += 4)
                        for (int col = x; col < x + 8; col += 4)
                            coefficients.Write(dc4, 0, col, row, 4, splitLuma: true, lossless: true);
                for (int plane = 1; plane < 3; plane++)
                    coefficients.Write(dc4, plane, x / 2, y / 2, 4, lossless: lossless);
            }

        var header = new BitWriter();
        header.Write(1, 4);
        header.Write(0, 3);
        header.Write(3, 2);
        header.Write(quantizer, 8);
        header.Write(1, 5);
        for (int segment = 0; segment < 8; segment++)
        {
            header.Write(segment == 1 ? 1u : 0u, 1);
            if (segment == 1) header.Write((uint)(-quantizer & 511), 9);
            header.Write(0, 7);
        }
        header.Write(0, 1); // No per-superblock quantizer changes.
        header.Write(0, 17); // No deblocking or transform size selection.
        header.Write(1, 1); // Reduced transform set.
        byte[] frame = AvifEncoder.Obu(6, [.. header.Finish(false), .. symbols.Finish()]);
        string file = Path.Combine(directory, "mixed-lossless-segments.ivf");
        using (var output = File.Create(file))
        {
            Av1Ivf.WriteHeader(output, new Av1VideoInfo(size, size, 30, 1));
            Av1Ivf.WritePacket(output, 0, [0x12, 0, .. AvifEncoder.Obu(1, Av1Syntax.Sequence(size, size)), .. frame]);
        }
        using var input = File.OpenRead(file);
        byte[] expected = Av1Ivf.DecodeScalableTimedFrames(input, 0).Single().Picture.Pixels;
        await Compare(ffmpeg, file, "libdav1d", expected);
        await Compare(ffmpeg, file, "libaom-av1", expected);
        Console.WriteLine($"mixed-lossless-segments SHA256={Convert.ToHexString(SHA256.HashData(expected))}");

        string temporalFile = Path.Combine(directory, "temporal-segment-map.ivf");
        using (var output = File.Create(temporalFile))
        {
            Av1Ivf.WriteHeader(output, new Av1VideoInfo(size, size, 30, 4));
            Av1Ivf.WritePacket(output, 0, [0x12, 0, .. AvifEncoder.Obu(1, Av1Syntax.Sequence(size, size)), .. frame]);
            for (int i = 1; i < 4; i++)
                Av1Ivf.WritePacket(output, i, [0x12, 0, .. PredictedFrame(i, updateMap: i == 1)]);
        }
        using var temporal = File.OpenRead(temporalFile);
        var pictures = Av1Ivf.DecodeScalableTimedFrames(temporal).ToArray();
        if (pictures.Length != 4 || pictures.Where((picture, index) => picture.Timestamp != index ||
            !picture.Picture.Pixels.AsSpan().SequenceEqual(expected)).Any())
            throw new InvalidDataException("A predicted or inherited segment map changed the decoded picture.");
        byte[] all = pictures.SelectMany(picture => picture.Picture.Pixels).ToArray();
        await Compare(ffmpeg, temporalFile, "libdav1d", all);
        await Compare(ffmpeg, temporalFile, "libaom-av1", all);
        Console.WriteLine($"temporal-segment-map SHA256={Convert.ToHexString(SHA256.HashData(all))}");

        string motionFile = Path.Combine(directory, "mixed-lossless-inter-prediction.ivf");
        using (var output = File.Create(motionFile))
        {
            Av1Ivf.WriteHeader(output, new Av1VideoInfo(size, size, 30, 2));
            Av1Ivf.WritePacket(output, 0, [0x12, 0, .. AvifEncoder.Obu(1, Av1Syntax.Sequence(size, size)), .. frame]);
            Av1Ivf.WritePacket(output, 1, [0x12, 0, .. PredictedFrame(1, updateMap: true, interPrediction: true)]);
        }
        using var motionInput = File.OpenRead(motionFile);
        var motion = Av1Ivf.DecodeScalableTimedFrames(motionInput).ToArray();
        if (motion.Length != 2 || !motion[0].Picture.Pixels.AsSpan().SequenceEqual(expected) ||
            motion[1].Picture.Pixels[0] == expected[0] || motion[1].Picture.Pixels[8] == expected[8])
            throw new InvalidDataException("Mixed-segment inter prediction did not apply both residuals.");
        byte[] withMotion = motion.SelectMany(picture => picture.Picture.Pixels).ToArray();
        await Compare(ffmpeg, motionFile, "libdav1d", withMotion);
        await Compare(ffmpeg, motionFile, "libaom-av1", withMotion);
        Console.WriteLine($"Mixed lossless inter prediction SHA256={Convert.ToHexString(SHA256.HashData(withMotion))}");

        byte[] PredictedFrame(int index, bool updateMap, bool interPrediction = false)
        {
            var tile = new SymbolWriter();
            var partition = new AdaptiveCdf(ProbabilityTables.Partition[0][0]);
            var blockSkip = new AdaptiveCdf([ProbabilityTables.Skip[0], 32768]);
            var segmentPredictors = Enumerable.Range(0, 3).Select(_ => new AdaptiveCdf([16384, 32768])).ToArray();
            AdaptiveCdf[] intraFlags = [new([806, 32768]), new([20186, 32768]), new([26538, 32768])];
            AdaptiveCdf[] singleGroup = [new([16973, 32768]), new([29744, 32768])];
            AdaptiveCdf[] singleForward = [new([19647, 32768]), new([31194, 32768])];
            AdaptiveCdf[] singleLast = [new([24773, 32768]), new([31895, 32768])];
            AdaptiveCdf[] newVector = [new([24035, 32768]), new([8386, 32768]), new([4676, 32768])];
            var globalVector = new AdaptiveCdf([2175, 32768]);
            var prediction = new AdaptiveCdf([18673, 19845, 22631, 23318, 23950, 24649, 25527, 27364, 28152, 29701, 29984, 30852, 32768]);
            var uvMode = new AdaptiveCdf(CoefficientTables.ChromaModes.AsSpan(0, 14).ToArray());
            var levels = new CoefficientWriter(tile, quantizer, [16, 8, 8], [16, 8, 8]) { TrackTransformMagnitudes = true };
            tile.Write(3, new AdaptiveCdf(ProbabilityTables.Partition[1][0]));
            for (int y = 0; y < size; y += 8)
                for (int x = 0; x < size; x += 8)
                {
                    int neighbours = (x > 0 ? 1 : 0) + (y > 0 ? 1 : 0);
                    bool lossless = x > 0;
                    tile.Write(0, partition);
                    tile.Write(0, blockSkip);
                    if (updateMap) tile.Write(1, segmentPredictors[neighbours]);
                    if (interPrediction)
                    {
                        tile.Write(1, intraFlags[0]);
                        int refContext = neighbours == 0 ? 0 : 1;
                        tile.Write(0, singleGroup[refContext]);
                        tile.Write(0, singleForward[refContext]);
                        tile.Write(0, singleLast[refContext]);
                        tile.Write(1, newVector[neighbours]);
                        tile.Write(0, globalVector);
                    }
                    else
                    {
                        tile.Write(0, intraFlags[neighbours]);
                        tile.Write(0, prediction);
                        tile.Write(0, uvMode);
                    }
                    if (!lossless) levels.Write(dc8, 0, x, y, 8, inter: interPrediction);
                    else
                        for (int row = y; row < y + 8; row += 4)
                            for (int col = x; col < x + 8; col += 4)
                                levels.Write(dc4, 0, col, row, 4, inter: interPrediction, splitLuma: true, lossless: true);
                    for (int plane = 1; plane < 3; plane++)
                        levels.Write(dc4, plane, x / 2, y / 2, 4, inter: interPrediction, lossless: lossless);
                }

            var bits = new BitWriter();
            bits.Write(3, 4); // Shown inter frame.
            bits.Write(0, 6); // Reuse frame geometry and the LAST reference's state.
            bits.Write(1u << index, 8);
            for (int reference = 0; reference < 7; reference++) bits.Write((uint)(index - 1), 3);
            bits.Write(0, 6); // Render size, precision, interpolation and motion mode.
            bits.Write(3, 2);
            bits.Write(quantizer, 8);
            bits.Write(1, 5);
            bits.Write(updateMap ? 6u : 0u, updateMap ? 3 : 2);
            bits.Write(0, 19);
            bits.Write(1, 1);
            bits.Write(0, 7);
            return AvifEncoder.Obu(6, [.. bits.Finish(false), .. tile.Finish()]);
        }
    }

    private static async Task CheckCadenceQuantization(string directory, string ffmpeg)
    {
        const int interval = 31, quantizer = 84;
        var info = new Av1VideoInfo(64, 48, 30, 2 * interval + 7);
        int area = info.Width * info.Height, frameBytes = area * 3 / 2;
        byte[] source = new byte[frameBytes * info.FrameCount];
        Array.Fill(source, (byte)128);
        for (int frame = 0; frame < info.FrameCount; frame++)
        {
            int offset = frame * frameBytes;
            int level = 24 * (((frame + 1) / 4) % 4);
            for (int y = 0; y < info.Height; y++)
                for (int x = 0; x < info.Width; x++)
                    source[offset + y * info.Width + x] = (byte)(48 + level + (3 * x + 5 * y) % 96);
        }

        using var raw = new MemoryStream(source);
        using var baseline = new MemoryStream();
        using var candidate = new MemoryStream();
        Av1Ivf.Encode(raw, baseline, info, quantizer, interval);
        raw.Position = 0;
        var phases = new List<int>();
        Av1Ivf.EncodeWithCadenceQuantization(raw, candidate, info, interval, (output, group, phase, offset) =>
        {
            if (phase >= 0 && offset == 0) phases.Add(phase);
            Av1Ivf.Encode(raw, output, group, quantizer + offset, interval, 1, reportStatistics: null,
                keyQuantizerDelta: -offset, cadencePhase: phase);
        });
        if (!phases.SequenceEqual([3, 0]) || raw.Position != raw.Length || candidate.Length > baseline.Length)
            throw new InvalidDataException("Cadence quantization changed source consumption or missed the expected phases.");
        raw.Position = 0;
        using var publicOutput = new MemoryStream();
        Av1Ivf.EncodeWithCadenceQuantization(raw, publicOutput, info, quantizer, interval);
        if (!publicOutput.ToArray().AsSpan().SequenceEqual(candidate.ToArray()))
            throw new InvalidDataException("The public cadence encoder selected a different stream.");

        baseline.Position = 0;
        candidate.Position = 0;
        var control = Av1Ivf.DecodeFrames(baseline).ToArray();
        var selected = Av1Ivf.DecodeFrames(candidate).ToArray();
        if (selected.Length != info.FrameCount || control.Length != info.FrameCount)
            throw new InvalidDataException("Cadence quantization changed the picture count.");
        long baselineGopError = 0, selectedGopError = 0;
        for (int frame = 0; frame < selected.Length; frame++)
        {
            long baselineError = Error(control[frame].Pixels, frame);
            long selectedError = Error(selected[frame].Pixels, frame);
            if (selected[frame].Index != frame || selected[frame].IsKeyFrame != (frame % interval == 0) ||
                selectedError > baselineError * Math.Pow(10, .5 / 10) ||
                frame % interval == 0 && !selected[frame].Pixels.AsSpan().SequenceEqual(control[frame].Pixels))
                throw new InvalidDataException("Cadence quantization changed a keyframe or exceeded the per-picture quality limit.");
            baselineGopError += baselineError;
            selectedGopError += selectedError;
            if ((frame + 1) % interval != 0 && frame + 1 != selected.Length) continue;
            if (selectedGopError > baselineGopError)
                throw new InvalidDataException("Cadence quantization exceeded the GOP quality limit.");
            baselineGopError = selectedGopError = 0;
        }
        string path = Path.Combine(directory, "cadence-quantization.ivf");
        await File.WriteAllBytesAsync(path, candidate.ToArray());
        byte[] expected = selected.SelectMany(picture => picture.Pixels).ToArray();
        foreach (string referenceDecoder in new[] { "libdav1d", "libaom-av1" })
            await Compare(ffmpeg, path, referenceDecoder, expected);

        long Error(byte[] decoded, int frame)
        {
            long error = 0;
            for (int sample = 0; sample < frameBytes; sample++)
            {
                int difference = source[frame * frameBytes + sample] - decoded[sample];
                error += difference * difference;
            }
            return error;
        }
    }

    private static async Task CheckAdaptiveGops(string directory, string ffmpeg)
    {
        const int interval = 8, quantizer = 55;
        var info = new Av1VideoInfo(96, 80, 30, 2 * interval + 3);
        int luma = info.Width * info.Height, frameBytes = luma * 3 / 2;
        byte[] raw = new byte[frameBytes * info.FrameCount];
        raw.AsSpan().Fill(128);
        for (int frame = 0; frame < info.FrameCount; frame++)
        {
            int level = frame < interval ? 48 + 2 * frame : (frame & 1) == 0 ? 64 : 192;
            for (int y = 0; y < info.Height; y++)
                for (int x = 0; x < info.Width; x++)
                    raw[frame * frameBytes + y * info.Width + x] = (byte)(level + ((x * 13 + y * 3) & 31));
        }

        using var source = new MemoryStream(raw);
        using var encoded = new MemoryStream();
        var selections = new List<Av1Ivf.GopPrediction>();
        Av1Ivf.EncodeAdaptiveGops(source, encoded, info, interval, (output, gop, prediction, _) =>
        {
            selections.Add(prediction);
            if (prediction != Av1Ivf.GopPrediction.LowDelay)
                Av1Ivf.EncodeBuffered(source, output, gop, quantizer + 9, interval, 6, CompoundEncodingMode.None,
                    hierarchicalAnchors: true, keyAdaptiveQuantization: 8, searchKeyFrameModes: true);
            else
                Av1Ivf.Encode(source, output, gop, quantizer, interval, 2, null, directionalKey: true,
                    keyAdaptiveQuantization: 8);
        });
        if (selections is not [Av1Ivf.GopPrediction.QuietLookahead, Av1Ivf.GopPrediction.LowDelay, Av1Ivf.GopPrediction.LowDelay] ||
            source.Position != source.Length)
            throw new InvalidDataException("Adaptive video selected the wrong prediction structure.");
        encoded.Position = 0;
        var pictures = Av1Ivf.DecodeTimedFrames(encoded).ToArray();
        if (pictures.Length != info.FrameCount ||
            pictures.Where((frame, i) => frame.Timestamp != i || frame.Picture.IsKeyFrame != (i % interval == 0)).Any())
            throw new InvalidDataException("Adaptive video changed the display order or forced keyframe cadence.");

        string file = Path.Combine(directory, "adaptive-gops.ivf");
        await File.WriteAllBytesAsync(file, encoded.ToArray());
        byte[] expected = pictures.SelectMany(frame => frame.Picture.Pixels).ToArray();
        await Compare(ffmpeg, file, "libdav1d", expected);
        await Compare(ffmpeg, file, "libaom-av1", expected);
        Console.WriteLine($"adaptive-gops SHA256={Convert.ToHexString(SHA256.HashData(expected))}");

        for (int frame = interval; frame < 2 * interval; frame++)
            for (int y = 0; y < info.Height; y++)
                for (int x = 0; x < info.Width; x++)
                    raw[frame * frameBytes + y * info.Width + x] = (byte)(((frame + x + y) & 1) == 0 ? 48 : 208);
        source.Position = 0;
        encoded.SetLength(0);
        selections.Clear();
        Av1Ivf.EncodeAdaptiveGops(source, encoded, info, interval, (output, gop, prediction, _) =>
        {
            selections.Add(prediction);
            if (prediction == Av1Ivf.GopPrediction.LowDelay) Av1Ivf.Encode(source, output, gop, quantizer, interval);
            else Av1Ivf.EncodeBuffered(source, output, gop, quantizer, interval, 6);
        }, detectTexture: true);
        if (selections is not [Av1Ivf.GopPrediction.QuietLookahead, Av1Ivf.GopPrediction.TexturedLookahead, Av1Ivf.GopPrediction.LowDelay])
            throw new InvalidDataException("Adaptive video did not distinguish busy texture from near-static pictures.");

        Array.Fill(raw, (byte)128);
        source.Position = 0;
        encoded.SetLength(0);
        int comparisons = 0;
        EncodeCompared(source, encoded, info);
        encoded.Position = 0;
        var compared = Av1Ivf.DecodeTimedFrames(encoded).ToArray();
        if (comparisons != 3 || source.Position != source.Length || compared.Length != info.FrameCount ||
            compared.Where((frame, i) => frame.Timestamp != i || frame.Picture.IsKeyFrame != (i % interval == 0)).Any() ||
            compared.SelectMany(frame => frame.Picture.Pixels).Any(pixel => pixel != 128))
            throw new InvalidDataException("GOP comparison did not keep the smaller exact reconstruction and original cadence.");
        using var concurrent = new MemoryStream();
        Av1Ivf.EncodeParallelGops(() => new MemoryStream(raw), concurrent, info, interval, 2, EncodeCompared);
        if (comparisons != 6 || !concurrent.ToArray().AsSpan().SequenceEqual(encoded.ToArray()))
            throw new InvalidDataException("Parallel adaptive encoding changed the IVF bytes or skipped a GOP comparison.");

        void EncodeCompared(Stream input, Stream output, Av1VideoInfo segment)
        {
            Av1Ivf.EncodeAdaptiveGops(input, output, segment, interval, (packets, gop, prediction, _) =>
            {
                if (prediction == Av1Ivf.GopPrediction.LowDelay)
                {
                    Interlocked.Increment(ref comparisons);
                    Av1Ivf.Encode(input, packets, gop, quantizer, interval);
                }
                else Av1Ivf.EncodeLossless(input, packets, new(gop.Width, gop.Height, 1, (uint)gop.FramesPerSecond, (uint)gop.FrameCount));
            }, detectTexture: true, comparePrediction: true);
        }
    }

    private static async Task CheckAnchorDisplayReuse(string directory, string ffmpeg)
    {
        var info = new Av1VideoInfo(96, 80, 30, 19);
        byte[] raw = new byte[info.Width * info.Height * 3 / 2 * info.FrameCount];
        var random = new Random(1429);
        for (int i = 0; i < raw.Length; i++) raw[i] = (byte)(128 + random.Next(-1, 2));
        using var source = new MemoryStream(raw);
        using var ordinary = new MemoryStream();
        using var compact = new MemoryStream();
        Av1Ivf.EncodeBuffered(source, ordinary, info, 110, 30, 6, CompoundEncodingMode.None, hierarchicalAnchors: true);
        source.Position = 0;
        Av1Ivf.EncodeBuffered(source, compact, info, 110, 30, 6, CompoundEncodingMode.None, hierarchicalAnchors: true,
            anchorDisplayTolerance: 10);
        if (compact.Length >= ordinary.Length) throw new InvalidDataException("Approximate anchor display failed to save bytes.");

        ordinary.Position = compact.Position = 0;
        using var baseline = new MemoryStream();
        using var output = new MemoryStream();
        Av1Ivf.Decode(ordinary, baseline);
        Av1Ivf.Decode(compact, output);
        byte[] expected = output.ToArray();
        if (!expected.AsSpan().SequenceEqual(baseline.ToArray()))
            throw new InvalidDataException("Anchor display changed the reconstruction of the flat noise fixture.");
        byte[] stream = compact.ToArray();
        bool mixedPacket = false;
        for (int offset = 32; offset < stream.Length;)
        {
            int length = ReadInt32LittleEndian(stream.AsSpan(offset));
            ReadOnlySpan<byte> units = stream.AsSpan(offset + 12, length);
            offset += 12 + length;
            bool stored = false;
            while (!units.IsEmpty)
            {
                var obu = Av1Obu.Read(ref units);
                stored |= obu.Type == Av1ObuType.Frame && (obu.Payload[0] >> 4) == 2;
                mixedPacket |= stored && obu.Type == Av1ObuType.FrameHeader;
            }
        }
        if (!mixedPacket) throw new InvalidDataException("Expected a temporal unit with hidden coding and a stored display.");
        string file = Path.Combine(directory, "anchor-display-reuse.ivf");
        await File.WriteAllBytesAsync(file, stream);
        await Compare(ffmpeg, file, "libdav1d", expected);
        await Compare(ffmpeg, file, "libaom-av1", expected);
        Console.WriteLine($"anchor-display-reuse {ordinary.Length} to {compact.Length} bytes");
    }

    private static async Task CheckBufferedLocalMotion(string directory, string ffmpeg)
    {
        foreach (var (name, retainAnchors, hierarchical, alternateTransforms, bothReferences, fineSearch, leafSpan) in new[]
        {
            ("buffered-local-motion", false, false, false, false, false, 0),
            ("buffered-retained-anchors", true, false, false, false, false, 0),
            ("buffered-hierarchical-anchors", true, true, false, false, false, 0),
            ("buffered-inter-transforms", true, true, true, false, false, 0),
            ("buffered-partition-references", true, true, true, true, false, 0),
            ("buffered-fine-motion-adaptive-rates", true, true, true, true, true, 0),
            ("buffered-rolling-leaf-references", true, true, true, true, false, 6)
        })
        {
            var info = new Av1VideoInfo(96, 80, 30, retainAnchors ? 31 : 11);
            int interval = retainAnchors ? 13 : 5;
            using var source = new MemoryStream(FractionalPan(info, 1));
            using var video = new MemoryStream();
            Av1Ivf.EncodeBuffered(source, video, info, 55, interval, retainAnchors ? 8 : 2, CompoundEncodingMode.None,
                singleLocal: true, localPartitionUnits: 4,
                filterMode: retainAnchors ? VideoFilterMode.Switchable : VideoFilterMode.Regular,
                optimizeInter: true, deblockingStrength: -1, cdefStrength: -1, localWarp: retainAnchors,
                directionalKey: retainAnchors, retainAnchors: retainAnchors, anchorQuantizerDelta: retainAnchors ? -8 : 0,
                hierarchicalAnchors: hierarchical, expandedTransforms: alternateTransforms,
                allowTransformSplit: alternateTransforms, splitMediumTransforms: alternateTransforms,
                searchBothPartitionReferences: bothReferences, fullResolutionMotionCost: bothReferences,
                interDeadZone: bothReferences ? 80 : 70, widerFineMotionSearch: fineSearch,
                adaptInterCoefficientRates: fineSearch, leafReferenceSpan: leafSpan);
            string path = Path.Combine(directory, name + ".ivf");
            byte[] encoded = video.ToArray();
            await File.WriteAllBytesAsync(path, encoded);
            if (hierarchical && leafSpan == 0) CheckHierarchicalRetry(encoded);
            video.Position = 0;
            using var reconstructed = new MemoryStream();
            int index = 0;
            foreach (var frame in Av1Ivf.DecodeFrames(video))
            {
                if (frame.Index != index || frame.IsKeyFrame != (index % interval == 0))
                    throw new InvalidDataException("Buffered local motion changed the display order or keyframe cadence.");
                reconstructed.Write(frame.Pixels);
                index++;
            }
            if (index != info.FrameCount) throw new InvalidDataException("Buffered local motion changed the displayed frame count.");
            byte[] decoded = reconstructed.ToArray();
            foreach (string referenceDecoder in new[] { "libdav1d", "libaom-av1" })
                await Compare(ffmpeg, path, referenceDecoder, decoded);
        }
    }

    private static void CheckHierarchicalRetry(byte[] encoded)
    {
        int keyBytes = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(encoded.AsSpan(32, 4));
        int nextOffset = 44 + keyBytes;
        int nextBytes = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(encoded.AsSpan(nextOffset, 4));
        int start = nextOffset + 12;
        ReadOnlySpan<byte> frames = encoded.AsSpan(start + 2, nextBytes - 2);
        int hidden = 0;
        while ((AvifDecoder.Obu(ref frames, 50)[0] >> 4) == 2) hidden++;
        if (hidden < 3) throw new InvalidDataException("Expected a temporal unit with three hidden anchors.");

        var retry = new Av1Decoder();
        var clean = new Av1Decoder();
        retry.DecodeFrame(encoded.AsSpan(44, keyBytes));
        clean.DecodeFrame(encoded.AsSpan(44, keyBytes));
        Reject(() => retry.DecodeFrame(encoded.AsSpan(start, nextBytes - 1)));
        byte[] expected = clean.DecodeFrame(encoded.AsSpan(start, nextBytes));
        if (!expected.AsSpan().SequenceEqual(retry.DecodeFrame(encoded.AsSpan(start, nextBytes))))
            throw new InvalidDataException("A truncated temporal unit changed an anchor slot.");
    }

    private static async Task CheckCompoundSkip(string directory, string ffmpeg)
    {
        const int width = 32, height = 16, step = width * height, size = step * 3 / 2;
        var frames = new[] { new byte[size], new byte[size], new byte[size] };
        for (int i = 0; i < frames.Length; i++)
        {
            frames[i].AsSpan().Fill(128);
            for (int y = 0; y < height; y++)
            {
                frames[i].AsSpan(y * width, width / 2).Fill((byte)(40 + i * 60));
                frames[i].AsSpan(y * width + width / 2, width / 2).Fill(i == 2 ? (byte)160 : (byte)60);
            }
        }

        // The displayed order crosses the eight-bit order-hint boundary.
        byte[] hints = [254, 254, 254, 254, 254, 254, 254, 254];
        byte[] key = Av1Encoder.EncodePicture(frames[0], width, height, 3, null, null, 0, 0, out byte[] past,
            referenceHints: hints, orderHint: 254);
        byte[] hidden = Av1Encoder.EncodePicture(frames[2], width, height, 3, past, null, 0, 1, out byte[] future,
            hidden: true, referenceHints: hints, orderHint: 0);
        hints[1] = 0;
        var statistics = new VideoEncodingStatistics();
        byte[] middle = Av1Encoder.EncodePicture(frames[1], width, height, 3, past, future, 0, 0, out byte[] expected,
            statistics: statistics, referenceHints: hints, orderHint: 255, compoundMode: CompoundEncodingMode.Skip);
        if (statistics.MotionBlocks[7] == 0 || statistics.MotionBlocks.Take(7).Sum() == 0)
            throw new InvalidDataException("Expected compound and single-reference blocks in the same frame.");

        var decoder = new Av1Decoder();
        byte[] keyPacket = [0x12, 0, .. AvifEncoder.Obu(1, Av1Syntax.Sequence(width, height, orderHints: true)), .. key];
        byte[] mixedPacket = [0x12, 0, .. hidden, .. middle];
        byte[] showPacket = [0x12, 0, .. Av1Syntax.ShowExisting(1)];
        decoder.DecodeFrame(keyPacket);
        Reject(() => decoder.DecodeFrame(mixedPacket.AsSpan(0, mixedPacket.Length - 1)));
        Reject(() => decoder.DecodeFrame(showPacket));
        if (!decoder.DecodeFrame(mixedPacket).AsSpan().SequenceEqual(expected) ||
            !decoder.DecodeFrame(showPacket).AsSpan().SequenceEqual(future))
            throw new InvalidDataException("Compound skip did not reconstruct or display the correct pictures.");

        using var source = new MemoryStream([.. frames[0], .. frames[1], .. frames[2]]);
        using var video = new MemoryStream();
        Av1Ivf.EncodeBuffered(source, video, new(width, height, 30, 3), 3, 30, 2, CompoundEncodingMode.Skip);
        string file = Path.Combine(directory, "buffered-compound.ivf");
        await File.WriteAllBytesAsync(file, video.ToArray());
        video.Position = 0;
        using var raw = new MemoryStream();
        Av1Ivf.Decode(video, raw);
        foreach (string referenceDecoder in new[] { "libdav1d", "libaom-av1" })
            await Compare(ffmpeg, file, referenceDecoder, raw.ToArray());

        string wrapFile = Path.Combine(directory, "buffered-compound-wrap.ivf");
        using (var wrap = File.Create(wrapFile))
        {
            Av1Ivf.WriteHeader(wrap, new(width, height, 30, 3));
            Av1Ivf.WritePacket(wrap, 0, keyPacket);
            Av1Ivf.WritePacket(wrap, 1, mixedPacket);
            Av1Ivf.WritePacket(wrap, 2, showPacket);
        }
        foreach (string referenceDecoder in new[] { "libdav1d", "libaom-av1" })
            await Compare(ffmpeg, wrapFile, referenceDecoder, [.. past, .. expected, .. future]);

        const int repeats = 131;
        using var longSource = new MemoryStream();
        for (int i = 0; i < repeats; i++) longSource.Write(frames[0]);
        longSource.Write(frames[1]);
        longSource.Write(frames[2]);
        longSource.Position = 0;
        using var longVideo = new MemoryStream();
        Av1Ivf.EncodeBuffered(longSource, longVideo, new(width, height, 30, repeats + 2), 3,
            keyFrameInterval: repeats + 2, groupSize: 2, compoundMode: CompoundEncodingMode.Skip);
        string longFile = Path.Combine(directory, "buffered-compound-repeats.ivf");
        await File.WriteAllBytesAsync(longFile, longVideo.ToArray());
        longVideo.Position = 0;
        using var longRaw = new MemoryStream();
        Av1Ivf.Decode(longVideo, longRaw);
        if (longRaw.Length != longSource.Length) throw new InvalidDataException("A long repeat changed the frame count.");
        foreach (string referenceDecoder in new[] { "libdav1d", "libaom-av1" })
            await Compare(ffmpeg, longFile, referenceDecoder, longRaw.ToArray());
    }

    private static async Task CheckCompoundResidual(string directory, string ffmpeg)
    {
        const int width = 48, height = 16, luma = width * height, size = luma * 3 / 2;
        byte[,] values = { { 40, 40, 60 }, { 104, 100, 60 }, { 160, 160, 160 } };
        byte[] source = new byte[size * 3];
        source.AsSpan().Fill(128);
        for (int frame = 0; frame < 3; frame++)
            for (int row = 0; row < height; row++)
                for (int part = 0; part < 3; part++)
                    source.AsSpan(frame * size + row * width + part * 16, 16).Fill(values[frame, part]);
        using var input = new MemoryStream(source);
        using var video = new MemoryStream();
        Av1Ivf.EncodeBuffered(input, video, new(width, height, 30, 3), 3, 30, 2, CompoundEncodingMode.Residual);
        string file = Path.Combine(directory, "buffered-compound-residual.ivf");
        await File.WriteAllBytesAsync(file, video.ToArray());
        video.Position = 0;
        using var raw = new MemoryStream();
        Av1Ivf.Decode(video, raw, (index, skip, residual, _, _, _, _) =>
        {
            if (index == 1 && (skip == 0 || residual == 0))
                throw new InvalidDataException("Expected coded compound residuals alongside compound skip.");
        });
        byte[] decoded = raw.ToArray();
        if (decoded.Length != source.Length || decoded[size] == 100 || Math.Abs(decoded[size] - source[size]) > 1)
            throw new InvalidDataException("The residual did not correct the two-reference prediction.");
        foreach (string referenceDecoder in new[] { "libdav1d", "libaom-av1" })
            await Compare(ffmpeg, file, referenceDecoder, decoded);
    }

    private static async Task CheckHierarchicalCompound(string directory, string ffmpeg)
    {
        const int width = 64, height = 48, count = 13, group = 4;
        const int pictureBytes = width * height * 3 / 2;
        var source = new byte[count * pictureBytes];
        var random = new Random(1986);
        for (int frame = 0; frame < count; frame += 2)
            for (int i = 0; i < pictureBytes; i++)
                source[frame * pictureBytes + i] = (byte)random.Next(24, 224);
        for (int frame = 1; frame < count; frame += 2)
            for (int i = 0; i < pictureBytes; i++)
                source[frame * pictureBytes + i] = (byte)((source[(frame - 1) * pictureBytes + i] +
                    source[(frame + 1) * pictureBytes + i] + 1) / 2);
        using var input = new MemoryStream(source);
        using var output = new MemoryStream();
        Av1Ivf.EncodeBuffered(input, output, new(width, height, 30, count), quantizer: 9, keyFrameInterval: count,
            groupSize: group, compoundMode: CompoundEncodingMode.LocalRateDistortion, hierarchicalAnchors: true);
        string file = Path.Combine(directory, "hierarchical-compound.ivf");
        await File.WriteAllBytesAsync(file, output.ToArray());
        output.Position = 0;
        using var decoded = new MemoryStream();
        int compoundBlocks = 0;
        Av1Ivf.Decode(output, decoded, (_, skip, residual, _, _, _, _) => compoundBlocks += skip + residual);
        if (compoundBlocks == 0 || decoded.Length != source.Length)
            throw new InvalidDataException("Hierarchical encoding did not produce and display compound pictures.");
        var pixels = decoded.ToArray();
        output.Position = 0;
        if (!Av1Ivf.DecodeScalableTimedFrames(output, 0).SelectMany(frame => frame.Picture.Pixels).SequenceEqual(pixels))
            throw new InvalidDataException("The legacy and scalable decoders disagree on hierarchical compound prediction.");
        await Compare(ffmpeg, file, "libdav1d", pixels);
        await Compare(ffmpeg, file, "libaom-av1", pixels);
        Console.WriteLine($"Hierarchical prediction used {compoundBlocks} compound blocks.");

        using var baseline = EncodeDifferenceWeighted(anchorStrength: 0);
        using var adaptive = EncodeDifferenceWeighted(anchorStrength: 24);
        byte[] stream = adaptive.ToArray();
        if (stream.AsSpan().SequenceEqual(baseline.ToArray()))
            throw new InvalidDataException("Adaptive quantization did not change the hierarchical reference stream.");
        string adaptiveFile = Path.Combine(directory, "hierarchical-compound-adaptive-anchors.ivf");
        await File.WriteAllBytesAsync(adaptiveFile, stream);
        adaptive.Position = 0;
        using var adaptivePixels = new MemoryStream();
        Av1Ivf.Decode(adaptive, adaptivePixels);
        if (adaptivePixels.Length != source.Length)
            throw new InvalidDataException("The hierarchical adaptive anchor stream lost displayed pictures.");
        byte[] adaptiveFrames = adaptivePixels.ToArray();
        await Compare(ffmpeg, adaptiveFile, "libdav1d", adaptiveFrames);
        await Compare(ffmpeg, adaptiveFile, "libaom-av1", adaptiveFrames);

        MemoryStream EncodeDifferenceWeighted(int anchorStrength)
        {
            input.Position = 0;
            var video = new MemoryStream();
            Av1Ivf.EncodeBuffered(input, video, new(width, height, 30, count), quantizer: 100, keyFrameInterval: count,
                groupSize: 6, compoundMode: CompoundEncodingMode.DifferenceWeighted, singleLocal: true,
                filterMode: VideoFilterMode.Regular, hierarchicalAnchors: true, anchorQuantizerDelta: -30,
                anchorAdaptiveQuantization: anchorStrength);
            return video;
        }
    }

    private static async Task CheckRollingLeafReferences(string directory, string ffmpeg)
    {
        const int width = 64, height = 48, count = 14, interval = 7;
        const int pictureBytes = width * height * 3 / 2;
        var source = new byte[count * pictureBytes];
        var random = new Random(1986);
        random.NextBytes(source);
        for (int first = 0; first < count; first += interval)
        {
            source.AsSpan((first + 1) * pictureBytes, pictureBytes).CopyTo(source.AsSpan((first + 2) * pictureBytes));
            source.AsSpan((first + 1) * pictureBytes, pictureBytes).CopyTo(source.AsSpan((first + 3) * pictureBytes));
        }

        var info = new Av1VideoInfo(width, height, 30, count);
        using var baseline = Encode(source, info, interval, rolling: false);
        using var output = Encode(source, info, interval, rolling: true);
        if (output.Length >= baseline.Length)
            throw new InvalidDataException("A rolling reference did not reduce the repeated leaves.");
        await Verify(output, "buffered-rolling-compact-leaf.ivf", count, interval);

        using var adaptive = Encode(source, info, interval, rolling: true, anchorAdaptiveQuantization: 12);
        if (adaptive.ToArray().AsSpan().SequenceEqual(output.ToArray()))
            throw new InvalidDataException("Adaptive quantization did not change the rolling reference stream.");
        await Verify(adaptive, "buffered-rolling-adaptive-anchor.ivf", count, interval);

        const int wideWidth = 128, wideHeight = 64, wideCount = 18, wideInterval = 9;
        const int widePictureBytes = wideWidth * wideHeight * 3 / 2;
        var wideInfo = new Av1VideoInfo(wideWidth, wideHeight, 30, wideCount);
        byte[] changingReuse = new byte[widePictureBytes * wideCount];
        random.NextBytes(changingReuse);
        for (int first = 0; first < wideCount; first += wideInterval)
            for (int picture = 1; picture <= 7; picture++)
            {
                if (picture == 4) continue;
                int left = picture < 4 ? 0 : wideWidth / 2;
                for (int y = 0; y < wideHeight; y++)
                {
                    int row = y * wideWidth + left;
                    changingReuse.AsSpan((first + 4) * widePictureBytes + row, wideWidth / 2)
                        .CopyTo(changingReuse.AsSpan((first + picture) * widePictureBytes + row));
                }
            }
        using var earlier = Encode(changingReuse, wideInfo, wideInterval, rolling: true, anchorAdaptiveQuantization: 12);
        using var lookahead = Encode(changingReuse, wideInfo, wideInterval, rolling: true, anchorAdaptiveQuantization: 12,
            anchorReuseLookahead: true);
        if (lookahead.ToArray().AsSpan().SequenceEqual(earlier.ToArray()))
            throw new InvalidDataException("Pictures after the anchor did not change the stream.");
        await Verify(lookahead, "buffered-rolling-anchor-lookahead.ivf", wideCount, wideInterval);

        long[] qualityReference = Enumerable.Repeat(500L, count).ToArray();
        using var unrefined = Encode(source, info, interval, rolling: true, qualityReference: qualityReference);
        using var refined = Encode(source, info, interval, rolling: true, qualityReference: qualityReference,
            refineHiddenAnchors: true);
        if (refined.ToArray().AsSpan().SequenceEqual(unrefined.ToArray()))
            throw new InvalidDataException("The hidden anchor stayed unchanged despite missing the display quality limit.");
        await Verify(refined, "buffered-rolling-refined-anchor.ivf", count, interval);

        long[] reuseQuality = Enumerable.Repeat(50_000L, count).ToArray();
        using var coded = Encode(source, info, interval, rolling: true, qualityReference: reuseQuality);
        using var reused = Encode(source, info, interval, rolling: true, qualityReference: reuseQuality, reuseBufferedPictures: true);
        if (reused.Length >= coded.Length)
            throw new InvalidDataException("Reusing buffered pictures did not reduce the repeated leaves.");
        await Verify(reused, "buffered-rolling-reused-pictures.ivf", count, interval);

        using var pairs = Encode(source, info, interval, rolling: true, qualityReference: reuseQuality,
            reuseBufferedPictures: true, groupSize: 2);
        await Verify(pairs, "buffered-rolling-reference-pairs.ivf", count, interval);

        output.Position = 0;
        long[] nearLimit = Av1Ivf.DecodeNativeTimedFrames(output).Select((frame, i) =>
        {
            long error = 0;
            byte[] decoded = frame.Picture.Pixels;
            for (int j = 0; j < pictureBytes; j++)
            {
                int difference = source[i * pictureBytes + j] - decoded[j];
                error += difference * difference;
            }
            return error;
        }).ToArray();
        nearLimit[1] = (long)Math.Round(nearLimit[1] / 1.095);
        using var usualTarget = Encode(source, info, interval, rolling: true, qualityReference: nearLimit);
        using var tighter = Encode(source, info, interval, rolling: true, qualityReference: nearLimit, bufferedPictureLoss: 35);
        if (tighter.ToArray().AsSpan().SequenceEqual(usualTarget.ToArray()))
            throw new InvalidDataException("A tighter picture loss target did not change the trial stream.");
        await Verify(tighter, "buffered-rolling-picture-loss-target.ivf", count, interval);

        const int plateauInterval = 9, plateauCount = plateauInterval * 2;
        var plateauInfo = new Av1VideoInfo(width, height, 30, plateauCount);
        byte[] plateaus = new byte[plateauCount * pictureBytes];
        for (int i = 0; i < plateauCount; i++)
        {
            Span<byte> frame = plateaus.AsSpan(i * pictureBytes, pictureBytes);
            frame[..(width * height)].Fill((byte)(48 + 48 * (i % plateauInterval / 3)));
            frame[(width * height)..].Fill(128);
            frame[0] += (byte)(i % 3);
        }
        using var fixedGroups = Encode(plateaus, plateauInfo, plateauInterval, rolling: true, groupSize: 6);
        using var alignedGroups = Encode(plateaus, plateauInfo, plateauInterval, rolling: true, groupSize: 6, alignBufferedGroups: true);
        if (fixedGroups.ToArray().AsSpan().SequenceEqual(alignedGroups.ToArray()))
            throw new InvalidDataException("A sudden source change did not shift the buffered groups.");
        await Verify(alignedGroups, "buffered-rolling-aligned-groups.ivf", plateauCount, plateauInterval);

        async Task Verify(MemoryStream video, string name, int frameCount, int keyInterval)
        {
            var frames = Av1Ivf.DecodeNativeTimedFrames(video).ToArray();
            if (frames.Length != frameCount ||
                frames.Where((frame, i) => frame.Timestamp != i || frame.Picture.IsKeyFrame != (i % keyInterval == 0)).Any())
                throw new InvalidDataException("Rolling leaf references changed the frame count or keyframe cadence.");
            byte[] pixels = frames.SelectMany(frame => frame.Picture.Pixels).ToArray();
            string file = Path.Combine(directory, name);
            await File.WriteAllBytesAsync(file, video.ToArray());
            await Compare(ffmpeg, file, "libdav1d", pixels);
            await Compare(ffmpeg, file, "libaom-av1", pixels);
        }

        static MemoryStream Encode(byte[] source, Av1VideoInfo info, int keyInterval, bool rolling,
            int anchorAdaptiveQuantization = 0, bool anchorReuseLookahead = false,
            long[]? qualityReference = null, bool refineHiddenAnchors = false, bool reuseBufferedPictures = false,
            int groupSize = 4, int? bufferedPictureLoss = null, bool alignBufferedGroups = false)
        {
            using var input = new MemoryStream(source);
            var video = new MemoryStream();
            Av1Ivf.EncodeBuffered(input, video, info, quantizer: 65, keyFrameInterval: keyInterval,
                groupSize: groupSize, compoundMode: CompoundEncodingMode.DifferenceWeighted, singleLocal: true,
                filterMode: VideoFilterMode.Regular, retainAnchors: true, anchorAdaptiveQuantization: anchorAdaptiveQuantization,
                rollingLeafReferences: rolling, qualityReference: qualityReference, anchorReuseLookahead: anchorReuseLookahead,
                refineHiddenAnchors: refineHiddenAnchors, reuseBufferedPictures: reuseBufferedPictures,
                bufferedPictureLoss: bufferedPictureLoss, alignBufferedGroups: alignBufferedGroups);
            video.Position = 0;
            return video;
        }
    }

    private static void CheckGuardedBufferedSelection()
    {
        const int interval = 6;
        var info = new Av1VideoInfo(32, 32, 30, interval * 2);
        var pixels = new byte[info.Width * info.Height * 3 / 2 * info.FrameCount];
        new Random(1986).NextBytes(pixels);
        using var source = new MemoryStream(pixels);
        using var expected = new MemoryStream();
        using var guarded = new MemoryStream();
        int tried = 0;
        Av1Ivf.Encode(source, expected, info, quantizer: 1, keyFrameInterval: interval);
        source.Position = 0;
        Av1Ivf.EncodeGuardedBufferedGops(source, guarded, info, interval,
            (input, output, group) => Av1Ivf.Encode(input, output, group, quantizer: 1, keyFrameInterval: interval),
            (input, output, group, errors) =>
            {
                if (errors.Count != group.FrameCount)
                    throw new InvalidDataException("A guarded candidate needs an error target for every displayed picture.");
                Av1Ivf.Encode(input, output, group, quantizer: 255, keyFrameInterval: interval);
                tried++;
            });
        if (tried != 2 || !guarded.ToArray().AsSpan().SequenceEqual(expected.ToArray()))
            throw new InvalidDataException("The quality guard accepted a smaller GOP that lost too much quality.");

        Array.Fill(pixels, (byte)96);
        source.Position = 0;
        using var repeated = new MemoryStream();
        using var selected = new MemoryStream();
        Av1Ivf.Encode(source, repeated, info, quantizer: 60, keyFrameInterval: interval, referenceFrames: 1,
            reportStatistics: null, reuseRepeats: true);
        source.Position = 0;
        Av1Ivf.EncodeGuardedBufferedGops(source, selected, info, interval,
            (input, output, group) => Av1Ivf.Encode(input, output, group, quantizer: 60, keyFrameInterval: interval),
            (input, output, group, _) => Av1Ivf.Encode(input, output, group, quantizer: 60, keyFrameInterval: interval,
                referenceFrames: 1, reportStatistics: null, reuseRepeats: true));
        if (!selected.ToArray().AsSpan().SequenceEqual(repeated.ToArray()))
            throw new InvalidDataException("The quality guard missed a smaller GOP with identical displayed quality.");

        source.Position = 0;
        using var fallback = new MemoryStream();
        Av1Ivf.EncodeGuardedBufferedGops(source, fallback, info, interval,
            (input, output, group) => Av1Ivf.Encode(input, output, group, quantizer: 60, keyFrameInterval: interval,
                referenceFrames: 1, reportStatistics: null, reuseRepeats: true),
            (_, output, _, _) => output.Write(new byte[32]));
        if (!fallback.ToArray().AsSpan().SequenceEqual(repeated.ToArray()))
            throw new InvalidDataException("The quality guard accepted an invalid buffered GOP.");

        source.Position = 0;
        using var alternateSelected = new MemoryStream();
        var trials = new List<Av1Ivf.GuardedGopResult>();
        Av1Ivf.EncodeGuardedBufferedGops(source, alternateSelected, info, interval,
            (input, output, group) => Av1Ivf.Encode(input, output, group, quantizer: 60, keyFrameInterval: interval),
            (_, output, _, _) => output.Write(new byte[32]), report: trials.Add,
            encodeAlternate: (input, output, group, _) => Av1Ivf.Encode(input, output, group, quantizer: 60,
                keyFrameInterval: interval, referenceFrames: 1, reportStatistics: null, reuseRepeats: true));
        if (!alternateSelected.ToArray().AsSpan().SequenceEqual(repeated.ToArray()) ||
            trials.Count != 4 || trials.Count(trial => trial.Trial == 2 && trial.Selected) != 2)
            throw new InvalidDataException("The quality guard missed a valid alternate GOP after an invalid primary trial.");
    }

    private static async Task CheckDistanceWeightedCompound(string directory, string ffmpeg)
    {
        const int width = 64, height = 48, count = 5, pictureBytes = width * height * 3 / 2;
        var source = new byte[count * pictureBytes];
        var random = new Random(1986);
        for (int i = 0; i < pictureBytes; i++)
        {
            int past = source[i] = (byte)random.Next(24, 224);
            int future = source[4 * pictureBytes + i] = (byte)random.Next(24, 224);
            for (int frame = 1; frame < 4; frame++)
            {
                int weight = ExternalInterReferences.DistanceWeight(frame, 4 - frame);
                source[frame * pictureBytes + i] = (byte)((weight * past + (16 - weight) * future + 8) >> 4);
            }
        }
        byte[] average = Encode(CompoundEncodingMode.LocalRateDistortion);
        byte[] weighted = Encode(CompoundEncodingMode.DistanceWeighted);
        if (weighted.Length >= average.Length)
            throw new InvalidDataException("Distance weighting did not improve the generated blend.");
        string file = Path.Combine(directory, "distance-weighted-compound.ivf");
        await File.WriteAllBytesAsync(file, weighted);
        using var encoded = new MemoryStream(weighted);
        var frames = Av1Ivf.DecodeScalableTimedFrames(encoded, 0).ToArray();
        if (frames.Length != count || frames.Where((frame, i) => frame.Timestamp != i).Any())
            throw new InvalidDataException("Incorrect display order for distance-weighted compound prediction.");
        byte[] pixels = frames.SelectMany(frame => frame.Picture.Pixels).ToArray();
        await Compare(ffmpeg, file, "libdav1d", pixels);
        await Compare(ffmpeg, file, "libaom-av1", pixels);
        Console.WriteLine($"Distance-weighted compound prediction used {weighted.Length} bytes versus {average.Length}.");

        byte[] Encode(CompoundEncodingMode mode)
        {
            using var input = new MemoryStream(source);
            using var output = new MemoryStream();
            Av1Ivf.EncodeBuffered(input, output, new(width, height, 30, count), quantizer: 9, keyFrameInterval: count,
                groupSize: 4, compoundMode: mode, retainAnchors: true);
            return output.ToArray();
        }
    }

    private static async Task CheckFractionalCompoundResidual(string directory, string ffmpeg, bool local, bool regular = false,
        bool mixed = false, bool warp = false, bool switchable = false)
    {
        const int width = 32, height = 32, size = width * height * 3 / 2, quantizer = 5;
        var sourcePast = new byte[size];
        var sourceFuture = new byte[size];
        var centre = new byte[size];
        var random = new Random(219);
        for (int i = 0; i < size; i++)
        {
            sourcePast[i] = (byte)random.Next(24, 224);
            sourceFuture[i] = (byte)random.Next(24, 224);
        }
        byte[] hints = new byte[8];
        byte[] key = Av1Encoder.EncodePicture(sourcePast, width, height, quantizer, null, null, 0, 0, out byte[] past,
            referenceHints: hints);
        byte[] hidden = Av1Encoder.EncodePicture(sourceFuture, width, height, quantizer, past, null, 0, 1, out byte[] future,
            hidden: true, referenceHints: hints, orderHint: 2);
        hints[1] = 2;
        VideoMotion motionA = new(-3, 1), motionB = new(3, -1, true);
        VideoMotion[] motions = [default, motionA, default, default, new(0, 0, true), default, motionB];
        if (local)
        {
            motions[1] = default;
            motions[6] = new(0, 0, true);
            motionA = new(16, 2);
            motionB = new(-16, -2, true);
            if (mixed)
            {
                motionA = new(16, 0);
                motionB = new(-16, 0, true);
                motions[1] = new(8, 0);
                motions[6] = motionB;
            }
        }
        for (int plane = 0, offset = 0; plane < 3; plane++)
        {
            int scale = plane == 0 ? 1 : 2;
            int stride = width / scale, rows = height / scale;
            var filteredPast = regular ? new int[stride * rows] : [];
            var filteredFuture = regular ? new int[stride * rows] : [];
            if (regular)
            {
                VideoInterpolation.PredictRectangle(past.AsSpan(offset), stride, rows, 0, 0, stride, rows, motionA, scale, 0,
                    filteredPast, compound: true);
                VideoInterpolation.PredictRectangle(future.AsSpan(offset), stride, rows, 0, 0, stride, rows, motionB, scale, 0,
                    filteredFuture, compound: true);
            }
            for (int y = 0; y < rows; y++)
                for (int x = 0; x < stride; x++)
                {
                    int i = y * stride + x;
                    int a = regular ? filteredPast[i] : motionA.SampleCompound(past, offset, stride, rows, x, y, scale);
                    int b = regular ? filteredFuture[i] : motionB.SampleCompound(future, offset, stride, rows, x, y, scale);
                    centre[offset + i] = mixed && x < stride / 4
                        ? (byte)motionA.Sample(past, offset, stride, rows, x, y, scale)
                        : (byte)Math.Clamp(((a + b + 16) >> 5) + 2, 0, 255);
                }
            offset += stride * rows;
        }
        var codec = new ResidualTile(null, width, height, new() { Quantizer = quantizer })
        {
            OppositeSingleReferences = mixed,
            OverlapMotion = warp
        };
        var mode = mixed ? CompoundEncodingMode.DifferenceWeighted :
            local ? CompoundEncodingMode.LocalRateDistortion : CompoundEncodingMode.FractionalRateDistortion;
        byte[] tile = codec.EncodeVideo(centre, past, motions, out byte[] expected, future,
            compoundMode: mode, regularFilter: regular, singleLocal: mixed, localWarp: warp, switchableFilter: switchable);
        if (codec.CompoundTranslatedBlockCount == 0) throw new InvalidDataException("Expected fractional compound blocks.");
        if (local && !mixed && codec.CompoundLocalBlockCount == 0)
            throw new InvalidDataException("Expected explicit compound motion vectors.");
        if (mixed && codec.SingleLocalBlockCount == 0) throw new InvalidDataException("Expected local single-reference blocks.");
        byte[] inter = AvifEncoder.Obu(6,
            [.. Av1Syntax.Header(width, height, quantizer, false, motions, 0, 0,
                referenceHints: hints, orderHint: 1, compoundSkip: true, forceBilinear: local, regularFilter: regular,
                singleLocal: mixed, localWarp: warp, switchableFilter: switchable), .. tile]);
        string file = Path.Combine(directory, switchable ? "buffered-compound-mixed-switchable.ivf" : warp ? "buffered-compound-mixed-warp.ivf" :
            mixed ? "buffered-compound-mixed.ivf" : regular ? "buffered-compound-regular.ivf" :
            local ? "buffered-compound-local.ivf" : "buffered-compound-fractional.ivf");
        using (var stream = File.Create(file))
        {
            Av1Ivf.WriteHeader(stream, new(width, height, 30, 3));
            Av1Ivf.WritePacket(stream, 0, [0x12, 0, .. AvifEncoder.Obu(1,
                Av1Syntax.Sequence(width, height, true, enableWarp: warp, enableMaskedCompound: mixed)), .. key]);
            Av1Ivf.WritePacket(stream, 1, [0x12, 0, .. hidden, .. inter]);
            Av1Ivf.WritePacket(stream, 2, [0x12, 0, .. Av1Syntax.ShowExisting(1)]);
        }
        byte[] expectedVideo = [.. past, .. expected, .. future];
        using var input = File.OpenRead(file);
        using var output = new MemoryStream();
        if (mixed) Av1Ivf.Decode(input, output);
        else Av1Ivf.Decode(input, output, (frame, _, _, _, _, _, bits) =>
        {
            double expectedBits = frame == 1 ? codec.LocalVectorBits : 0;
            if (Math.Abs(bits - expectedBits) > .001)
                throw new InvalidDataException("Encoder and decoder reported different local-vector costs.");
        });
        if (!output.ToArray().AsSpan().SequenceEqual(expectedVideo))
            throw new InvalidDataException("Fractional compound reconstruction changed between encoding and decoding.");
        foreach (string referenceDecoder in new[] { "libdav1d", "libaom-av1" })
            await Compare(ffmpeg, file, referenceDecoder, expectedVideo);
    }

    private static async Task CheckSingleLocal(string directory, string ffmpeg)
    {
        const int width = 64, height = 40, size = width * height * 3 / 2;
        var source = new byte[size * 3];
        var seed = new Random(422);
        for (int i = 0; i < size; i++) source[i] = (byte)seed.Next(32, 224);
        var model = new ResidualTile(null, width, height, new() { Quantizer = 3 });
        model.EncodeVideo(source.AsSpan(0, size), null, [], out byte[] key, null);
        var left = new VideoMotion(-13, 5);
        var right = new VideoMotion(19, -7);
        for (int plane = 0, offset = 0; plane < 3; plane++)
        {
            int scale = plane == 0 ? 1 : 2;
            int stride = width / scale, rows = height / scale;
            for (int y = 0; y < rows; y++)
                for (int x = 0; x < stride; x++)
                {
                    var motion = x < stride / 2 ? left : right;
                    source[size + offset + y * stride + x] = motion.Sample(key, offset, stride, rows, x, y, scale);
                    source[2 * size + offset + y * stride + x] = (byte)(source[size + offset + y * stride + x] + (x % 3));
                }
            offset += stride * rows;
        }

        var (baseLocal16, _) = await CheckMode("single-local.ivf", 1);
        var (comparedLocal16, _) = await CheckMode("single-local-partitions.ivf", 2);
        if (comparedLocal16 <= baseLocal16)
            throw new InvalidDataException("Partition scoring should retain 16x16 blocks under coherent local motion.");
        var (_, local32) = await CheckMode("single-local-large-partitions.ivf", 4);
        if (local32 == 0)
            throw new InvalidDataException("Expected 32x32 blocks under coherent local motion.");
        await CheckMode("single-local-regular.ivf", 1, VideoFilterMode.Regular);
        await CheckMode("single-local-regular-large.ivf", 4, VideoFilterMode.Regular);
        await CheckFilterDecision("single-local-adaptive-filter.ivf", VideoFilterMode.Adaptive);
        await CheckFilterDecision("single-local-sampled-filter.ivf", VideoFilterMode.Sampled);

        async Task<(int Local16, int Local32)> CheckMode(string name, int partitionUnits, VideoFilterMode filterMode = default)
        {
            int local16 = 0, local32 = 0;
            using var input = new MemoryStream(source);
            using var video = new MemoryStream();
            Av1Ivf.Encode(input, video, new(width, height, 30, 3), 3, 30, 1,
                statistics =>
                {
                    local16 += statistics.Local16Blocks;
                    local32 += statistics.Local32Blocks;
                }, singleLocal: true, localPartitionUnits: partitionUnits, filterMode: filterMode);
            string file = Path.Combine(directory, name);
            await File.WriteAllBytesAsync(file, video.ToArray());
            video.Position = 0;
            using var output = new MemoryStream();
            Av1Ivf.Decode(video, output, (frame, _, _, _, _, single, vectorBits) =>
            {
                if (frame == 1 && (single < 2 || vectorBits <= 0))
                    throw new InvalidDataException("Expected explicit single-reference vectors in multiple blocks.");
            });
            byte[] decoded = output.ToArray();
            foreach (string referenceDecoder in new[] { "libdav1d", "libaom-av1" })
                await Compare(ffmpeg, file, referenceDecoder, decoded);
            return (local16, local32);
        }

        async Task CheckFilterDecision(string name, VideoFilterMode filterMode)
        {
            var encoder = new Av1Encoder(width, height, 3)
            {
                UseLocalMotion = true,
                FilterMode = filterMode
            };
            var selected = new List<bool>();
            encoder.ReportStatistics = statistics => selected.Add(statistics.RegularFilter);
            var decoder = new Av1Decoder();
            using var video = new MemoryStream();
            using var decoded = new MemoryStream();
            Av1Ivf.WriteHeader(video, new(width, height, 30, 3));
            byte[] packet = encoder.EncodeFrame(source.AsSpan(0, size));
            Av1Ivf.WritePacket(video, 0, packet);
            byte[] reference = decoder.DecodeFrame(packet);
            decoded.Write(reference);
            for (int frame = 1; frame < 3; frame++)
            {
                var input = new byte[size];
                for (int plane = 0, offset = 0; plane < 3; plane++)
                {
                    int scale = plane == 0 ? 1 : 2;
                    int stride = width / scale, rows = height / scale, extent = 8 / scale;
                    var block = new int[extent * extent];
                    for (int y = 0; y < rows; y += extent)
                        for (int x = 0; x < stride; x += extent)
                        {
                            var motion = x < stride / 2 ? left : right;
                            if (frame == 1)
                                VideoInterpolation.Predict(reference.AsSpan(offset), stride, rows, x, y, extent, extent,
                                    motion, scale, extent == 4, block);
                            for (int row = 0; row < extent; row++)
                                for (int col = 0; col < extent; col++)
                                    input[offset + (y + row) * stride + x + col] = frame == 1
                                        ? (byte)block[row * extent + col]
                                        : motion.Sample(reference, offset, stride, rows, x + col, y + row, scale);
                        }
                    offset += stride * rows;
                }
                packet = encoder.EncodeFrame(input);
                Av1Ivf.WritePacket(video, frame, packet);
                reference = decoder.DecodeFrame(packet);
                decoded.Write(reference);
            }
            if (selected is not [false, true, false])
                throw new InvalidDataException($"{filterMode} interpolation should select the filter used by each synthetic motion field.");
            string path = Path.Combine(directory, name);
            await File.WriteAllBytesAsync(path, video.ToArray());
            byte[] expected = decoded.ToArray();
            foreach (string referenceDecoder in new[] { "libdav1d", "libaom-av1" })
                await Compare(ffmpeg, path, referenceDecoder, expected);
        }
    }

    private static async Task CheckTwoPastLocal(string directory, string ffmpeg)
    {
        const int width = 64, height = 40, size = width * height * 3 / 2;
        var source = new byte[size * 3];
        var random = new Random(136);
        for (int i = 0; i < size * 2; i++) source[i] = (byte)random.Next(32, 224);
        for (int plane = 0, offset = 0; plane < 3; plane++)
        {
            int scale = plane == 0 ? 1 : 2;
            int stride = width / scale, rows = height / scale;
            for (int y = 0; y < rows; y++)
                for (int x = 0; x < stride; x++)
                {
                    bool older = x < stride * 3 / 4;
                    var motion = y < rows / 2 ? new VideoMotion(-8, 8) : new VideoMotion(8, -8);
                    source[2 * size + offset + y * stride + x] = motion.Sample(source, offset + (older ? 0 : size),
                        stride, rows, x, y, scale);
                }
            offset += stride * rows;
        }

        using var input = new MemoryStream([.. source, .. source]);
        using var video = new MemoryStream();
        int frame = 0;
        Av1Ivf.Encode(input, video, new(width, height, 30, 6), 12, 3, 2, stats =>
        {
            if (stats.KeyFrame != (frame % 3 == 0) || (stats.OlderLocalBlocks > 0) != (frame % 3 == 2))
                throw new InvalidDataException($"Unexpected older local reference usage at frame {frame}.");
            frame++;
        }, singleLocal: true);
        string path = Path.Combine(directory, "two-past-local.ivf");
        await File.WriteAllBytesAsync(path, video.ToArray());
        video.Position = 0;
        using var output = new MemoryStream();
        Av1Ivf.Decode(video, output);
        byte[] decoded = output.ToArray();
        if (!decoded.AsSpan(0, source.Length).SequenceEqual(decoded.AsSpan(source.Length)))
            throw new InvalidDataException("Local reference state differed across identical keyframe intervals.");
        foreach (string referenceDecoder in new[] { "libdav1d", "libaom-av1" })
            await Compare(ffmpeg, path, referenceDecoder, decoded);

        foreach (bool searchBoth in new[] { false, true })
        {
            using var retainedInput = new MemoryStream([.. source, .. source, .. source]);
            using var retained = new MemoryStream();
            Av1Ivf.Encode(retainedInput, retained, new(width, height, 30, 9), 12, 8, 2, null, singleLocal: true,
                filterMode: VideoFilterMode.Regular, refineRegularMotion: true, retainedReferenceInterval: 3,
                searchBothPartitionReferences: searchBoth);
            string retainedPath = Path.Combine(directory, searchBoth ? "two-past-partition-references.ivf" : "retained-past-reference.ivf");
            await File.WriteAllBytesAsync(retainedPath, retained.ToArray());
            retained.Position = 0;
            using var retainedOutput = new MemoryStream();
            Av1Ivf.Decode(retained, retainedOutput);
            foreach (string referenceDecoder in new[] { "libdav1d", "libaom-av1" })
                await Compare(ffmpeg, retainedPath, referenceDecoder, retainedOutput.ToArray());
        }
    }

    private static async Task CheckWideLocalMotion(string directory, string ffmpeg, bool extended = false,
        bool largePartitions = false, bool far = false)
    {
        const int height = 64;
        int width = far ? 224 : extended ? 144 : 96, frameBytes = width * height * 3 / 2;
        int translation = far ? 352 : extended ? 192 : 112;
        var source = new byte[frameBytes * 3];
        new Random(317).NextBytes(source.AsSpan(0, frameBytes));
        var model = new ResidualTile(null, width, height, new() { Quantizer = 48 });
        model.EncodeVideo(source.AsSpan(0, frameBytes), null, [], out byte[] key, null);
        for (int plane = 0, offset = 0; plane < 3; plane++)
        {
            int scale = plane == 0 ? 1 : 2;
            int stride = width / scale, rows = height / scale;
            for (int y = 0; y < rows; y++)
                for (int x = 0; x < stride; x++)
                {
                    var motion = new VideoMotion(y < rows / 2 ? translation : -translation, 0);
                    byte value = motion.Sample(key, offset, stride, rows, x, y, scale);
                    source[frameBytes + offset + y * stride + x] = value;
                    source[2 * frameBytes + offset + y * stride + x] = value;
                }
            offset += stride * rows;
        }

        using var input = new MemoryStream(source);
        using var video = new MemoryStream();
        int wideBlocks = 0, largeBlocks = 0;
        Av1Ivf.Encode(input, video, new(width, height, 30, 3), 48, 30, 1,
            stats =>
            {
                wideBlocks += far ? stats.FarLocalBlocks : extended ? stats.ExtendedLocalBlocks : stats.WideLocalBlocks;
                largeBlocks += stats.Local32Blocks;
            }, localPartitionUnits: largePartitions ? 4 : 1,
            wideLocalMotion: true, extendedLocalMotion: extended, refineLargeMotion: largePartitions, farLocalMotion: far);
        if (wideBlocks < 2) throw new InvalidDataException("Expected local vectors in the extended search region.");
        if (largePartitions && largeBlocks == 0) throw new InvalidDataException("Expected a coded large motion partition.");
        string path = Path.Combine(directory, far ? "far-local-motion.ivf" : largePartitions ? "extended-large-local-motion.ivf" :
            extended ? "extended-local-motion.ivf" : "wide-local-motion.ivf");
        await File.WriteAllBytesAsync(path, video.ToArray());
        video.Position = 0;
        using var output = new MemoryStream();
        Av1Ivf.Decode(video, output);
        foreach (string referenceDecoder in new[] { "libdav1d", "libaom-av1" })
            await Compare(ffmpeg, path, referenceDecoder, output.ToArray());
    }

    private static async Task CheckGlobalTranslationRange(string directory, string ffmpeg)
    {
        var info = new Av1VideoInfo(144, 64, 30, 2);
        const int q = 60;
        var encoder = new Av1Encoder(info.Width, info.Height, q);
        byte[] key = encoder.EncodeFrame(Pattern(info).AsSpan(0, encoder.FrameBytes));
        byte[] reference = new Av1Decoder().DecodeFrame(key);
        var image = new byte[reference.Length];
        VideoMotion[] motions = [default, new(256, -136), new(-256, 136), default, default, default, default];
        int offset = 0;
        for (int plane = 0; plane < 3; plane++)
        {
            int scale = plane == 0 ? 1 : 2;
            int stride = info.Width / scale, rows = info.Height / scale;
            for (int y = 0; y < rows; y++)
                for (int x = 0; x < stride; x++)
                    image[offset + y * stride + x] = motions[x < stride / 2 ? 1 : 2]
                        .Sample(reference, offset, stride, rows, x, y, scale);
            offset += stride * rows;
        }
        var codec = new ResidualTile(null, info.Width, info.Height, new() { Quantizer = q });
        byte[] tile = codec.EncodeVideo(image, reference, motions, out _, null);
        byte[] frame = [.. Av1Syntax.Header(info.Width, info.Height, q, false, motions, 0, 0), .. tile];
        Av1Syntax.Parse(frame, info.Width, info.Height, false, out var header);
        if (!header.Motions.AsSpan().SequenceEqual(motions))
            throw new InvalidDataException("Global translations did not round-trip the signed subexponential range.");
        using var video = new MemoryStream();
        Av1Ivf.WriteHeader(video, info);
        Av1Ivf.WritePacket(video, 0, key);
        Av1Ivf.WritePacket(video, 1, [0x12, 0, .. AvifEncoder.Obu(6, frame)]);
        string path = Path.Combine(directory, "global-translation-range.ivf");
        await File.WriteAllBytesAsync(path, video.ToArray());
        video.Position = 0;
        using var output = new MemoryStream();
        Av1Ivf.Decode(video, output);
        foreach (string referenceDecoder in new[] { "libdav1d", "libaom-av1" })
            await Compare(ffmpeg, path, referenceDecoder, output.ToArray());
    }

    private static async Task CheckGlobalAffineMotion(string directory, string ffmpeg, bool reuseEntropy = false,
        bool highPrecision = false)
    {
        var info = new Av1VideoInfo(192, 144, 30, reuseEntropy ? 5 : 2);
        const int q = 50;
        var encoder = new Av1Encoder(info.Width, info.Height, q);
        var original = new byte[encoder.FrameBytes];
        new Random(792).NextBytes(original);
        byte[] key = encoder.EncodeFrame(original);
        byte[] reference = new Av1Decoder().DecodeFrame(key);
        var image = new byte[reference.Length];
        var narrow = new byte[reference.Length];
        // The keyframe uses the normal tile and enables local warp in its sequence header.
        ReadOnlySpan<byte> keyPayload = key.AsSpan(2);
        AvifDecoder.Obu(ref keyPayload, 10);
        byte[] sequence = AvifEncoder.Obu(1, Av1Syntax.Sequence(info.Width, info.Height, enableWarp: true));
        using var video = new MemoryStream();
        using var expected = new MemoryStream();
        expected.Write(reference);
        Av1Ivf.WriteHeader(video, info);
        Av1Ivf.WritePacket(video, 0, [0x12, 0, .. sequence, .. keyPayload]);
        VideoFrameEntropy? previous = null;
        for (int frame = 1; frame < info.FrameCount; frame++)
        {
            WarpedPrediction warp = frame == 3 ? default :
                WarpedPrediction.Create(-98304 + (frame - 1) * 10240, 49152, 66560, -1536, 768, 66048);
            if (warp.Valid)
            {
                VideoGlobalMotion.Shift(reference, image, narrow, info.Width, info.Height, warp, regular: true, highPrecision);
                if (highPrecision) narrow.CopyTo(image, 0);
            }
            else reference.CopyTo(image, 0);

            var motion = warp.Valid ? VideoGlobalMotion.Placeholder : new VideoMotion(4, -8);
            VideoMotion[] motions = [default, default, default, default, default, default, motion];
            var statistics = new VideoEncodingStatistics();
            var saved = reuseEntropy ? new VideoFrameEntropy(q, previous) : null;
            var codec = new ResidualTile(null, info.Width, info.Height, new() { Quantizer = q })
            {
                GlobalWarp = warp,
                HighPrecision = highPrecision,
                LoadVideoEntropy = previous,
                SaveVideoEntropy = saved
            };
            byte[] tile = codec.EncodeVideo(image, reference, motions, out byte[] reconstructed, null, statistics, singleLocal: true,
                localPartitionUnits: highPrecision ? 1 : 4, regularFilter: true, localWarp: true, switchableFilter: true);
            if (warp.Valid && statistics.GlobalWarpBlocks == 0) throw new InvalidDataException("Expected affine global-motion blocks.");
            byte[] header = Av1Syntax.Header(info.Width, info.Height, q, false, motions, 0, 0, singleLocal: true,
                regularFilter: true, localWarp: true, switchableFilter: true, globalWarp: warp, previousEntropy: previous,
                saveEntropy: saved is not null, highPrecision: highPrecision);
            Av1Ivf.WritePacket(video, frame, [0x12, 0, .. AvifEncoder.Obu(6, [.. header, .. tile])]);
            reference = reconstructed;
            expected.Write(reconstructed);
            previous = saved;
        }
        string path = Path.Combine(directory, highPrecision ? "global-affine-eighth-pel.ivf" :
            reuseEntropy ? "global-affine-reused-cdfs.ivf" : "global-affine-motion.ivf");
        await File.WriteAllBytesAsync(path, video.ToArray());
        video.Position = 0;
        using var output = new MemoryStream();
        Av1Ivf.Decode(video, output);
        byte[] decoded = output.ToArray();
        if (highPrecision && !decoded.AsSpan().SequenceEqual(expected.ToArray()))
            throw new InvalidDataException("Affine motion with eighth-pixel precision changed the reconstructed picture.");
        foreach (string referenceDecoder in new[] { "libdav1d", "libaom-av1" })
            await Compare(ffmpeg, path, referenceDecoder, decoded);
    }

    private static async Task CheckEighthPelMotion(string directory, string ffmpeg, bool rateDistortionSkip = false)
    {
        var info = new Av1VideoInfo(96, 80, 30, 2);
        VideoFilterMode[] filters = rateDistortionSkip ? [VideoFilterMode.Switchable] : [VideoFilterMode.Bilinear, VideoFilterMode.Switchable];
        foreach (var filter in filters)
        {
            int fineBlocks = 0, fractionalSkips = 0;
            var encoder = new Av1Encoder(info.Width, info.Height, quantizer: 60)
            {
                HighPrecision = true,
                UseLocalMotion = true,
                RefineRegularMotion = true,
                FilterMode = filter,
                RateDistortionSkip = rateDistortionSkip,
                ReportStatistics = statistics =>
                {
                    fineBlocks += statistics.EighthPelBlocks;
                    fractionalSkips += statistics.FractionalSkippedBlocks;
                }
            };
            byte[] image = new byte[encoder.FrameBytes];
            new Random(792).NextBytes(image);
            byte[] key = encoder.EncodeFrame(image);
            var decoder = new Av1Decoder();
            byte[] reference = decoder.DecodeFrame(key);
            for (int plane = 0, offset = 0; plane < 3; plane++)
            {
                int scale = plane == 0 ? 1 : 2;
                int stride = info.Width / scale, rows = info.Height / scale, size = 8 / scale;
                var prediction = new int[size * size];
                for (int y = 0; y < rows; y += size)
                    for (int x = 0; x < stride; x += size)
                    {
                        var motion = VideoMotion.FromEighths(3, (x * scale & 8) == 0 ? -5 : 1, false);
                        if (filter != VideoFilterMode.Bilinear)
                            VideoInterpolation.Predict(reference.AsSpan(offset), stride, rows, x, y, size, size,
                                motion, scale, size == 4, prediction, (y * scale / 8) % 3);
                        for (int row = 0; row < size; row++)
                            for (int col = 0; col < size; col++)
                                image[offset + (y + row) * stride + x + col] = filter == VideoFilterMode.Bilinear ?
                                    motion.Sample(reference, offset, stride, rows, x + col, y + row, scale) :
                                    (byte)prediction[row * size + col];
                    }
                offset += stride * rows;
            }
            byte[] inter = encoder.EncodeFrame(image);
            if (fineBlocks == 0) throw new InvalidDataException("Expected eighth-pixel motion blocks.");
            if (rateDistortionSkip && fractionalSkips == 0)
                throw new InvalidDataException("Expected skipped blocks with fractional motion.");
            using var video = new MemoryStream();
            Av1Ivf.WriteHeader(video, info);
            Av1Ivf.WritePacket(video, 0, key);
            Av1Ivf.WritePacket(video, 1, inter);
            string path = Path.Combine(directory, rateDistortionSkip ? "fractional-rate-distortion-skip.ivf" : $"eighth-pel-{filter}.ivf");
            await File.WriteAllBytesAsync(path, video.ToArray());
            video.Position = 0;
            using var output = new MemoryStream();
            Av1Ivf.Decode(video, output);
            foreach (string referenceDecoder in new[] { "libdav1d", "libaom-av1" })
                await Compare(ffmpeg, path, referenceDecoder, output.ToArray());
        }
    }

    private static async Task CheckSkippedSuperblocks(string directory, string ffmpeg)
    {
        var info = new Av1VideoInfo(144, 136, 30, 3);
        int largeSkips = 0;
        var encoder = new Av1Encoder(info.Width, info.Height, quantizer: 60)
        {
            LocalPartitionUnits = 8,
            UseLocalMotion = true,
            UseLocalWarp = true,
            FilterMode = VideoFilterMode.Switchable,
            AllowTransformSplit = true,
            DeblockingStrength = -1,
            CdefStrength = -1,
            ReportStatistics = statistics => largeSkips += statistics.LargeSkippedBlocks
        };
        var decoder = new Av1Decoder();
        byte[] key = encoder.EncodeFrame(Pattern(info).AsSpan(0, encoder.FrameBytes));
        byte[] source = decoder.DecodeFrame(key);
        byte[] still = encoder.EncodeFrame(source);
        source[0] = (byte)(255 - source[0]);
        byte[] changed = encoder.EncodeFrame(source);
        if (largeSkips < 4) throw new InvalidDataException("Expected 32 or 64-pixel skipped blocks.");
        using var video = new MemoryStream();
        Av1Ivf.WriteHeader(video, info);
        Av1Ivf.WritePacket(video, 0, key);
        Av1Ivf.WritePacket(video, 1, still);
        Av1Ivf.WritePacket(video, 2, changed);
        string path = Path.Combine(directory, "skipped-superblocks.ivf");
        await File.WriteAllBytesAsync(path, video.ToArray());
        video.Position = 0;
        using var output = new MemoryStream();
        Av1Ivf.Decode(video, output);
        foreach (string referenceDecoder in new[] { "libdav1d", "libaom-av1" })
            await Compare(ffmpeg, path, referenceDecoder, output.ToArray());
    }

    private static async Task CheckLocalWarp(string directory, string ffmpeg)
    {
        const int width = 112, height = 88, frameBytes = width * height * 3 / 2, count = 7;
        var source = new byte[frameBytes * count];
        var random = new Random(491);
        random.NextBytes(source.AsSpan(0, frameBytes));
        for (int frame = 1; frame < count; frame++)
            for (int plane = 0, offset = 0; plane < 3; plane++)
            {
                int scale = plane == 0 ? 1 : 2;
                int stride = width / scale, rows = height / scale;
                for (int y = 0; y < rows; y++)
                    for (int x = 0; x < stride; x++)
                    {
                        int dx = (y * scale - height / 2) * frame / 12;
                        int dy = -(x * scale - width / 2) * frame / 12;
                        var motion = new VideoMotion(dx, dy);
                        source[frame * frameBytes + offset + y * stride + x] =
                            motion.Sample(source, offset, stride, rows, x, y, scale);
                    }
                offset += stride * rows;
            }

        foreach (var (switchable, overlap, name) in new[]
        {
            (false, false, "local-warp.ivf"),
            (true, false, "local-warp-switchable.ivf"),
            (true, true, "local-warp-overlap.ivf")
        })
        {
            using var input = new MemoryStream(source);
            using var video = new MemoryStream();
            int warpedBlocks = 0, alternateFilters = 0, overlappedBlocks = 0;
            Av1Ivf.Encode(input, video, new(width, height, 30, count), 52, 4, 2, stats =>
            {
                warpedBlocks += stats.WarpedBlocks;
                alternateFilters += stats.AlternateInterpolationBlocks;
                overlappedBlocks += stats.OverlappedBlocks;
            }, localPartitionUnits: 4, filterMode: switchable ? VideoFilterMode.Switchable : VideoFilterMode.Regular,
                deblockingStrength: -1, cdefStrength: -1, allowTransformSplit: true, localWarp: true, chromaDelta: switchable ? -6 : 0,
                highPrecision: overlap, overlapMotion: overlap, refineLargeMotion: overlap);
            if (warpedBlocks < 2) throw new InvalidDataException("Expected locally warped blocks on rotating texture.");
            if (switchable && alternateFilters == 0) throw new InvalidDataException("Expected an alternate interpolation filter.");
            if (overlap && overlappedBlocks == 0) throw new InvalidDataException("Expected overlap on rotating texture.");
            string path = Path.Combine(directory, name);
            await File.WriteAllBytesAsync(path, video.ToArray());
            video.Position = 0;
            using var output = new MemoryStream();
            Av1Ivf.Decode(video, output);
            foreach (string referenceDecoder in new[] { "libdav1d", "libaom-av1" })
                await Compare(ffmpeg, path, referenceDecoder, output.ToArray());
        }
    }

    private static async Task CheckDirectionalKeyFrames(string directory, string ffmpeg)
    {
        var info = new Av1VideoInfo(136, 88, 30, 7);
        foreach (int delta in new[] { 0, -12 })
        {
            using var source = new MemoryStream(Pattern(info));
            using var video = new MemoryStream();
            int keyFrames = 0;
            Av1Ivf.Encode(source, video, info, 55, 3, 1, stats =>
            {
                if (stats.KeyFrame) keyFrames++;
            }, deblockingStrength: -1, cdefStrength: -1, directionalKey: true, keyQuantizerDelta: delta);
            if (keyFrames != 3) throw new InvalidDataException("Expected a directional keyframe with each reference reset.");
            byte[] stream = video.ToArray();
            int size = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(stream.AsSpan(32, 4));
            ReadOnlySpan<byte> firstPacket = stream.AsSpan(46, size - 2);
            AvifDecoder.Obu(ref firstPacket, 10);
            var frame = AvifDecoder.Obu(ref firstPacket, 50);
            Av1Syntax.Parse(frame, info.Width, info.Height, true, out var header, enableCdef: true);
            if (header.Q != 55 + delta) throw new InvalidDataException("Unexpected keyframe quantizer.");
            string path = Path.Combine(directory, delta == 0 ? "directional-keyframes.ivf" : "directional-keyframe-quantizer.ivf");
            await File.WriteAllBytesAsync(path, stream);
            video.Position = 0;
            using var output = new MemoryStream();
            Av1Ivf.Decode(video, output);
            foreach (string referenceDecoder in new[] { "libdav1d", "libaom-av1" })
                await Compare(ffmpeg, path, referenceDecoder, output.ToArray());
        }
    }

    private static async Task CheckIntraOnlyRefresh(string directory, string ffmpeg, bool reuseEntropy = false,
        bool fastRefresh = false)
    {
        int cutIndex = reuseEntropy ? 2 : 1;
        var info = new Av1VideoInfo(144, 112, 30, cutIndex + 3);
        int intraFrames = 0;
        var encoder = new Av1Encoder(info.Width, info.Height, quantizer: 75, keyFrameInterval: 30, referenceFrames: 2)
        {
            UseIntraOnlyRefresh = true,
            ReuseVideoEntropy = reuseEntropy,
            FastIntraRefresh = fastRefresh,
            SearchKeyFrameModes = fastRefresh,
            UseLocalMotion = true,
            UseLocalWarp = true,
            UseDirectionalKeyFrames = true,
            LocalPartitionUnits = 4,
            FilterMode = VideoFilterMode.SampledSwitchable,
            DeblockingStrength = -1,
            CdefStrength = -1,
            ReportStatistics = statistics => intraFrames += statistics.IntraOnlyFrame ? 1 : 0
        };
        var pixels = new byte[encoder.FrameBytes];
        Array.Fill(pixels, (byte)128);
        pixels.AsSpan(0, info.Width * info.Height).Fill(28);
        using var video = new MemoryStream();
        Av1Ivf.WriteHeader(video, info);
        byte[] firstPacket = encoder.EncodeFrame(pixels);
        Av1Ivf.WritePacket(video, 0, firstPacket);
        byte[]? beforeCut = null;
        if (reuseEntropy)
        {
            pixels[0] = 37;
            beforeCut = encoder.EncodeFrame(pixels);
            Av1Ivf.WritePacket(video, 1, beforeCut);
        }
        for (int y = 0; y < info.Height; y++)
            for (int x = 0; x < info.Width; x++)
                pixels[y * info.Width + x] = (byte)(56 + (3 * y + 2 * x) % 152);
        byte[] refresh = encoder.EncodeFrame(pixels);
        ReadOnlySpan<byte> refreshedFrame = refresh.AsSpan(2);
        if (intraFrames != 1 || AvifDecoder.Obu(ref refreshedFrame, 50)[0] >> 4 != 5)
            throw new InvalidDataException("Expected an intra-only refresh without a keyframe.");
        Av1Ivf.WritePacket(video, cutIndex, refresh);
        for (int i = cutIndex + 1; i < info.FrameCount; i++)
        {
            pixels[i * 16] += 5;
            Av1Ivf.WritePacket(video, i, encoder.EncodeFrame(pixels));
        }
        string suffix = fastRefresh ? "-fast" : reuseEntropy ? "-cdf" : "";
        string path = Path.Combine(directory, $"intra-only-refresh{suffix}.ivf");
        await File.WriteAllBytesAsync(path, video.ToArray());
        video.Position = 0;
        using var output = new MemoryStream();
        Av1Ivf.Decode(video, output);
        byte[] expected = output.ToArray();
        var general = new Av1Decoder();
        if (!general.DecodeTemporalUnit(firstPacket).Single().Pixels.AsSpan().SequenceEqual(expected.AsSpan(0, pixels.Length)))
            throw new InvalidDataException("General frame decoding changed the first reference.");
        if (beforeCut is not null &&
            !general.DecodeTemporalUnit(beforeCut).Single().Pixels.AsSpan().SequenceEqual(expected.AsSpan(pixels.Length, pixels.Length)))
            throw new InvalidDataException("General frame decoding changed the reference before the cut.");
        if (!general.DecodeTemporalUnit(refresh).Single().Pixels.AsSpan().SequenceEqual(expected.AsSpan(cutIndex * pixels.Length, pixels.Length)))
            throw new InvalidDataException("General frame decoding changed the independent references at an intra-only refresh.");
        foreach (string referenceDecoder in new[] { "libdav1d", "libaom-av1" })
            await Compare(ffmpeg, path, referenceDecoder, expected);
    }

    private static async Task CheckBufferedIntraOnlyRefresh(string directory, string ffmpeg, bool fastRefresh = false)
    {
        var info = new Av1VideoInfo(144, 112, 30, 15);
        const int interval = 9;
        int area = info.Width * info.Height, frameBytes = area * 3 / 2;
        byte[] raw = new byte[frameBytes * info.FrameCount];
        Array.Fill(raw, (byte)128);
        for (int frame = 0; frame < info.FrameCount; frame++)
        {
            Span<byte> luma = raw.AsSpan(frame * frameBytes, area);
            if (frame is < 4 or >= 11)
                luma.Fill((byte)(28 + frame));
            else
                for (int y = 0; y < info.Height; y++)
                    for (int x = 0; x < info.Width; x++)
                        luma[y * info.Width + x] = (byte)(56 + (3 * y + 2 * x) % 152 + frame);
        }
        using var source = new MemoryStream(raw);
        using var video = new MemoryStream();
        Av1Ivf.EncodeBuffered(source, video, info, 75, interval, 6, CompoundEncodingMode.None,
            singleLocal: true, localPartitionUnits: 4, filterMode: VideoFilterMode.SampledSwitchable,
            deblockingStrength: -1, cdefStrength: -1, localWarp: true, directionalKey: true,
            hierarchicalAnchors: true, intraOnlyRefresh: true, searchKeyFrameModes: fastRefresh,
            fastIntraRefresh: fastRefresh);
        string path = Path.Combine(directory, fastRefresh ? "buffered-intra-refresh-fast.ivf" : "buffered-intra-refresh.ivf");
        byte[] data = video.ToArray();
        await File.WriteAllBytesAsync(path, data);
        video.Position = 0;
        var frames = Av1Ivf.DecodeFrames(video).ToArray();
        using var output = new MemoryStream();
        int packet = 32;
        if (frames.Length != info.FrameCount || packet >= data.Length)
            throw new InvalidDataException("Buffered scene refresh changed the picture count.");
        for (int i = 0; i < frames.Length; i++)
        {
            int size = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(packet, 4));
            ReadOnlySpan<byte> payload = data.AsSpan(packet + 14, size - 2);
            if (i is 4 or 11 && AvifDecoder.Obu(ref payload, 50)[0] >> 4 != 5)
                throw new InvalidDataException("Expected an intra-only refresh at the cut.");
            packet += size + 12;
            if (frames[i].Index != i || frames[i].IsKeyFrame != (i % interval == 0) ||
                Math.Abs(frames[i].Pixels[0] - raw[i * frameBytes]) > 5)
                throw new InvalidDataException("Buffered scene refresh changed the picture or its timestamps.");
            output.Write(frames[i].Pixels);
        }
        foreach (string referenceDecoder in new[] { "libdav1d", "libaom-av1" })
            await Compare(ffmpeg, path, referenceDecoder, output.ToArray());
    }

    private static async Task CheckLowDelayRepeats(string directory, string ffmpeg, int references = 1)
    {
        const int width = 32, height = 24, count = 12, interval = 5, size = width * height * 3 / 2;
        var frames = Pattern(new(width, height, 30, 3));
        using var source = new MemoryStream();
        for (int i = 0; i < count; i++)
        {
            int frame = i switch { 0 => 0, 1 or 2 => 1, 3 or 4 => 2, < 10 => 1, _ => 2 };
            source.Write(frames.AsSpan(frame * size, size));
        }
        source.Position = 0;
        using var video = new MemoryStream();
        int index = 0;
        Av1Ivf.Encode(source, video, new(width, height, 30, count), 70, interval, references, stats =>
        {
            bool repeated = index is 2 or 4 or 7 or 8 or 9;
            if (stats.KeyFrame != (index % interval == 0) || stats.RepeatedFrame != repeated ||
                (repeated && stats.TileBytes != 0))
                throw new InvalidDataException($"Unexpected repeat or keyframe decision at {index}.");
            index++;
        }, reuseRepeats: true);
        string path = Path.Combine(directory, $"low-delay-repeated-{references}.ivf");
        await File.WriteAllBytesAsync(path, video.ToArray());
        video.Position = 0;
        var decoded = Av1Ivf.DecodeFrames(video).ToArray();
        if (index != count || decoded.Length != count)
            throw new InvalidDataException("Repeated pictures should count as displayed frames.");
        using var output = new MemoryStream();
        for (int i = 0; i < decoded.Length; i++)
        {
            if (decoded[i].IsKeyFrame != (i % interval == 0) || decoded[i].Index != i ||
                ((i is 2 or 4 or 7 or 8 or 9) && !decoded[i].Pixels.AsSpan().SequenceEqual(decoded[i - 1].Pixels)))
                throw new InvalidDataException($"Unexpected repeated picture at {i}.");
            output.Write(decoded[i].Pixels);
        }
        byte[] expected = output.ToArray();
        foreach (string referenceDecoder in new[] { "libdav1d", "libaom-av1" })
            await Compare(ffmpeg, path, referenceDecoder, expected);
    }

    private static async Task CheckSimilarPictureReuse(string directory, string ffmpeg)
    {
        const int width = 64, height = 48, count = 6, interval = 5, frameBytes = width * height * 3 / 2;
        var source = new byte[count * frameBytes];
        byte[] luma = [64, 84, 84, 180, 90, 110];
        for (int i = 0; i < count; i++)
        {
            source.AsSpan(i * frameBytes, width * height).Fill(luma[i]);
            source.AsSpan(i * frameBytes + width * height, width * height / 2).Fill(128);
        }
        source[2 * frameBytes + width * (height / 2) + width / 2]++;
        using var raw = new MemoryStream(source);
        using var video = new MemoryStream();
        int index = 0;
        Av1Ivf.Encode(raw, video, new(width, height, 30, count), 70, interval, 2, stats =>
        {
            if (stats.KeyFrame != (index % interval == 0) || stats.RepeatedFrame != (index == 2))
                throw new InvalidDataException($"Unexpected similar picture reuse at index {index}.");
            index++;
        }, singleLocal: true, localWarp: true, reuseVideoEntropy: true, reuseSimilarPictures: true);
        string path = Path.Combine(directory, "low-delay-similar-picture.ivf");
        await File.WriteAllBytesAsync(path, video.ToArray());
        video.Position = 0;
        var frames = Av1Ivf.DecodeTimedFrames(video).ToArray();
        if (index != count || frames.Length != count || frames.Where((frame, i) => frame.Timestamp != i ||
            frame.Picture.IsKeyFrame != (i % interval == 0)).Any() ||
            !frames[2].Picture.Pixels.AsSpan().SequenceEqual(frames[1].Picture.Pixels))
            throw new InvalidDataException("Similar picture reuse changed the timeline or stored picture.");
        byte[] expected = frames.SelectMany(frame => frame.Picture.Pixels).ToArray();
        await Compare(ffmpeg, path, "libdav1d", expected);
        await Compare(ffmpeg, path, "libaom-av1", expected);
    }

    private static async Task CheckVideoCdfReuse(string directory, string ffmpeg)
    {
        var info = new Av1VideoInfo(144, 112, 30, 18);
        byte[] source = Pattern(info);
        const int interval = 9;
        using var video = new MemoryStream();
        using var raw = new MemoryStream(source);
        int frameBytes = info.Width * info.Height * 3 / 2;
        source.AsSpan(4 * frameBytes, frameBytes).CopyTo(source.AsSpan(5 * frameBytes, frameBytes));
        Av1Ivf.Encode(raw, video, info, 75, interval, 2, null, singleLocal: true, localPartitionUnits: 8,
            filterMode: VideoFilterMode.SampledSwitchable, reuseRepeats: true, optimizeInter: true,
            localWarp: true, directionalKey: true, overlapMotion: true, highPrecision: true, cdefStrength: -2,
            deblockingStrength: 12, chromaCdef: 4, reuseVideoEntropy: true);
        string file = Path.Combine(directory, "low-delay-reused-cdfs.ivf");
        await File.WriteAllBytesAsync(file, video.ToArray());
        video.Position = 0;
        var frames = Av1Ivf.DecodeTimedFrames(video).ToArray();
        if (frames.Length != info.FrameCount || frames.Where((frame, i) => frame.Timestamp != i ||
            frame.Picture.IsKeyFrame != (i % interval == 0)).Any() ||
            !frames[4].Picture.Pixels.AsSpan().SequenceEqual(frames[5].Picture.Pixels))
            throw new InvalidDataException("Reusing CDFs changed the displayed frame sequence.");
        byte[] expected = frames.SelectMany(frame => frame.Picture.Pixels).ToArray();
        await Compare(ffmpeg, file, "libdav1d", expected);
        await Compare(ffmpeg, file, "libaom-av1", expected);
        video.Position = 0;
        var general = Av1Ivf.DecodeScalableTimedFrames(video).ToArray();
        if (general.Length != frames.Length || general.Where((frame, i) => frame.Timestamp != frames[i].Timestamp ||
            !frame.Picture.Pixels.AsSpan().SequenceEqual(frames[i].Picture.Pixels)).Any())
            throw new InvalidDataException("General decoding changed the segmented low-delay stream.");
        Console.WriteLine($"low-delay-reused-cdfs SHA256={Convert.ToHexString(SHA256.HashData(expected))}");
    }

    private static async Task CheckInterCoefficientOptimization(string directory, string ffmpeg)
    {
        var info = new Av1VideoInfo(96, 80, 30, 8);
        var source = Pattern(info);
        using var baseline = Encode(false);
        using var optimized = Encode(true);
        if (baseline.ToArray().AsSpan().SequenceEqual(optimized.ToArray()))
            throw new InvalidDataException("Inter coefficient scoring should change at least one predicted packet.");
        string path = Path.Combine(directory, "inter-coefficient-optimization.ivf");
        await File.WriteAllBytesAsync(path, optimized.ToArray());
        using var output = new MemoryStream();
        Av1Ivf.Decode(optimized, output);
        byte[] expected = output.ToArray();
        foreach (string referenceDecoder in new[] { "libdav1d", "libaom-av1" })
            await Compare(ffmpeg, path, referenceDecoder, expected);

        MemoryStream Encode(bool optimize)
        {
            using var input = new MemoryStream(source);
            var video = new MemoryStream();
            Av1Ivf.Encode(input, video, info, 70, 30, 1, reportStatistics: null, singleLocal: true,
                localPartitionUnits: 4, optimizeInter: optimize);
            video.Position = 0;
            return video;
        }
    }

    private static async Task CheckDirectionalInterTransforms(string directory, string ffmpeg)
    {
        var info = new Av1VideoInfo(96, 80, 30, 8);
        using var source = new MemoryStream(Pattern(info));
        using var video = new MemoryStream();
        int directionalBlocks = 0;
        Av1Ivf.Encode(source, video, info, 70, 4, 1, stats => directionalBlocks += stats.DirectionalTransformBlocks,
            singleLocal: true, localPartitionUnits: 4, optimizeInter: true, expandedTransforms: true);
        if (directionalBlocks == 0)
            throw new InvalidDataException("Expected an inter block using an asymmetric sine transform.");

        string path = Path.Combine(directory, "directional-inter.ivf");
        await File.WriteAllBytesAsync(path, video.ToArray());
        video.Position = 0;
        using var output = new MemoryStream();
        Av1Ivf.Decode(video, output);
        byte[] decoded = output.ToArray();
        foreach (string referenceDecoder in new[] { "libdav1d", "libaom-av1" })
            await Compare(ffmpeg, path, referenceDecoder, decoded);
    }

    private static async Task CheckAdaptiveDeblocking(string directory, string ffmpeg)
    {
        var info = new Av1VideoInfo(96, 80, 30, 8);
        int samples = info.Width * info.Height, frameBytes = samples * 3 / 2;
        var frames = new byte[frameBytes * info.FrameCount];
        Array.Fill(frames, (byte)128);
        for (int frame = 1; frame < info.FrameCount; frame++)
            for (int y = 0; y < info.Height; y++)
                for (int x = 0; x < info.Width; x++)
                    frames[frame * frameBytes + y * info.Width + x] = (byte)(48 + x + (y + frame * 2) / 3);
        using var source = new MemoryStream(frames);
        using var video = new MemoryStream();
        var levels = new HashSet<int>();
        Av1Ivf.Encode(source, video, info, 110, 5, 1, stats => levels.Add(stats.DeblockingLevel),
            singleLocal: true, localPartitionUnits: 4, filterMode: VideoFilterMode.Adaptive, deblockingStrength: -1);
        if (levels.Count < 2)
            throw new InvalidDataException("Expected adaptive filtering to select different deblocking levels.");
        string path = Path.Combine(directory, "adaptive-deblocking.ivf");
        await File.WriteAllBytesAsync(path, video.ToArray());
        video.Position = 0;
        using var output = new MemoryStream();
        Av1Ivf.Decode(video, output);
        foreach (string referenceDecoder in new[] { "libdav1d", "libaom-av1" })
            await Compare(ffmpeg, path, referenceDecoder, output.ToArray());
    }

    private static async Task CheckDifferenceWeightedCompound(string directory, string ffmpeg)
    {
        const int width = 64, height = 48, luma = width * height, frameBytes = 3 * luma / 2;
        var source = new byte[3 * frameBytes];
        var random = new Random(2178);
        random.NextBytes(source.AsSpan(0, frameBytes));
        random.NextBytes(source.AsSpan(2 * frameBytes));
        var mask = new int[luma];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x;
                int weight = 38 + (Math.Abs(source[i] - source[2 * frameBytes + i]) >> 4);
                mask[i] = (x / 16 & 1) == 0 ? weight : 64 - weight;
                Blend(i, mask[i]);
            }
        for (int plane = 0; plane < 2; plane++)
            for (int y = 0; y < height / 2; y++)
                for (int x = 0; x < width / 2; x++)
                {
                    int at = 2 * y * width + 2 * x;
                    int weight = (mask[at] + mask[at + 1] + mask[at + width] + mask[at + width + 1] + 2) >> 2;
                    Blend(luma + plane * luma / 4 + y * (width / 2) + x, weight);
                }

        byte[] average = Encode(CompoundEncodingMode.LocalRateDistortion);
        byte[] weighted = Encode(CompoundEncodingMode.DifferenceWeighted);
        if (weighted.Length >= average.Length)
            throw new InvalidDataException("Difference weighting did not improve the generated blend.");
        string file = Path.Combine(directory, "difference-weighted-compound.ivf");
        await File.WriteAllBytesAsync(file, weighted);
        using var encoded = new MemoryStream(weighted);
        byte[] pixels = Av1Ivf.DecodeScalableTimedFrames(encoded).SelectMany(frame => frame.Picture.Pixels).ToArray();
        encoded.Position = 0;
        using var raw = new MemoryStream();
        Av1Ivf.Decode(encoded, raw);
        if (pixels.Length != source.Length || !pixels.AsSpan().SequenceEqual(raw.ToArray()))
            throw new InvalidDataException("The readers disagree on the difference-weighted compound pictures.");
        await Compare(ffmpeg, file, "libdav1d", pixels);
        await Compare(ffmpeg, file, "libaom-av1", pixels);
        Console.WriteLine($"Difference-weighted compound prediction used {weighted.Length} bytes versus {average.Length}.");

        void Blend(int index, int weight) => source[frameBytes + index] =
            (byte)((weight * source[index] + (64 - weight) * source[2 * frameBytes + index] + 32) >> 6);

        byte[] Encode(CompoundEncodingMode mode)
        {
            using var input = new MemoryStream(source);
            using var output = new MemoryStream();
            Av1Ivf.EncodeBuffered(input, output, new(width, height, 30, 3), 9, 30, 2, mode,
                filterMode: VideoFilterMode.Regular);
            return output.ToArray();
        }
    }

    private static async Task CheckChromaDeblocking(string directory, string ffmpeg)
    {
        var info = new Av1VideoInfo(112, 88, 30, 5);
        int samples = info.Width * info.Height, frameBytes = samples * 3 / 2;
        var frames = Pattern(info);
        for (int frame = 0; frame < info.FrameCount; frame++)
            for (int plane = 0; plane < 2; plane++)
            {
                int start = frame * frameBytes + samples + plane * samples / 4;
                for (int row = 0; row < info.Height / 2; row++)
                    for (int col = 0; col < info.Width / 2; col++)
                        frames[start + row * info.Width / 2 + col] =
                            (byte)(100 + plane * 30 + 6 * ((col / 4 + row / 8 + frame) % 4));
            }

        byte[] baseline = EncodeAndRead(0, out _);
        byte[] filtered = EncodeAndRead(36, out byte[] stream);
        if (!filtered.AsSpan(0, frameBytes).SequenceEqual(baseline.AsSpan(0, frameBytes)) ||
            filtered.AsSpan(frameBytes + samples, samples / 2).SequenceEqual(baseline.AsSpan(frameBytes + samples, samples / 2)))
            throw new InvalidDataException("Expected chroma filtering on the predicted picture.");
        string path = Path.Combine(directory, "chroma-deblocking.ivf");
        await File.WriteAllBytesAsync(path, stream);
        foreach (string referenceDecoder in new[] { "libdav1d", "libaom-av1" })
            await Compare(ffmpeg, path, referenceDecoder, filtered);

        byte[] withCdef = EncodeAndRead(36, out byte[] cdefStream, chromaCdef: 6);
        if (!withCdef.AsSpan(0, frameBytes).SequenceEqual(filtered.AsSpan(0, frameBytes)) ||
            withCdef.AsSpan(frameBytes + samples, samples / 2).SequenceEqual(filtered.AsSpan(frameBytes + samples, samples / 2)))
            throw new InvalidDataException("Expected chroma CDEF to filter the predicted picture.");
        string cdefPath = Path.Combine(directory, "chroma-cdef.ivf");
        await File.WriteAllBytesAsync(cdefPath, cdefStream);
        foreach (string referenceDecoder in new[] { "libdav1d", "libaom-av1" })
            await Compare(ffmpeg, cdefPath, referenceDecoder, withCdef);

        byte[] EncodeAndRead(int chroma, out byte[] encoded, int chromaCdef = 0)
        {
            using var source = new MemoryStream(frames);
            using var video = new MemoryStream();
            Av1Ivf.Encode(source, video, info, 76, 30, 1, null, singleLocal: true, localPartitionUnits: 4,
                deblockingStrength: 12, chromaDeblocking: chroma, chromaCdef: chromaCdef);
            encoded = video.ToArray();
            video.Position = 0;
            using var output = new MemoryStream();
            Av1Ivf.Decode(video, output);
            return output.ToArray();
        }
    }

    private static async Task CheckVideoCdef(string directory, string ffmpeg)
    {
        var info = new Av1VideoInfo(96, 80, 30, 8);
        byte[] source = Pattern(info);
        int frameBytes = info.Width * info.Height * 3 / 2;
        for (int frame = 0; frame < info.FrameCount; frame++)
            for (int y = 0; y < info.Height; y++)
                for (int x = 0; x < info.Width; x++)
                    source[frame * frameBytes + y * info.Width + x] = (byte)(48 + x + y / 3 +
                        (x + y > 75 + frame * 2 ? 40 : 0));
        using var unfiltered = Encode(0);
        using var baseline = new MemoryStream();
        Av1Ivf.Decode(unfiltered, baseline);
        byte[] expectedUnfiltered = baseline.ToArray();
        foreach (var (strength, name) in new[]
        {
            (6, "video-cdef.ivf"),
            (-1, "video-cdef-adaptive.ivf"),
            (-2, "video-cdef-superblock.ivf")
        })
        {
            using var filtered = Encode(strength);
            using var reconstructed = new MemoryStream();
            Av1Ivf.Decode(filtered, reconstructed);
            byte[] decoded = reconstructed.ToArray();
            if (decoded.AsSpan().SequenceEqual(expectedUnfiltered))
                throw new InvalidDataException("CDEF should change at least one reconstructed sample.");
            string path = Path.Combine(directory, name);
            await File.WriteAllBytesAsync(path, filtered.ToArray());
            foreach (string referenceDecoder in new[] { "libdav1d", "libaom-av1" })
                await Compare(ffmpeg, path, referenceDecoder, decoded);
        }

        MemoryStream Encode(int primary)
        {
            using var input = new MemoryStream(source);
            var video = new MemoryStream();
            Av1Ivf.Encode(input, video, info, 110, 5, 1, reportStatistics: null, singleLocal: true,
                localPartitionUnits: 4, deblockingStrength: -1, cdefStrength: primary);
            video.Position = 0;
            return video;
        }
    }

    private static async Task CheckSplitVideoTransforms(string directory, string ffmpeg)
    {
        const int width = 128, height = 96, samples = width * height, frameBytes = samples * 3 / 2;
        var info = new Av1VideoInfo(width, height, 30, 8);
        var pixels = new byte[frameBytes * info.FrameCount];
        var random = new Random(276);
        random.NextBytes(pixels.AsSpan(0, frameBytes));
        var keyEncoder = new ResidualTile(null, width, height, new() { Quantizer = 45 });
        keyEncoder.EncodeVideo(pixels.AsSpan(0, frameBytes), null, [], out byte[] key, null);
        for (int frame = 1; frame < info.FrameCount; frame++)
        {
            key.CopyTo(pixels, frame * frameBytes);
            var motion = new VideoMotion(frame * 2, 0);
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int bias = ((x / 16 + y / 16) & 1) == 0 ? 2 : -2;
                    pixels[frame * frameBytes + y * width + x] = (byte)Math.Clamp(
                        motion.Sample(key, 0, width, height, x, y, 1) + bias, 0, 255);
                }
        }
        using var source = new MemoryStream(pixels);
        using var video = new MemoryStream();
        int splits = 0;
        Av1Ivf.Encode(source, video, info, 45, 5, 1, stats => splits += stats.SplitTransformBlocks,
            singleLocal: true, localPartitionUnits: 4, optimizeInter: true,
            deblockingStrength: -1, cdefStrength: -1, allowTransformSplit: true);
        if (splits == 0) throw new InvalidDataException("Expected a 32x32 motion block with four 16x16 luma transforms.");
        string path = Path.Combine(directory, "video-transform-tree.ivf");
        await File.WriteAllBytesAsync(path, video.ToArray());
        video.Position = 0;
        using var output = new MemoryStream();
        Av1Ivf.Decode(video, output);
        foreach (string referenceDecoder in new[] { "libdav1d", "libaom-av1" })
            await Compare(ffmpeg, path, referenceDecoder, output.ToArray());
    }

    private static void CheckLargeDcResidual()
    {
        foreach (int quantizer in new[] { 1, 70, 255 })
            foreach (int dc in new[] { -681, -25, -1, 1, 25, 681 })
            {
                var block = new int[32 * 32];
                block[0] = dc;
                var expected = ResidualTransform.Reconstruct(block, 32, quantizer);
                ResidualTransform.ReconstructVideo(block, 32, quantizer, 1, 1);
                if (!expected.AsSpan().SequenceEqual(block))
                    throw new InvalidDataException("32x32 DC-only reconstruction differs from the full inverse transform.");
            }
    }

    private static void CheckCoefficientSigns()
    {
        foreach (int size in new[] { 4, 8, 16, 32 })
        {
            int[] scan = size switch
            {
                4 => CoefficientTables.Scan4,
                8 => CoefficientTables.Scan8,
                16 => CoefficientTables.Scan16,
                _ => CoefficientTables.Scan32
            };
            var writer = new SymbolWriter();
            var encoder = new CoefficientWriter(writer, 70, [size], [size]);
            var cases = new List<int[]>();
            foreach (int end in new[] { 0, 1, 2, 16, 63, 64, 65, scan.Length })
            {
                if (end > scan.Length) continue;
                var levels = new int[scan.Length];
                for (int i = 1; i < end; i += 5) levels[scan[i]] = i % 2 == 0 ? 3 : -17;
                if (end > 0) levels[scan[end - 1]] = end % 2 == 0 ? -31 : 15;
                if (end > 2 && end % 2 == 0) levels[0] = -1;
                encoder.Write(levels, 0, 0, 0, size);
                cases.Add(levels);
            }
            var reader = new SymbolReader(writer.Finish());
            var decoder = new CoefficientWriter(new SymbolWriter(), 70, [size], [size]);
            foreach (int[] expected in cases)
            {
                int transform = 1;
                if (!decoder.Read(reader, 0, 0, 0, size, 0, ref transform).AsSpan().SequenceEqual(expected))
                    throw new InvalidDataException("A coefficient changed sign or magnitude.");
            }
            reader.Finish();
        }
    }

    private static void CheckTransformRates()
    {
        int[] levels = Enumerable.Range(0, 64).Select(i => (i % 7) - 3).ToArray();
        var control = new SymbolWriter();
        var trial = new SymbolWriter();
        var baseline = new CoefficientWriter(control, 70, [16], [8]);
        var measured = new CoefficientWriter(trial, 70, [16], [8]);
        for (int x = 0; x < 16; x += 8)
        {
            var model = measured.Model(0, x, 0, 8);
            double identity = model.InterRate(levels, 0);
            double dct = model.InterRate(levels, 1);
            if (!(identity > dct && dct > 0) || identity != model.InterRate(levels, 0))
                throw new InvalidDataException("Inter transform rate estimates are inconsistent.");
            CheckTailRates(model, CoefficientTables.Scan8);
            baseline.Write(levels, 0, x, 0, 8, inter: true);
            measured.Write(levels, 0, x, 0, 8, inter: true);
        }
        if (!control.Finish().AsSpan().SequenceEqual(trial.Finish()))
            throw new InvalidDataException("Trial transforms changed the coded stream.");
        var large = new CoefficientWriter(new SymbolWriter(), 70, [32], [32]);
        CheckTailRates(large.Model(0, 0, 0, 32), CoefficientTables.Scan32);
    }

    private static void CheckTailRates(CoefficientWriter.RateModel model, int[] scan)
    {
        var random = new Random(28);
        foreach (int transform in new[] { 0, 1 })
            foreach (int gap in new[] { 1, 2, 5, 16 })
            {
                var levels = new int[scan.Length];
                for (int i = 0; i < scan.Length; i += gap)
                    levels[scan[i]] = random.Next(1, 18);
                for (int last = (scan.Length - 1) / gap * gap; last >= 0; last -= gap)
                {
                    double before = model.InterRate(levels, transform);
                    double saved = model.RemoveLast(levels, last, Math.Max(-1, last - gap), transform);
                    if (levels[scan[last]] != 0 || Math.Abs(before - saved - model.InterRate(levels, transform)) > 1e-8)
                        throw new InvalidDataException("Incremental coefficient cost differs from a full rescore.");
                }
            }
    }

    private static void CheckRangeRefill()
    {
        var random = new Random(23);
        for (int length = 1; length <= 80; length++)
        {
            var symbols = new int[length];
            var writer = new SymbolWriter();
            var distribution = new AdaptiveCdf([12000, 24000, 30000, 32768]);
            for (int i = 0; i < length; i++)
            {
                symbols[i] = random.Next(4);
                writer.Write(symbols[i], distribution);
                writer.Literal((uint)(i & 7), 3);
            }
            byte[] data = writer.Finish();
            void Decode(byte[] encoded, int count)
            {
                var reader = new SymbolReader(encoded.AsSpan(0, count));
                var cdf = new AdaptiveCdf([12000, 24000, 30000, 32768]);
                for (int i = 0; i < length; i++)
                    if (reader.ReadFour(cdf) != symbols[i] || reader.Literal(3) != (i & 7))
                        throw new InvalidDataException("Range refill changed the symbol sequence.");
                reader.Finish();
            }
            Decode(data, data.Length);
            Reject(() => Decode(data, data.Length - 1));
            byte[] padded = [.. data, 0, 0];
            Decode(padded, padded.Length);
            padded[^1] = 1;
            Reject(() => Decode(padded, padded.Length));
        }
    }

    private static void CheckDeferredBits()
    {
        // Approach the midpoint from either side. The range coder must hold
        // the carry across a long series of complementary bits.
        int[] distribution = [8192, 24576, 32768];
        foreach (byte fill in new byte[] { 0, 255 })
        {
            var input = new byte[4096];
            Array.Fill(input, fill);
            input[0] ^= 128;
            var source = new SymbolReader(input);
            var symbols = new int[4096];
            var writer = new SymbolWriter();
            for (int i = 0; i < symbols.Length; i++)
            {
                symbols[i] = source.Read(distribution);
                writer.Write(symbols[i], distribution);
            }
            writer.Literal(0xBEEF, 16);
            var reader = new SymbolReader(writer.Finish());
            foreach (int symbol in symbols)
                if (reader.Read(distribution) != symbol)
                    throw new InvalidDataException("Range coder lost a deferred bit.");
            if (reader.Literal(16) != 0xBEEF) throw new InvalidDataException("Range coder lost the final literal.");
            reader.Finish();
        }
    }

    private static void CheckInverseTransforms()
    {
        var random = new Random(89);
        foreach (int size in new[] { 4, 8, 16 })
            foreach (int q in new[] { 1, 70, 255 })
                foreach (int transform in new[] { 0, 1 })
                    for (int trial = 0; trial < 96; trial++)
                    {
                        var block = new int[size * size];
                        int magnitude = trial % 2 == 0 ? 8 : 32767;
                        int end = trial < 12 ? 1 : block.Length;
                        for (int i = 0; i < end; i++) block[i] = random.Next(-magnitude, magnitude + 1);
                        int[] expected = ResidualTransform.Reconstruct(block, size, q, transform);
                        ResidualTransform.ReconstructVideo(block, size, q, transform, end);
                        if (!block.AsSpan().SequenceEqual(expected))
                            throw new InvalidDataException("Video inverse transform differs from scalar output.");
                    }
    }

    private static void CheckInterpolation()
    {
        const int width = 40, height = 24;
        var source = new byte[width * height * 3 / 2];
        var shifted = new byte[source.Length];
        new Random(23).NextBytes(source);
        foreach (int dx in new[] { -31, -8, -5, -4, -3, -2, -1, 0, 1, 2, 3, 4, 7, 32 })
            for (int dy = -5; dy <= 5; dy++)
            {
                var motion = new VideoMotion(dx, dy);
                motion.Shift(source, shifted, width, height);
                int offset = 0;
                foreach (int scale in new[] { 1, 2, 2 })
                {
                    int stride = width / scale, rows = height / scale;
                    for (int y = 0; y < rows; y++)
                        for (int x = 0; x < stride; x++)
                            if (shifted[offset + y * stride + x] != motion.Sample(source, offset, stride, rows, x, y, scale))
                                throw new InvalidDataException("Shifted plane differs from scalar interpolation.");
                    offset += stride * rows;
                }
            }
    }

    private static byte[] FractionalPan(Av1VideoInfo info, int quarters)
    {
        int frameSize = info.Width * info.Height * 3 / 2;
        var frames = new byte[frameSize * info.FrameCount];
        new Random(17).NextBytes(frames.AsSpan(0, frameSize));
        for (int frame = 1; frame < info.FrameCount; frame++)
        {
            int offset = frame * frameSize;
            for (int plane = 0; plane < 3; plane++)
            {
                int scale = plane == 0 ? 1 : 2;
                int width = info.Width / scale, height = info.Height / scale;
                int denominator = 4 * scale / quarters;
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        int at = offset + y * width + x;
                        int from = at - frameSize;
                        int dx = Math.Clamp(x + (frame <= 2 ? 1 : -1), 0, width - 1) - x;
                        int dy = (Math.Clamp(y + (frame % 2 == 0 ? 1 : -1), 0, height - 1) - y) * width;
                        int weight = denominator - 1;
                        int total = weight * weight * frames[from] + weight * (frames[from + dx] + frames[from + dy])
                            + frames[from + dx + dy];
                        frames[at] = (byte)((total + denominator * denominator / 2) / (denominator * denominator));
                    }
                offset += width * height;
            }
        }
        return frames;
    }

    private static byte[] SparseChanges(Av1VideoInfo info)
    {
        int area = info.Width * info.Height;
        int frameSize = area * 3 / 2;
        var frames = new byte[frameSize * info.FrameCount];
        Array.Fill(frames, (byte)128);
        // Isolated luma and chroma changes exercise identity coding beside skipped blocks.
        for (int i = 1; i < info.FrameCount; i++)
        {
            int start = frameSize * i;
            frames[start + 3 * info.Width + i] = 224;
            frames[start + area + info.Width / 2 + i / 2] = 32;
            frames[start + area * 5 / 4 + info.Width / 2 + i / 2] = 180;
        }
        return frames;
    }

    private static void CheckLegacyAndSkippedBlocks()
    {
        // Two neutral 16x16 I420 frames produced before inter blocks could signal skip.
        byte[] legacy = Convert.FromBase64String(
            "REtJRgAAIABBVjAxEAAQAB4AAAABAAAAAgAAAAAAAAAcAAAAAAAAAAAAAAASAAoOAAAASqgHgPAACAgICCAyCBGeAAAAgBGgHAAAAAEAAAAAAAAAEgAyGDgCAAAAM8CCUFILQYg1ByD0EoAACAAUIA==");
        using var source = new MemoryStream(legacy);
        using var raw = new MemoryStream();
        var info = Av1Ivf.Decode(source, raw);
        if (raw.Length != 768 || raw.ToArray().AsSpan().ContainsAnyExcept((byte)128))
            throw new InvalidDataException("Legacy inter frame decoded incorrectly.");
        raw.Position = 0;
        using var encoded = new MemoryStream();
        Av1Ivf.Encode(raw, encoded, info);
        encoded.Position = 0;
        using var output = new MemoryStream();
        Av1Ivf.Decode(encoded, output);
        if (!output.ToArray().AsSpan().SequenceEqual(raw.ToArray()))
            throw new InvalidDataException("Static prediction changed a neutral frame.");
    }

    private static byte[] Alternating(Av1VideoInfo info)
    {
        int pair = info.Width * info.Height * 3;
        var frames = new byte[pair * (info.FrameCount / 2)];
        new Random(17).NextBytes(frames.AsSpan(0, pair));
        for (int i = pair; i < frames.Length; i += pair)
            Array.Copy(frames, 0, frames, i, pair);
        return frames;
    }

    private static void CheckReferenceSlots()
    {
        var encoder = new Av1Encoder(32, 24, 60, 30, referenceFrames: 2);
        var decoder = new Av1Decoder();
        var random = new Random(11);
        byte[] a = new byte[encoder.FrameBytes], b = new byte[encoder.FrameBytes];
        random.NextBytes(a);
        random.NextBytes(b);
        byte[] first = encoder.EncodeFrame(a);
        byte[] next = encoder.EncodeFrame(b);
        decoder.DecodeFrame(first);
        ReadOnlySpan<byte> packet = next.AsSpan(2);
        int header = next.Length - AvifDecoder.Obu(ref packet, 50).Length;
        // The refresh mask starts at bit 7 and the first reference index at bit 15.
        foreach (int bit in new[] { 7, 14, 15, 18 })
        {
            byte[] invalid = (byte[])next.Clone();
            invalid[header + bit / 8] ^= (byte)(128 >> (bit % 8));
            Reject(() => decoder.DecodeFrame(invalid));
        }
        decoder.DecodeFrame(next);
        decoder.DecodeFrame(encoder.EncodeFrame(a));
        byte[] reset = encoder.EncodeFrame(a, forceKeyFrame: true);
        decoder.DecodeFrame(reset);
        byte[] afterReset = encoder.EncodeFrame(b);
        if (!reset.AsSpan().SequenceEqual(first) || !afterReset.AsSpan().SequenceEqual(next))
            throw new InvalidDataException("A forced keyframe retained earlier references.");
        decoder.DecodeFrame(afterReset);
        var smaller = new Av1Encoder(16, 8);
        var small = new byte[smaller.FrameBytes];
        random.NextBytes(small);
        var saved = decoder.DecodeFrame(smaller.EncodeFrame(small));
        if (saved.Length != small.Length || decoder.Width != 16 || decoder.Height != 8)
            throw new InvalidDataException("A new sequence retained the previous output size.");
        byte[] copy = (byte[])saved.Clone();
        decoder.DecodeFrame(smaller.EncodeFrame(small));
        decoder.DecodeFrame(first);
        if (!saved.AsSpan().SequenceEqual(copy))
            throw new InvalidDataException("Decoding another packet changed a returned frame.");
    }

    private static void CheckTemporalUnitRetry(string directory)
    {
        var (oldKey, oldInter) = FirstTwoPackets("aom-inter-motion.ivf");
        var (newKey, newInter) = FirstTwoPackets("aom-inter-temporal-motion.ivf");
        byte[] corrupt = [.. newKey, .. AvifEncoder.Obu((int)Av1ObuType.Frame, [0x30])];
        ReadOnlySpan<byte> interUnits = newInter;
        if (Av1Obu.TypeOf(interUnits[0]) == Av1ObuType.TemporalDelimiter) Av1Obu.Read(ref interUnits);
        byte[] complete = [.. newKey, .. interUnits];

        var baseline = new Av1Decoder();
        var retried = new Av1Decoder();
        baseline.DecodeTemporalUnit(oldKey);
        retried.DecodeTemporalUnit(oldKey);
        Reject(() => retried.DecodeTemporalUnit(corrupt));
        var expected = baseline.DecodeTemporalUnit(oldInter).Single();
        var actual = retried.DecodeTemporalUnit(oldInter).Single();
        if (actual.Index != expected.Index || !actual.Pixels.AsSpan().SequenceEqual(expected.Pixels))
            throw new InvalidDataException("A malformed temporal unit changed an existing reference or display index.");

        var retry = retried.DecodeTemporalUnit(complete);
        var independent = new Av1Decoder().DecodeTemporalUnit(complete);
        if (retry.Count != 2 || retry[0].Index != 2 || retry[1].Index != 3 ||
            !retry[0].Pixels.AsSpan().SequenceEqual(independent[0].Pixels) ||
            !retry[1].Pixels.AsSpan().SequenceEqual(independent[1].Pixels))
            throw new InvalidDataException("A retried temporal unit changed the reconstructed pictures or display order.");

        (byte[] Key, byte[] Inter) FirstTwoPackets(string name)
        {
            byte[] data = File.ReadAllBytes(Path.Combine(directory, name));
            int first = ReadInt32LittleEndian(data.AsSpan(32));
            int next = 44 + first;
            int second = ReadInt32LittleEndian(data.AsSpan(next));
            return (data.AsSpan(44, first).ToArray(), data.AsSpan(next + 12, second).ToArray());
        }
    }

    private static void CheckPackets()
    {
        var encoder = new Av1Encoder(32, 24);
        byte[] raw = new byte[encoder.FrameBytes];
        var random = new Random(11);
        random.NextBytes(raw);
        byte[] first = encoder.EncodeFrame(raw);
        random.NextBytes(raw);
        byte[] next = encoder.EncodeFrame(raw);
        byte[] reset = encoder.EncodeFrame(raw, true);
        var decoder = new Av1Decoder();
        Reject(() => decoder.DecodeFrame(next));
        decoder.DecodeFrame(first);
        Reject(() => decoder.DecodeFrame(next.AsSpan(0, next.Length - 1)));
        Reject(() => decoder.DecodeFrame([.. next, 0]));
        decoder.DecodeFrame(next);
        if (decoder.IsKeyFrame) throw new InvalidDataException("Expected a predicted frame.");
        decoder.DecodeFrame(reset);
        if (!decoder.IsKeyFrame) throw new InvalidDataException("Forced keyframe missing.");
        using var encoded = new MemoryStream();
        using var input = new MemoryStream(raw);
        Av1Ivf.Encode(input, encoded, new(32, 24, 30, 1));
        foreach (int i in new[] { 0, 8, 12, 20, 35, 36 })
        {
            byte[] bytes = encoded.ToArray();
            bytes[i] ^= 128;
            using var invalid = new MemoryStream(bytes);
            Reject(() => Av1Ivf.Decode(invalid, Stream.Null));
        }
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new InvalidDataException("Invalid video was accepted.");
    }

    private static void CheckSharedIvfStream()
    {
        var info = new Av1VideoInfo(8, 8, 30, 1);
        Check(stream => Av1Ivf.Encode(stream, stream, info));
        Check(stream => Av1Ivf.EncodeBuffered(stream, stream, info));
        Check(stream => Av1Ivf.EncodeLossless(stream, stream, new(8, 8, 1, 30, 1)));

        static void Check(Action<Stream> encode)
        {
            byte[] raw = new byte[96];
            using var stream = new MemoryStream(raw);
            try { encode(stream); }
            catch (ArgumentException ex) when (ex.ParamName == "destination")
            {
                if (stream.Position == 0 && !raw.AsSpan().ContainsAnyExcept((byte)0)) return;
                throw new InvalidDataException("IVF encoding modified the shared input stream.", ex);
            }
            throw new InvalidDataException("IVF encoding accepted a shared input and output stream.");
        }
    }

    private static void CheckIvfTiming()
    {
        var encoder = new Av1Encoder(32, 24);
        var raw = new byte[encoder.FrameBytes];
        new Random(73).NextBytes(raw);
        var first = encoder.EncodeFrame(raw);
        var second = encoder.EncodeFrame(raw);
        using var encoded = new MemoryStream();
        Av1Ivf.WriteHeader(encoded, new(32, 24, 30, 2));
        Av1Ivf.WritePacket(encoded, 9000, first);
        Av1Ivf.WritePacket(encoded, 12003, second);
        byte[] ivf = encoded.ToArray();
        WriteUInt32LittleEndian(ivf.AsSpan(16), 30000);
        WriteUInt32LittleEndian(ivf.AsSpan(20), 1001);
        using var stream = new MemoryStream(ivf);
        var picture = Av1Ivf.DecodeTimedFrames(stream).ToArray();
        if (picture.Length != 2 || picture[0].Timestamp != 9000 || picture[1].Timestamp != 12003 ||
            picture[0].TimeBaseNumerator != 1001 || picture[0].TimeBaseDenominator != 30000 ||
            picture[0].Picture.Index != 0 || !picture[0].Picture.IsKeyFrame || picture[1].Picture.IsKeyFrame)
            throw new InvalidDataException("IVF rational timing or frame order was lost.");
        using var fixedRate = new MemoryStream(ivf);
        Reject(() => Av1Ivf.ReadHeader(fixedRate));
        WriteUInt32LittleEndian(ivf.AsSpan(24), 0);
        using var unknownCount = new MemoryStream(ivf);
        if (Av1Ivf.DecodeTimedFrames(unknownCount).Count() != 2)
            throw new InvalidDataException("IVF streaming decode lost pictures without a packet count.");
        using var partial = new MemoryStream([.. ivf, 0]);
        Reject(() => _ = Av1Ivf.DecodeTimedFrames(partial).Count());
    }

    private static byte[] Pattern(Av1VideoInfo info)
    {
        int w = info.Width, h = info.Height;
        byte[] result = new byte[w * h * 3 / 2 * info.FrameCount];
        int i = 0;
        for (int frame = 0; frame < info.FrameCount; frame++)
            for (int plane = 0; plane < 3; plane++)
            {
                int scale = plane == 0 ? 1 : 2;
                for (int y = 0; y < h / scale; y++)
                    for (int x = 0; x < w / scale; x++)
                    {
                        int dx = y < h / scale / 2 ? 2 : -4;
                        int dy = x < w / scale / 2 ? -2 : 6;
                        int u = x + frame * dx / scale, v = y + frame * dy / scale;
                        result[i++] = (byte)(16 + ((u * 13 + v * 7 + (u ^ v) + 71 * plane) & 255) % 220);
                    }
            }
        return result;
    }

    private static void CheckObuFraming()
    {
        ReadOnlySpan<byte> input = [0x12, 0, 0x36, 0x48, 0x81, 0, 0x80];
        var delimiter = Av1Obu.Read(ref input);
        var frame = Av1Obu.Read(ref input);
        if (delimiter.Type != Av1ObuType.TemporalDelimiter || !delimiter.Payload.IsEmpty ||
            frame.Type != Av1ObuType.Frame || frame.TemporalId != 2 || frame.SpatialId != 1 ||
            !frame.Payload.SequenceEqual(new byte[] { 0x80 }) || !input.IsEmpty)
            throw new InvalidDataException("Incorrect low-overhead AV1 OBU framing.");
        ReadOnlySpan<byte> paddedDelimiter = [0x12, 3, 0x80, 0, 0];
        if (Av1Obu.Read(ref paddedDelimiter).Type != Av1ObuType.TemporalDelimiter || !paddedDelimiter.IsEmpty)
            throw new InvalidDataException("An AV1 temporal delimiter rejected legal trailing bits.");
        ReadOnlySpan<byte> annex = [4, 3, 2, 0x30, 0x80];
        var temporal = Av1Obu.ReadAnnexBUnit(ref annex);
        var unit = Av1Obu.ReadAnnexBUnit(ref temporal);
        var obu = Av1Obu.ReadAnnexBUnit(ref unit);
        frame = Av1Obu.Read(ref obu, lengthDelimited: true);
        if (frame.Type != Av1ObuType.Frame || !frame.Payload.SequenceEqual(new byte[] { 0x80 }) ||
            !annex.IsEmpty || !temporal.IsEmpty || !unit.IsEmpty || !obu.IsEmpty)
            throw new InvalidDataException("Incorrect Annex B length framing.");

        foreach (byte[] bytes in new byte[][] { [], [0x82, 0], [0x36], [0x32, 0x80], [0x32, 2, 0], [0x12, 1, 0], [0x30, 0] })
        {
            ReadOnlySpan<byte> invalid = bytes;
            try { Av1Obu.Read(ref invalid); }
            catch (InvalidDataException) { continue; }
            throw new InvalidDataException("Accepted malformed OBU framing.");
        }
    }

    private static async Task CheckIntraBlockRefresh(string directory, string ffmpeg)
    {
        var info = new Av1VideoInfo(128, 96, 30, 6);
        int frameBytes = info.Width * info.Height * 3 / 2;
        byte[] source = Pattern(info);
        AddOcclusion(source, info, frameBytes);
        int intraBlocks = 0;
        var encoder = new Av1Encoder(info.Width, info.Height, quantizer: 60, keyFrameInterval: 3, referenceFrames: 2)
        {
            LocalPartitionUnits = 4,
            IntraBlockRefresh = true,
            ReuseVideoEntropy = true,
            UseLocalWarp = true,
            OptimizeInterCoefficients = true,
            AllowTransformSplit = true,
            ReportStatistics = statistics => intraBlocks += statistics.IntraRefreshBlocks
        };
        using var movie = new MemoryStream();
        Av1Ivf.WriteHeader(movie, info);
        for (int i = 0; i < info.FrameCount; i++)
            Av1Ivf.WritePacket(movie, i, encoder.EncodeFrame(source.AsSpan(i * frameBytes, frameBytes)));
        if (intraBlocks == 0)
            throw new InvalidDataException("Expected intra refresh to select at least one block.");

        movie.Position = 0;
        using var decoded = new MemoryStream();
        if (Av1Ivf.Decode(movie, decoded) != info || decoded.Length != source.Length)
            throw new InvalidDataException("Intra block refresh changed the displayed picture count or size.");
        string path = Path.Combine(directory, "managed-video-intra-block-refresh.ivf");
        await File.WriteAllBytesAsync(path, movie.ToArray());
        byte[] pixels = decoded.ToArray();
        await Compare(ffmpeg, path, "libdav1d", pixels);
        await Compare(ffmpeg, path, "libaom-av1", pixels);
    }

    private static void AddOcclusion(byte[] source, Av1VideoInfo info, int frameBytes)
    {
        for (int frame = 1; frame < Math.Min(info.FrameCount, 3); frame++)
            for (int row = 16; row < 64; row++)
                source.AsSpan(frame * frameBytes + row * info.Width + 24, 64).Fill(216);
    }

    private static async Task CheckSuperResolutionEncoding(string directory, string ffmpeg, bool twoReferences = false,
        bool enableCdef = false, bool intraBlockRefresh = false, bool reuseVideoEntropy = false)
    {
        int interval = twoReferences || reuseVideoEntropy ? 5 : 3;
        var coded = new Av1VideoInfo(128, 96, 30, interval + (reuseVideoEntropy ? 2 : 1));
        var displayed = coded with { Width = 160 };
        int frameBytes = coded.Width * coded.Height * 3 / 2;
        byte[] sourceFrames = Pattern(coded);
        if (intraBlockRefresh) AddOcclusion(sourceFrames, coded, frameBytes);
        sourceFrames.AsSpan(frameBytes, frameBytes).CopyTo(sourceFrames.AsSpan(2 * frameBytes, frameBytes));
        if (twoReferences || reuseVideoEntropy)
            sourceFrames.AsSpan(0, frameBytes).CopyTo(sourceFrames.AsSpan(3 * frameBytes, frameBytes));
        using var source = new MemoryStream(sourceFrames);
        using var movie = new MemoryStream();
        using var expected = new MemoryStream();
        Av1Ivf.EncodeSuperResolution(source, movie, displayed, denominator: 10, quantizer: 60, keyFrameInterval: interval,
            reportReconstruction: picture => expected.Write(picture), referenceFrames: twoReferences ? 2 : 1,
            enableCdef: enableCdef, intraBlockRefresh: intraBlockRefresh, reuseVideoEntropy: reuseVideoEntropy);

        movie.Position = 0;
        using var decoded = new MemoryStream();
        var info = Av1Ivf.Decode(movie, decoded);
        byte[] pixels = expected.ToArray();
        if (info != displayed || !decoded.ToArray().AsSpan().SequenceEqual(pixels))
            throw new InvalidDataException("Super-resolution output differs from the encoder's upscaled reference pictures.");
        byte[] encoded = movie.ToArray();
        if (intraBlockRefresh)
        {
            source.Position = 0;
            using var interOnly = new MemoryStream();
            Av1Ivf.EncodeSuperResolution(source, interOnly, displayed, denominator: 10, quantizer: 60,
                keyFrameInterval: interval, referenceFrames: 2, enableCdef: enableCdef, reuseVideoEntropy: reuseVideoEntropy);
            if (encoded.AsSpan().SequenceEqual(interOnly.ToArray()))
                throw new InvalidDataException("Expected super-resolution intra refresh to change the coded pictures.");
        }
        int packet = 32;
        for (int i = 0; i < 2; i++) packet += 12 + System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(encoded.AsSpan(packet));
        byte[] repeat = [0x12, 0, .. Av1Syntax.ShowExisting(twoReferences ? 1 : 0)];
        int repeatBytes = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(encoded.AsSpan(packet));
        if (repeatBytes != repeat.Length || !encoded.AsSpan(packet + 12, repeatBytes).SequenceEqual(repeat))
            throw new InvalidDataException("Expected a display-existing packet for the repeated upscaled picture.");
        if (reuseVideoEntropy)
        {
            int alternate = twoReferences ? 1 : 0;
            CheckScaledPrimaryReference(encoded, 1, lastSlot: 0, refreshSlot: alternate, inherits: false);
            CheckScaledPrimaryReference(encoded, 3, lastSlot: alternate, refreshSlot: 0, inherits: true);
            CheckScaledPrimaryReference(encoded, 4, lastSlot: 0, refreshSlot: alternate, inherits: true);
            CheckScaledPrimaryReference(encoded, interval + 1, lastSlot: 0, refreshSlot: alternate, inherits: false);
        }
        string path = Path.Combine(directory, twoReferences ? "managed-video-super-resolution-two-references.ivf"
            : "managed-video-super-resolution.ivf");
        if (enableCdef) path = Path.ChangeExtension(path, ".cdef.ivf");
        if (intraBlockRefresh) path = Path.ChangeExtension(path, ".intra.ivf");
        if (reuseVideoEntropy) path = Path.ChangeExtension(path, ".reuse.ivf");
        await File.WriteAllBytesAsync(path, encoded);
        await Compare(ffmpeg, path, "libdav1d", pixels);
        await Compare(ffmpeg, path, "libaom-av1", pixels);
    }

    private static void CheckScaledPrimaryReference(byte[] movie, int index, int lastSlot, int refreshSlot, bool inherits)
    {
        int packet = 32;
        for (int i = 0; i < index; i++)
            packet += 12 + System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(movie.AsSpan(packet));
        int length = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(movie.AsSpan(packet));
        ReadOnlySpan<byte> payload = movie.AsSpan(packet + 12, length);
        AvifDecoder.Require(Av1Obu.Read(ref payload).Type == Av1ObuType.TemporalDelimiter);
        var frame = Av1Obu.Read(ref payload);
        AvifDecoder.Require(frame.Type == Av1ObuType.Frame);
        var bits = new AvifDecoder.Bits(frame.Payload);
        bits.Expect(4, 3); // Displayed inter picture.
        bits.Expect(1, inherits ? 0 : 1); // Error resilience.
        bits.Expect(2); // CDF updates enabled and no size override.
        if (inherits) bits.Expect(3); // LAST supplies the primary reference.
        bits.Expect(8, 1 << refreshSlot);
        bits.Expect(3, lastSlot);
    }

    private static async Task CheckIndependentIntra(string directory, string ffmpeg)
    {
        const string pattern = "geq=lum=126+3*mod(X+Y\\,5):cb=113:cr=139";
        const string tiledPattern = "geq=lum=126+3*mod(X+Y\\,5)+8*floor(X/64)+4*floor(Y/64):cb=113+5*floor(X/32):cr=139-4*floor(Y/32)";
        foreach (var (name, width, height, filter, tiles, groups, tools, filters, extended) in new[]
        {
            ("aom-keyframe", 32, 32, $"nullsrc=s=32x32,{pattern}", "1x1", 1, "", false, false),
            ("aom-odd-keyframe", 31, 27, $"nullsrc=s=32x32,{pattern},crop=31:27:0:0:exact=1", "1x1", 1, "", false, false),
            ("aom-tiled-keyframe", 128, 128, $"nullsrc=s=128x128,{tiledPattern}", "2x2", 1, "", false, false),
            ("aom-tiled-partial-edges", 144, 72, $"nullsrc=s=144x72,{pattern}", "2x2", 1, "", false, false),
            ("aom-separated-tile-groups", 128, 128, $"nullsrc=s=128x128,{tiledPattern}", "2x2", 4, "", false, false),
            ("aom-quantizer-matrices", 32, 32, $"nullsrc=s=32x32,{pattern}", "1x1", 1, ":enable-qm=1:qm-min=8:qm-max=8", false, false),
            ("aom-filtered-keyframe", 96, 80, "nullsrc=s=96x80,geq=lum=126+3*mod(X+Y\\,5)+18*floor(X/16):cb=113+3*mod(X+Y\\,5):cr=139-3*mod(X+Y\\,5)",
                "1x1", 1, ":sharpness=5", true, false),
            ("aom-directional-keyframe", 96, 80, "nullsrc=s=96x80,geq=lum=60+124*gte(mod(X+Y*0.67\\,28)\\,14):cb=118+9*sin(X/6):cr=135-6*cos(Y/8)",
                "1x1", 1, "", false, true)
        })
        {
            string file = Path.Combine(directory, name + ".ivf");
            string[] arguments =
            [
                "-nostdin", "-v", "error", "-y", "-f", "lavfi", "-i", filter,
                "-frames:v", "1", "-c:v", "libaom-av1", "-usage", "allintra", "-cpu-used", "8",
                "-crf", "35", "-b:v", "0", "-threads", "1", "-tiles", tiles,
                "-enable-cdef", filters ? "1" : "0", "-enable-restoration", "0", "-enable-intrabc", "0", "-enable-filter-intra", extended ? "1" : "0",
                "-enable-intra-edge-filter", extended ? "1" : "0", "-enable-palette", "0", "-enable-rect-partitions", "0",
                "-enable-ab-partitions", "0", "-enable-1to4-partitions", "0", "-reduced-tx-type-set", extended ? "0" : "1",
                "-aom-params", FormattableString.Invariant($"min-partition-size=8:max-partition-size=32:enable-keyframe-filtering=0:enable-chroma-deltaq=0:deltaq-mode=0:loopfilter-control={(filters ? 1 : 0)}:sb-size=64:num-tile-groups={groups}{tools}"),
                file
            ];
            await GenerateIndependentVideo(ffmpeg, name, arguments);

            using var input = File.OpenRead(file);
            var picture = Av1Ivf.DecodeFrames(input).Single();
            int chromaLength = (width + 1) / 2 * ((height + 1) / 2);
            if (!picture.IsKeyFrame || picture.Width != width || picture.Height != height || picture.Y.Length != width * height ||
                picture.U.Length != chromaLength || picture.V.Length != chromaLength)
                throw new InvalidDataException($"Incorrect independent frame dimensions or sample count for {name}.");
            await Compare(ffmpeg, file, "libdav1d", picture.Pixels);
            await Compare(ffmpeg, file, "libaom-av1", picture.Pixels);
            byte[] lowOverhead = File.ReadAllBytes(file)[44..];
            byte[] annexB = WrapAnnexB(lowOverhead, groups);
            using var consecutive = new MemoryStream([.. annexB, .. annexB]);
            using var pictures = Av1Elementary.DecodePictures(consecutive, Av1ElementaryFormat.AnnexB).GetEnumerator();
            if (!pictures.MoveNext() || consecutive.Position != annexB.Length ||
                !pictures.MoveNext() || consecutive.Position != consecutive.Length || pictures.MoveNext())
                throw new InvalidDataException("Annex B decoding did not stop at each temporal unit boundary.");
            var decoder = new Av1Decoder();
            if (!decoder.DecodeAnnexBTemporalUnit(annexB).AsSpan().SequenceEqual(picture.Pixels))
                throw new InvalidDataException($"Annex B changed the independent reconstruction for {name}.");
            Reject(() => decoder.DecodeAnnexBTemporalUnit(annexB.AsSpan(0, annexB.Length - 1)));
            if (groups > 1)
            {
                byte[] bundled = WrapAnnexB(lowOverhead, groups, repeatFrameUnit: true);
                using var inputWithDelimiters = new MemoryStream(bundled);
                var displayed = Av1Elementary.DecodePictures(inputWithDelimiters, Av1ElementaryFormat.AnnexB).ToArray();
                if (displayed.Length != 2 || displayed.Any(frame => !frame.Pixels.AsSpan().SequenceEqual(picture.Pixels)))
                    throw new InvalidDataException("A delimiter inside the Annex B envelope changed the displayed pictures.");
            }
            foreach (var (bytes, format) in new[] { (annexB, Av1ElementaryFormat.AnnexB), (lowOverhead, Av1ElementaryFormat.LowOverhead) })
            {
                using var elementary = new MemoryStream(bytes);
                var frames = Av1Elementary.DecodePictures(elementary, format).ToArray();
                if (frames is not [var frame] || !frame.Pixels.AsSpan().SequenceEqual(picture.Pixels))
                    throw new InvalidDataException($"Streaming {format} changed the independent reconstruction for {name}.");
            }
            Console.WriteLine($"{name} SHA256={Convert.ToHexString(SHA256.HashData(picture.Pixels))}");
        }
    }

    private static async Task CheckIndependentInter(string directory, string ffmpeg)
    {
        foreach (var (name, pattern, crf, superblock, orderHints, frameCount, keyInterval, temporal, filters) in new[]
        {
            ("aom-inter-flat", "color=c=gray:size=96x80:rate=30", "30", "64", "0", 4, 60, false, false),
            ("aom-inter-flat-large-superblock", "color=c=gray:size=256x256:rate=30", "30", "128", "0", 4, 60, false, false),
            ("aom-inter-repeated-lossless", "testsrc2=size=128x96:rate=30,loop=loop=3:size=1:start=0", "0", "64", "0", 4, 60, false, false),
            ("aom-inter-lossless-residual", "nullsrc=size=96x80:rate=30,geq=lum=126+3*N:cb=112+2*N:cr=140-N", "0", "64", "0", 4, 60, false, false),
            ("aom-inter-motion", "nullsrc=size=128x96:rate=30,geq=lum=126+43*sin((X+N)/7)+32*cos((Y+N)/8):cb=110+20*sin((X+N/2)/6):cr=134+22*cos((Y+N/2)/5)",
                "23", "64", "0", 4, 60, false, false),
            ("aom-inter-ordered-multi-gop", "testsrc2=size=128x96:rate=30", "30", "64", "1", 16, 6, false, false),
            ("aom-inter-temporal-motion", "testsrc2=size=128x96:rate=30", "30", "64", "1", 16, 60, true, true)
        })
        {
            string file = Path.Combine(directory, name + ".ivf");
            string[] arguments =
            [
                "-nostdin", "-v", "error", "-y", "-f", "lavfi", "-i", pattern,
                "-frames:v", frameCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "-c:v", "libaom-av1", "-cpu-used", "8", "-crf", crf, "-b:v", "0",
                "-threads", "1", "-g", keyInterval.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "-error-resilience", temporal ? "0" : "default", "-frame-parallel", temporal ? "0" : "1", "-lag-in-frames", "0",
                "-enable-global-motion", "0", "-enable-ref-frame-mvs", temporal ? "1" : "0", "-enable-obmc", "0",
                "-enable-cdef", filters ? "1" : "0", "-enable-restoration", "0", "-enable-intrabc", "0",
                "-aom-params", $"enable-order-hint={orderHints}:sb-size={superblock}:deltaq-mode=0:loopfilter-control={(filters ? 1 : 0)}:enable-warped-motion=0",
                "-f", "ivf", file
            ];
            await GenerateIndependentVideo(ffmpeg, name, arguments);
            using var input = File.OpenRead(file);
            var frames = Av1Ivf.DecodeTimedFrames(input).ToArray();
            if (frames.Length != frameCount || frames.Where((frame, i) => frame.Timestamp != i ||
                frame.Picture.IsKeyFrame != (i % keyInterval == 0)).Any())
                throw new InvalidDataException($"Incorrect display order for {name}.");
            byte[] expected = frames.SelectMany(frame => frame.Picture.Pixels).ToArray();
            await Compare(ffmpeg, file, "libdav1d", expected);
            await Compare(ffmpeg, file, "libaom-av1", expected);
            Console.WriteLine($"{name} SHA256={Convert.ToHexString(SHA256.HashData(expected))}");
        }
    }

    private static async Task CheckIndependentLookahead(
        string directory, string ffmpeg, string name, string size, string crf, int keyInterval, string[] options)
    {
        string file = Path.Combine(directory, name + ".ivf");
        await GenerateIndependentVideo(ffmpeg, name,
        [
            "-nostdin", "-v", "error", "-y", "-f", "lavfi", "-i", $"testsrc2=size={size}:rate=30",
            "-frames:v", "24", "-c:v", "libaom-av1", "-cpu-used", "4", "-crf", crf, "-b:v", "0",
            "-threads", "1", "-g", keyInterval.ToString(CultureInfo.InvariantCulture), .. options, "-f", "ivf", file
        ]);
        using var input = File.OpenRead(file);
        var frames = Av1Ivf.DecodeScalableTimedFrames(input, 0).ToArray();
        if (frames.Length != 24 || frames.Where((frame, i) => frame.Timestamp != i || frame.Picture.IsKeyFrame != (i % keyInterval == 0)).Any())
            throw new InvalidDataException($"Incorrect display order for {name}.");
        byte[] expected = frames.SelectMany(frame => frame.Picture.Pixels).ToArray();
        await Compare(ffmpeg, file, "libdav1d", expected);
        await Compare(ffmpeg, file, "libaom-av1", expected);
        Console.WriteLine($"{name} SHA256={Convert.ToHexString(SHA256.HashData(expected))}");
    }

    private static async Task CheckInterAdaptiveQuantization(string directory, string ffmpeg)
    {
        const int width = 192, height = 128, count = 8;
        const int quantizer = 70, strength = 16;
        const string name = "managed-inter-adaptive-quantization";
        string raw = Path.Combine(directory, name + ".yuv");
        await GenerateIndependentVideo(ffmpeg, name,
        [
            "-nostdin", "-v", "error", "-y", "-f", "lavfi", "-i", $"testsrc2=size={width}x{height}:rate=30",
            "-frames:v", "8", "-pix_fmt", "yuv420p", "-f", "rawvideo", raw
        ]);
        var info = new Av1VideoInfo(width, height, 30, count);
        foreach (var (suffix, buffered, anchorQuantization) in new[]
        {
            ("False", false, false), ("True", true, false), ("anchor", true, true)
        })
        {
            string path = Path.Combine(directory, $"{name}-{suffix}.ivf");
            using (var source = File.OpenRead(raw))
            using (var encoded = File.Create(path))
            {
                if (buffered)
                    Av1Ivf.EncodeBuffered(source, encoded, info, quantizer, count, 4, CompoundEncodingMode.None,
                        singleLocal: true, localPartitionUnits: 4, filterMode: VideoFilterMode.SampledSwitchable,
                        optimizeInter: true, deblockingStrength: 12, cdefStrength: -2, hierarchicalAnchors: true,
                        allowTransformSplit: true, interAdaptiveQuantization: anchorQuantization ? 0 : strength,
                        anchorAdaptiveQuantization: anchorQuantization ? strength : 0, motionAnchorFilter: anchorQuantization ? 2 : 0);
                else
                    Av1Ivf.Encode(source, encoded, info, quantizer, count, 2, null, singleLocal: true, localPartitionUnits: 4,
                        filterMode: VideoFilterMode.SampledSwitchable, optimizeInter: true, deblockingStrength: 12, cdefStrength: -2,
                        allowTransformSplit: true, interAdaptiveQuantization: strength);
            }
            using var input = File.OpenRead(path);
            var frames = Av1Ivf.DecodeScalableTimedFrames(input).ToArray();
            if (frames.Length != count || frames.Where((frame, i) => frame.Timestamp != i || frame.Picture.IsKeyFrame != (i == 0)).Any())
                throw new InvalidDataException("Adaptive quantization changed the display order.");
            byte[] expected = frames.SelectMany(frame => frame.Picture.Pixels).ToArray();
            input.Position = 0;
            if (!Av1Ivf.DecodeFrames(input).SelectMany(frame => frame.Pixels).SequenceEqual(expected))
                throw new InvalidDataException("Adaptive quantization changed reconstruction in the fixed-rate decoder.");
            await Compare(ffmpeg, path, "libdav1d", expected);
            await Compare(ffmpeg, path, "libaom-av1", expected);
            Console.WriteLine($"{name}-{suffix} SHA256={Convert.ToHexString(SHA256.HashData(expected))}");
        }
    }

    private static async Task CheckIndependentGlobalMotion(string directory, string ffmpeg)
    {
        const string name = "aom-global-motion-pan";
        const string pattern = "testsrc2=s=576x288:r=30,loop=loop=-1:size=1:start=0,crop=512:256:x=2*n:y=n";
        string file = Path.Combine(directory, name + ".ivf");
        await GenerateIndependentVideo(ffmpeg, name,
        [
            "-nostdin", "-v", "error", "-y", "-f", "lavfi", "-i", pattern, "-frames:v", "24", "-c:v", "libaom-av1",
            "-cpu-used", "2", "-threads", "1", "-g", "24", "-lag-in-frames", "0", "-crf", "38", "-b:v", "0",
            "-aom-params", "enable-global-motion=1:enable-restoration=0:enable-masked-comp=0", "-f", "ivf", file
        ]);
        using var input = File.OpenRead(file);
        var frames = Av1Ivf.DecodeNativeTimedFrames(input).ToArray();
        if (frames.Length != 24 || frames.Where((frame, i) => frame.Timestamp != i || frame.Picture.IsKeyFrame != (i == 0)).Any())
            throw new InvalidDataException($"Incorrect display order for {name}.");
        byte[] expected = frames.SelectMany(frame => frame.Picture.Pixels).ToArray();
        await Compare(ffmpeg, file, "libdav1d", expected);
        await Compare(ffmpeg, file, "libaom-av1", expected);
        Console.WriteLine($"{name} SHA256={Convert.ToHexString(SHA256.HashData(expected))}");
    }

    private static async Task CheckIvfByteBudget(string directory, string ffmpeg)
    {
        var format = new Av1VideoInfo(40, 32, 30, 4);
        byte[] source = Pattern(format);
        using var input = new MemoryStream();
        input.WriteByte(0x55);
        input.Write(source);
        input.Position = 1;
        using var ordinary = new MemoryStream();
        Av1Ivf.Encode(input, ordinary, format, 95, 4);
        input.Position = 1;
        using var budgeted = new MemoryStream();
        if (Av1Ivf.TryEncodeToTargetBytes(input, budgeted, format, 32, out int impossible, 4) ||
            impossible != 0 || input.Position != 1 || budgeted.Length != 0)
            throw new InvalidDataException("A failed size search consumed input or touched its destination.");
        long target = ordinary.Length;
        if (!Av1Ivf.TryEncodeToTargetBytes(input, budgeted, format, target, out int selected, 4) ||
            selected < 1 || selected > 255 || budgeted.Length > target || input.Position != input.Length)
            throw new InvalidDataException("The selected quantizer missed the IVF byte budget.");
        using var verification = new MemoryStream();
        input.Position = 1;
        Av1Ivf.Encode(input, verification, format, selected, 4);
        if (!budgeted.ToArray().AsSpan().SequenceEqual(verification.ToArray()))
            throw new InvalidDataException("Target-size encoding changed the selected constant-quantizer stream.");
        string file = Path.Combine(directory, "target-size.ivf");
        await File.WriteAllBytesAsync(file, budgeted.ToArray());
        budgeted.Position = 0;
        byte[] decoded = Av1Ivf.DecodeNativeTimedFrames(budgeted).SelectMany(frame => frame.Picture.Pixels).ToArray();
        await Compare(ffmpeg, file, "libdav1d", decoded);
        await Compare(ffmpeg, file, "libaom-av1", decoded);
        Console.WriteLine($"Target-size encoding used {budgeted.Length} of {target} bytes at Q{selected}.");
    }

    private static async Task CheckIndependentRotZoom(string directory, string ffmpeg)
    {
        foreach (var (name, pattern) in new[]
        {
            ("aom-global-motion-rotation", "testsrc2=size=256x192:rate=30,rotate='0.012*n':c=black"),
            ("aom-global-motion-zoom", "testsrc2=size=256x192:rate=30,zoompan=z='1+0.01*on':x='iw/2-iw/zoom/2':y='ih/2-ih/zoom/2':d=1:s=256x192:fps=30")
        })
        {
            string file = Path.Combine(directory, name + ".ivf");
            await GenerateIndependentVideo(ffmpeg, name,
            [
                "-nostdin", "-v", "error", "-y", "-f", "lavfi", "-i", pattern, "-frames:v", "24", "-pix_fmt", "yuv420p",
                "-c:v", "libaom-av1", "-cpu-used", "4", "-threads", "1", "-row-mt", "0", "-g", "24",
                "-lag-in-frames", "19", "-crf", "30", "-b:v", "0", "-f", "ivf", file
            ]);
            using var input = File.OpenRead(file);
            var frames = Av1Ivf.DecodeNativeTimedFrames(input).ToArray();
            if (frames.Length != 24 || frames.Where((frame, i) => frame.Timestamp != i || frame.Picture.IsKeyFrame != (i == 0)).Any())
                throw new InvalidDataException($"Incorrect display order for {name}.");
            byte[] expected = frames.SelectMany(frame => frame.Picture.Pixels).ToArray();
            await Compare(ffmpeg, file, "libdav1d", expected);
            await Compare(ffmpeg, file, "libaom-av1", expected);
            Console.WriteLine($"{name} SHA256={Convert.ToHexString(SHA256.HashData(expected))}");
        }
    }

    private static async Task CheckDelayedRandomAccess(string directory, string ffmpeg)
    {
        const int width = 32, height = 24;
        const int renderWidth = 40, renderHeight = 30;
        var color = new Av1ColorConfiguration(8, false, 1, 13, 6, true, true, true, 0, false);
        byte[] source = Pattern(new(width, height, 30, 1));
        byte[] generated = new NativePictureEncoder(source, width, height, color).Encode(sequenceSample: true);
        ReadOnlySpan<byte> units = generated;
        var sequence = Av1Obu.Read(ref units);
        var frame = Av1Obu.Read(ref units);
        var tile = Av1IntraHeader.Read(frame.Payload, Av1SequenceHeader.Read(sequence.Payload), out _);
        var header = new BitWriter();
        header.Write(0, 4); // Hidden keyframe.
        header.Write(3, 2); // Showable and error resilient.
        header.Write(0, 2); // Update the tile CDFs and use the sequence dimensions.
        header.Write(2, 8); // Refresh slot one.
        header.Write(1, 1); // Separate render dimensions.
        header.Write(renderWidth - 1, 16);
        header.Write(renderHeight - 1, 16);
        header.Write(1, 1); // No frame-end CDF update.
        Av1TileLayout.WriteUniform(header, width, height, 0, 0, 0);
        header.Write(0, 13); // Lossless quantization without deltas, matrices or segmentation.
        header.Write(1, 1);
        byte[] hidden = [0x12, 0, .. AvifEncoder.Obu(1, sequence.Payload.ToArray()), .. AvifEncoder.Obu(6, [.. header.Finish(false), .. tile])];
        byte[] recovery = [0x12, 0, .. Av1Syntax.ShowExisting(1)];
        var decoder = new Av1Decoder();
        if (decoder.DecodeTemporalUnit(hidden).Count != 0) throw new InvalidDataException("A delayed keyframe became visible.");
        var picture = decoder.DecodeTemporalUnit(recovery).Single();
        if (!picture.IsKeyFrame || picture.Width != width || picture.Height != height || picture.RenderWidth != renderWidth ||
            picture.RenderHeight != renderHeight || picture.ColorInfo != new Av1ColorInfo(1, 13, 6, true, 0) ||
            !picture.Pixels.AsSpan().SequenceEqual(source))
            throw new InvalidDataException("Delayed random access changed the recovered keyframe.");

        using var video = new MemoryStream();
        Av1Ivf.WriteHeader(video, new Av1VideoInfo(width, height, 30, 2));
        Av1Ivf.WritePacket(video, 0, hidden);
        Av1Ivf.WritePacket(video, 1, recovery);
        string file = Path.Combine(directory, "delayed-random-access.ivf");
        await File.WriteAllBytesAsync(file, video.ToArray());
        await Compare(ffmpeg, file, "libdav1d", source);
        await Compare(ffmpeg, file, "libaom-av1", source);
        Console.WriteLine($"delayed-random-access SHA256={Convert.ToHexString(SHA256.HashData(source))}");
    }

    private static async Task CheckManagedWienerRestoration(string directory, string ffmpeg)
    {
        var info = new Av1VideoInfo(200, 168, 30, 11);
        byte[] source = Pattern(info);
        foreach (bool buffered in new[] { false, true })
        {
            string path = Path.Combine(directory, buffered ? "managed-wiener-buffered.ivf" : "managed-wiener-low-delay.ivf");
            using (var file = File.Create(path)) Encode(file, enabled: true);
            using var control = new MemoryStream();
            Encode(control, enabled: false);
            control.Position = 0;
            using var fileInput = File.OpenRead(path);
            byte[] expected = Av1Ivf.DecodeScalableTimedFrames(fileInput).SelectMany(frame => frame.Picture.Pixels).ToArray();
            byte[] unfiltered = Av1Ivf.DecodeScalableTimedFrames(control).SelectMany(frame => frame.Picture.Pixels).ToArray();
            if (expected.Length != source.Length || expected.AsSpan().SequenceEqual(unfiltered))
                throw new InvalidDataException("Wiener restoration did not change the predicted video samples.");
            await Compare(ffmpeg, path, "libdav1d", expected);
            await Compare(ffmpeg, path, "libaom-av1", expected);

            void Encode(Stream output, bool enabled)
            {
                using var input = new MemoryStream(source, writable: false);
                if (buffered)
                    Av1Ivf.EncodeBuffered(input, output, info, 115, 7, 6, CompoundEncodingMode.None,
                        deblockingStrength: 12, chromaDeblocking: 12, cdefStrength: -2, chromaCdef: 4,
                        hierarchicalAnchors: true, wienerRestoration: enabled);
                else
                    Av1Ivf.Encode(input, output, info, 115, 7, 2, reportStatistics: null, deblockingStrength: 12, chromaDeblocking: 12,
                        cdefStrength: 4, chromaCdef: 4, wienerRestoration: enabled);
            }
        }
    }

    private static async Task CheckIndependentTilesAndRestoration(string directory, string ffmpeg)
    {
        foreach (var (name, pattern, frames, gop, speed, crf, options) in new (string, string, int, int, string, string, string[])[]
        {
            ("aom-four-inter-tiles", "testsrc2=size=176x152:rate=30", 12, 6, "8", "30",
                ["-tiles", "2x2", "-aom-params", "num-tile-groups=1"]),
            ("aom-four-inter-tile-groups", "testsrc2=size=176x152:rate=30", 12, 6, "8", "30",
                ["-tiles", "2x2", "-aom-params", "num-tile-groups=4"]),
            ("aom-large-tiled-pan", "testsrc2=size=1280x576:rate=30,loop=loop=-1:size=1:start=0,crop=640:360:x=70*n:y=96",
                8, 8, "6", "30", ["-tiles", "4x1", "-lag-in-frames", "0", "-aom-params", "enable-global-motion=0:enable-masked-comp=0"]),
            ("aom-inter-restoration", "testsrc2=size=336x208:rate=30", 10, 5, "6", "38",
                ["-aom-params", "enable-restoration=1"]),
            ("aom-intra-wiener", "testsrc=size=320x240:rate=30", 1, 1, "5", "20",
                ["-aom-params", "enable-restoration=1"]),
            ("aom-hd-motion", "testsrc2=size=1280x720:rate=30", 24, 12, "8", "30", [])
        })
        {
            string file = Path.Combine(directory, name + ".ivf");
            string[] arguments =
            [
                "-nostdin", "-v", "error", "-y", "-f", "lavfi", "-i", pattern,
                "-frames:v", frames.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "-pix_fmt", "yuv420p", "-c:v", "libaom-av1", "-cpu-used", speed, "-crf", crf, "-b:v", "0",
                "-threads", name == "aom-hd-motion" ? "2" : "1", "-g", gop.ToString(System.Globalization.CultureInfo.InvariantCulture),
                .. options, "-f", "ivf", file
            ];
            await GenerateIndependentVideo(ffmpeg, name, arguments);
            using var input = File.OpenRead(file);
            var pictures = Av1Ivf.DecodeTimedFrames(input).ToArray();
            if (pictures.Length != frames || pictures.Where((frame, i) => frame.Timestamp != i || frame.Picture.IsKeyFrame != (i % gop == 0)).Any())
                throw new InvalidDataException($"Incorrect display order for {name}.");
            byte[] expected = pictures.SelectMany(frame => frame.Picture.Pixels).ToArray();
            await Compare(ffmpeg, file, "libdav1d", expected);
            await Compare(ffmpeg, file, "libaom-av1", expected);
            Console.WriteLine($"{name} SHA256={Convert.ToHexString(SHA256.HashData(expected))}");
            if (name == "aom-four-inter-tile-groups") await CheckRedundantFrameHeaders(directory, ffmpeg, file, expected);
        }
    }

    private static async Task CheckRedundantFrameHeaders(string directory, string ffmpeg, string source, byte[] expected)
    {
        byte[] ivf = File.ReadAllBytes(source);
        using var rewritten = new MemoryStream();
        rewritten.Write(ivf.AsSpan(0, 32));
        int offset = 32, copies = 0;
        while (offset < ivf.Length)
        {
            int size = ReadInt32LittleEndian(ivf.AsSpan(offset));
            int timestamp = checked((int)ReadInt64LittleEndian(ivf.AsSpan(offset + 4)));
            ReadOnlySpan<byte> units = ivf.AsSpan(offset + 12, size);
            offset += size + 12;
            using var packet = new MemoryStream();
            byte[]? header = null;
            int tileGroups = 0;
            while (!units.IsEmpty)
            {
                var obu = Av1Obu.Read(ref units);
                if (obu.Type == Av1ObuType.FrameHeader) header = obu.Payload.ToArray();
                if (obu.Type == Av1ObuType.TileGroup && tileGroups++ > 0 && header is not null)
                {
                    var redundant = new Av1Obu(Av1ObuType.RedundantFrameHeader, obu.TemporalId, obu.SpatialId, header);
                    redundant.WriteLowOverhead(packet);
                    copies++;
                }
                obu.WriteLowOverhead(packet);
            }
            Av1Ivf.WritePacket(rewritten, timestamp, packet.ToArray());
        }
        if (copies == 0) throw new InvalidDataException("No redundant frame headers were added.");
        string file = Path.Combine(directory, "aom-redundant-frame-headers.ivf");
        await File.WriteAllBytesAsync(file, rewritten.ToArray());
        rewritten.Position = 0;
        var frames = Av1Ivf.DecodeTimedFrames(rewritten);
        if (!frames.SelectMany(frame => frame.Picture.Pixels).SequenceEqual(expected))
            throw new InvalidDataException("Redundant frame headers changed the displayed reconstruction.");
        await Compare(ffmpeg, file, "libdav1d", expected);
        await Compare(ffmpeg, file, "libaom-av1", expected);
        Console.WriteLine($"aom-redundant-frame-headers SHA256={Convert.ToHexString(SHA256.HashData(expected))}");
    }

    private static async Task CheckIndependentSuperResolution(string directory, string ffmpeg)
    {
        foreach (var (name, width, height, denominator, columns) in new[]
        {
            ("svt-superres", 176, 152, 11, 0), ("svt-superres-tiled", 320, 256, 10, 1)
        })
        {
            string file = Path.Combine(directory, name + ".ivf");
            string[] arguments =
            [
                "-nostdin", "-v", "error", "-y", "-f", "lavfi", "-i", $"testsrc2=size={width}x{height}:rate=30",
                "-frames:v", "8", "-pix_fmt", "yuv420p", "-c:v", "libsvtav1", "-preset", "10", "-crf", "35",
                "-threads", "1", "-g", "4", "-svtav1-params",
                $"superres-mode=1:superres-denom={denominator}:superres-kf-denom=12:tile-columns={columns}", "-f", "ivf", file
            ];
            await GenerateIndependentVideo(ffmpeg, name, arguments);
            using var input = File.OpenRead(file);
            var frames = Av1Ivf.DecodeTimedFrames(input).ToArray();
            if (frames.Length != 8 || frames.Where((frame, i) => frame.Timestamp != i || frame.Picture.IsKeyFrame != (i % 4 == 0) ||
                frame.Picture.Width != width || frame.Picture.Height != height).Any())
                throw new InvalidDataException($"Incorrect display order or upscaled geometry for {name}.");
            var expected = frames.SelectMany(frame => frame.Picture.Pixels).ToArray();
            await Compare(ffmpeg, file, "libdav1d", expected);
            await Compare(ffmpeg, file, "libaom-av1", expected);
            Console.WriteLine($"{name} SHA256={Convert.ToHexString(SHA256.HashData(expected))}");
        }
    }

    private static async Task CheckIndependentFilmGrain(string directory, string ffmpeg)
    {
        foreach (var (test, format) in new[] { (1, "yuv420p"), (4, "yuv420p10le"), (7, "yuv420p12le"), (9, "yuv444p10le"), (12, "gray10le") })
        {
            string name = $"aom-grain-{test}-{format}", file = Path.Combine(directory, name + ".ivf");
            string[] arguments =
            [
                "-nostdin", "-v", "error", "-y", "-f", "lavfi", "-i", "testsrc2=size=128x96:rate=30",
                "-frames:v", "8", "-pix_fmt", format, "-c:v", "libaom-av1", "-cpu-used", "8", "-crf", "30",
                "-b:v", "0", "-threads", "1", "-g", "4", "-aom-params", $"film-grain-test={test}", "-f", "ivf", file
            ];
            await GenerateIndependentVideo(ffmpeg, name, arguments);
            using var input = File.OpenRead(file);
            var displayed = Av1Ivf.DecodeNativeTimedFrames(input).ToArray();
            input.Position = 0;
            var reconstructed = Av1Ivf.DecodeNativeTimedFrames(input, applyFilmGrain: false).ToArray();
            byte[] expected = displayed.SelectMany(frame => frame.Picture.Pixels).ToArray();
            byte[] ungrained = reconstructed.SelectMany(frame => frame.Picture.Pixels).ToArray();
            if (displayed.Length != 8 || reconstructed.Length != 8 || expected.AsSpan().SequenceEqual(ungrained))
                throw new InvalidDataException($"Film grain test {name} did not synthesise grain on the output pictures.");
            await Compare(ffmpeg, file, "libdav1d", expected, format);
            await Compare(ffmpeg, file, "libaom-av1", expected, format);
            await Compare(ffmpeg, file, "libdav1d", ungrained, format, skipFilmGrain: true);
            Console.WriteLine($"{name} display SHA256={Convert.ToHexString(SHA256.HashData(expected))}, " +
                $"reconstruction SHA256={Convert.ToHexString(SHA256.HashData(ungrained))}");
        }
    }

    internal static async Task GenerateIndependentVideo(string ffmpeg, string name, string[] arguments)
    {
        var start = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true
        };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("FFmpeg failed to start.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var errors = process.StandardError.ReadToEndAsync(timeout.Token);
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(true); throw; }
        string message = await errors;
        if (process.ExitCode != 0) throw new InvalidDataException($"Could not generate independent fixture {name}. {message}");
    }

    private static async Task CheckIndependentPrecision(string directory, string ffmpeg)
    {
        foreach (var (format, depth, subX, subY, mono) in new[]
        {
            ("yuv420p10le", 10, true, true, false), ("yuv420p12le", 12, true, true, false),
            ("yuv422p12le", 12, true, false, false), ("yuv444p10le", 10, false, false, false),
            ("gray10le", 10, true, true, true)
        })
        {
            string name = "aom-video-" + format, file = Path.Combine(directory, name + ".ivf");
            string[] arguments =
            [
                "-nostdin", "-v", "error", "-y", "-f", "lavfi", "-i", $"testsrc2=size=128x96:rate=30,format={format}",
                "-frames:v", "12", "-c:v", "libaom-av1", "-cpu-used", "8", "-crf", "30", "-b:v", "0", "-threads", "1",
                "-g", "6", "-f", "ivf", file
            ];
            await GenerateIndependentVideo(ffmpeg, name, arguments);
            using var input = File.OpenRead(file);
            var frames = Av1Ivf.DecodeNativeTimedFrames(input).ToArray();
            if (frames.Length != 12 || frames.Where((frame, i) => frame.Timestamp != i || frame.Picture.IsKeyFrame != (i % 6 == 0) ||
                frame.Picture.BitDepth != depth || frame.Picture.Monochrome != mono || frame.Picture.SubsamplingX != subX ||
                frame.Picture.SubsamplingY != subY || frame.Picture.Y.Length != 128 * 96 * 2).Any())
                throw new InvalidDataException($"Incorrect sample metadata for {name}.");
            byte[] expected = frames.SelectMany(frame => frame.Picture.Pixels).ToArray();
            await Compare(ffmpeg, file, "libdav1d", expected, format);
            await Compare(ffmpeg, file, "libaom-av1", expected, format);
            Console.WriteLine($"{name} SHA256={Convert.ToHexString(SHA256.HashData(expected))}");
        }
    }

    private static async Task CheckLossyNativeVideo(string directory, string ffmpeg, Av1IvfInfo info, int depth,
        bool subX, bool subY, bool mono, string format, byte[] input, int keyInterval = 1, Av1LosslessTileLayout? layout = null)
    {
        string name = (layout.HasValue ? "tiled-" : "") + (keyInterval == 1 ? "intra" : "inter");
        string file = Path.Combine(directory, $"managed-lossy-{name}-{format}.ivf");
        using (var raw = new MemoryStream(input))
        using (var output = File.Create(file))
            if (layout is { } tiles && keyInterval > 1)
                Av1Ivf.EncodeNativeInter(raw, output, info, 84, tiles, keyInterval, depth, mono, subX, subY);
            else if (layout is { } intraTiles) Av1Ivf.EncodeNativeIntra(raw, output, info, 84, intraTiles, depth, mono, subX, subY);
            else if (keyInterval == 1) Av1Ivf.EncodeNativeIntra(raw, output, info, 84, depth, mono, subX, subY);
            else Av1Ivf.EncodeNativeInter(raw, output, info, 84, keyInterval, depth, mono, subX, subY);
        using var encoded = File.OpenRead(file);
        var frames = Av1Ivf.DecodeNativeTimedFrames(encoded).ToArray();
        if (frames.Length != info.PacketCount || frames.Where((frame, i) => frame.Timestamp != i || frame.Picture.IsKeyFrame != (i % keyInterval == 0) ||
            frame.TimeBaseNumerator != info.TimeBaseNumerator || frame.TimeBaseDenominator != info.TimeBaseDenominator ||
            frame.Picture.BitDepth != depth || frame.Picture.Monochrome != mono ||
            frame.Picture.SubsamplingX != subX || frame.Picture.SubsamplingY != subY).Any())
            throw new InvalidDataException("Native lossy encoding changed the IVF timing or format.");
        byte[] expected = frames.SelectMany(frame => frame.Picture.Pixels).ToArray();
        if (expected.AsSpan().SequenceEqual(input))
            throw new InvalidDataException("The lossy native fixture retained every input sample.");
        await Compare(ffmpeg, file, "libdav1d", expected, format);
        await Compare(ffmpeg, file, "libaom-av1", expected, format);
        Console.WriteLine($"Managed native {name} {format} SHA256={Convert.ToHexString(SHA256.HashData(expected))}");
    }

    private static async Task CheckLosslessNativeEncoding(string directory, string ffmpeg)
    {
        const int count = 3;
        foreach (var (format, depth, subX, subY, mono, budget, width, height, tileColumns, tileRows, expectedTiles) in new[]
        {
            ("yuv420p", 8, true, true, false, (int?)1000, 39, 27, 0, 0, 1),
            ("gray10le", 10, true, true, true, null, 39, 27, 0, 0, 1),
            ("yuv422p12le", 12, true, false, false, null, 39, 27, 0, 0, 1),
            ("yuv444p10le", 10, false, false, false, null, 39, 27, 0, 0, 1),
            ("gray", 8, true, true, true, null, 39, 27, 0, 0, 1),
            ("yuv422p", 8, true, false, false, null, 39, 27, 0, 0, 1),
            ("yuv444p", 8, false, false, false, null, 39, 27, 0, 0, 1),
            ("yuv420p10le", 10, true, true, false, null, 39, 27, 0, 0, 1),
            ("yuv422p10le", 10, true, false, false, null, 39, 27, 0, 0, 1),
            ("gray12le", 12, true, true, true, null, 39, 27, 0, 0, 1),
            ("yuv420p12le", 12, true, true, false, null, 39, 27, 0, 0, 1),
            ("yuv444p12le", 12, false, false, false, null, 39, 27, 0, 0, 1),
            ("yuv420p", 8, true, true, false, null, 177, 149, 1, 1, 4),
            ("yuv422p12le", 12, true, false, false, null, 257, 177, 2, 2, 9),
            ("yuv422p12le", 12, true, false, false, null, 319, 177, -1, -1, 6),
        })
        {
            var info = new Av1IvfInfo(width, height, 1001, 30000, count);
            int luma = width * height;
            int chroma = mono ? 0 : (subX ? (width + 1) / 2 : width) * (subY ? (height + 1) / 2 : height);
            int samples = luma + 2 * chroma, sampleBytes = depth > 8 ? 2 : 1;
            byte[] expected = new byte[samples * sampleBytes * count];
            for (int frame = 0; frame < count; frame++)
                for (int i = 0; i < samples; i++)
                {
                    int value = ((i / 19) * 7 + frame * 23 + (i % 19) / 4) & ((1 << depth) - 1);
                    int offset = (frame * samples + i) * sampleBytes;
                    if (sampleBytes == 1) expected[offset] = (byte)value;
                    else WriteUInt16LittleEndian(expected.AsSpan(offset), (ushort)value);
                }
            string name = "managed-lossless-" + format + (expectedTiles > 1 ? $"-{expectedTiles}-tiles" : "");
            string file = Path.Combine(directory, name + ".ivf");
            bool explicitSpacing = tileColumns < 0;
            var layout = explicitSpacing ? new Av1LosslessTileLayout([1, 3, 1], [2, 1]) : new(tileColumns, tileRows);
            using (var raw = new MemoryStream(expected))
            using (var output = File.Create(file))
                Av1Ivf.EncodeLossless(raw, output, info, layout, depth, mono, subX, subY,
                    maximumPacketBytes: budget);

            using var input = File.OpenRead(file);
            if (Av1Ivf.ReadFormat(input) != info) throw new InvalidDataException("Lossless IVF header changed its time base.");
            input.Position = 0;
            var frames = Av1Ivf.DecodeNativeTimedFrames(input).ToArray();
            if (frames.Length != count || frames.Where((frame, i) => frame.Timestamp != i || frame.TimeBaseNumerator != 1001 ||
                frame.TimeBaseDenominator != 30000 || !frame.Picture.IsKeyFrame || frame.Picture.BitDepth != depth ||
                frame.Picture.Monochrome != mono || frame.Picture.SubsamplingX != subX || frame.Picture.SubsamplingY != subY).Any() ||
                !frames.SelectMany(frame => frame.Picture.Pixels).SequenceEqual(expected))
                throw new InvalidDataException($"Managed lossless {format} timing or pixels changed.");
            byte[] packet = File.ReadAllBytes(file);
            ReadOnlySpan<byte> obus = packet.AsSpan(44, ReadInt32LittleEndian(packet.AsSpan(32)));
            _ = Av1Obu.Read(ref obus);
            var sequence = Av1SequenceHeader.Read(Av1Obu.Read(ref obus).Payload);
            Av1IntraHeader.Read(Av1Obu.Read(ref obus).Payload, sequence, out var header);
            if (sequence.OperatingPoints[0].Level != (budget.HasValue ? 0 : 31))
                throw new InvalidDataException("Unexpected lossless operating point level.");
            if (header.Tiles.Count != expectedTiles || header.Tiles.ExplicitSpacing != explicitSpacing)
                throw new InvalidDataException("Unexpected lossless tile count.");
            if (explicitSpacing && (header.Tiles.Bounds(1) != (64, 0, 192, 128) || header.Tiles.Bounds(5) != (256, 128, 63, 49)))
                throw new InvalidDataException("Incorrect non-uniform lossless tile dimensions.");
            await Compare(ffmpeg, file, "libdav1d", expected, format);
            await Compare(ffmpeg, file, "libaom-av1", expected, format);
            Console.WriteLine($"{name} SHA256={Convert.ToHexString(SHA256.HashData(expected))}");
            if (expectedTiles == 1)
            {
                await CheckLossyNativeVideo(directory, ffmpeg, info, depth, subX, subY, mono, format, expected);
                await CheckLossyNativeVideo(directory, ffmpeg, info, depth, subX, subY, mono, format, expected, 3);
            }
            if (explicitSpacing)
                await CheckLossyNativeVideo(directory, ffmpeg, info, depth, subX, subY, mono, format, expected, layout: layout);
            if (expectedTiles is 4 or 6)
            {
                var translated = expected.ToArray();
                for (int plane = 0, offset = 0; plane < 3; plane++)
                {
                    int scaleX = plane == 0 || !subX ? 1 : 2;
                    int scaleY = plane == 0 || !subY ? 1 : 2;
                    int stride = (width + scaleX - 1) / scaleX, rows = (height + scaleY - 1) / scaleY;
                    for (int frame = 1; frame < count; frame++)
                        for (int y = 0; y < rows; y++)
                            for (int x = 0; x < stride; x++)
                            {
                                int source = offset + Math.Max(0, y - 2 * frame / scaleY) * stride + Math.Min(stride - 1, x + 2 * frame / scaleX);
                                int destination = frame * samples + offset + y * stride + x;
                                expected.AsSpan(source * sampleBytes, sampleBytes)
                                    .CopyTo(translated.AsSpan(destination * sampleBytes, sampleBytes));
                            }
                    offset += stride * rows;
                }
                await CheckLossyNativeVideo(directory, ffmpeg, info, depth, subX, subY, mono, format, translated, 3, layout);
            }
        }
    }

    private static byte[] WrapAnnexB(ReadOnlySpan<byte> packet, int expectedGroups, bool repeatFrameUnit = false)
    {
        static byte[] PrefixLength(ReadOnlySpan<byte> payload)
        {
            var unit = new List<byte>();
            int length = payload.Length;
            while (length >= 128)
            {
                unit.Add((byte)(128 | (length & 127)));
                length >>= 7;
            }
            unit.Add((byte)length);
            return [.. unit, .. payload];
        }

        var units = new List<byte>();
        int groupCount = 0;
        while (!packet.IsEmpty)
        {
            var obu = Av1Obu.Read(ref packet);
            if (obu.Type == Av1ObuType.TileGroup) groupCount++;
            units.AddRange(PrefixLength([(byte)((int)obu.Type << 3), .. obu.Payload]));
        }
        if (groupCount != (expectedGroups == 1 ? 0 : expectedGroups))
            throw new InvalidDataException("Independent keyframe has an unexpected number of tile groups.");
        byte[] frame = PrefixLength(units.ToArray());
        return PrefixLength(repeatFrameUnit ? [.. frame, .. frame] : frame);
    }

    private static async Task Compare(string ffmpeg, string file, string decoder, byte[] expected, string format = "yuv420p", bool skipFilmGrain = false)
    {
        var start = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        string[] inputOptions = skipFilmGrain ? ["-filmgrain", "0"] : [];
        foreach (string arg in (string[])["-nostdin", "-v", "error", .. inputOptions, "-c:v", decoder, "-i", file,
            "-pix_fmt", format, "-f", "rawvideo", "pipe:1"])
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("FFmpeg failed to start.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var errors = process.StandardError.ReadToEndAsync(timeout.Token);
        using var output = new MemoryStream();
        try
        {
            await process.StandardOutput.BaseStream.CopyToAsync(output, timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException) { process.Kill(true); throw; }
        string message = await errors;
        if (process.ExitCode != 0 || message.Length != 0 || !expected.AsSpan().SequenceEqual(output.ToArray()))
            throw new InvalidDataException($"{decoder} disagreed with the managed video decoder. {message}");
    }
}
