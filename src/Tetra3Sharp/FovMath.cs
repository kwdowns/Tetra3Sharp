// Ported to C# from tetra3 0.14.0 (src/solver/mod.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Diagnostics.CodeAnalysis;
using Tetra3Sharp.Numerics;

namespace Tetra3Sharp;

/// <summary>Pinhole FOV helpers shared by the solver stages (<c>solver/mod.rs</c>).</summary>
internal static class FovMath
{
    /// <summary><c>focal_length_from_fov</c>: <c>(max(W, 1) / 2) / tan(fov / 2)</c>, in f64.</summary>
    public static double FocalLengthFromFov(uint imageWidth, double fovRad) =>
        ((double)Math.Max(imageWidth, 1u) / 2.0) / Math.Tan(fovRad / 2.0);

    /// <summary><c>pixel_scale_from_fov</c>: <c>1 / focal_length_from_fov</c>.</summary>
    public static double PixelScaleFromFov(uint imageWidth, double fovRad) => 1.0 / FocalLengthFromFov(imageWidth, fovRad);
}
