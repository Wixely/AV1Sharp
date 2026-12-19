namespace AV1Sharp;

public readonly record struct AvifCrop(int X, int Y, int Width, int Height);

public readonly record struct AvifPixelAspectRatio(uint HorizontalSpacing, uint VerticalSpacing)
{
    internal static bool Match(AvifImageMetadata? first, AvifImageMetadata? second)
    {
        var a = first?.PixelAspectRatio ?? new(1, 1);
        var b = second?.PixelAspectRatio ?? new(1, 1);
        return (ulong)a.HorizontalSpacing * b.VerticalSpacing == (ulong)b.HorizontalSpacing * a.VerticalSpacing;
    }

    internal static AvifPixelAspectRatio Read(ReadOnlySpan<byte> payload)
    {
        AvifDecoder.Require(payload.Length == 8);
        uint horizontal = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(payload);
        uint vertical = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(payload[4..]);
        AvifDecoder.Require(horizontal != 0 && vertical != 0);
        return new(horizontal, vertical);
    }
}

public readonly record struct AvifContentLightLevel(ushort MaximumContentLightLevel, ushort MaximumFrameAverageLightLevel);

public readonly record struct AvifChromaticity(ushort X, ushort Y);

public readonly record struct AvifMasteringDisplay(AvifChromaticity Green, AvifChromaticity Blue, AvifChromaticity Red,
    AvifChromaticity WhitePoint, uint MaximumLuminance, uint MinimumLuminance);

public enum AvifMirrorAxis
{
    TopToBottom,
    LeftToRight
}

public sealed record AvifImageMetadata
{
    public AvifPixelAspectRatio? PixelAspectRatio { get; init; }
    public AvifCrop? CleanAperture { get; init; }
    public int CounterClockwiseQuarterTurns { get; init; }
    public AvifMirrorAxis? MirrorAxis { get; init; }
    public byte[]? IccProfile { get; init; }
    public bool RestrictedIccProfile { get; init; }
    public byte[]? ExifTiff { get; init; }
    public byte[]? Xmp { get; init; }
    public AvifContentLightLevel? ContentLightLevel { get; init; }
    public AvifMasteringDisplay? MasteringDisplay { get; init; }
}
