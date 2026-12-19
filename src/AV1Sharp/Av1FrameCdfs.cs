namespace AV1Sharp;

internal sealed class Av1FrameCdfs(int coefficientContext, Av1FrameCdfs? primary = null)
{
    private readonly Dictionary<string, int[][]> groups = primary is null ? [] : new(primary.groups);
    internal readonly Dictionary<(int[] Table, int Offset), int[]> Coefficients =
        primary is null ? [] : new(primary.Coefficients);
    internal int CoefficientContext { get; } = primary?.CoefficientContext ?? coefficientContext;

    internal void Transfer(string name, bool save, params AdaptiveCdf[] distributions)
    {
        if (save)
        {
            groups[name] = distributions.Select(cdf => cdf.Values.ToArray()).ToArray();
            return;
        }
        if (!groups.TryGetValue(name, out var saved)) return;
        AvifDecoder.Require(saved.Length == distributions.Length);
        for (int i = 0; i < distributions.Length; i++) distributions[i].Reset(saved[i], null);
    }

    internal void Transfer(string name, bool save, AdaptiveCdf[][] distributions)
    {
        for (int i = 0; i < distributions.Length; i++)
            Transfer(name + i.ToString(System.Globalization.CultureInfo.InvariantCulture), save, distributions[i]);
    }
}
