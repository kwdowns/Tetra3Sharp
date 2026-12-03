// Ported to C# from tetra3 0.14.0 (src/distortion/calibrate.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

namespace Tetra3Sharp;

/// <summary>The variants of tetra3's <c>DistortionModelType</c>.</summary>
public enum DistortionModelKind
{
    /// <summary>SIP-like polynomial of a given order (<see cref="PolynomialDistortion"/>).</summary>
    Polynomial,

    /// <summary>Brown–Conrady radial and tangential with a fitted optical centre and focal scale (<see cref="RadialDistortion"/>).</summary>
    Radial,
}
