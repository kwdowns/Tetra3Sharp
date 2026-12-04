namespace Tetra3Sharp;

/// <summary>Settings for camera calibration.</summary>
/// <remarks>
/// The defaults are those of tetra3rs's own calibration settings. Its Python binding's
/// calibration call defaults the iteration limit to 10 instead of 20.
/// </remarks>
public sealed record CalibrateConfig
{
    /// <summary>The distortion model to fit. Default a polynomial of order 4.</summary>
    public DistortionModelType Model { get; init; } = DistortionModelType.Default;

    /// <summary>Maximum sigma-clip iterations. Default 20.</summary>
    public uint MaxIterations { get; init; } = 20;

    /// <summary>Sigma threshold for MAD-based outlier rejection. Default 3.</summary>
    public double SigmaClip { get; init; } = 3.0;

    /// <summary>Multi-image outer loop: stop when the RMSE changes by less than this (pixels). Default 0.01.</summary>
    public double ConvergenceThresholdPx { get; init; } = 0.01;
}
