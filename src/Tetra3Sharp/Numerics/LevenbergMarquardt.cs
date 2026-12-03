// Ported to C# from numeris 0.6.0 (src/optim/dyn_optim.rs), MIT; modified by Kyle Downs, 2026.

namespace Tetra3Sharp.Numerics;

/// <summary>
/// numeris's dynamically sized Levenberg–Marquardt (<c>least_squares_lm_dyn</c>) and the
/// forward-difference Jacobian (<c>finite_difference_jacobian_dyn</c>).
/// </summary>
/// <remarks>
/// C# differences: <c>Result&lt;_, OptimError&gt;</c> becomes a <c>Try</c> method with an
/// <see cref="OptimError"/> out parameter. Vectors are <c>double[]</c>. tetra3 supplies an
/// analytic Jacobian; the finite-difference one is ported to check it in tests.
/// </remarks>
internal static class LevenbergMarquardt
{
    /// <summary>
    /// <c>least_squares_lm_dyn</c>: minimise <c>0.5·‖r(x)‖²</c> with damped normal equations
    /// <c>(JᵀJ + μI)·δ = −Jᵀr</c> and a trust-region gain ratio. Converges on the gradient norm, the
    /// relative step or the relative cost change; fails with <see cref="OptimError.MaxIterations"/>
    /// (the iterate is discarded, as in numeris) or <see cref="OptimError.Singular"/>.
    /// </summary>
    public static bool TrySolve(
        Func<double[], double[]> residual,
        Func<double[], DynMatrix> jacobian,
        ReadOnlySpan<double> x0,
        in LmSettings settings,
        out LeastSquaresResultDyn result,
        out OptimError error)
    {
        int n = x0.Length;
        double[] x = x0.ToArray();
        double[] r = residual(x);
        int rEvals = 1;
        int jEvals = 0;

        const double Half = 1.0 / (1.0 + 1.0);
        double cost = DynVector.Dot(r, r) * Half;
        double mu = settings.MuInit;

        for (int iter = 0; iter < settings.MaxIter; iter++)
        {
            DynMatrix j = jacobian(x);
            jEvals++;
            if (j.NRows != r.Length) throw new InvalidOperationException("jacobian rows must match residual length");
            if (j.NCols != n) throw new InvalidOperationException("jacobian cols must match x length");

            DynMatrix jtj = j.Transpose() * j;
            double[] g = MattVec(j, r);
            double gNorm = DynVector.Norm(g);

            if (gNorm < settings.GradTol)
            {
                result = new LeastSquaresResultDyn(x, cost, gNorm, iter, rEvals, jEvals);
                error = OptimError.None;
                return true;
            }

            var negG = new double[n];
            for (int i = 0; i < n; i++) negG[i] = 0.0 - g[i];
            if (!TrySolveDamped(jtj, mu, negG, out double[] delta))
            {
                result = default;
                error = OptimError.Singular;
                return false;
            }

            var xNew = new double[n];
            for (int i = 0; i < n; i++) xNew[i] = x[i] + delta[i];
            double[] rNew = residual(xNew);
            rEvals++;
            double costNew = DynVector.Dot(rNew, rNew) * Half;

            // Predicted reduction: δᵀ(μ·δ − g).
            var muDeltaMinusG = new double[n];
            for (int i = 0; i < n; i++) muDeltaMinusG[i] = (delta[i] * mu) - g[i];
            double predicted = DynVector.Dot(delta, muDeltaMinusG);

            if (predicted > 0.0 && Math.Abs(predicted) >= RustMath.F64Epsilon * Math.Abs(cost))
            {
                double actual = cost - costNew;
                double gainRatio = actual / predicted;
                if (gainRatio > 0.0)
                {
                    x = xNew;
                    r = rNew;
                    cost = costNew;
                    mu = RustMath.Max(mu * settings.MuDecrease, settings.MuMin);

                    if (DynVector.Norm(delta) < settings.XTol * (1.0 + DynVector.Norm(x)) ||
                        Math.Abs(actual) < settings.FTol * (1.0 + Math.Abs(cost)))
                    {
                        result = new LeastSquaresResultDyn(x, cost, gNorm, iter + 1, rEvals, jEvals);
                        error = OptimError.None;
                        return true;
                    }
                }
                else
                {
                    mu = RustMath.Min(mu * settings.MuIncrease, settings.MuMax);
                }
            }
            else
            {
                mu = RustMath.Min(mu * settings.MuIncrease, settings.MuMax);
            }
        }

        result = default;
        error = OptimError.MaxIterations;
        return false;
    }

    /// <summary><c>solve_damped_dyn</c>: <c>(A + μI)·x = b</c> by Cholesky, falling back to LU.</summary>
    private static bool TrySolveDamped(DynMatrix a, double mu, double[] b, out double[] x)
    {
        int n = a.NRows;
        DynMatrix damped = a.Clone();
        for (int i = 0; i < n; i++) damped[i, i] += mu;
        if (damped.TryCholesky(out DynCholesky chol, out _))
        {
            x = chol.Solve(b);
            return true;
        }
        if (damped.TryLu(out DynLu lu, out _))
        {
            x = lu.Solve(b);
            return true;
        }
        x = [];
        return false;
    }

    /// <summary><c>matt_vec</c>: <c>mᵀ·v</c>, one sequential sum per column.</summary>
    private static double[] MattVec(DynMatrix m, ReadOnlySpan<double> v)
    {
        var output = new double[m.NCols];
        for (int j = 0; j < m.NCols; j++)
        {
            double s = 0.0;
            for (int i = 0; i < m.NRows; i++) s += m[i, j] * v[i];
            output[j] = s;
        }
        return output;
    }

    /// <summary>
    /// <c>finite_difference_jacobian_dyn</c>: forward differences with step
    /// <c>h_j = √ε·max(|x_j|, 1)</c> (<c>fd_step</c>).
    /// </summary>
    public static DynMatrix FiniteDifferenceJacobian(Func<double[], double[]> f, ReadOnlySpan<double> x)
    {
        double[] xp = x.ToArray();
        double[] f0 = f(xp);
        int n = x.Length;
        int m = f0.Length;
        DynMatrix jac = DynMatrix.Zeros(m, n);
        double sqrtEps = Math.Sqrt(RustMath.F64Epsilon);
        for (int j = 0; j < n; j++)
        {
            double h = sqrtEps * RustMath.Max(Math.Abs(x[j]), 1.0);
            xp[j] = x[j] + h;
            double[] fp = f(xp);
            xp[j] = x[j];
            for (int i = 0; i < m; i++) jac[i, j] = (fp[i] - f0[i]) / h;
        }
        return jac;
    }
}
