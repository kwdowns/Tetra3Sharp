using System.Runtime.CompilerServices;

namespace Tetra3Sharp.LinearAlgebra;

/// <summary>A 3-vector of f64 with fixed rounding; see <see cref="Float3"/> for the conventions.</summary>
internal readonly struct Double3
{
    public readonly double X;
    public readonly double Y;
    public readonly double Z;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Double3(double x, double y, double z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public static Double3 Zero => default;

    /// <summary>The vector of <c>a[0..3]</c>.</summary>
    public static Double3 FromArray(ReadOnlySpan<double> a) => new(a[0], a[1], a[2]);

    public double this[int i] => i switch
    {
        0 => X,
        1 => Y,
        2 => Z,
        _ => throw new ArgumentOutOfRangeException(nameof(i)),
    };

    /// <summary>
    /// Dot product in the order of the two-lane f64 kernel (<see cref="FixedOrderKernels.Dot"/>) on three elements: the 8-wide loop runs zero
    /// times, one 2-lane remainder step forms <c>(+0 + x·x', +0 + y·y')</c>, its lanes are added
    /// into the +0 running sum, then the last element is added in scalar.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public double Dot(in Double3 b)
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
    public Double3 Normalize()
    {
        double n = Norm();
        return this * (1.0 / n);
    }

    /// <summary><c>cross</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Double3 Cross(in Double3 r) => new(
        (Y * r.Z) - (Z * r.Y),
        (Z * r.X) - (X * r.Z),
        (X * r.Y) - (Y * r.X));

    /// <summary><c>outer</c>: <c>result[i, j] = self[i] · rhs[j]</c>.</summary>
    public Double3x3 Outer(in Double3 r) => new(
        X * r.X, X * r.Y, X * r.Z,
        Y * r.X, Y * r.Y, Y * r.Z,
        Z * r.X, Z * r.Y, Z * r.Z);

    /// <summary>Element-wise f64 → f32 (<c>as f32</c>, round to nearest even).</summary>
    public Float3 ToFloat3() => new((float)X, (float)Y, (float)Z);

    public static Double3 operator +(in Double3 a, in Double3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

    public static Double3 operator -(in Double3 a, in Double3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    /// <summary>Negation as <c>0 − x</c>, so −(+0) is +0 (unlike a sign flip).</summary>
    public static Double3 operator -(in Double3 a) => new(0.0 - a.X, 0.0 - a.Y, 0.0 - a.Z);

    public static Double3 operator *(in Double3 a, double s) => new(a.X * s, a.Y * s, a.Z * s);

    /// <summary>Same as <c>a * s</c>.</summary>
    public static Double3 operator *(double s, in Double3 a) => a * s;

    public static Double3 operator /(in Double3 a, double s) => new(a.X / s, a.Y / s, a.Z / s);

    public override string ToString() => $"[{X}, {Y}, {Z}]";
}
