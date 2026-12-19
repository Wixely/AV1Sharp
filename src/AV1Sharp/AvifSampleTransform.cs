using System.Numerics;
using static AV1Sharp.AvifDecoder;

namespace AV1Sharp;

internal sealed class AvifSampleTransform
{
    private readonly record struct Token(byte Code, long Constant);
    private readonly Token[] expression;
    private readonly int signedDepth;
    private readonly long minimum;
    private readonly long maximum;

    private AvifSampleTransform(Token[] expression, int signedDepth)
    {
        this.expression = expression;
        this.signedDepth = signedDepth;
        minimum = -(1L << (signedDepth - 1));
        maximum = ~minimum;
    }

    internal static AvifSampleTransform? Read(ReadOnlySpan<byte> payload, int inputs)
    {
        var bits = new Bits(payload);
        if (bits.Take(2) != 0) return null;
        bits.Take(4);
        int depth = 1 << (bits.Take(2) + 3);
        int count = bits.Take(8);
        Require(count > 0);
        var tokens = new Token[count];
        int stackSize = 0;
        for (int i = 0; i < count; i++)
        {
            byte code = (byte)bits.Take(8);
            long constant = 0;
            if (code == 0)
            {
                constant = depth == 64 ? unchecked((long)(((ulong)bits.Unsigned(32) << 32) | bits.Unsigned(32))) : bits.Signed(depth);
                stackSize++;
            }
            else if (code <= 32)
            {
                Require(code <= inputs);
                stackSize++;
            }
            else if (code is >= 64 and <= 67) Require(stackSize >= 1);
            else if (code is >= 128 and <= 137)
            {
                Require(stackSize >= 2);
                stackSize--;
            }
            else return null;
            tokens[i] = new(code, constant);
        }
        Require(stackSize == 1 && bits.Remaining == 0);
        return new(tokens, depth);
    }

    internal byte[] Apply(byte[][] inputs, int[] inputDepths, int sampleCount, int ySamples, int outputDepth, bool fullRange)
    {
        Require((long)sampleCount * expression.Length <= 64 * 1024 * 1024);
        bool checkSamples = inputDepths.Any(depth => depth >= signedDepth);
        var result = new byte[sampleCount * (outputDepth > 8 ? 2 : 1)];
        Span<long> stack = stackalloc long[128];
        int shift = outputDepth - 8;
        for (int i = 0; i < sampleCount; i++)
        {
            int depth = 0;
            foreach (var token in expression)
            {
                int code = token.Code;
                if (code == 0) stack[depth++] = token.Constant;
                else if (code <= 32)
                {
                    int input = ReadSample(inputs[code - 1], i, inputDepths[code - 1] > 8 ? 2 : 1);
                    if (checkSamples) Require(input <= maximum);
                    stack[depth++] = input;
                }
                else if (code < 128) stack[depth - 1] = Unary(code, stack[depth - 1]);
                else
                {
                    long right = stack[--depth];
                    stack[depth - 1] = Binary(code, stack[depth - 1], right);
                }
            }
            int lo = fullRange ? 0 : 16 << shift;
            int hi = fullRange ? (1 << outputDepth) - 1 : (i < ySamples ? 235 : 240) << shift;
            int sample = (int)Math.Clamp(stack[0], lo, hi);
            if (outputDepth <= 8) result[i] = (byte)sample;
            else
            {
                result[i * 2] = (byte)sample;
                result[i * 2 + 1] = (byte)(sample >> 8);
            }
        }
        return result;
    }

    private long Unary(int code, long value) => code switch
    {
        64 => Clamp(-(Int128)value),
        65 => Clamp(Int128.Abs(value)),
        66 => ~value,
        _ => value > 0 ? BitOperations.Log2((ulong)value) : 0
    };

    private long Binary(int code, long left, long right) => code switch
    {
        128 => Clamp((Int128)left + right),
        129 => Clamp((Int128)left - right),
        130 => Clamp((Int128)left * right),
        131 => right == 0 ? left : Clamp((Int128)left / right),
        132 => left & right,
        133 => left | right,
        134 => left ^ right,
        135 => Power(left, right),
        136 => Math.Min(left, right),
        _ => Math.Max(left, right)
    };

    private long Power(long value, long exponent)
    {
        if (value == 0) return 0;
        bool negative = value < 0 && (exponent & 1) != 0;
        if (exponent < 0) return value is -1 or 1 ? (negative ? -1 : 1) : 0;
        Int128 factor = Int128.Abs(value), product = 1, limit = negative ? -(Int128)minimum : maximum;
        while (exponent != 0)
        {
            if ((exponent & 1) != 0)
            {
                product *= factor;
                if (product > limit) return negative ? minimum : maximum;
            }
            exponent >>= 1;
            if (exponent != 0) factor = Int128.Min(factor * factor, limit + 1);
        }
        return (long)(negative ? -product : product);
    }

    private long Clamp(Int128 value) => (long)Int128.Clamp(value, minimum, maximum);
}
