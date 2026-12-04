using System.Runtime.CompilerServices;
using Tetra3Sharp.LinearAlgebra;
using Tetra3Sharp.Scratch;

namespace Tetra3Sharp.Solver;

/// <summary>
/// Result of the WCS TAN-projection refinement. <see cref="Matches"/> is a view into the
/// refinement scratch, valid until the next refinement.
/// </summary>
internal readonly ref struct WcsRefineResult
{
    /// <summary>CD matrix <c>[[CD11, CD12], [CD21, CD22]]</c>, tangent-plane radians per pixel.</summary>
    public Matrix2D CdMatrix { get; init; }

    public double CrvalRa { get; init; }

    public double CrvalDec { get; init; }

    /// <summary>Fitted rotation angle (camera roll in the tangent plane), radians.</summary>
    public double ThetaRad { get; init; }

    /// <summary>The pixel scale the fit was locked to (radians per pixel).</summary>
    public double PixelScale { get; init; }

    /// <summary>Final matched pairs <c>(centroid_local_idx, catalog_star_idx)</c>.</summary>
    public ReadOnlySpan<MatchPair> Matches { get; init; }

    /// <summary>RMSE of the tangent-plane residuals, radians.</summary>
    public double RmseRad { get; init; }

    /// <summary>Covariance of <c>[θ, ξ₀, η₀]</c> (rad²).</summary>
    public Double3x3 Covariance { get; init; }
}
