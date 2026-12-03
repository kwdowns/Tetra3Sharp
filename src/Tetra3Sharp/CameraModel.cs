// Ported to C# from tetra3 0.14.0 (src/camera_model.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Diagnostics.CodeAnalysis;
using Tetra3Sharp.Numerics;

namespace Tetra3Sharp;

/// <summary>
/// Camera intrinsics: focal length, sensor size, optical-centre offset, parity and lens distortion. Maps between
/// pixel coordinates (origin at the image centre, +X right, +Y down) and gnomonic tangent-plane
/// coordinates (ξ East, η North when parity is not flipped).
/// </summary>
/// <remarks>
/// <para>Pipeline: pixel → subtract CRPIX → undistort → parity → divide by f, and the reverse.</para>
/// <para>
/// C# differences: tetra3's <c>Distortion::None</c> is a null <see cref="Distortion"/>, and then the
/// conversions skip the distortion step entirely. Equality compares the distortion by value.
/// <see cref="SaveToFile"/> / <see cref="LoadFromFile"/> (and <see cref="ToBytes"/> /
/// <see cref="FromBytes"/>, the Python binding's pickle bytes) use tetra3's postcard layout, so
/// files swap with tetra3rs both ways.
/// </para>
/// </remarks>
[System.Text.Json.Serialization.JsonConverter(typeof(Serialization.CameraModelJsonConverter))]
public readonly partial record struct CameraModel
{
    /// <summary>A camera model with CRPIX [0, 0] and no parity flip.</summary>
    public CameraModel(double focalLengthPx, uint imageWidth, uint imageHeight)
    {
        FocalLengthPx = focalLengthPx;
        ImageWidth = imageWidth;
        ImageHeight = imageHeight;
    }

    /// <summary>Focal length in pixels: <c>f = (width / 2) / tan(fov / 2)</c>.</summary>
    public double FocalLengthPx { get; init; }

    /// <summary>Sensor width in pixels.</summary>
    public uint ImageWidth { get; init; }

    /// <summary>Sensor height in pixels.</summary>
    public uint ImageHeight { get; init; }

    /// <summary>Optical-centre offset from the geometric image centre, x (pixels).</summary>
    public double CrpixX { get; init; }

    /// <summary>Optical-centre offset from the geometric image centre, y (pixels).</summary>
    public double CrpixY { get; init; }

    /// <summary>Whether the image x-axis is flipped (e.g. FITS images with CDELT1 &lt; 0).</summary>
    public bool ParityFlip { get; init; }

    /// <summary>
    /// Lens distortion, applied in pixel space after CRPIX subtraction; null (the default) for none
    /// (<c>Distortion::None</c>).
    /// </summary>
    public Distortion? Distortion { get; init; }

    /// <summary>
    /// <c>from_fov</c>: a camera model from a horizontal field of view and image dimensions
    /// (CRPIX [0, 0], no parity flip, no distortion).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Unless <paramref name="fovRad"/> lies in (0, π) (Rust panics).</exception>
    public static CameraModel FromFov(double fovRad, uint imageWidth, uint imageHeight)
    {
        if (!(double.IsFinite(fovRad) && fovRad > 0.0 && fovRad < Math.PI))
        {
            throw new ArgumentOutOfRangeException(nameof(fovRad), fovRad, $"from_fov: fov_rad must be in (0, π), got {fovRad}");
        }
        double f = ((double)imageWidth / 2.0) / Math.Tan(fovRad / 2.0);
        return new CameraModel(f, imageWidth, imageHeight);
    }

    /// <summary>
    /// The Python binding's <c>CameraModel.from_fov</c>: <see cref="FromFov"/> with the field of view
    /// in degrees.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Unless <paramref name="fovDeg"/> lies in (0, 180) and both dimensions are non-zero (Python <c>ValueError</c>).</exception>
    public static CameraModel FromFovDeg(double fovDeg, uint imageWidth, uint imageHeight)
    {
        if (!(double.IsFinite(fovDeg) && fovDeg > 0.0 && fovDeg < 180.0))
        {
            throw new ArgumentOutOfRangeException(nameof(fovDeg), fovDeg, $"fov_deg must be in (0, 180), got {fovDeg}");
        }
        if (imageWidth == 0 || imageHeight == 0)
        {
            throw new ArgumentOutOfRangeException(imageWidth == 0 ? nameof(imageWidth) : nameof(imageHeight), $"image dimensions must be non-zero, got {imageWidth}x{imageHeight}");
        }
        return FromFov(RustMath.ToRadians(fovDeg), imageWidth, imageHeight);
    }

    /// <summary>Pixel scale in radians per pixel at the image centre: <c>1 / focal_length_px</c>.</summary>
    public double PixelScale() => 1.0 / FocalLengthPx;

    /// <summary>Horizontal field of view in degrees, using <see cref="ImageWidth"/>.</summary>
    public double FovDeg() => RustMath.ToDegrees(FovRad());

    /// <summary>Horizontal field of view in radians: <c>2·atan((W / 2) / f)</c>.</summary>
    public double FovRad() => 2.0 * Math.Atan(((double)ImageWidth / 2.0) / FocalLengthPx);

    /// <summary>Pixel → tangent plane: subtract CRPIX, undistort, apply parity, divide by f.</summary>
    public (double Xi, double Eta) PixelToTanplane(double px, double py)
    {
        double x = px - CrpixX;
        double y = py - CrpixY;
        (double ux, double uy) = Undistort(x, y);
        ux = ParityFlip ? -ux : ux;
        return (ux / FocalLengthPx, uy / FocalLengthPx);
    }

    /// <summary>Tangent plane → pixel: multiply by f, apply parity, distort, add CRPIX.</summary>
    public (double X, double Y) TanplaneToPixel(double xi, double eta)
    {
        double x = xi * FocalLengthPx;
        double y = eta * FocalLengthPx;
        x = ParityFlip ? -x : x;
        (double dx, double dy) = Distort(x, y);
        return (dx + CrpixX, dy + CrpixY);
    }

    /// <summary>
    /// Check the invariants of a well-formed camera model: finite positive focal length, non-zero
    /// image dimensions, finite CRPIX and a self-consistent distortion model.
    /// </summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public void Validate()
    {
        if (!TryValidate(out string? error)) throw Tetra3Exception.InvalidInput(error);
    }

    internal bool TryValidate([NotNullWhen(false)] out string? error)
    {
        if (!(double.IsFinite(FocalLengthPx) && FocalLengthPx > 0.0))
        {
            error = $"CameraModel: focal_length_px must be finite and > 0, got {FocalLengthPx}";
            return false;
        }
        if (ImageWidth == 0 || ImageHeight == 0)
        {
            error = $"CameraModel: image dimensions must be non-zero, got {ImageWidth}x{ImageHeight}";
            return false;
        }
        if (!(double.IsFinite(CrpixX) && double.IsFinite(CrpixY)))
        {
            error = $"CameraModel: crpix must be finite, got [{CrpixX}, {CrpixY}]";
            return false;
        }
        if (Distortion is { } d) return d.TryValidate(out error);
        error = null;
        return true;
    }

    /// <summary><c>distortion.undistort</c>; the identity, with no call, when there is no distortion.</summary>
    internal (double X, double Y) Undistort(double x, double y) => Distortion is { } d ? d.Undistort(x, y) : (x, y);

    /// <summary><c>distortion.distort</c>; the identity, with no call, when there is no distortion.</summary>
    internal (double X, double Y) Distort(double x, double y) => Distortion is { } d ? d.Distort(x, y) : (x, y);
}
