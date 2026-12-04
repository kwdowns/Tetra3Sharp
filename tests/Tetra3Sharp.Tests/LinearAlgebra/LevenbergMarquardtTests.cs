using Tetra3Sharp.LinearAlgebra;
using Xunit;

namespace Tetra3Sharp.Tests.LinearAlgebra;

/// <summary>numeris's <c>least_squares_lm_dyn</c> tests.</summary>
public sealed class LevenbergMarquardtTests
{
    private const double LooseTol = 1e-4;

    private static readonly double[] T = [0.0, 1.0, 2.0, 3.0, 4.0];
    private static readonly double[] YData = [2.0, 2.7, 3.65, 4.95, 6.7];

    private static double[] ExpResidual(double[] x)
    {
        var r = new double[5];
        for (int i = 0; i < 5; i++) r[i] = (x[0] * Math.Exp(x[1] * T[i])) - YData[i];
        return r;
    }

    private static DenseMatrix ExpJacobian(double[] x)
    {
        DenseMatrix j = DenseMatrix.Zeros(5, 2);
        for (int i = 0; i < 5; i++)
        {
            double e = Math.Exp(x[1] * T[i]);
            j[i, 0] = e;
            j[i, 1] = x[0] * T[i] * e;
        }
        return j;
    }

    [Fact]
    public void LmDynExponentialFit()
    {
        Assert.True(LevenbergMarquardt.TrySolve(ExpResidual, ExpJacobian, [1.0, 0.1], new LevenbergMarquardtSettings(), out LeastSquaresResult r, out _));
        Assert.True(r.Cost < 0.1, $"dyn lm exp cost = {r.Cost}");
    }

    [Fact]
    public void LmDynCircleFit()
    {
        double[] angles = [0.0, 1.0, 2.0, 3.0, 4.0, 5.0];
        var px = new double[6];
        var py = new double[6];
        for (int i = 0; i < 6; i++)
        {
            px[i] = 1.0 + (2.0 * Math.Cos(angles[i]));
            py[i] = 1.0 + (2.0 * Math.Sin(angles[i]));
        }
        double[] Residual(double[] x)
        {
            var r = new double[6];
            for (int i = 0; i < 6; i++)
            {
                double dx = px[i] - x[0];
                double dy = py[i] - x[1];
                r[i] = Math.Sqrt((dx * dx) + (dy * dy)) - x[2];
            }
            return r;
        }
        DenseMatrix Jacobian(double[] x)
        {
            DenseMatrix j = DenseMatrix.Zeros(6, 3);
            for (int i = 0; i < 6; i++)
            {
                double dx = px[i] - x[0];
                double dy = py[i] - x[1];
                double d = Math.Sqrt((dx * dx) + (dy * dy));
                j[i, 0] = -dx / d;
                j[i, 1] = -dy / d;
                j[i, 2] = -1.0;
            }
            return j;
        }
        Assert.True(LevenbergMarquardt.TrySolve(Residual, Jacobian, [0.0, 0.0, 1.0], new LevenbergMarquardtSettings(), out LeastSquaresResult r, out _));
        Assert.True(Math.Abs(r.X[0] - 1.0) < LooseTol);
        Assert.True(Math.Abs(r.X[1] - 1.0) < LooseTol);
        Assert.True(Math.Abs(r.X[2] - 2.0) < LooseTol);
    }

    [Fact]
    public void LmDynWithNumericalJacobian()
    {
        Assert.True(LevenbergMarquardt.TrySolve(
            ExpResidual, x => LevenbergMarquardt.FiniteDifferenceJacobian(ExpResidual, x), [1.0, 0.1], new LevenbergMarquardtSettings(), out LeastSquaresResult r, out _));
        Assert.True(r.Cost < 0.1, $"dyn lm numerical jac cost = {r.Cost}");
    }

    [Fact]
    public void MaxIterationsIsAnError()
    {
        Assert.False(LevenbergMarquardt.TrySolve(ExpResidual, ExpJacobian, [1.0, 0.1], new LevenbergMarquardtSettings { MaxIter = 1 }, out _, out OptimizationError error));
        Assert.Equal(OptimizationError.MaxIterations, error);
    }
}
