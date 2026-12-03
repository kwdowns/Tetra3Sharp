using Tetra3Sharp.Format;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Scratch;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp;

/// <summary>
/// One image centroid as the solver takes it (tetra3 <c>Centroid</c>): position in pixels with the
/// origin at the image centre (+X right, +Y down), an optional brightness (higher = brighter, used
/// for ordering) and an optional position covariance in px² (used in the verification σ).
/// </summary>
public readonly record struct ImageCentroid
{
    /// <summary>A centroid without brightness or covariance.</summary>
    public ImageCentroid(float x, float y)
    {
        X = x;
        Y = y;
    }

    /// <summary>A centroid with a brightness (tetra3's Nx3 <c>[x, y, brightness]</c> input).</summary>
    public ImageCentroid(float x, float y, float brightness)
        : this(x, y)
    {
        Brightness = brightness;
    }

    /// <summary>A centroid with brightness and position covariance <c>[[cxx, cxy], [cxy, cyy]]</c> (px²).</summary>
    public ImageCentroid(float x, float y, float? brightness, float covXX, float covXY, float covYY)
        : this(x, y)
    {
        Brightness = brightness;
        HasCovariance = true;
        CovXX = covXX;
        CovXY = covXY;
        CovYY = covYY;
    }

    /// <summary>Column position, pixels from the image centre (+X right).</summary>
    public float X { get; init; }

    /// <summary>Row position, pixels from the image centre (+Y down).</summary>
    public float Y { get; init; }

    /// <summary>Brightness (tetra3 <c>mass</c>); null = unknown (sorts last).</summary>
    public float? Brightness { get; init; }

    /// <summary>Whether <see cref="CovXX"/>, <see cref="CovXY"/> and <see cref="CovYY"/> are set.</summary>
    public bool HasCovariance { get; init; }

    /// <summary>Position covariance element xx (px²).</summary>
    public float CovXX { get; init; }

    /// <summary>Position covariance element xy (px²).</summary>
    public float CovXY { get; init; }

    /// <summary>Position covariance element yy (px²).</summary>
    public float CovYY { get; init; }

    internal Centroid ToCentroid() =>
        new(X, Y, Brightness, HasCovariance ? new Mat2f(CovXX, CovXY, CovXY, CovYY) : null);
}
