// Ported to C# from tetra3 0.14.0 (src/centroid.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Numerics;

namespace Tetra3Sharp;

/// <summary>
/// A centroid (centre of mass) representing a star detection in an unresolved image: the output
/// of star extraction and the input to star matching.
/// </summary>
/// <remarks>Equality is Rust's derived <c>PartialEq</c> (fields compared with <c>==</c>).</remarks>
[System.Text.Json.Serialization.JsonConverter(typeof(Serialization.CentroidJsonConverter))]
public readonly partial struct Centroid : IEquatable<Centroid>
{
    /// <summary>A centroid at (<paramref name="x"/>, <paramref name="y"/>) pixels from the image centre, with an optional brightness and position covariance (px²).</summary>
    public Centroid(float x, float y, float? mass = null, Matrix2F? cov = null)
    {
        X = x;
        Y = y;
        Mass = mass;
        Cov = cov;
    }

    /// <summary>A centroid with brightness and the covariance <c>[[covXX, covXY], [covXY, covYY]]</c> (px²).</summary>
    public Centroid(float x, float y, float? mass, float covXX, float covXY, float covYY)
        : this(x, y, mass, new Matrix2F(covXX, covXY, covXY, covYY))
    {
    }

    /// <summary>
    /// Position in pixels along columns (image x-axis). Origin is at the image centre, so values
    /// can be negative. +X points right.
    /// </summary>
    public float X { get; }

    /// <summary>
    /// Position in pixels along rows (image y-axis). Origin is at the image centre, so values can
    /// be negative. +Y points down.
    /// </summary>
    public float Y { get; }

    /// <summary>Optional brightness used for sorting (brighter = higher); image-dependent meaning.</summary>
    public float? Mass { get; }

    /// <summary>Optional covariance matrix of the centroid position uncertainty (px²).</summary>
    public Matrix2F? Cov { get; }

    /// <summary>
    /// Unit vector to the centroid in camera coordinates (+Z optical axis, +X right, +Y down):
    /// <c>(x·ps, y·ps, 1)</c> normalised, with <paramref name="pixelScale"/> in radians per pixel.
    /// </summary>
    internal Vec3f UVec(float pixelScale)
    {
        float x = X * pixelScale;
        float y = Y * pixelScale;
        // For small angles: uvec ≈ (x, y, 1) normalized
        const float z = 1f;
        float norm = MathF.Sqrt(x * x + y * y + z * z);
        return new Vec3f(x / norm, y / norm, z / norm);
    }

    public bool Equals(Centroid other) =>
        X == other.X && Y == other.Y && NullableEq(Mass, other.Mass) && Cov == other.Cov;

    public override bool Equals(object? obj) => obj is Centroid c && Equals(c);

    // + 0f folds -0 into +0 so values that compare equal hash equal.
    public override int GetHashCode() =>
        HashCode.Combine(X + 0f, Y + 0f, Mass.HasValue ? Mass.GetValueOrDefault() + 0f : 0f, Cov);

    public static bool operator ==(Centroid left, Centroid right) => left.Equals(right);

    public static bool operator !=(Centroid left, Centroid right) => !left.Equals(right);

    public override string ToString() =>
        $"Centroid {{ x: {X}, y: {Y}, mass: {(Mass.HasValue ? Mass.GetValueOrDefault().ToString(System.Globalization.CultureInfo.InvariantCulture) : "None")}, cov: {(Cov.HasValue ? Cov.GetValueOrDefault().ToString() : "None")} }}";

    private static bool NullableEq(float? a, float? b) =>
        a.HasValue ? b.HasValue && a.GetValueOrDefault() == b.GetValueOrDefault() : !b.HasValue;
}
