namespace Tetra3Sharp;

/// <summary>The kinds of lens-distortion model (the variant tags of <see cref="DistortionModelType"/>).</summary>
public enum DistortionModelKind
{
    /// <summary>SIP-like polynomial of a given order (<see cref="PolynomialDistortion"/>).</summary>
    Polynomial,

    /// <summary>Brown–Conrady radial and tangential with a fitted optical centre and focal scale (<see cref="RadialDistortion"/>).</summary>
    Radial,
}
