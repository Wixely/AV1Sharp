namespace AV1Sharp;

internal sealed class VideoFrameEntropy(int quantizer, VideoFrameEntropy? previous)
{
    internal Av1FrameCdfs Cdfs { get; } = new(CoefficientWriter.QuantizerContext(quantizer), previous?.Cdfs);
    internal VideoMotion[] Motions { get; set; } = [];
    internal WarpedPrediction GlobalWarp { get; set; }

    internal Av1GlobalMotion GlobalParameters(int reference)
    {
        if (reference == VideoGlobalMotion.Segment && GlobalWarp.Valid)
            return new(3, GlobalWarp.XOffset, GlobalWarp.YOffset, GlobalWarp.A, GlobalWarp.B, GlobalWarp.C, GlobalWarp.D);
        var motion = Motions[reference];
        return new(1, motion.EighthY << 13, motion.EighthX << 13, 65536, 0, 0, 65536);
    }
}
