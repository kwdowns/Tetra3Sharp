// Ported to C# from tetra3 0.14.0 (tests/common/mod.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Numerics;

namespace Tetra3Sharp.Tests.Fixtures;

/// <summary>
/// tetra3's test RNG: a minimal deterministic xorshift64* generator, so recorded streams match
/// the Rust tests exactly.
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

    /// <summary>Uniform f32 in [0, 1).</summary>
    public float Unit() => (float)(NextU64() >> 40) / (float)(1u << 24);

    /// <summary>Uniform f64 in [0, 1).</summary>
    public double UnitF64() => (double)(NextU64() >> 11) / (double)(1UL << 53);

    /// <summary>Standard normal deviate (Box–Muller).</summary>
    public float Gauss()
    {
        double u1 = RustMath.Max(UnitF64(), 1e-12);
        double u2 = UnitF64();
        return (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(Math.Tau * u2));
    }

    /// <summary>Uniformly distributed unit vector.</summary>
    public Vec3f Direction()
    {
        float z = (2f * Unit()) - 1f;
        float phi = Unit() * MathF.Tau;
        float r = MathF.Sqrt(RustMath.Max(1f - (z * z), 0f));
        return new Vec3f(r * MathF.Cos(phi), r * MathF.Sin(phi), z).Normalize();
    }
}
