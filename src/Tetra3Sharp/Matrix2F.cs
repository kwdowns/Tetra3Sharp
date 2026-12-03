using Tetra3Sharp.Catalogs;
using Tetra3Sharp.CentroidExtraction;
using Tetra3Sharp.Format;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Scratch;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp;

/// <summary>
/// numeris <c>Matrix2&lt;f32&gt;</c> as tetra3 uses it (a centroid covariance): plain storage,
/// row-major <c>M[i, j]</c>. Equality is element-wise <c>==</c> (Rust <c>PartialEq</c>).
/// </summary>
public readonly struct Matrix2F : IEquatable<Matrix2F>
{
    public float M00 { get; }
    public float M01 { get; }
    public float M10 { get; }
    public float M11 { get; }

    public Matrix2F(float m00, float m01, float m10, float m11)
    {
        M00 = m00;
        M01 = m01;
        M10 = m10;
        M11 = m11;
    }

    public float this[int i, int j] => (i, j) switch
    {
        (0, 0) => M00,
        (0, 1) => M01,
        (1, 0) => M10,
        (1, 1) => M11,
        _ => throw new ArgumentOutOfRangeException(nameof(i)),
    };

    public bool Equals(Matrix2F other) =>
        M00 == other.M00 && M01 == other.M01 && M10 == other.M10 && M11 == other.M11;

    public override bool Equals(object? obj) => obj is Matrix2F m && Equals(m);

    // + 0f folds -0 into +0 so values that compare equal hash equal.
    public override int GetHashCode() => HashCode.Combine(M00 + 0f, M01 + 0f, M10 + 0f, M11 + 0f);

    public static bool operator ==(Matrix2F left, Matrix2F right) => left.Equals(right);

    public static bool operator !=(Matrix2F left, Matrix2F right) => !left.Equals(right);

    public override string ToString() => $"[[{M00}, {M01}], [{M10}, {M11}]]";
}
