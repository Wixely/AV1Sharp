using System.Numerics;
using System.Runtime.CompilerServices;

namespace AV1Sharp;

internal sealed class AdaptiveCdf(int[] initial)
{
    public int[] Values { get; } = (int[])initial.Clone();
    private int count;

    public void Reset(ReadOnlySpan<int> values, AdaptiveCdf? current)
    {
        values.CopyTo(Values);
        count = current?.count ?? 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ObserveFour(int symbol)
    {
        int shift = 5 + (count >> 4);
        // Bias falling probabilities so signed shifts round toward zero.
        int low = (1 << shift) - 1;
        Values[0] += ((symbol > 0 ? low : 32768) - Values[0]) >> shift;
        Values[1] += ((symbol > 1 ? low : 32768) - Values[1]) >> shift;
        Values[2] += ((symbol > 2 ? low : 32768) - Values[2]) >> shift;
        count = Math.Min(32, count + 1);
    }

    public void Observe(int symbol)
    {
        int rate = 3 + (count > 15 ? 1 : 0) + (count > 31 ? 1 : 0) + Math.Min(BitOperations.Log2((uint)Values.Length), 2);
        for (int i = 0; i < Values.Length - 1; i++)
        {
            int target = i < symbol ? 0 : 32768;
            if (Values[i] > target) Values[i] -= (Values[i] - target) >> rate;
            else Values[i] += (target - Values[i]) >> rate;
        }
        count = Math.Min(32, count + 1);
    }
}
