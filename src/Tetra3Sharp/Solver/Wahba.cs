using System.Runtime.CompilerServices;
using Tetra3Sharp.LinearAlgebra;
using Tetra3Sharp.Scratch;

namespace Tetra3Sharp.Solver;

/// <summary><c>wahba_rotation</c>: the least-squares rotation from paired image/catalog unit vectors.</summary>
internal static class Wahba
{
    /// <summary>One pair's term of <c>H = Σ img ⊗ cat</c>, accumulated in f64 (<c>h += img.outer(cat)</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Double3x3 Accumulate(in Double3x3 h, in Float3 img, in Float3 cat) => h + img.ToDouble3().Outer(cat.ToDouble3());

    /// <summary>
    /// <c>R = U·Vᵀ</c> from the SVD of <paramref name="h"/>, cast to f32, with no determinant
    /// correction (its sign is the parity signal). False when the SVD fails.
    /// </summary>
    public static bool TryRotation(in Double3x3 h, out Float3x3 rotation)
    {
        if (!Svd3x3.TryRotationUVt(h, out Double3x3 r64))
        {
            rotation = default;
            return false;
        }
        rotation = r64.ToFloat3x3();
        return true;
    }
}
