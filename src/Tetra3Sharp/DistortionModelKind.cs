namespace Tetra3Sharp;

/// <summary>The variants of tetra3's <c>DistortionModelType</c>.</summary>
public enum DistortionModelKind
{
    /// <summary>SIP-like polynomial of a given order (<see cref="PolynomialDistortion"/>).</summary>
    Polynomial,

    /// <summary>Brown–Conrady radial and tangential with a fitted optical centre and focal scale (<see cref="RadialDistortion"/>).</summary>
    Radial,
}
