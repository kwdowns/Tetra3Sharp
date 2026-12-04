namespace Tetra3Sharp.LinearAlgebra;

/// <summary>
/// numeris's dynamically sized Levenberg–Marquardt (<c>least_squares_lm_dyn</c>) and the
/// forward-difference Jacobian (<c>finite_difference_jacobian_dyn</c>).
/// </summary>
/// <remarks>
/// C# differences: <c>Result&lt;_, OptimizationError&gt;</c> becomes a <c>Try</c> method with an
/// <see cref="OptimizationError"/> out parameter. Vectors are <c>double[]</c>. tetra3 supplies an
/// analytic Jacobian; the finite-difference one is ported to check it in tests.
/// </remarks>
internal static class LevenbergMarquardt
{
    /// <summary>
    /// <c>least_squares_lm_dyn</c>: minimise <c>0.5·‖r(x)‖²</c> with damped normal equations
    /// <c>(JᵀJ + μI)·δ = −Jᵀr</c> and a trust-region gain ratio. Converges on the gradient norm, the
    /// relative step or the relative cost change; fails with <see cref="OptimizationError.MaxIterations"/>
    /// (the iterate is discarded, as in numeris) or <see cref="OptimizationError.Singular"/>.
    /// </summary>
    public static bool TrySolve(
        Func<double[], double[]> residual,
        Func<double[], DenseMatrix> jacobian,
        ReadOnlySpan<double> x0,
        in LevenbergMarquardtSettings settings,
        out LeastSquaresResult result,
        out OptimizationError error)
    {
        int n = x0.Length;
        double[] x = x0.ToArray();
        double[] r = residual(x);
        int rEvals = 1;
        int jEvals = 0;

        const double Half = 1.0 / (1.0 + 1.0);
        double cost = DenseVector.Dot(r, r) * Half;
        double mu = settings.MuInit;

        for (int iter = 0; iter < settings.MaxIter; iter++)
        {
            DenseMatrix j = jacobian(x);
            jEvals++;
            if (j.NRows != r.Length) throw new InvalidOperationException("jacobian rows must match residual length");
            if (j.NCols != n) throw new InvalidOperationException("jacobian cols must match x length");

            DenseMatrix jtj = j.Transpose() * j;
            double[] g = MattVec(j, r);
            double gNorm = DenseVector.Norm(g);

            if (gNorm < settings.GradTol)
            {
                result = new LeastSquaresResult(x, cost, gNorm, iter, rEvals, jEvals);
                error = OptimizationError.None;
                return true;
            }

            var negG = new double[n];
            for (int i = 0; i < n; i++) negG[i] = 0.0 - g[i];
            if (!TrySolveDamped(jtj, mu, negG, out double[] delta))
            {
                result = default;
                error = OptimizationError.Singular;
                return false;
            }

            var xNew = new double[n];
            for (int i = 0; i < n; i++) xNew[i] = x[i] + delta[i];
            double[] rNew = residual(xNew);
            rEvals++;
            double costNew = DenseVector.Dot(rNew, rNew) * Half;

            // Predicted reduction: δᵀ(μ·δ − g).
            var muDeltaMinusG = new double[n];
            for (int i = 0; i < n; i++) muDeltaMinusG[i] = (delta[i] * mu) - g[i];
            double predicted = DenseVector.Dot(delta, muDeltaMinusG);

            if (predicted > 0.0 && Math.Abs(predicted) >= FloatMath.DoubleEpsilon * Math.Abs(cost))
            {
                double actual = cost - costNew;
                double gainRatio = actual / predicted;
                if (gainRatio > 0.0)
                {
                    x = xNew;
                    r = rNew;
                    cost = costNew;
                    mu = double.MaxNumber(mu * settings.MuDecrease, settings.MuMin);

                    if (DenseVector.Norm(delta) < settings.XTol * (1.0 + DenseVector.Norm(x)) ||
                        Math.Abs(actual) < settings.FTol * (1.0 + Math.Abs(cost)))
                    {
                        result = new LeastSquaresResult(x, cost, gNorm, iter + 1, rEvals, jEvals);
                        error = OptimizationError.None;
                        return true;
                    }
                }
                else
                {
                    mu = double.MinNumber(mu * settings.MuIncrease, settings.MuMax);
                }
            }
            else
            {
                mu = double.MinNumber(mu * settings.MuIncrease, settings.MuMax);
            }
        }

        result = default;
        error = OptimizationError.MaxIterations;
        return false;
    }

    /// <summary><c>solve_damped_dyn</c>: <c>(A + μI)·x = b</c> by Cholesky, falling back to LU.</summary>
    private static bool TrySolveDamped(DenseMatrix a, double mu, double[] b, out double[] x)
    {
        int n = a.NRows;
        DenseMatrix damped = a.Clone();
        for (int i = 0; i < n; i++) damped[i, i] += mu;
        if (damped.TryCholesky(out CholeskyDecomposition chol, out _))
        {
            x = chol.Solve(b);
            return true;
        }
        if (damped.TryLu(out LuDecomposition lu, out _))
        {
            x = lu.Solve(b);
            return true;
        }
        x = [];
        return false;
    }

    /// <summary><c>matt_vec</c>: <c>mᵀ·v</c>, one sequential sum per column.</summary>
    private static double[] MattVec(DenseMatrix m, ReadOnlySpan<double> v)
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
    public static DenseMatrix FiniteDifferenceJacobian(Func<double[], double[]> f, ReadOnlySpan<double> x)
    {
        double[] xp = x.ToArray();
        double[] f0 = f(xp);
        int n = x.Length;
        int m = f0.Length;
        DenseMatrix jac = DenseMatrix.Zeros(m, n);
        double sqrtEps = Math.Sqrt(FloatMath.DoubleEpsilon);
        for (int j = 0; j < n; j++)
        {
            double h = sqrtEps * double.MaxNumber(Math.Abs(x[j]), 1.0);
            xp[j] = x[j] + h;
            double[] fp = f(xp);
            xp[j] = x[j];
            for (int i = 0; i < m; i++) jac[i, j] = (fp[i] - f0[i]) / h;
        }
        return jac;
    }
}
