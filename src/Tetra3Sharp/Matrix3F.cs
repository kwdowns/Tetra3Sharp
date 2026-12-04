using System.Numerics;
using Tetra3Sharp.LinearAlgebra;

namespace Tetra3Sharp;

/// <summary>A row-major 3×3 float matrix (<c>M[row, col]</c>) that acts on column vectors.</summary>
/// <remarks>
/// .NET has no 3×3 matrix; <see cref="Matrix4x4"/> uses the row-vector convention (its rotation
/// matrices are the transpose of these) and 1-based element names, so this stays a plain 3×3.
/// </remarks>
public readonly record struct Matrix3F(
    float M00, float M01, float M02,
    float M10, float M11, float M12,
    float M20, float M21, float M22)
{
    /// <summary>Element <c>[row, col]</c>.</summary>
    public float this[int row, int col] => ToFloat3x3()[row, col];

    /// <summary>
    /// The rotation matrix of unit quaternion <paramref name="q"/> (Hamilton convention), acting on
    /// column vectors: for <see cref="Solution.Quaternion"/> it is the ICRS→camera matrix.
    /// </summary>
    public static Matrix3F FromQuaternion(Quaternion q) => From(QuaternionMath.ToRotationMatrix(q));

    internal Float3x3 ToFloat3x3() => new(M00, M01, M02, M10, M11, M12, M20, M21, M22);

    internal static Matrix3F From(in Float3x3 m) => new(m.M00, m.M01, m.M02, m.M10, m.M11, m.M12, m.M20, m.M21, m.M22);
}
