namespace Tetra3Sharp;

// Conveniences from the tetra3rs Python binding (python/src/centroid.rs): move a centroid through a
// distortion model.
public readonly partial struct Centroid
{
    /// <summary>
    /// Remove lens distortion from this centroid's position (distorted → ideal): the position goes
    /// through <see cref="Distortion.Undistort"/> in f64 and back to f32; brightness and covariance
    /// are kept.
    /// </summary>
    public Centroid Undistort(Distortion distortion)
    {
        ArgumentNullException.ThrowIfNull(distortion);
        (double x, double y) = distortion.Undistort(X, Y);
        return new Centroid((float)x, (float)y, Mass, Cov);
    }

    /// <summary>
    /// Apply lens distortion to this centroid's position (ideal → distorted): the position goes
    /// through <see cref="Distortion.Distort"/> in f64 and back to f32; brightness and covariance
    /// are kept.
    /// </summary>
    public Centroid Distort(Distortion distortion)
    {
        ArgumentNullException.ThrowIfNull(distortion);
        (double x, double y) = distortion.Distort(X, Y);
        return new Centroid((float)x, (float)y, Mass, Cov);
    }
}
