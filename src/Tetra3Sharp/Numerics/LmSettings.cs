// Ported to C# from numeris 0.6.0 (src/optim/levenberg_marquardt.rs), MIT; modified by Kyle Downs, 2026.

namespace Tetra3Sharp.Numerics;

/// <summary>numeris <c>LmSettings&lt;f64&gt;</c>: Levenberg–Marquardt tolerances and damping schedule.</summary>
internal readonly record struct LmSettings
{
    /// <summary><c>LmSettings::&lt;f64&gt;::default()</c>.</summary>
    public LmSettings()
    {
    }

    /// <summary>Convergence tolerance on the gradient norm <c>‖Jᵀr‖</c>.</summary>
    public double GradTol { get; init; } = 1e-8;

    /// <summary>Convergence tolerance on the relative step size.</summary>
    public double XTol { get; init; } = 1e-12;

    /// <summary>Convergence tolerance on the relative cost change.</summary>
    public double FTol { get; init; } = 1e-12;

    /// <summary>Maximum number of iterations.</summary>
    public int MaxIter { get; init; } = 100;

    /// <summary>Initial damping μ.</summary>
    public double MuInit { get; init; } = 1e-3;

    /// <summary>Damping factor on a rejected step.</summary>
    public double MuIncrease { get; init; } = 10.0;

    /// <summary>Damping factor on an accepted step.</summary>
    public double MuDecrease { get; init; } = 0.1;

    /// <summary>Smallest damping.</summary>
    public double MuMin { get; init; } = 1e-10;

    /// <summary>Largest damping.</summary>
    public double MuMax { get; init; } = 1e10;
}
