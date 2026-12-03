// Ported to C# from tetra3 0.14.0 (src/distortion/mod.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Diagnostics.CodeAnalysis;

namespace Tetra3Sharp;

/// <summary>
/// A lens distortion model: <see cref="RadialDistortion"/> (Brown–Conrady radial and tangential
/// about a fitted optical centre) or <see cref="PolynomialDistortion"/> (SIP-like polynomial with
/// cross terms). Coordinates are pixels relative to the image centre, after CRPIX subtraction.
/// </summary>
/// <remarks>
/// <para>
/// The solver undistorts the observed centroids once, before they become unit vectors, so the
/// correction benefits pattern hashing, verification and refinement alike. A model travels in
/// <see cref="CameraModel.Distortion"/>; it is known in advance or fitted with
/// <see cref="SolverDatabase.CalibrateCamera(SolveResult, ReadOnlySpan{Centroid}, uint, uint, CalibrateConfig?)"/>.
/// </para>
/// <para>
/// C# differences: tetra3's <c>Distortion</c> enum becomes this abstract class with one subclass per
/// model, and <c>Distortion::None</c> is a null reference. Models are immutable. Equality compares
/// the coefficients by value (<see cref="double.Equals(double)"/>, so NaN equals NaN).
/// </para>
/// </remarks>
public abstract class Distortion : IEquatable<Distortion>
{
    private protected Distortion()
    {
    }

    /// <summary>
    /// <c>undistort</c>: observed (distorted) pixel coordinates to ideal (pinhole) ones. This is the
    /// operation the solver applies to centroids.
    /// </summary>
    public abstract (double X, double Y) Undistort(double x, double y);

    /// <summary>
    /// <c>distort</c>: ideal (pinhole) pixel coordinates to observed (distorted) ones, the forward
    /// model: where a star a perfect pinhole camera would put at (x, y) actually appears.
    /// </summary>
    public abstract (double X, double Y) Distort(double x, double y);

    /// <summary>
    /// <c>validate</c>: check the model's invariants (finite coefficients; for a polynomial also the
    /// order bound, coefficient counts and a positive scale). Call it after decoding a model from an
    /// untrusted source.
    /// </summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public void Validate()
    {
        if (!TryValidate(out string? error)) throw Tetra3Exception.InvalidInput(error);
    }

    /// <summary><see cref="Validate"/> without the throw; allocates only on failure.</summary>
    internal abstract bool TryValidate([NotNullWhen(false)] out string? error);

    /// <inheritdoc/>
    public abstract bool Equals(Distortion? other);

    /// <inheritdoc/>
    public sealed override bool Equals(object? obj) => Equals(obj as Distortion);

    /// <inheritdoc/>
    public abstract override int GetHashCode();
}
