namespace AV1Sharp;

internal readonly record struct AvifTransferFunction(int Transfer)
{
    internal AvifLinearRgbScale Scale => Transfer == 16 ? AvifLinearRgbScale.CandelasPerSquareMetre : AvifLinearRgbScale.Relative;

    internal static AvifTransferFunction Create(int transfer) => transfer switch
    {
        1 or 6 or 8 or 13 or 14 or 15 or 16 or 18 => new(transfer),
        _ => throw new InvalidDataException("Unsupported AVIF transfer function for linear RGB output.")
    };

    internal float Linear(double encoded)
    {
        double value = Math.Clamp(encoded, 0, 1);
        return (float)(Transfer switch
        {
            8 => value,
            13 => value <= .04045 ? value / 12.92 : Math.Pow((value + .055) / 1.055, 2.4),
            15 => Rec709(value, 1.0993, .0181),
            16 => PerceptualQuantizer(value),
            18 => HybridLogGamma(value),
            _ => Rec709(value, 1.099, .018)
        });
    }

    internal double Encoded(double linear)
    {
        double value = Math.Clamp(linear, 0, Transfer == 16 ? 10000 : 1);
        return Transfer switch
        {
            8 => value,
            13 => value <= .0031308 ? 12.92 * value : 1.055 * Math.Pow(value, 1 / 2.4) - .055,
            15 => EncodeRec709(value, 1.0993, .0181),
            16 => EncodePerceptualQuantizer(value),
            18 => value <= 1d / 12 ? Math.Sqrt(3 * value) :
                .17883277 * Math.Log(12 * value - (1 - 4 * .17883277)) + .559910729529562,
            _ => EncodeRec709(value, 1.099, .018)
        };
    }

    private static double EncodeRec709(double value, double alpha, double beta) =>
        value < beta ? 4.5 * value : alpha * Math.Pow(value, .45) - (alpha - 1);

    private static double EncodePerceptualQuantizer(double value)
    {
        const double m1 = 2610d / 16384, m2 = 2523d / 32, c1 = 3424d / 4096, c2 = 2413d / 128, c3 = 2392d / 128;
        double power = Math.Pow(value / 10000, m1);
        return Math.Pow((c1 + c2 * power) / (1 + c3 * power), m2);
    }

    private static double Rec709(double value, double alpha, double beta) =>
        value < 4.5 * beta ? value / 4.5 : Math.Pow((value + alpha - 1) / alpha, 1 / .45);

    private static double PerceptualQuantizer(double value)
    {
        const double m1 = 2610d / 16384, m2 = 2523d / 32, c1 = 3424d / 4096, c2 = 2413d / 128, c3 = 2392d / 128;
        double root = Math.Pow(value, 1 / m2);
        return 10000 * Math.Pow(Math.Max(0, root - c1) / (c2 - c3 * root), 1 / m1);
    }

    private static double HybridLogGamma(double value)
    {
        const double a = .17883277, b = 1 - 4 * a, c = .559910729529562;
        return value <= .5 ? value * value / 3 : (Math.Exp((value - c) / a) + b) / 12;
    }
}
