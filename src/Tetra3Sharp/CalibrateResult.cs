namespace Tetra3Sharp;

/// <summary><c>CalibrateResult</c>: the fitted camera model and fit statistics.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(Serialization.CalibrateResultJsonConverter))]
public sealed class CalibrateResult
{
    internal CalibrateResult(CameraModel cameraModel, double rmseBeforePx, double rmseAfterPx, int nInliers, int nOutliers, uint iterations)
    {
        CameraModel = cameraModel;
        RmseBeforePx = rmseBeforePx;
        RmseAfterPx = rmseAfterPx;
        NInliers = nInliers;
        NOutliers = nOutliers;
        Iterations = iterations;
    }

    /// <summary>The fitted camera model (focal length, CRPIX, distortion).</summary>
    public CameraModel CameraModel { get; }

    /// <summary>RMS residual in pixels before calibration (inliers only).</summary>
    public double RmseBeforePx { get; }

    /// <summary>RMS residual in pixels after calibration (inliers only).</summary>
    public double RmseAfterPx { get; }

    /// <summary>Number of inlier star matches used in the fit.</summary>
    public int NInliers { get; }

    /// <summary>Number of star matches rejected by sigma clipping.</summary>
    public int NOutliers { get; }

    /// <summary>Number of sigma-clip iterations performed.</summary>
    public uint Iterations { get; }

    /// <inheritdoc/>
    public override string ToString() => FormattableString.Invariant(
        $"CalibrateResult(rmse={RmseBeforePx:F3}->{RmseAfterPx:F3} px, inliers={NInliers}, outliers={NOutliers}, iterations={Iterations})");
}
