// Ported to C# from tetra3 0.14.0 (src/distortion/calibrate.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

namespace Tetra3Sharp;

/// <summary><c>CalibrateConfig</c>: settings for camera calibration.</summary>
/// <remarks>
/// The defaults are Rust's <c>CalibrateConfig::default()</c>. The Python binding's
/// <c>calibrate_camera</c> defaults <c>max_iterations</c> to 10 instead of 20.
/// </remarks>
public sealed record CalibrateConfig
{
    /// <summary>The distortion model to fit. Default <c>Polynomial { order: 4 }</c>.</summary>
    public DistortionModelType Model { get; init; } = DistortionModelType.Default;

    /// <summary>Maximum sigma-clip iterations. Default 20.</summary>
    public uint MaxIterations { get; init; } = 20;

    /// <summary>Sigma threshold for MAD-based outlier rejection. Default 3.</summary>
    public double SigmaClip { get; init; } = 3.0;

    /// <summary>Multi-image outer loop: stop when the RMSE changes by less than this (pixels). Default 0.01.</summary>
    public double ConvergenceThresholdPx { get; init; } = 0.01;
}
