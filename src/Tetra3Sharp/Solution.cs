using System.Numerics;
using Tetra3Sharp.LinearAlgebra;
using Tetra3Sharp.Scratch;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp;

/// <summary>
/// A successful plate solve (tetra3 <c>Solution</c>).
/// </summary>
/// <remarks>
/// <para>
/// Allocation-free reuse: a <see cref="PlateSolver"/> owns one <see cref="Solution"/> and overwrites
/// it on every solve, so the values (and the <see cref="MatchedCatalogIds"/> /
/// <see cref="MatchedCentroidIndices"/> spans) are valid until the next solve on that solver. Copy
/// what must outlive it.
/// </para>
/// <para>
/// <see cref="RaDeg"/>, <see cref="DecDeg"/> and <see cref="RollDeg"/> are derived the way the
/// tetra3rs Python binding derives them, from <see cref="RotationMatrixIcrsToCamera"/> (the f32
/// matrix of <see cref="Quaternion"/>): RA/Dec of the boresight (row 2) and roll = the position
/// angle of camera +Y (row 1), East of North.
/// </para>
/// </remarks>
public sealed partial class Solution
{
    private long[] _ids = new long[64];
    private int[] _centroidIdx = new int[64];

    internal Solution()
    {
    }

    /// <summary>
    /// Unit quaternion (Hamilton convention) rotating ICRS vectors to camera-frame vectors (+X right,
    /// +Y down, +Z boresight). Note <see cref="System.Numerics.Quaternion"/>'s constructor order is
    /// <c>(x, y, z, w)</c>; <see cref="Matrix3F.FromQuaternion"/> gives the matrix.
    /// </summary>
    public Quaternion Quaternion { get; internal set; }

    /// <summary>Estimated (refined) horizontal field of view, radians.</summary>
    public float FovRad { get; internal set; }

    /// <summary><see cref="FovRad"/> in degrees (<c>f32::to_degrees</c>).</summary>
    public float FovDeg => FloatMath.ToDegrees(FovRad);

    /// <summary>Number of matched stars (the WCS refinement's match set).</summary>
    public uint NumMatches { get; internal set; }

    /// <summary>RMS angular residual of the matched stars, radians.</summary>
    public float RmseRad { get; internal set; }

    /// <summary>90th-percentile angular residual, radians.</summary>
    public float P90eRad { get; internal set; }

    /// <summary>Maximum angular residual, radians.</summary>
    public float MaxErrRad { get; internal set; }

    /// <summary>False-positive probability bound of the accepted match, after the multiple-comparison correction.</summary>
    public double Prob { get; internal set; }

    /// <summary><see cref="RmseRad"/> in arcseconds, as the Python binding converts it (f32 degrees × 3600).</summary>
    public double RmseArcsec => (double)FloatMath.ToDegrees(RmseRad) * 3600.0;

    /// <summary><see cref="P90eRad"/> in arcseconds.</summary>
    public double P90eArcsec => (double)FloatMath.ToDegrees(P90eRad) * 3600.0;

    /// <summary><see cref="MaxErrRad"/> in arcseconds.</summary>
    public double MaxErrArcsec => (double)FloatMath.ToDegrees(MaxErrRad) * 3600.0;

    /// <summary><see cref="ThetaRad"/> in degrees.</summary>
    public double ThetaDeg => FloatMath.ToDegrees(ThetaRad);

    /// <summary><see cref="CrvalRaRad"/> in degrees, [0, 360).</summary>
    public double CrvalRaDeg => FloatMath.EuclideanRemainder(FloatMath.ToDegrees(CrvalRaRad), 360.0);

    /// <summary><see cref="CrvalDecRad"/> in degrees.</summary>
    public double CrvalDecDeg => FloatMath.ToDegrees(CrvalDecRad);

    /// <summary>Wall-clock time spent solving, milliseconds.</summary>
    public float SolveTimeMs { get; internal set; }

    /// <summary>Covariance of the refined <c>[θ, ξ₀, η₀]</c> (rad²), row-major.</summary>
    internal Double3x3 AttitudeCov { get; set; }

    /// <summary>Element <c>[row, col]</c> of the attitude covariance over <c>[θ, ξ₀, η₀]</c> (rad²).</summary>
    public double AttitudeCovariance(int row, int col) => AttitudeCov[row, col];

    /// <summary>1σ uncertainty of <c>[θ, ξ₀, η₀]</c> element <paramref name="i"/>: the square root of the covariance diagonal.</summary>
    public double AttitudeSigmaRad(int i) => Math.Sqrt(AttitudeCov[i, i]);

    /// <summary>Whether the image x-axis was flipped to achieve a proper rotation.</summary>
    public bool ParityFlip { get; internal set; }

    /// <summary>The observer velocity (km/s, ICRS) the solve corrected aberration for, as given.</summary>
    public Vector3D? ObserverVelocityKmS { get; internal set; }

    /// <summary>Number of entries in <see cref="MatchedCatalogIds"/> and <see cref="MatchedCentroidIndices"/>.</summary>
    internal int MatchCount { get; private set; }

    /// <summary>Catalog ids of the matched stars.</summary>
    public ReadOnlySpan<long> MatchedCatalogIds => _ids.AsSpan(0, MatchCount);

    /// <summary>Index into the caller's input centroid list for each match.</summary>
    public ReadOnlySpan<int> MatchedCentroidIndices => _centroidIdx.AsSpan(0, MatchCount);

    /// <summary>WCS CD matrix element CD11 (tangent-plane radians per pixel).</summary>
    public double Cd11 => CdMatrix.A00;

    /// <summary>WCS CD matrix element CD12.</summary>
    public double Cd12 => CdMatrix.A01;

    /// <summary>WCS CD matrix element CD21.</summary>
    public double Cd21 => CdMatrix.A10;

    /// <summary>WCS CD matrix element CD22.</summary>
    public double Cd22 => CdMatrix.A11;

    /// <summary>The WCS CD matrix (tangent-plane radians per pixel).</summary>
    public Matrix2D CdMatrix { get; internal set; }

    /// <summary>WCS reference point RA (CRVAL1), radians.</summary>
    public double CrvalRaRad { get; internal set; }

    /// <summary>WCS reference point Dec (CRVAL2), radians.</summary>
    public double CrvalDecRad { get; internal set; }

    /// <summary>Camera model used during solving: refined focal length, detected parity.</summary>
    public CameraModel CameraModel { get; internal set; }

    /// <summary>Fitted rotation angle (camera roll in the tangent plane), radians: ξ (East) → camera +X, counter-clockwise.</summary>
    public double ThetaRad { get; internal set; }

    /// <summary>The ICRS→camera matrix of <see cref="Quaternion"/> (f32, as the Python binding exposes it).</summary>
    public Matrix3F RotationMatrixIcrsToCamera => Matrix3F.FromQuaternion(Quaternion);

    /// <summary>Boresight right ascension in degrees, [0, 360).</summary>
    public double RaDeg => RaDecRoll().Ra;

    /// <summary>Boresight declination in degrees.</summary>
    public double DecDeg => RaDecRoll().Dec;

    /// <summary>Roll in degrees: the position angle of camera +Y, East of North, in (−180, 180].</summary>
    public double RollDeg => RaDecRoll().Roll;

    /// <summary>RA, Dec and roll in degrees, derived as the Python binding derives them.</summary>
    public (double Ra, double Dec, double Roll) RaDecRoll()
    {
        Float3x3 m = QuaternionMath.ToRotationMatrix(Quaternion);
        double bx = m.M20, by = m.M21, bz = m.M22;
        // f32 rotation rows can round a hair past ±1 (cf. wcs_refine.rs); clamp so Dec never goes NaN at the pole.
        double dec = Math.Asin(Math.Clamp(bz, -1.0, 1.0));
        double ra = Math.Atan2(by, bx);
        double yx = m.M10, yy = m.M11, yz = m.M12;
        double sinD = Math.Sin(dec), cosD = Math.Cos(dec), sinA = Math.Sin(ra), cosA = Math.Cos(ra);
        double yNorth = (yx * (-sinD * cosA)) + (yy * (-sinD * sinA)) + (yz * cosD);
        double yEast = (yx * -sinA) + (yy * cosA);
        double roll = Math.Atan2(yEast, yNorth);
        return (FloatMath.EuclideanRemainder(FloatMath.ToDegrees(ra), 360.0), FloatMath.ToDegrees(dec), FloatMath.ToDegrees(roll));
    }

    /// <summary>
    /// <c>pixel_to_world</c>: centred pixel coordinates (+X right, +Y down) → (RA, Dec) in degrees.
    /// </summary>
    public (double RaDeg, double DecDeg) PixelToWorld(double x, double y)
    {
        (double xiCam, double etaCam) = CameraModel.PixelToTanplane(x, y);
        // Rotate from the camera frame to the sky frame: R(θ)·[ξ, η].
        double cosT = Math.Cos(ThetaRad);
        double sinT = Math.Sin(ThetaRad);
        double xi = (cosT * xiCam) - (sinT * etaCam);
        double eta = (sinT * xiCam) + (cosT * etaCam);
        (double ra, double dec) = WcsRefine.InverseTanProject(xi, eta, CrvalRaRad, CrvalDecRad);
        return (FloatMath.EuclideanRemainder(FloatMath.ToDegrees(ra), 360.0), FloatMath.ToDegrees(dec));
    }

    /// <summary>
    /// <c>world_to_pixel</c>: (RA, Dec) in degrees → centred pixel coordinates; false when the point
    /// is behind the camera.
    /// </summary>
    public bool WorldToPixel(double raDeg, double decDeg, out double x, out double y)
    {
        double ra = FloatMath.ToRadians(raDeg);
        double dec = FloatMath.ToRadians(decDeg);
        if (!WcsRefine.TanProject(ra, dec, CrvalRaRad, CrvalDecRad, out double xi, out double eta))
        {
            x = 0.0;
            y = 0.0;
            return false;
        }
        // Rotate from the sky frame to the camera frame: R(−θ)·[ξ, η].
        double cosT = Math.Cos(ThetaRad);
        double sinT = Math.Sin(ThetaRad);
        double xiCam = (cosT * xi) + (sinT * eta);
        double etaCam = (-sinT * xi) + (cosT * eta);
        (x, y) = CameraModel.TanplaneToPixel(xiCam, etaCam);
        return true;
    }

    /// <summary>Makes room for <paramref name="n"/> matches.</summary>
    internal void ReserveMatches(int n)
    {
        ScratchArray.Ensure(ref _ids, n);
        ScratchArray.Ensure(ref _centroidIdx, n);
    }

    /// <summary>Sizes the match lists to <paramref name="n"/> entries and returns them for filling.</summary>
    internal void ResetMatches(int n, out Span<long> ids, out Span<int> centroidIndices)
    {
        ScratchArray.Ensure(ref _ids, n);
        ScratchArray.Ensure(ref _centroidIdx, n);
        MatchCount = n;
        ids = _ids.AsSpan(0, n);
        centroidIndices = _centroidIdx.AsSpan(0, n);
    }

    /// <summary>The centroid-index list, writable (for the index remap after preprocessing).</summary>
    internal Span<int> CentroidIndicesMutable => _centroidIdx.AsSpan(0, MatchCount);
}
