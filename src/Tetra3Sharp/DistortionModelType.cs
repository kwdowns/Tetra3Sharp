// Ported to C# from tetra3 0.14.0 (src/distortion/calibrate.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Globalization;

namespace Tetra3Sharp;

/// <summary>
/// <c>DistortionModelType</c>: which distortion model <see cref="SolverDatabase.CalibrateCamera(SolveResult, ReadOnlySpan{Centroid}, uint, uint, CalibrateConfig?)"/>
/// fits — <see cref="Polynomial"/> of an order (2–6), or <see cref="Radial"/>.
/// </summary>
/// <remarks>
/// C# differences: the Rust enum with data becomes a value with a <see cref="Kind"/> and an
/// <see cref="Order"/>. <c>default(DistortionModelType)</c> is a polynomial of order 0, which
/// calibration rejects; Rust's <c>Default</c> (polynomial order 4) is <see cref="Default"/>.
/// </remarks>
public readonly record struct DistortionModelType
{
    private DistortionModelType(DistortionModelKind kind, uint order)
    {
        Kind = kind;
        Order = order;
    }

    /// <summary>The model.</summary>
    public DistortionModelKind Kind { get; }

    /// <summary>The polynomial order; 0 for <see cref="DistortionModelKind.Radial"/>.</summary>
    public uint Order { get; }

    /// <summary>
    /// <c>Polynomial { order }</c>: SIP-like polynomial (2–6). Captures arbitrary 2-D distortion,
    /// tangential and decentering included; preferred for off-axis detectors and astronomy WCS.
    /// </summary>
    public static DistortionModelType Polynomial(uint order) => new(DistortionModelKind.Polynomial, order);

    /// <summary>
    /// <c>Radial</c>: Brown–Conrady (k1, k2, k3) + tangential (p1, p2), with the optical centre and a
    /// focal-scale factor fitted jointly (8 parameters) — the standard computer-vision model.
    /// </summary>
    public static DistortionModelType Radial => new(DistortionModelKind.Radial, 0);

    /// <summary>Rust's <c>DistortionModelType::default()</c>: <c>Polynomial { order: 4 }</c>.</summary>
    public static DistortionModelType Default => Polynomial(4);

    /// <summary>Rust's <c>Debug</c> text: <c>Polynomial { order: 4 }</c> or <c>Radial</c>.</summary>
    public override string ToString() =>
        Kind == DistortionModelKind.Radial ? "Radial" : string.Create(CultureInfo.InvariantCulture, $"Polynomial {{ order: {Order} }}");
}
