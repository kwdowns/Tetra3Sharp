// Ported to C# from tetra3 0.14.0 (src/distortion/radial.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Diagnostics.CodeAnalysis;
using Tetra3Sharp.Distortions;

namespace Tetra3Sharp;

/// <summary>
/// Brown–Conrady radial and tangential distortion — the OpenCV / photogrammetry model:
/// <code>
/// x_d = x·(1 + k1·r² + k2·r⁴ + k3·r⁶) + 2·p1·x·y + p2·(r² + 2·x²)
/// y_d = y·(1 + k1·r² + k2·r⁴ + k3·r⁶) + p1·(r² + 2·y²) + 2·p2·x·y
/// </code>
/// in coordinates relative to the model's own <see cref="CenterX"/>, <see cref="CenterY"/> (the
/// optical axis; the model shifts in and out of that frame, so callers pass image-centre-origin
/// pixels). With <c>p1 = p2 = 0</c> it is pure radial. Undistortion is 2-D Newton iteration on the
/// forward model.
/// </summary>
/// <remarks>
/// References: Conrady (1919), MNRAS 79: 384; Brown (1966), Photogrammetric Engineering 32: 444;
/// Brown (1971), Photogrammetric Engineering 37: 855; Zhang (2000), IEEE TPAMI 22(11): 1330.
/// </remarks>
public sealed class RadialDistortion : Distortion
{
    /// <summary><c>RadialDistortion::new</c>: pure radial (<c>p1 = p2 = 0</c>), centred on the image centre.</summary>
    public RadialDistortion(double k1, double k2, double k3)
        : this(k1, k2, k3, 0.0, 0.0, 0.0, 0.0)
    {
    }

    /// <summary><c>with_tangential</c>: radial and tangential coefficients, centred on the image centre.</summary>
    public RadialDistortion(double k1, double k2, double k3, double p1, double p2)
        : this(k1, k2, k3, p1, p2, 0.0, 0.0)
    {
    }

    /// <summary>
    /// <c>with_center</c>: the full model centred on the optical axis at
    /// (<paramref name="centerX"/>, <paramref name="centerY"/>) pixels in the image-centre-origin frame.
    /// Nothing is validated (call <see cref="Distortion.Validate"/>), as in Rust.
    /// </summary>
    public RadialDistortion(double k1, double k2, double k3, double p1, double p2, double centerX, double centerY)
    {
        K1 = k1;
        K2 = k2;
        K3 = k3;
        P1 = p1;
        P2 = p2;
        CenterX = centerX;
        CenterY = centerY;
    }

    /// <summary>First radial coefficient (barrel &lt; 0, pincushion &gt; 0).</summary>
    public double K1 { get; }

    /// <summary>Second radial coefficient.</summary>
    public double K2 { get; }

    /// <summary>Third radial coefficient.</summary>
    public double K3 { get; }

    /// <summary>First tangential (decentering) coefficient.</summary>
    public double P1 { get; }

    /// <summary>Second tangential (decentering) coefficient.</summary>
    public double P2 { get; }

    /// <summary>
    /// Distortion centre (optical axis) x, in pixels from the image centre. Distinct from the camera
    /// model's CRPIX: on mosaic cameras the optical axis can be far off the detector.
    /// </summary>
    public double CenterX { get; }

    /// <summary>Distortion centre (optical axis) y, in pixels from the image centre.</summary>
    public double CenterY { get; }

    /// <inheritdoc/>
    public override (double X, double Y) Distort(double x, double y)
    {
        BrownConradyEval e = BrownConradyEval.Forward(K1, K2, K3, P1, P2, x - CenterX, y - CenterY);
        return (e.Fx + CenterX, e.Fy + CenterY);
    }

    /// <summary>
    /// <c>undistort</c>: up to 20 Newton steps on the forward model from <c>(x_d, y_d)</c>, stopping
    /// when the squared residual is below 1e-20, the Jacobian determinant is below 1e-15, or the step
    /// (|dx| + |dy|) is below 1e-12.
    /// </summary>
    public override (double X, double Y) Undistort(double x, double y)
    {
        double xd = x - CenterX;
        double yd = y - CenterY;
        double ux = xd;
        double uy = yd;
        for (int iter = 0; iter < 20; iter++)
        {
            BrownConradyEval e = BrownConradyEval.Forward(K1, K2, K3, P1, P2, ux, uy);
            double rx = e.Fx - xd;
            double ry = e.Fy - yd;
            if ((rx * rx) + (ry * ry) < 1e-20) break;

            double j11 = e.J11, j12 = e.J12, j21 = e.J12, j22 = e.J22;
            double det = (j11 * j22) - (j12 * j21);
            if (Math.Abs(det) < 1e-15) break;
            double invDet = 1.0 / det;
            double dxStep = invDet * ((j22 * rx) - (j12 * ry));
            double dyStep = invDet * ((-j21 * rx) + (j11 * ry));
            ux -= dxStep;
            uy -= dyStep;
            if (Math.Abs(dxStep) + Math.Abs(dyStep) < 1e-12) break;
        }
        return (ux + CenterX, uy + CenterY);
    }

    internal override bool TryValidate([NotNullWhen(false)] out string? error)
    {
        bool finite = double.IsFinite(K1) && double.IsFinite(K2) && double.IsFinite(K3) && double.IsFinite(P1) && double.IsFinite(P2)
            && double.IsFinite(CenterX) && double.IsFinite(CenterY);
        error = finite ? null : "RadialDistortion: coefficients and center must be finite";
        return finite;
    }

    /// <inheritdoc/>
    public override bool Equals(Distortion? other) =>
        other is RadialDistortion o && K1.Equals(o.K1) && K2.Equals(o.K2) && K3.Equals(o.K3) && P1.Equals(o.P1) && P2.Equals(o.P2)
        && CenterX.Equals(o.CenterX) && CenterY.Equals(o.CenterY);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(K1, K2, K3, P1, P2, CenterX, CenterY);

    /// <inheritdoc/>
    public override string ToString() => FormattableString.Invariant(
        $"RadialDistortion(k1={K1:E3}, k2={K2:E3}, k3={K3:E3}, p1={P1:E3}, p2={P2:E3}, center=({CenterX:F1}, {CenterY:F1}))");
}
