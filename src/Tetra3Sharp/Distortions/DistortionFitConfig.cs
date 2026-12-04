namespace Tetra3Sharp.Distortions;

/// <summary>The sigma-clipping settings the fitters use.</summary>
internal readonly record struct DistortionFitConfig
{
    /// <summary>Defaults: <see cref="SigmaClip"/> 3, <see cref="MaxIterations"/> 20.</summary>
    public DistortionFitConfig()
    {
    }

    /// <summary>
    /// A point is an inlier when its residual is within <c>median + sigma_clip·σ</c>, both taken
    /// (MAD-robustly) over all points' residuals under the current model.
    /// </summary>
    public double SigmaClip { get; init; } = 3.0;

    /// <summary>Maximum sigma-clip iterations.</summary>
    public uint MaxIterations { get; init; } = 20;

    /// <summary><c>From&lt;&amp;CalibrateConfig&gt;</c>: the fitter settings a calibration passes down.</summary>
    public static DistortionFitConfig From(CalibrateConfig config) => new() { SigmaClip = config.SigmaClip, MaxIterations = config.MaxIterations };
}
