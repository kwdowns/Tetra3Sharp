// Ported to C# from numeris 0.6.0 (src/matrix/vector.rs), MIT; modified by Kyle Downs, 2026.
// Ported to C# from numeris 0.6.0 (src/matrix/norm.rs), MIT; modified by Kyle Downs, 2026.
// Ported to C# from numeris 0.6.0 (src/matrix/ops.rs), MIT; modified by Kyle Downs, 2026.
// Ported to C# from numeris 0.6.0 (src/simd/f64_sse2.rs), MIT; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;

namespace Tetra3Sharp.Numerics;

/// <summary>numeris <c>Vector3&lt;f64&gt;</c>; see <see cref="Vec3f"/> for the conventions.</summary>
internal readonly struct Vec3d
{
    public readonly double X;
    public readonly double Y;
    public readonly double Z;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Vec3d(double x, double y, double z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public static Vec3d Zero => default;

    /// <summary><c>Vector3::from_array</c>.</summary>
    public static Vec3d FromArray(ReadOnlySpan<double> a) => new(a[0], a[1], a[2]);

    public double this[int i] => i switch
    {
        0 => X,
        1 => Y,
        2 => Z,
        _ => throw new ArgumentOutOfRangeException(nameof(i)),
    };

    /// <summary>
    /// <c>dot</c>, as numeris's f64 SSE2 kernel evaluates three elements: the 8-wide loop runs zero
    /// times, one 2-lane remainder step forms <c>(+0 + x·x', +0 + y·y')</c>, its lanes are added
    /// into the +0 running sum, then the last element is added in scalar.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public double Dot(in Vec3d b)
    {
        double lane0 = 0.0 + (X * b.X);
        double lane1 = 0.0 + (Y * b.Y);
        double sum = 0.0;
        sum += lane0 + lane1;
        sum += Z * b.Z;
        return sum;
    }

    /// <summary><c>norm_squared</c>: plain <see cref="Dot"/> with itself (not compensated).</summary>
    public double NormSquared() => Dot(this);

    /// <summary><c>norm</c>: Kahan-compensated sum of squared moduli, then sqrt.</summary>
    public double Norm()
    {
        double sum = 0.0;
        double comp = 0.0;
        Kahan(ref sum, ref comp, X);
        Kahan(ref sum, ref comp, Y);
        Kahan(ref sum, ref comp, Z);
        return Math.Sqrt(sum);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Kahan(ref double sum, ref double comp, double v)
    {
        double m = Math.Abs(v);
        double prod = m * m;
        double y = prod - comp;
        double t = sum + y;
        comp = (t - sum) - y;
        sum = t;
    }

    /// <summary><c>normalize</c>: multiplies by the reciprocal of <see cref="Norm"/> (not a division).</summary>
    public Vec3d Normalize()
    {
        double n = Norm();
        return this * (1.0 / n);
    }

    /// <summary><c>cross</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Vec3d Cross(in Vec3d r) => new(
        (Y * r.Z) - (Z * r.Y),
        (Z * r.X) - (X * r.Z),
        (X * r.Y) - (Y * r.X));

    /// <summary><c>outer</c>: <c>result[i, j] = self[i] · rhs[j]</c>.</summary>
    public Mat3d Outer(in Vec3d r) => new(
        X * r.X, X * r.Y, X * r.Z,
        Y * r.X, Y * r.Y, Y * r.Z,
        Z * r.X, Z * r.Y, Z * r.Z);

    /// <summary>Element-wise f64 → f32 (<c>as f32</c>, round to nearest even).</summary>
    public Vec3f ToVec3f() => new((float)X, (float)Y, (float)Z);

    public static Vec3d operator +(in Vec3d a, in Vec3d b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

    public static Vec3d operator -(in Vec3d a, in Vec3d b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    /// <summary>numeris negation is <c>0 − x</c>, so −(+0) is +0.</summary>
    public static Vec3d operator -(in Vec3d a) => new(0.0 - a.X, 0.0 - a.Y, 0.0 - a.Z);

    public static Vec3d operator *(in Vec3d a, double s) => new(a.X * s, a.Y * s, a.Z * s);

    /// <summary>numeris <c>scalar * matrix</c> forwards to <c>matrix * scalar</c>.</summary>
    public static Vec3d operator *(double s, in Vec3d a) => a * s;

    public static Vec3d operator /(in Vec3d a, double s) => new(a.X / s, a.Y / s, a.Z / s);

    public override string ToString() => $"[{X}, {Y}, {Z}]";
}
