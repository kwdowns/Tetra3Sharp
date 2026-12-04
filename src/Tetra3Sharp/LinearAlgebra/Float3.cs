using System.Runtime.CompilerServices;

namespace Tetra3Sharp.LinearAlgebra;

/// <summary>
/// A 3-vector of f32 whose operations round the same on every runtime and CPU: scalar instructions
/// in a fixed order, no FMA, no vector dot, no horizontal add.
/// </summary>
/// <remarks>
/// <see cref="System.Numerics.Vector3"/> is not a substitute: its negation flips the sign of zero,
/// <see cref="System.Numerics.Vector3.Length"/> is not compensated, and its dot product and
/// transforms are vectorised (and fused on some CPUs and runtimes), so their bits are not fixed.
/// </remarks>
internal readonly struct Float3
{
    public readonly float X;
    public readonly float Y;
    public readonly float Z;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Float3(float x, float y, float z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public static Float3 Zero => default;

    /// <summary>The vector of <c>a[0..3]</c>.</summary>
    public static Float3 FromArray(ReadOnlySpan<float> a) => new(a[0], a[1], a[2]);

    public float this[int i] => i switch
    {
        0 => X,
        1 => Y,
        2 => Z,
        _ => throw new ArgumentOutOfRangeException(nameof(i)),
    };

    /// <summary>
    /// Dot product <c>((+0 + x·x') + y·y') + z·z'</c>, the order of the SSE2 kernel on three elements.
    /// The leading +0 turns an all-(−0) sum into +0.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float Dot(in Float3 b)
    {
        float sum = 0f;
        sum += X * b.X;
        sum += Y * b.Y;
        sum += Z * b.Z;
        return sum;
    }

    /// <summary><c>norm_squared</c>: plain <see cref="Dot"/> with itself (not compensated).</summary>
    public float NormSquared() => Dot(this);

    /// <summary><c>norm</c>: Kahan-compensated sum of squared moduli, then sqrt.</summary>
    public float Norm()
    {
        float sum = 0f;
        float comp = 0f;
        Kahan(ref sum, ref comp, X);
        Kahan(ref sum, ref comp, Y);
        Kahan(ref sum, ref comp, Z);
        return MathF.Sqrt(sum);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Kahan(ref float sum, ref float comp, float v)
    {
        float m = MathF.Abs(v);
        float prod = m * m;
        float y = prod - comp;
        float t = sum + y;
        comp = (t - sum) - y;
        sum = t;
    }

    /// <summary><c>normalize</c>: multiplies by the reciprocal of <see cref="Norm"/> (not a division).</summary>
    public Float3 Normalize()
    {
        float n = Norm();
        return this * (1f / n);
    }

    /// <summary><c>cross</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Float3 Cross(in Float3 r) => new(
        (Y * r.Z) - (Z * r.Y),
        (Z * r.X) - (X * r.Z),
        (X * r.Y) - (Y * r.X));

    /// <summary><c>outer</c>: <c>result[i, j] = self[i] · rhs[j]</c>.</summary>
    public Float3x3 Outer(in Float3 r) => new(
        X * r.X, X * r.Y, X * r.Z,
        Y * r.X, Y * r.Y, Y * r.Z,
        Z * r.X, Z * r.Y, Z * r.Z);

    /// <summary>Element-wise f32 → f64 widening (exact).</summary>
    public Double3 ToDouble3() => new(X, Y, Z);

    public static Float3 operator +(in Float3 a, in Float3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

    public static Float3 operator -(in Float3 a, in Float3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    /// <summary>Negation as <c>0 − x</c>, so −(+0) is +0 (unlike a sign flip or <see cref="System.Numerics.Vector3"/>'s negation).</summary>
    public static Float3 operator -(in Float3 a) => new(0f - a.X, 0f - a.Y, 0f - a.Z);

    public static Float3 operator *(in Float3 a, float s) => new(a.X * s, a.Y * s, a.Z * s);

    /// <summary>Same as <c>a * s</c>.</summary>
    public static Float3 operator *(float s, in Float3 a) => a * s;

    public static Float3 operator /(in Float3 a, float s) => new(a.X / s, a.Y / s, a.Z / s);

    public override string ToString() => $"[{X}, {Y}, {Z}]";
}
