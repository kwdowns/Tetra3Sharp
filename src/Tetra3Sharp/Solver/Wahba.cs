// Ported to C# from tetra3 0.14.0 (src/solver/solve.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Scratch;

namespace Tetra3Sharp.Solver;

/// <summary><c>wahba_rotation</c>: the least-squares rotation from paired image/catalog unit vectors.</summary>
internal static class Wahba
{
    /// <summary>One pair's term of <c>H = Σ img ⊗ cat</c>, accumulated in f64 (<c>h += img.outer(cat)</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Mat3d Accumulate(in Mat3d h, in Vec3f img, in Vec3f cat) => h + img.ToVec3d().Outer(cat.ToVec3d());

    /// <summary>
    /// <c>R = U·Vᵀ</c> from the SVD of <paramref name="h"/>, cast to f32, with no determinant
    /// correction (its sign is the parity signal). False when the SVD fails.
    /// </summary>
    public static bool TryRotation(in Mat3d h, out Mat3f rotation)
    {
        if (!Svd3.TryRotationUVt(h, out Mat3d r64))
        {
            rotation = default;
            return false;
        }
        rotation = r64.ToMat3f();
        return true;
    }
}
