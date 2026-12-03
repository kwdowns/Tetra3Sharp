// Ported to C# from tetra3 0.14.0 (src/solver/mod.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Diagnostics.CodeAnalysis;
using Tetra3Sharp.Numerics;

namespace Tetra3Sharp;

/// <summary>A row-major 3×3 f32 matrix (<c>M[row, col]</c>).</summary>
public readonly record struct Matrix3F(
    float M00, float M01, float M02,
    float M10, float M11, float M12,
    float M20, float M21, float M22)
{
    /// <summary>Element <c>[row, col]</c>.</summary>
    public float this[int row, int col] => ToMat3f()[row, col];

    internal Mat3f ToMat3f() => new(M00, M01, M02, M10, M11, M12, M20, M21, M22);

    internal static Matrix3F From(in Mat3f m) => new(m.M00, m.M01, m.M02, m.M10, m.M11, m.M12, m.M20, m.M21, m.M22);
}
