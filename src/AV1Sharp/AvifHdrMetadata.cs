using static AV1Sharp.AvifContainer;
using static System.Buffers.Binary.BinaryPrimitives;

namespace AV1Sharp;

internal static class AvifHdrMetadata
{
    internal static AvifContentLightLevel ReadLightLevel(ReadOnlySpan<byte> box)
    {
        AvifDecoder.Require(box.Length == 4);
        return new(ReadUInt16BigEndian(box), ReadUInt16BigEndian(box[2..]));
    }

    internal static AvifMasteringDisplay ReadMasteringDisplay(ReadOnlySpan<byte> box)
    {
        AvifDecoder.Require(box.Length == 24);
        return new(ReadPoint(box), ReadPoint(box[4..]), ReadPoint(box[8..]), ReadPoint(box[12..]),
            ReadUInt32BigEndian(box[16..]), ReadUInt32BigEndian(box[20..]));
    }

    private static AvifChromaticity ReadPoint(ReadOnlySpan<byte> box) => new(ReadUInt16BigEndian(box), ReadUInt16BigEndian(box[2..]));

    internal static byte[] LightLevel(AvifContentLightLevel level) =>
        Box("clli", U16(level.MaximumContentLightLevel), U16(level.MaximumFrameAverageLightLevel));

    internal static byte[] MasteringDisplay(AvifMasteringDisplay display) =>
        Box("mdcv", U16(display.Green.X), U16(display.Green.Y), U16(display.Blue.X), U16(display.Blue.Y),
            U16(display.Red.X), U16(display.Red.Y), U16(display.WhitePoint.X), U16(display.WhitePoint.Y),
            U32(display.MaximumLuminance), U32(display.MinimumLuminance));
}
