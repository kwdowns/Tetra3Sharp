// Ported to C# from tetra3 0.14.0 (src/distortion/radial.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

namespace Tetra3Sharp.Distortions;

/// <summary>
/// <c>BrownConradyEval</c>: one evaluation of the Brown–Conrady forward model at optical-axis-centred
/// coordinates — the distorted position, the 2×2 Jacobian of the forward map (symmetric mixed term,
/// so <c>j21 == j12</c>) and the radius powers. <see cref="Forward"/> is the single source of the
/// model formulas, shared by <see cref="RadialDistortion"/> and the intrinsics LM fit.
/// </summary>
internal readonly record struct BrownConradyEval(double Fx, double Fy, double J11, double J12, double J22, double R2, double R4, double R6)
{
    /// <summary>
    /// <c>brown_conrady_forward</c>:
    /// <code>
    /// r² = x² + y²,  radial = 1 + k1·r² + k2·r⁴ + k3·r⁶
    /// fx = x·radial + 2·p1·x·y + p2·(r² + 2x²)
    /// fy = y·radial + p1·(r² + 2y²) + 2·p2·x·y
    /// </code>
    /// with <c>radial′ = d(radial)/d(r²)</c> in the Jacobian.
    /// </summary>
    public static BrownConradyEval Forward(double k1, double k2, double k3, double p1, double p2, double x, double y)
    {
        double r2 = (x * x) + (y * y);
        double r4 = r2 * r2;
        double r6 = r2 * r4;
        double radial = 1.0 + (k1 * r2) + (k2 * r4) + (k3 * r6);
        double radialPrime = k1 + (2.0 * k2 * r2) + (3.0 * k3 * r4);
        double dxT = (2.0 * p1 * x * y) + (p2 * (r2 + (2.0 * x * x)));
        double dyT = (p1 * (r2 + (2.0 * y * y))) + (2.0 * p2 * x * y);
        return new BrownConradyEval(
            Fx: (x * radial) + dxT,
            Fy: (y * radial) + dyT,
            J11: radial + (2.0 * x * x * radialPrime) + (2.0 * p1 * y) + (6.0 * p2 * x),
            J12: (2.0 * x * y * radialPrime) + (2.0 * p1 * x) + (2.0 * p2 * y),
            J22: radial + (2.0 * y * y * radialPrime) + (6.0 * p1 * y) + (2.0 * p2 * x),
            R2: r2,
            R4: r4,
            R6: r6);
    }
}
