using System.Diagnostics.CodeAnalysis;

namespace Tetra3Sharp;

/// <summary>Pinhole FOV helpers shared by the solver stages.</summary>
internal static class FovMath
{
    /// <summary>Focal length in pixels: <c>(max(W, 1) / 2) / tan(fov / 2)</c>, in double.</summary>
    public static double FocalLengthFromFov(uint imageWidth, double fovRad) =>
        ((double)Math.Max(imageWidth, 1u) / 2.0) / Math.Tan(fovRad / 2.0);

    /// <summary>Pixel scale (rad/px): <c>1 / FocalLengthFromFov</c>.</summary>
    public static double PixelScaleFromFov(uint imageWidth, double fovRad) => 1.0 / FocalLengthFromFov(imageWidth, fovRad);
}
