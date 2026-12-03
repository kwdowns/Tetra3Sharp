// Ported to C# from tetra3 0.14.0 (src/solver/mod.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Diagnostics.CodeAnalysis;
using Tetra3Sharp.Numerics;

namespace Tetra3Sharp;

/// <summary>
/// Parameters controlling a plate-solve attempt (tetra3 <c>SolveConfig</c>).
/// </summary>
/// <remarks>
/// <para>
/// One config serves both solve modes: lost-in-space (pattern-hash search) unless
/// <see cref="AttitudeHint"/> is set, which selects tracking. Camera geometry and the
/// matching/verification fields apply to both; <see cref="FovMaxErrorRad"/>,
/// <see cref="MatchMaxError"/>, <see cref="MaxPatternsChecked"/> and
/// <see cref="PatternCheckingStars"/> tune the lost-in-space search only.
/// </para>
/// <para>
/// Tracking trusts the camera model: it uses its pixel scale, FOV and parity as given (no sweep,
/// no parity detection), and the hint as given (not normalised). C# difference: the camera model
/// has no distortion (tetra3's <c>Distortion::None</c>, the only variant ported).
/// </para>
/// </remarks>
public sealed class SolveConfig
{
    /// <summary>Default <see cref="MaxPatternsChecked"/>: ten million image patterns.</summary>
    public const ulong DefaultMaxPatternsChecked = 10_000_000;

    /// <summary>Default <see cref="PatternCheckingStars"/>.</summary>
    public const uint DefaultPatternCheckingStars = 24;

    /// <summary>
    /// <c>SolveConfig::default()</c>: the unconfigured placeholder camera model (focal length 1, zero
    /// image size), which fails <see cref="Validate"/>.
    /// </summary>
    public SolveConfig()
    {
        CameraModel = new CameraModel(1.0, 0, 0);
    }

    /// <summary>
    /// <c>SolveConfig::new</c>: a configuration with the given FOV estimate (radians) and image
    /// dimensions, using a simple pinhole camera model (<see cref="CameraModel.FromFov"/> with the
    /// FOV widened to f64).
    /// </summary>
    public static SolveConfig Create(float fovEstimateRad, uint imageWidth, uint imageHeight) =>
        WithCameraModel(CameraModel.FromFov(fovEstimateRad, imageWidth, imageHeight));

    /// <summary><c>SolveConfig::with_camera_model</c>: defaults plus the given camera model.</summary>
    public static SolveConfig WithCameraModel(CameraModel cameraModel) => new() { CameraModel = cameraModel };

    // ── Camera geometry (both modes) ──

    /// <summary>Camera intrinsics: the single source of camera geometry (FOV estimate, image size, CRPIX, parity).</summary>
    public CameraModel CameraModel { get; set; }

    // ── Matching & verification (both modes) ──

    /// <summary>Maximum match distance as a fraction of the FOV. Default 0.01.</summary>
    public float MatchRadius { get; set; } = 0.01f;

    /// <summary>False-positive probability budget for accepting a solution. Default 1e-5.</summary>
    public double MatchThreshold { get; set; } = 1e-5;

    /// <summary>Wall-clock timeout in milliseconds; null = none. Default 5000.</summary>
    public ulong? SolveTimeoutMs { get; set; } = 5000;

    // ── Lost-in-space pattern search ──

    /// <summary>
    /// Maximum acceptable FOV error in radians; null = no FOV filtering. When set, the solver sweeps
    /// FOV values across <c>estimate ± error</c> and rejects matches implying a FOV outside it.
    /// </summary>
    public float? FovMaxErrorRad { get; set; }

    /// <summary>Maximum edge-ratio error for matching; null = the database value (values below it are clamped up).</summary>
    public float? MatchMaxError { get; set; }

    /// <summary>
    /// Maximum number of image 4-star patterns the lost-in-space search tests before giving up with
    /// <see cref="SolveStatus.Timeout"/>; null = unbounded. Default <see cref="DefaultMaxPatternsChecked"/>.
    /// </summary>
    public ulong? MaxPatternsChecked { get; set; } = DefaultMaxPatternsChecked;

    /// <summary>Number of brightest pattern-eligible centroids the search forms patterns from (at least 4). Default 24.</summary>
    public uint PatternCheckingStars { get; set; } = DefaultPatternCheckingStars;

    // ── Tracking (inert unless AttitudeHint is set) ──

    /// <summary>Optional attitude hint (ICRS→camera, like <see cref="Solution.Quaternion"/>); selects tracking mode.</summary>
    public QuaternionF? AttitudeHint { get; set; }

    /// <summary>Angular uncertainty (radians) of <see cref="AttitudeHint"/>. Default 1°.</summary>
    public float HintUncertaintyRad { get; set; } = RustMath.ToRadians(1.0f);

    /// <summary>When true, a failed hinted solve does not fall back to lost-in-space.</summary>
    public bool StrictHint { get; set; }

    // ── Stellar aberration (both modes) ──

    /// <summary>Observer barycentric velocity in km/s (ICRS); null = no aberration correction.</summary>
    public Vector3D? ObserverVelocityKmS { get; set; }

    /// <summary>Estimated horizontal FOV in radians, from the camera model (<c>fov_rad() as f32</c>).</summary>
    public float FovEstimateRad => (float)CameraModel.FovRad();

    /// <summary>Image width in pixels (from the camera model).</summary>
    public uint ImageWidth => CameraModel.ImageWidth;

    /// <summary>Image height in pixels (from the camera model).</summary>
    public uint ImageHeight => CameraModel.ImageHeight;

    /// <summary>Pixel scale (rad/px) <c>1/f</c> as f32, or 0 for the unconfigured placeholder model.</summary>
    internal float PixelScale() =>
        CameraModel.ImageWidth > 0 && CameraModel.FocalLengthPx > 0.0 ? (float)CameraModel.PixelScale() : 0.0f;

    /// <summary>Check that this configuration can produce a meaningful solve (tetra3's rules).</summary>
    /// <exception cref="PlateSolveException">Kind <see cref="PlateSolveErrorKind.InvalidInput"/>, naming the first offending field.</exception>
    public void Validate()
    {
        if (!TryValidate(out string? error)) throw PlateSolveException.InvalidInput(error);
    }

    /// <summary><see cref="Validate"/> without the exception (allocation-free when the config is valid).</summary>
    internal bool TryValidate([NotNullWhen(false)] out string? error)
    {
        if (!CameraModel.TryValidate(out error)) return false;
        if (!(float.IsFinite(MatchRadius) && MatchRadius > 0.0f))
        {
            error = $"match_radius must be finite and > 0, got {MatchRadius}";
            return false;
        }
        if (!(double.IsFinite(MatchThreshold) && MatchThreshold > 0.0))
        {
            error = $"match_threshold must be finite and > 0, got {MatchThreshold}";
            return false;
        }
        if (FovMaxErrorRad is float fe && !(float.IsFinite(fe) && fe >= 0.0f))
        {
            error = $"fov_max_error_rad must be finite and >= 0, got {fe}";
            return false;
        }
        if (MatchMaxError is float me && !(float.IsFinite(me) && me > 0.0f))
        {
            error = $"match_max_error must be finite and > 0, got {me}";
            return false;
        }
        if (MaxPatternsChecked == 0)
        {
            error = "max_patterns_checked must be > 0 (None = unbounded)";
            return false;
        }
        if (PatternCheckingStars < Solver.Pattern.PatternSize)
        {
            error = $"pattern_checking_stars must be >= {Solver.Pattern.PatternSize} (a 4-star pattern needs 4 stars), got {PatternCheckingStars}";
            return false;
        }
        if (ObserverVelocityKmS is Vector3D v && !(double.IsFinite(v.X) && double.IsFinite(v.Y) && double.IsFinite(v.Z)))
        {
            error = $"observer_velocity_km_s components must be finite, got [{v.X}, {v.Y}, {v.Z}]";
            return false;
        }
        if (AttitudeHint.HasValue && !(float.IsFinite(HintUncertaintyRad) && HintUncertaintyRad > 0.0f))
        {
            error = $"hint_uncertainty_rad must be finite and > 0, got {HintUncertaintyRad}";
            return false;
        }
        error = null;
        return true;
    }
}
