// Ported to C# from tetra3 0.14.0 (src/solver/preprocess.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;
using Tetra3Sharp.Numerics;

namespace Tetra3Sharp.Solver;

/// <summary>
/// Brightness-ordered camera-frame unit vectors together with the geometry they were built at, so
/// a stage that needs vectors at a different scale can see the mismatch and rebuild.
/// </summary>
internal readonly ref struct CentroidVectors
{
    public CentroidVectors(float pixelScale, bool parityFlip, ReadOnlySpan<Vec3f> data)
    {
        PixelScale = pixelScale;
        ParityFlip = parityFlip;
        Data = data;
    }

    /// <summary>Pixel scale (rad/px) the vectors were built at.</summary>
    public float PixelScale { get; }

    /// <summary>Whether the x-axis was negated (parity applied).</summary>
    public bool ParityFlip { get; }

    /// <summary>The unit vectors, in brightness order (<c>sorted_indices</c> order).</summary>
    public ReadOnlySpan<Vec3f> Data { get; }
}
