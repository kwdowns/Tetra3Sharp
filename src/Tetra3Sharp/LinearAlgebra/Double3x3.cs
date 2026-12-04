using System.Runtime.CompilerServices;

namespace Tetra3Sharp.LinearAlgebra;

/// <summary>
/// A 3×3 double matrix with the conventions of <see cref="Float3x3"/>: acts on column vectors, fields
/// row-major <c>M{row}{col}</c>, products summed as <c>((+0 + a[i,0]·b[0,j]) + a[i,1]·b[1,j]) + a[i,2]·b[2,j]</c>,
/// scalar only, no FMA.
/// </summary>
internal readonly struct Double3x3
{
    public readonly double M00, M01, M02;
    public readonly double M10, M11, M12;
    public readonly double M20, M21, M22;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Double3x3(
        double m00, double m01, double m02,
        double m10, double m11, double m12,
        double m20, double m21, double m22)
    {
        M00 = m00; M01 = m01; M02 = m02;
        M10 = m10; M11 = m11; M12 = m12;
        M20 = m20; M21 = m21; M22 = m22;
    }

    public static Double3x3 Zero => default;

    /// <summary>The identity matrix.</summary>
    public static Double3x3 Identity => new(1.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 1.0);

    /// <summary>The matrix with rows <paramref name="r0"/>, <paramref name="r1"/>, <paramref name="r2"/>.</summary>
    public static Double3x3 FromRows(in Double3 r0, in Double3 r1, in Double3 r2) => new(
        r0.X, r0.Y, r0.Z,
        r1.X, r1.Y, r1.Z,
        r2.X, r2.Y, r2.Z);

    public double this[int row, int col] => (row * 3 + col) switch
    {
        0 => M00,
        1 => M01,
        2 => M02,
        3 => M10,
        4 => M11,
        5 => M12,
        6 => M20,
        7 => M21,
        8 => M22,
        _ => throw new ArgumentOutOfRangeException(nameof(row)),
    };

    public Double3 Row(int i) => new(this[i, 0], this[i, 1], this[i, 2]);

    public Double3 Col(int j) => new(this[0, j], this[1, j], this[2, j]);

    /// <summary>The transpose.</summary>
    public Double3x3 Transpose() => new(
        M00, M10, M20,
        M01, M11, M21,
        M02, M12, M22);

    /// <summary>Determinant by the cofactor formula <c>a(ei − fh) − b(di − fg) + c(dh − eg)</c>.</summary>
    public double Det()
    {
        double a = M00, b = M01, c = M02;
        double d = M10, e = M11, f = M12;
        double g = M20, h = M21, i = M22;
        return (a * ((e * i) - (f * h))) - (b * ((d * i) - (f * g))) + (c * ((d * h) - (e * g)));
    }

    /// <summary>Element-wise double → float (round to nearest even).</summary>
    public Float3x3 ToFloat3x3() => new(
        (float)M00, (float)M01, (float)M02,
        (float)M10, (float)M11, (float)M12,
        (float)M20, (float)M21, (float)M22);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double Sum3(double p0, double p1, double p2)
    {
        double acc = 0.0;
        acc += p0;
        acc += p1;
        acc += p2;
        return acc;
    }

    /// <summary>Matrix × matrix, each element summed as <c>((+0 + p0) + p1) + p2</c>.</summary>
    public static Double3x3 operator *(in Double3x3 a, in Double3x3 b) => new(
        Sum3(a.M00 * b.M00, a.M01 * b.M10, a.M02 * b.M20),
        Sum3(a.M00 * b.M01, a.M01 * b.M11, a.M02 * b.M21),
        Sum3(a.M00 * b.M02, a.M01 * b.M12, a.M02 * b.M22),
        Sum3(a.M10 * b.M00, a.M11 * b.M10, a.M12 * b.M20),
        Sum3(a.M10 * b.M01, a.M11 * b.M11, a.M12 * b.M21),
        Sum3(a.M10 * b.M02, a.M11 * b.M12, a.M12 * b.M22),
        Sum3(a.M20 * b.M00, a.M21 * b.M10, a.M22 * b.M20),
        Sum3(a.M20 * b.M01, a.M21 * b.M11, a.M22 * b.M21),
        Sum3(a.M20 * b.M02, a.M21 * b.M12, a.M22 * b.M22));

    /// <summary>Matrix × column vector, summed the same way.</summary>
    public static Double3 operator *(in Double3x3 a, in Double3 v) => new(
        Sum3(a.M00 * v.X, a.M01 * v.Y, a.M02 * v.Z),
        Sum3(a.M10 * v.X, a.M11 * v.Y, a.M12 * v.Z),
        Sum3(a.M20 * v.X, a.M21 * v.Y, a.M22 * v.Z));

    public static Double3x3 operator +(in Double3x3 a, in Double3x3 b) => new(
        a.M00 + b.M00, a.M01 + b.M01, a.M02 + b.M02,
        a.M10 + b.M10, a.M11 + b.M11, a.M12 + b.M12,
        a.M20 + b.M20, a.M21 + b.M21, a.M22 + b.M22);

    public static Double3x3 operator -(in Double3x3 a, in Double3x3 b) => new(
        a.M00 - b.M00, a.M01 - b.M01, a.M02 - b.M02,
        a.M10 - b.M10, a.M11 - b.M11, a.M12 - b.M12,
        a.M20 - b.M20, a.M21 - b.M21, a.M22 - b.M22);

    /// <summary>Negation as <c>0 − x</c>.</summary>
    public static Double3x3 operator -(in Double3x3 a) => new(
        0.0 - a.M00, 0.0 - a.M01, 0.0 - a.M02,
        0.0 - a.M10, 0.0 - a.M11, 0.0 - a.M12,
        0.0 - a.M20, 0.0 - a.M21, 0.0 - a.M22);

    public static Double3x3 operator *(in Double3x3 a, double s) => new(
        a.M00 * s, a.M01 * s, a.M02 * s,
        a.M10 * s, a.M11 * s, a.M12 * s,
        a.M20 * s, a.M21 * s, a.M22 * s);

    public static Double3x3 operator *(double s, in Double3x3 a) => a * s;

    public static Double3x3 operator /(in Double3x3 a, double s) => new(
        a.M00 / s, a.M01 / s, a.M02 / s,
        a.M10 / s, a.M11 / s, a.M12 / s,
        a.M20 / s, a.M21 / s, a.M22 / s);

    public override string ToString() => $"[[{M00}, {M01}, {M02}], [{M10}, {M11}, {M12}], [{M20}, {M21}, {M22}]]";
}
