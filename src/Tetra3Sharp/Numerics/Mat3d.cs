// Ported to C# from numeris 0.6.0 (src/matrix/mod.rs), MIT; modified by Kyle Downs, 2026.
// Ported to C# from numeris 0.6.0 (src/matrix/ops.rs), MIT; modified by Kyle Downs, 2026.
// Ported to C# from numeris 0.6.0 (src/matrix/square.rs), MIT; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;

namespace Tetra3Sharp.Numerics;

/// <summary>
/// numeris <c>Matrix3&lt;f64&gt;</c>; same conventions as <see cref="Mat3f"/>. Fields are row-major <c>M{row}{col}</c>; numeris stores column-major,
/// which changes nothing observable because every product below is written out in numeris's own
/// order: <c>out[i, j] = ((+0 + a[i,0]·b[0,j]) + a[i,1]·b[1,j]) + a[i,2]·b[2,j]</c> (the j-k-i loop of
/// the ≤3×3 path, accumulating from a zero matrix). Scalar only, no FMA.
/// </summary>
internal readonly struct Mat3d
{
    public readonly double M00, M01, M02;
    public readonly double M10, M11, M12;
    public readonly double M20, M21, M22;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Mat3d(
        double m00, double m01, double m02,
        double m10, double m11, double m12,
        double m20, double m21, double m22)
    {
        M00 = m00; M01 = m01; M02 = m02;
        M10 = m10; M11 = m11; M12 = m12;
        M20 = m20; M21 = m21; M22 = m22;
    }

    public static Mat3d Zero => default;

    /// <summary><c>Matrix::eye</c>.</summary>
    public static Mat3d Identity => new(1.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 1.0);

    /// <summary><c>Matrix::new([[row0], [row1], [row2]])</c>.</summary>
    public static Mat3d FromRows(in Vec3d r0, in Vec3d r1, in Vec3d r2) => new(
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

    public Vec3d Row(int i) => new(this[i, 0], this[i, 1], this[i, 2]);

    public Vec3d Col(int j) => new(this[0, j], this[1, j], this[2, j]);

    /// <summary><c>transpose</c>.</summary>
    public Mat3d Transpose() => new(
        M00, M10, M20,
        M01, M11, M21,
        M02, M12, M22);

    /// <summary><c>det</c>, the numeris 3×3 cofactor formula: <c>a(ei − fh) − b(di − fg) + c(dh − eg)</c>.</summary>
    public double Det()
    {
        double a = M00, b = M01, c = M02;
        double d = M10, e = M11, f = M12;
        double g = M20, h = M21, i = M22;
        return (a * ((e * i) - (f * h))) - (b * ((d * i) - (f * g))) + (c * ((d * h) - (e * g)));
    }

    /// <summary>numeris <c>cast::&lt;f32&gt;()</c>: element-wise <c>as f32</c> (round to nearest even).</summary>
    public Mat3f ToMat3f() => new(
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

    /// <summary>Matrix × matrix (numeris ≤3×3 j-k-i path).</summary>
    public static Mat3d operator *(in Mat3d a, in Mat3d b) => new(
        Sum3(a.M00 * b.M00, a.M01 * b.M10, a.M02 * b.M20),
        Sum3(a.M00 * b.M01, a.M01 * b.M11, a.M02 * b.M21),
        Sum3(a.M00 * b.M02, a.M01 * b.M12, a.M02 * b.M22),
        Sum3(a.M10 * b.M00, a.M11 * b.M10, a.M12 * b.M20),
        Sum3(a.M10 * b.M01, a.M11 * b.M11, a.M12 * b.M21),
        Sum3(a.M10 * b.M02, a.M11 * b.M12, a.M12 * b.M22),
        Sum3(a.M20 * b.M00, a.M21 * b.M10, a.M22 * b.M20),
        Sum3(a.M20 * b.M01, a.M21 * b.M11, a.M22 * b.M21),
        Sum3(a.M20 * b.M02, a.M21 * b.M12, a.M22 * b.M22));

    /// <summary>Matrix × column vector (numeris (3×3)·(3×1), same j-k-i path).</summary>
    public static Vec3d operator *(in Mat3d a, in Vec3d v) => new(
        Sum3(a.M00 * v.X, a.M01 * v.Y, a.M02 * v.Z),
        Sum3(a.M10 * v.X, a.M11 * v.Y, a.M12 * v.Z),
        Sum3(a.M20 * v.X, a.M21 * v.Y, a.M22 * v.Z));

    public static Mat3d operator +(in Mat3d a, in Mat3d b) => new(
        a.M00 + b.M00, a.M01 + b.M01, a.M02 + b.M02,
        a.M10 + b.M10, a.M11 + b.M11, a.M12 + b.M12,
        a.M20 + b.M20, a.M21 + b.M21, a.M22 + b.M22);

    public static Mat3d operator -(in Mat3d a, in Mat3d b) => new(
        a.M00 - b.M00, a.M01 - b.M01, a.M02 - b.M02,
        a.M10 - b.M10, a.M11 - b.M11, a.M12 - b.M12,
        a.M20 - b.M20, a.M21 - b.M21, a.M22 - b.M22);

    /// <summary>numeris negation is <c>0 − x</c>.</summary>
    public static Mat3d operator -(in Mat3d a) => new(
        0.0 - a.M00, 0.0 - a.M01, 0.0 - a.M02,
        0.0 - a.M10, 0.0 - a.M11, 0.0 - a.M12,
        0.0 - a.M20, 0.0 - a.M21, 0.0 - a.M22);

    public static Mat3d operator *(in Mat3d a, double s) => new(
        a.M00 * s, a.M01 * s, a.M02 * s,
        a.M10 * s, a.M11 * s, a.M12 * s,
        a.M20 * s, a.M21 * s, a.M22 * s);

    public static Mat3d operator *(double s, in Mat3d a) => a * s;

    public static Mat3d operator /(in Mat3d a, double s) => new(
        a.M00 / s, a.M01 / s, a.M02 / s,
        a.M10 / s, a.M11 / s, a.M12 / s,
        a.M20 / s, a.M21 / s, a.M22 / s);

    public override string ToString() => $"[[{M00}, {M01}, {M02}], [{M10}, {M11}, {M12}], [{M20}, {M21}, {M22}]]";
}
