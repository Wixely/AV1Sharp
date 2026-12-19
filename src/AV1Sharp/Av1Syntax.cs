namespace AV1Sharp;

internal static class Av1Syntax
{
    internal const int MaximumPacket = 32 * 1024 * 1024;
    internal const int ReferenceSlots = 8;

    internal readonly record struct FrameHeader(int Q, VideoMotion[] Motions, int PreviousSlot, int AlternateSlot, int RefreshSlot,
        byte OrderHint, bool CompoundSkip, bool Bilinear, bool SingleLocal, bool ExpandedTransforms, int DeblockingStrength,
        int CdefStrength, int[]? CdefPresets, bool AllowTransformSplit, bool LocalWarp, int ChromaDelta, bool SwitchableFilter,
        WarpedPrediction GlobalWarp, bool HighPrecision, (int U, int V) ChromaDeblocking, int ChromaCdef,
        bool LoadEntropy, bool SaveEntropy, int? DeltaQuantizerShift);

    internal static bool ValidSize(int width, int height) => ValidDecodedSize(width, height) && (width | height) % 8 == 0;

    internal static bool ValidDecodedSize(int width, int height) =>
        width is >= 1 and <= 1920 && height is >= 1 and <= 1080;

    internal static bool ValidNativeSize(int width, int height) =>
        width is >= 1 and <= Av1VideoDecodeLimits.MaximumSupportedWidth &&
        height is >= 1 and <= Av1VideoDecodeLimits.MaximumSupportedHeight &&
        (long)width * height <= Av1VideoDecodeLimits.MaximumSupportedPixels;

    internal static byte[] Sequence(int width, int height, bool orderHints = false, bool enableCdef = false, bool enableWarp = false,
        bool enableJointCompound = false, bool enableMaskedCompound = false, bool enableRestoration = false,
        bool enableSuperResolution = false)
    {
        var bits = new BitWriter();
        bits.Write(0, 24); // Main profile, one operating point, timing supplied by the container.
        bits.Write(9, 5);
        bits.Write(0, 1);
        bits.Write(0xaa, 8);
        bits.Write((uint)width - 1, 11);
        bits.Write((uint)height - 1, 11);
        bits.Write((enableWarp ? 2u : 0u) | (enableMaskedCompound ? 4u : 0u), 8);
        bits.Write(orderHints ? 1u : 0u, 1);
        if (orderHints) bits.Write(enableJointCompound ? 2u : 0u, 2);
        bits.Write(0, 2);
        if (orderHints) bits.Write(7, 3);
        bits.Write((enableSuperResolution ? 16u : 0u) | (enableCdef ? 8u : 0u) | (enableRestoration ? 4u : 0u), 5);
        bits.Write(1, 1);
        bits.Write(0x010101, 24); // BT.709, limited range, 4:2:0.
        bits.Write(0, 5);
        return bits.Finish(true);
    }

    internal static void WriteQuantizerSegments(BitWriter bits, int quantizer, int strength)
    {
        bits.Write(strength > 0 ? 1u : 0u, 1);
        if (strength == 0) return;
        for (int segment = 0; segment < 8; segment++)
        {
            bits.Write(1, 1);
            int delta = Math.Clamp(quantizer + (segment - 3) * strength, 1, 255) - quantizer;
            bits.Write((uint)(delta & 511), 9);
            bits.Write(0, 7);
        }
    }

    internal static byte[] Header(int width, int height, int q, bool key, VideoMotion[] motions, int previousSlot, int refreshSlot,
        bool hidden = false, ReadOnlySpan<byte> referenceHints = default, byte orderHint = 0, bool compoundSkip = false,
        bool forceBilinear = false, bool singleLocal = false, bool regularFilter = false, bool expandedTransforms = false,
        int deblockingStrength = 0, int cdefStrength = -1, bool allowTransformSplit = false, bool localWarp = false,
        int chromaDelta = 0, bool switchableFilter = false, int alternateSlot = -1, int[]? cdefPresets = null,
        WarpedPrediction globalWarp = default, bool highPrecision = false, bool intraOnly = false,
        int chromaDeblocking = 0, int chromaCdef = 0, VideoFrameEntropy? previousEntropy = null, bool saveEntropy = false,
        int intraAdaptiveQuantization = 0, int? deltaQuantizerShift = null, (int Last, int Golden)? shortReferences = null,
        bool monochrome = false, Av1TileLayout? tiles = null, int columnLog2 = 0, int rowLog2 = 0, int tileSizeBytes = 0,
        (int Width, int Height)? sequenceSize = null, bool enableWienerRestoration = false, int superResolutionDenominator = 8,
        bool signalNoRestoration = false)
    {
        var bits = new BitWriter();
        bool intra = key || intraOnly;
        bool errorResilient = !localWarp && previousEntropy is null;
        if (shortReferences.HasValue && (intra || referenceHints.IsEmpty))
            throw new ArgumentException("Short references require order hints on an inter picture.", nameof(shortReferences));
        if (sequenceSize.HasValue && (intra || !errorResilient))
            throw new ArgumentException("The explicit sequence size is used on error-resilient inter pictures.", nameof(sequenceSize));
        if (superResolutionDenominator is < 8 or > 16)
            throw new ArgumentOutOfRangeException(nameof(superResolutionDenominator));
        bits.Write(key ? 1u : intraOnly ? 5u : hidden ? 2u : 3u, 4);
        if (hidden) bits.Write(1, 1); // The stored inter picture can be displayed later.
        if (!key) bits.Write(errorResilient ? 1u : 0u, 1);
        bool overrideSize = sequenceSize is { } dimensions && (width != dimensions.Width || height != dimensions.Height);
        bits.Write(overrideSize ? 1u : 0u, 2);
        if (!referenceHints.IsEmpty) bits.Write(orderHint, 8);
        if (!intra && !errorResilient) bits.Write(previousEntropy is null ? 7u : 0u, 3);
        if (!key)
        {
            bits.Write(refreshSlot < 0 ? 0u : 1u << refreshSlot, 8);
            if (!referenceHints.IsEmpty)
            {
                if (errorResilient)
                    foreach (byte hint in referenceHints) bits.Write(hint, 8);
                if (!intra) bits.Write(shortReferences.HasValue ? 1u : 0u, 1);
                if (shortReferences is { } pair)
                {
                    bits.Write((uint)pair.Last, 3);
                    bits.Write((uint)pair.Golden, 3);
                }
            }
            int secondary = alternateSlot < 0 ? 1 - previousSlot : alternateSlot;
            if (!shortReferences.HasValue)
                foreach (var motion in motions)
                    bits.Write((uint)(motion.Older ? secondary : previousSlot), 3);
        }
        if (overrideSize)
        {
            bits.Write((uint)(width - 1), AvifEncoder.FrameDimensionBits(sequenceSize!.Value.Width));
            bits.Write((uint)(height - 1), AvifEncoder.FrameDimensionBits(sequenceSize.Value.Height));
        }
        if (superResolutionDenominator != 8)
        {
            bits.Write(1, 1);
            bits.Write((uint)(superResolutionDenominator - 9), 3);
        }
        bits.Write(0, 1);
        // Preserve the original filter and header for whole-pixel luma and chroma.
        if (!intra)
        {
            bits.Write(highPrecision ? 1u : 0u, 1);
            bits.Write(switchableFilter ? 1u : 0u, 1);
            if (!switchableFilter)
            {
                bool bilinear = !regularFilter && (forceBilinear || motions.Any(m => m.NeedsInterpolation));
                bits.Write(bilinear ? 3u : 0u, 2);
            }
            bits.Write(localWarp ? 1u : 0u, 1);
        }
        bits.Write(saveEntropy ? 0u : 1u, 1);
        if (tiles is { ExplicitSpacing: true }) tiles.WriteExplicit(bits, tileSizeBytes);
        else Av1TileLayout.WriteUniform(bits, width, height, columnLog2, rowLog2, tileSizeBytes);
        bits.Write((uint)q, 8);
        bits.Write(0, 1); // No luma DC delta.
        for (int component = 0; !monochrome && component < 2; component++)
        {
            bits.Write(chromaDelta == 0 ? 0u : 1u, 1);
            if (chromaDelta != 0) bits.Write((uint)(chromaDelta & 127), 7);
        }
        bits.Write(0, 1); // No quantization matrix.
        if (intra) WriteQuantizerSegments(bits, q, intraAdaptiveQuantization);
        else
        {
            bits.Write(1, 1);
            if (previousEntropy is not null) bits.Write(5, 3); // Update the segment map and features.
            for (int i = 0; i < 7; i++) bits.Write(SegmentFeatures(i), 11);
            if (compoundSkip || singleLocal) bits.Write(1u << 16, 17); // A zero ALT_Q keeps segment 7 active.
            else bits.Write(SegmentFeatures(7), 11);
        }
        bits.Write(deltaQuantizerShift.HasValue ? 1u : 0u, 1);
        if (deltaQuantizerShift is { } resolution)
        {
            bits.Write((uint)resolution, 2);
            bits.Write(0, 1); // No per-superblock loop filter deltas.
        }
        bits.Write((uint)deblockingStrength, 6);
        bits.Write((uint)deblockingStrength, 6);
        if (deblockingStrength != 0 && !monochrome)
        {
            bits.Write((uint)chromaDeblocking, 6);
            bits.Write((uint)chromaDeblocking, 6);
        }
        bits.Write(0, 4); // No sharpness or filter deltas.
        if (cdefStrength >= 0 || cdefPresets is not null)
        {
            bits.Write(0, 2); // Damping three.
            if (cdefPresets is null)
            {
                bits.Write(0, 2);
                WriteCdefStrength(cdefStrength);
            }
            else
            {
                bits.Write((uint)System.Numerics.BitOperations.Log2((uint)cdefPresets.Length), 2);
                foreach (int strength in cdefPresets) WriteCdefStrength(strength);
            }
        }
        if (enableWienerRestoration)
        {
            bits.Write(intra ? 0u : 2u, 2);
            if (!monochrome) bits.Write(intra ? 0u : 10u, 4);
            if (!intra)
            {
                bits.Write(0, 1); // The luma restoration unit is the size of one superblock.
                if (!monochrome) bits.Write(1, 1);
            }
        }
        else if (signalNoRestoration) bits.Write(0, monochrome ? 2 : 6);
        bits.Write(!intra && allowTransformSplit ? 1u : 0u, 1);
        if (!intra) bits.Write(compoundSkip ? 3u : 0u, compoundSkip ? 2 : 1);
        if (localWarp) bits.Write(1, 1);
        bits.Write(intra || !expandedTransforms ? 1u : 0u, 1);
        for (int i = 0; i < motions.Length; i++)
        {
            int dx = highPrecision ? motions[i].EighthX : motions[i].X;
            int dy = highPrecision ? motions[i].EighthY : motions[i].Y;
            var previous = previousEntropy?.GlobalParameters(i) ?? new Av1GlobalMotion(0, 0, 0, 65536, 0, 0, 65536);
            if (i == VideoGlobalMotion.Segment && globalWarp.Valid)
            {
                bits.Write(4, 3); // Affine global motion.
                WriteMotionParameter(bits, (globalWarp.A - 65536) >> 1, 4096, (previous.A - 65536) >> 1);
                WriteMotionParameter(bits, globalWarp.B >> 1, 4096, previous.B >> 1);
                WriteMotionParameter(bits, globalWarp.C >> 1, 4096, previous.C >> 1);
                WriteMotionParameter(bits, (globalWarp.D - 65536) >> 1, 4096, (previous.D - 65536) >> 1);
                WriteMotionParameter(bits, globalWarp.XOffset >> 10, 4096, previous.First >> 10);
                WriteMotionParameter(bits, globalWarp.YOffset >> 10, 4096, previous.Second >> 10);
            }
            else if (dx == 0 && dy == 0) bits.Write(0, 1);
            else
            {
                bits.Write(5, 3); // Translation.
                // AV1 translation-only global MVs store the row component first.
                int shift = highPrecision ? 13 : 14;
                WriteMotionParameter(bits, dy, highPrecision ? 512 : 256, previous.First >> shift);
                WriteMotionParameter(bits, dx, highPrecision ? 512 : 256, previous.Second >> shift);
            }
        }
        return bits.Finish(false);

        void WriteCdefStrength(int strength)
        {
            bits.Write((uint)strength, 4);
            bits.Write(strength == 0 ? 0u : 1u, 2);
            bits.Write((uint)chromaCdef, 4);
            bits.Write(chromaCdef == 0 ? 0u : 1u, 2);
        }
    }

    // Enable REF_FRAME and GLOBALMV. The eighth segment keeps the segment alphabet at eight.
    private static uint SegmentFeatures(int i) => (uint)(33 + (1 + i % 7) * 4);

    private static void WriteMotionParameter(BitWriter bits, int parameter, int maximum, int prior = 0)
    {
        int symbols = 2 * maximum + 1;
        int center = maximum + prior, position = maximum + parameter;
        if (2 * center > symbols)
        {
            center = symbols - 1 - center;
            position = symbols - 1 - position;
        }
        int value = position > 2 * center ? position : position >= center ? 2 * (position - center) : 2 * (center - position) - 1;
        int width = 3, start = 0;
        while (symbols > start + 3 * (1 << width))
        {
            bool more = value >= start + (1 << width);
            bits.Write(more ? 1u : 0u, 1);
            if (!more)
            {
                bits.Write((uint)(value - start), width);
                return;
            }
            start += 1 << width;
            if (start > 8) width++;
        }
        int remaining = symbols - start;
        int n = System.Numerics.BitOperations.Log2((uint)remaining);
        int shortValues = (2 << n) - remaining;
        int offset = value - start;
        if (offset < shortValues) bits.Write((uint)offset, n);
        else bits.Write((uint)(offset + shortValues), n + 1);
    }

    private static int ReadMotionParameter(ref AvifDecoder.Bits bits, int maximum, int prior = 0)
    {
        int symbols = 2 * maximum + 1;
        int width = 3, start = 0;
        while (symbols > start + 3 * (1 << width))
        {
            if (!bits.Flag()) return RecenterMotion(start + bits.Take(width), maximum, prior);
            start += 1 << width;
            if (start > 8) width++;
        }
        int remaining = symbols - start;
        int n = System.Numerics.BitOperations.Log2((uint)remaining);
        int shortValues = (2 << n) - remaining;
        int offset = bits.Take(n);
        if (offset >= shortValues) offset = 2 * offset - shortValues + bits.Take(1);
        return RecenterMotion(start + offset, maximum, prior);
    }

    private static int RecenterMotion(int value, int maximum, int prior)
    {
        int center = maximum + prior;
        bool mirror = center > maximum;
        if (mirror) center = 2 * maximum - center;
        int position = value > 2 * center ? value : center + ((value & 1) == 0 ? value / 2 : -(value + 1) / 2);
        return (mirror ? 2 * maximum - position : position) - maximum;
    }

    internal static ReadOnlySpan<byte> Parse(ReadOnlySpan<byte> frame, int width, int height, bool key,
        out FrameHeader header, scoped ReadOnlySpan<byte> referenceHints = default,
        bool hidden = false, bool hasHiddenReference = false, bool enableCdef = false, bool enableWarp = false,
        bool allowExtendedSlots = false, VideoFrameEntropy? previousEntropy = null)
    {
        var bits = new AvifDecoder.Bits(frame);
        bool intraOnly = !key && !hidden && !frame.IsEmpty && (frame[0] >> 4) == 5;
        bool intra = key || intraOnly;
        AvifDecoder.Require(!intraOnly || referenceHints.IsEmpty);
        bits.Expect(4, key ? 1 : intraOnly ? 5 : hidden ? 2 : 3);
        if (hidden) bits.Expect(1, 1);
        bool localWarp = !key && !bits.Flag();
        AvifDecoder.Require(!localWarp || (!intra && enableWarp && referenceHints.IsEmpty));
        bits.Expect(2);
        byte orderHint = referenceHints.IsEmpty ? (byte)0 : (byte)bits.Take(8);
        int primary = localWarp ? bits.Take(3) : 7;
        bool loadEntropy = primary == 0;
        AvifDecoder.Require(primary == 7 || loadEntropy && previousEntropy is not null && !hidden);
        bool compoundSkip = false, singleLocal = false;
        int previousSlot = 0, refreshSlot = 0, alternateSlot = -1;
        int slotLimit = hidden || hasHiddenReference || allowExtendedSlots ? ReferenceSlots : 2;
        int indices = 0;
        if (!key)
        {
            int refresh = bits.Take(8);
            AvifDecoder.Require((refresh == 0 && !hidden && hasHiddenReference) ||
                (System.Numerics.BitOperations.IsPow2((uint)refresh) && refresh < (1 << slotLimit)));
            refreshSlot = refresh == 0 ? -1 : System.Numerics.BitOperations.TrailingZeroCount((uint)refresh);
            if (!referenceHints.IsEmpty)
            {
                foreach (byte hint in referenceHints) bits.Expect(8, hint);
                bits.Expect(1);
            }
            if (!intra)
            {
                indices = bits.Take(21);
                previousSlot = indices >> 18;
                AvifDecoder.Require(previousSlot < slotLimit);
            }
            else AvifDecoder.Require(refreshSlot >= 0);
        }
        bits.Expect(1);
        bool switchableFilter = false, bilinear = false, highPrecision = false;
        if (!intra)
        {
            highPrecision = bits.Flag();
            switchableFilter = bits.Flag();
            int filter = switchableFilter ? 0 : bits.Take(2);
            AvifDecoder.Require(filter is 0 or 3);
            bilinear = filter == 3;
            bits.Expect(1, localWarp ? 1 : 0);
        }
        bool saveEntropy = !bits.Flag();
        bits.Expect(1, 1);
        AvifDecoder.Require(!saveEntropy || localWarp && !hidden && refreshSlot >= 0);
        if (width > 64) bits.Expect(1);
        if (height > 64) bits.Expect(1);
        int q = bits.Take(8);
        AvifDecoder.Require(q != 0);
        bits.Expect(1);
        int chromaDelta = QuantizerDelta(ref bits);
        AvifDecoder.Require(chromaDelta == QuantizerDelta(ref bits) && Math.Abs(chromaDelta) <= 63);
        bits.Expect(2, intra ? 0 : 1);
        if (!intra)
        {
            if (loadEntropy) bits.Expect(3, 5);
            for (int i = 0; i < 7; i++) bits.Expect(11, (int)SegmentFeatures(i));
            int lastSegment = bits.Take(6);
            if (lastSegment == 32)
            {
                compoundSkip = !referenceHints.IsEmpty;
                singleLocal = !compoundSkip;
                AvifDecoder.Require(!compoundSkip || (!hidden && hasHiddenReference));
                bits.Expect(11);
            }
            else
            {
                AvifDecoder.Require(lastSegment == SegmentFeatures(7) >> 5);
                bits.Expect(5, (int)SegmentFeatures(7) & 31);
            }
        }
        int? deltaQuantizerShift = null;
        if (bits.Flag())
        {
            AvifDecoder.Require(!intra && !compoundSkip);
            deltaQuantizerShift = bits.Take(2);
            bits.Expect(1);
        }
        int deblockingStrength = bits.Take(6);
        bits.Expect(6, deblockingStrength);
        (int U, int V) chromaDeblocking = deblockingStrength != 0 ? (bits.Take(6), bits.Take(6)) : default;
        AvifDecoder.Require(!intra || chromaDeblocking == default);
        bits.Expect(4);
        int cdefStrength = 0, chromaCdef = 0;
        int[]? cdefPresets = null;
        if (enableCdef)
        {
            bits.Expect(2);
            int presetBits = bits.Take(2);
            if (presetBits == 0) cdefStrength = ReadCdefStrength(ref bits, out chromaCdef);
            else
            {
                AvifDecoder.Require(!intra && referenceHints.IsEmpty);
                cdefPresets = new int[1 << presetBits];
                for (int i = 0; i < cdefPresets.Length; i++)
                {
                    cdefPresets[i] = ReadCdefStrength(ref bits, out int presetChroma);
                    if (i == 0) chromaCdef = presetChroma;
                    else AvifDecoder.Require(chromaCdef == presetChroma);
                }
            }
        }
        AvifDecoder.Require(!intra || chromaCdef == 0);
        bool allowTransformSplit = bits.Flag();
        AvifDecoder.Require(!highPrecision || singleLocal);
        AvifDecoder.Require(!switchableFilter || singleLocal);
        AvifDecoder.Require(!allowTransformSplit || (!intra && referenceHints.IsEmpty));
        if (!intra) bits.Expect(compoundSkip ? 2 : 1, compoundSkip ? 3 : 0);
        if (localWarp)
        {
            AvifDecoder.Require(singleLocal);
            bits.Expect(1, 1);
        }
        bool expandedTransforms = !bits.Flag();
        AvifDecoder.Require(!expandedTransforms || (!intra && referenceHints.IsEmpty));
        VideoMotion[] motions = intra ? [] : new VideoMotion[7];
        WarpedPrediction globalWarp = default;
        for (int i = 0; i < motions.Length; i++)
        {
            int slot = (indices >> (18 - i * 3)) & 7;
            AvifDecoder.Require(slot < slotLimit);
            bool older = slot != previousSlot;
            if (older)
            {
                if (alternateSlot < 0) alternateSlot = slot;
                else AvifDecoder.Require(slot == alternateSlot);
            }
            if (!bits.Flag())
            {
                motions[i] = new(0, 0, older);
                continue;
            }
            int globalType = bits.Take(2);
            var previous = loadEntropy ? previousEntropy!.GlobalParameters(i) : new Av1GlobalMotion(0, 0, 0, 65536, 0, 0, 65536);
            if (globalType == 0)
            {
                AvifDecoder.Require(i == VideoGlobalMotion.Segment && referenceHints.IsEmpty);
                int a = 65536 + 2 * ReadMotionParameter(ref bits, 4096, (previous.A - 65536) >> 1);
                int b = 2 * ReadMotionParameter(ref bits, 4096, previous.B >> 1);
                int c = 2 * ReadMotionParameter(ref bits, 4096, previous.C >> 1);
                int d = 65536 + 2 * ReadMotionParameter(ref bits, 4096, (previous.D - 65536) >> 1);
                int tx = 1024 * ReadMotionParameter(ref bits, 4096, previous.First >> 10);
                int ty = 1024 * ReadMotionParameter(ref bits, 4096, previous.Second >> 10);
                globalWarp = WarpedPrediction.Create(tx, ty, a, b, c, d);
                AvifDecoder.Require(globalWarp.Valid);
                motions[i] = VideoGlobalMotion.Placeholder with { Older = older };
                continue;
            }
            AvifDecoder.Require(globalType == 1);
            int shift = highPrecision ? 13 : 14;
            int row = ReadMotionParameter(ref bits, highPrecision ? 512 : 256, previous.First >> shift);
            int column = ReadMotionParameter(ref bits, highPrecision ? 512 : 256, previous.Second >> shift);
            motions[i] = highPrecision ? VideoMotion.FromEighths(column, row, older) : new(column, row, older);
        }
        if (compoundSkip)
        {
            AvifDecoder.Require(motions[0] == default);
            VideoMotion future = motions.FirstOrDefault(motion => motion.Older);
            AvifDecoder.Require(future == new VideoMotion(0, 0, true));
            AvifDecoder.Require(HasOppositeOrderHints(referenceHints, orderHint, previousSlot, alternateSlot));
        }
        header = new(q, motions, previousSlot, alternateSlot, refreshSlot, orderHint, compoundSkip, bilinear, singleLocal,
            expandedTransforms, deblockingStrength, cdefStrength, cdefPresets, allowTransformSplit, localWarp, chromaDelta,
            switchableFilter, globalWarp, highPrecision, chromaDeblocking, chromaCdef, loadEntropy, saveEntropy, deltaQuantizerShift);
        return bits.Tile();
    }

    private static int QuantizerDelta(ref AvifDecoder.Bits bits) =>
        bits.Flag() ? (sbyte)(bits.Take(7) << 1) >> 1 : 0;

    private static int ReadCdefStrength(ref AvifDecoder.Bits bits, out int chroma)
    {
        int strength = bits.Take(4);
        bits.Expect(2, strength == 0 ? 0 : 1);
        chroma = bits.Take(4);
        bits.Expect(2, chroma == 0 ? 0 : 1);
        return strength;
    }

    internal static bool HasOppositeOrderHints(ReadOnlySpan<byte> referenceHints, byte orderHint, int previousSlot, int alternateSlot) =>
        !referenceHints.IsEmpty && alternateSlot >= 0 && (sbyte)(referenceHints[previousSlot] - orderHint) < 0 &&
        (sbyte)(referenceHints[alternateSlot] - orderHint) > 0;

    internal static byte[] ShowExisting(int slot) => AvifEncoder.Obu(3, [(byte)(0x88 | slot << 4)]);

    internal static int ParseShowExisting(ReadOnlySpan<byte> header)
    {
        AvifDecoder.Require(header.Length == 1 && (header[0] & 0x8F) == 0x88);
        int slot = (header[0] >> 4) & 7;
        AvifDecoder.Require(slot < ReferenceSlots);
        return slot;
    }
}
