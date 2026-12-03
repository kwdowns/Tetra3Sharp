// Ported to C# from numeris 0.6.0 (src/matrix/vector.rs), MIT; modified by Kyle Downs, 2026.
// Ported to C# from numeris 0.6.0 (src/matrix/norm.rs), MIT; modified by Kyle Downs, 2026.
// Ported to C# from numeris 0.6.0 (src/matrix/ops.rs), MIT; modified by Kyle Downs, 2026.
// Ported to C# from numeris 0.6.0 (src/simd/f32_sse2.rs), MIT; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;

namespace Tetra3Sharp.Numerics;

/// <summary>
/// numeris <c>Vector3&lt;f32&gt;</c>. Every operation reproduces numeris's arithmetic in order, with
/// scalar instructions only: no FMA, no vector dot, no horizontal add.
/// </summary>
internal readonly struct Vec3f
{
    public readonly float X;
    public readonly float Y;
    public readonly float Z;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Vec3f(float x, float y, float z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public static Vec3f Zero => default;

    /// <summary><c>Vector3::from_array</c>.</summary>
    public static Vec3f FromArray(ReadOnlySpan<float> a) => new(a[0], a[1], a[2]);

    public float this[int i] => i switch
    {
        0 => X,
        1 => Y,
        2 => Z,
        _ => throw new ArgumentOutOfRangeException(nameof(i)),
    };

    /// <summary>
    /// <c>dot</c>. numeris dispatches to its SSE2 kernel on x86-64 (the oracle); for three elements
    /// that kernel's vector loops run zero times and the result is <c>((+0 + x·x') + y·y') + z·z'</c>.
    /// The leading +0 turns an all-(−0) sum into +0.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float Dot(in Vec3f b)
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
    public Vec3f Normalize()
    {
        float n = Norm();
        return this * (1f / n);
    }

    /// <summary><c>cross</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Vec3f Cross(in Vec3f r) => new(
        (Y * r.Z) - (Z * r.Y),
        (Z * r.X) - (X * r.Z),
        (X * r.Y) - (Y * r.X));

    /// <summary><c>outer</c>: <c>result[i, j] = self[i] · rhs[j]</c>.</summary>
    public Mat3f Outer(in Vec3f r) => new(
        X * r.X, X * r.Y, X * r.Z,
        Y * r.X, Y * r.Y, Y * r.Z,
        Z * r.X, Z * r.Y, Z * r.Z);

    /// <summary>Element-wise f32 → f64 widening (exact).</summary>
    public Vec3d ToVec3d() => new(X, Y, Z);

    public static Vec3f operator +(in Vec3f a, in Vec3f b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

    public static Vec3f operator -(in Vec3f a, in Vec3f b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    /// <summary>numeris negation is <c>0 − x</c>, so −(+0) is +0.</summary>
    public static Vec3f operator -(in Vec3f a) => new(0f - a.X, 0f - a.Y, 0f - a.Z);

    public static Vec3f operator *(in Vec3f a, float s) => new(a.X * s, a.Y * s, a.Z * s);

    /// <summary>numeris <c>scalar * matrix</c> forwards to <c>matrix * scalar</c>.</summary>
    public static Vec3f operator *(float s, in Vec3f a) => a * s;

    public static Vec3f operator /(in Vec3f a, float s) => new(a.X / s, a.Y / s, a.Z / s);

    public override string ToString() => $"[{X}, {Y}, {Z}]";
}
