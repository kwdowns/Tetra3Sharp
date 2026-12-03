// Ported to C# from numeris 0.6.0 (src/matrix/mod.rs), MIT; modified by Kyle Downs, 2026.
// Ported to C# from numeris 0.6.0 (src/matrix/ops.rs), MIT; modified by Kyle Downs, 2026.
// Ported to C# from numeris 0.6.0 (src/matrix/square.rs), MIT; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;

namespace Tetra3Sharp.Numerics;

/// <summary>
/// numeris <c>Matrix3&lt;f32&gt;</c>. Fields are row-major <c>M{row}{col}</c>; numeris stores column-major,
/// which changes nothing observable because every product below is written out in numeris's own
/// order: <c>out[i, j] = ((+0 + a[i,0]·b[0,j]) + a[i,1]·b[1,j]) + a[i,2]·b[2,j]</c> (the j-k-i loop of
/// the ≤3×3 path, accumulating from a zero matrix). Scalar only, no FMA.
/// </summary>
internal readonly struct Mat3f
{
    public readonly float M00, M01, M02;
    public readonly float M10, M11, M12;
    public readonly float M20, M21, M22;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Mat3f(
        float m00, float m01, float m02,
        float m10, float m11, float m12,
        float m20, float m21, float m22)
    {
        M00 = m00; M01 = m01; M02 = m02;
        M10 = m10; M11 = m11; M12 = m12;
        M20 = m20; M21 = m21; M22 = m22;
    }

    public static Mat3f Zero => default;

    /// <summary><c>Matrix::eye</c>.</summary>
    public static Mat3f Identity => new(1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f);

    /// <summary><c>Matrix::new([[row0], [row1], [row2]])</c>.</summary>
    public static Mat3f FromRows(in Vec3f r0, in Vec3f r1, in Vec3f r2) => new(
        r0.X, r0.Y, r0.Z,
        r1.X, r1.Y, r1.Z,
        r2.X, r2.Y, r2.Z);

    public float this[int row, int col] => (row * 3 + col) switch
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

    public Vec3f Row(int i) => new(this[i, 0], this[i, 1], this[i, 2]);

    public Vec3f Col(int j) => new(this[0, j], this[1, j], this[2, j]);

    /// <summary><c>transpose</c>.</summary>
    public Mat3f Transpose() => new(
        M00, M10, M20,
        M01, M11, M21,
        M02, M12, M22);

    /// <summary><c>det</c>, the numeris 3×3 cofactor formula: <c>a(ei − fh) − b(di − fg) + c(dh − eg)</c>.</summary>
    public float Det()
    {
        float a = M00, b = M01, c = M02;
        float d = M10, e = M11, f = M12;
        float g = M20, h = M21, i = M22;
        return (a * ((e * i) - (f * h))) - (b * ((d * i) - (f * g))) + (c * ((d * h) - (e * g)));
    }

    /// <summary>Element-wise f32 → f64 widening (exact).</summary>
    public Mat3d ToMat3d() => new(
        M00, M01, M02,
        M10, M11, M12,
        M20, M21, M22);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Sum3(float p0, float p1, float p2)
    {
        float acc = 0f;
        acc += p0;
        acc += p1;
        acc += p2;
        return acc;
    }

    /// <summary>Matrix × matrix (numeris ≤3×3 j-k-i path).</summary>
    public static Mat3f operator *(in Mat3f a, in Mat3f b) => new(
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
    public static Vec3f operator *(in Mat3f a, in Vec3f v) => new(
        Sum3(a.M00 * v.X, a.M01 * v.Y, a.M02 * v.Z),
        Sum3(a.M10 * v.X, a.M11 * v.Y, a.M12 * v.Z),
        Sum3(a.M20 * v.X, a.M21 * v.Y, a.M22 * v.Z));

    public static Mat3f operator +(in Mat3f a, in Mat3f b) => new(
        a.M00 + b.M00, a.M01 + b.M01, a.M02 + b.M02,
        a.M10 + b.M10, a.M11 + b.M11, a.M12 + b.M12,
        a.M20 + b.M20, a.M21 + b.M21, a.M22 + b.M22);

    public static Mat3f operator -(in Mat3f a, in Mat3f b) => new(
        a.M00 - b.M00, a.M01 - b.M01, a.M02 - b.M02,
        a.M10 - b.M10, a.M11 - b.M11, a.M12 - b.M12,
        a.M20 - b.M20, a.M21 - b.M21, a.M22 - b.M22);

    /// <summary>numeris negation is <c>0 − x</c>.</summary>
    public static Mat3f operator -(in Mat3f a) => new(
        0f - a.M00, 0f - a.M01, 0f - a.M02,
        0f - a.M10, 0f - a.M11, 0f - a.M12,
        0f - a.M20, 0f - a.M21, 0f - a.M22);

    public static Mat3f operator *(in Mat3f a, float s) => new(
        a.M00 * s, a.M01 * s, a.M02 * s,
        a.M10 * s, a.M11 * s, a.M12 * s,
        a.M20 * s, a.M21 * s, a.M22 * s);

    public static Mat3f operator *(float s, in Mat3f a) => a * s;

    public static Mat3f operator /(in Mat3f a, float s) => new(
        a.M00 / s, a.M01 / s, a.M02 / s,
        a.M10 / s, a.M11 / s, a.M12 / s,
        a.M20 / s, a.M21 / s, a.M22 / s);

    public override string ToString() => $"[[{M00}, {M01}, {M02}], [{M10}, {M11}, {M12}], [{M20}, {M21}, {M22}]]";
}
