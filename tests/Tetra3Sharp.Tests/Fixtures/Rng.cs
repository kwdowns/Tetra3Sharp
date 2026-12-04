using Tetra3Sharp.LinearAlgebra;

namespace Tetra3Sharp.Tests.Fixtures;

/// <summary>
/// A minimal deterministic xorshift64* generator, so the synthetic test inputs and their
/// recorded expectations are reproducible.
/// </summary>
internal sealed class Rng
{
    public Rng(ulong seed)
    {
        State = seed;
    }

    public ulong State { get; private set; }

    public ulong NextU64()
    {
        ulong x = State;
        x ^= x >> 12;
        x ^= x << 25;
        x ^= x >> 27;
        State = x;
        return unchecked(x * 0x2545_F491_4F6C_DD1DUL);
    }

    /// <summary>Uniform float in [0, 1).</summary>
    public float Unit() => (float)(NextU64() >> 40) / (float)(1u << 24);

    /// <summary>Uniform double in [0, 1).</summary>
    public double UnitF64() => (double)(NextU64() >> 11) / (double)(1UL << 53);

    /// <summary>Standard normal deviate (Box–Muller).</summary>
    public float Gauss()
    {
        double u1 = double.MaxNumber(UnitF64(), 1e-12);
        double u2 = UnitF64();
        return (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(Math.Tau * u2));
    }

    /// <summary>Uniformly distributed unit vector.</summary>
    public Float3 Direction()
    {
        float z = (2f * Unit()) - 1f;
        float phi = Unit() * MathF.Tau;
        float r = MathF.Sqrt(float.MaxNumber(1f - (z * z), 0f));
        return new Float3(r * MathF.Cos(phi), r * MathF.Sin(phi), z).Normalize();
    }
}
