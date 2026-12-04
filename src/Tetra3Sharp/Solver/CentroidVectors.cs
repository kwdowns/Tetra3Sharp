using System.Runtime.CompilerServices;
using Tetra3Sharp.LinearAlgebra;

namespace Tetra3Sharp.Solver;

/// <summary>
/// Brightness-ordered camera-frame unit vectors together with the geometry they were built at, so
/// a stage that needs vectors at a different scale can see the mismatch and rebuild.
/// </summary>
internal readonly ref struct CentroidVectors
{
    public CentroidVectors(float pixelScale, bool parityFlip, ReadOnlySpan<Float3> data)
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
    public ReadOnlySpan<Float3> Data { get; }
}
