namespace AV1Sharp;

public readonly record struct AvifOverlayBackground(ushort Red, ushort Green, ushort Blue, ushort Alpha)
{
    public static AvifOverlayBackground Transparent => new(0, 0, 0, 0);
}

public sealed record AvifOverlayLayer(DecodedAvifPlanes Image, int X, int Y);

internal sealed record AvifOverlayLayout(int Width, int Height, AvifOverlayBackground Background, (int X, int Y)[] Offsets,
    AvifImageMetadata? Metadata);
