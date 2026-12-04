namespace Tetra3Sharp.LinearAlgebra;

/// <summary>The result of a successful <see cref="LevenbergMarquardt.TrySolve"/>.</summary>
/// <param name="X">The approximate minimiser of <c>0.5·‖r(x)‖²</c>.</param>
/// <param name="Cost">The final cost <c>0.5·‖r(x)‖²</c>.</param>
/// <param name="GradNorm">The gradient norm <c>‖Jᵀr‖</c> of the last iteration.</param>
/// <param name="Iterations">Iterations performed.</param>
/// <param name="REvals">Residual evaluations.</param>
/// <param name="JEvals">Jacobian evaluations.</param>
internal readonly record struct LeastSquaresResult(double[] X, double Cost, double GradNorm, int Iterations, int REvals, int JEvals);
