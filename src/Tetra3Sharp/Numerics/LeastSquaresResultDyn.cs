// Ported to C# from numeris 0.6.0 (src/optim/dyn_optim.rs), MIT; modified by Kyle Downs, 2026.

namespace Tetra3Sharp.Numerics;

/// <summary>numeris <c>LeastSquaresResultDyn&lt;f64&gt;</c>.</summary>
/// <param name="X">The approximate minimiser of <c>0.5·‖r(x)‖²</c>.</param>
/// <param name="Cost">The final cost <c>0.5·‖r(x)‖²</c>.</param>
/// <param name="GradNorm">The gradient norm <c>‖Jᵀr‖</c> of the last iteration.</param>
/// <param name="Iterations">Iterations performed.</param>
/// <param name="REvals">Residual evaluations.</param>
/// <param name="JEvals">Jacobian evaluations.</param>
internal readonly record struct LeastSquaresResultDyn(double[] X, double Cost, double GradNorm, int Iterations, int REvals, int JEvals);
