// Ported to C# from tetra3 0.14.0 (src/distortion/polynomial.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Diagnostics.CodeAnalysis;
using Tetra3Sharp.Numerics;

namespace Tetra3Sharp;

/// <summary>
/// SIP-like polynomial distortion with independent x and y correction terms:
/// <code>
/// x_d = x + s·Σ A_pq·(x/s)^p·(y/s)^q     (0 ≤ p+q ≤ order)
/// y_d = y + s·Σ B_pq·(x/s)^p·(y/s)^q
/// </code>
/// with <c>s</c> = <see cref="Scale"/> (typically half the image width). Order 0 is an optical-centre
/// shift, order 1 residual scale and rotation, order 2 and up the distortion proper; unlike the
/// radial model it captures tangential and decentering effects. Undistortion is Newton iteration
/// on the forward polynomial.
/// </summary>
/// <remarks>
/// <para>
/// Coefficients are stored flat, in order of increasing <c>p + q</c>, then decreasing <c>p</c>:
/// (0,0), (1,0), (0,1), (2,0), (1,1), (0,2), …. <see cref="ApCoeffs"/> and <see cref="BpCoeffs"/>
/// are legacy inverse coefficients, zero in every model tetra3 builds and kept only so saved files
/// keep their layout.
/// </para>
/// <para>References: Shupe et al. (2005), ASP Conf. Ser. 347: 491 (the SIP convention).</para>
/// </remarks>
public sealed class PolynomialDistortion : Distortion
{
    /// <summary>
    /// <c>MAX_POLY_ORDER</c>: the largest order the constructors and <see cref="Distortion.Validate"/>
    /// accept.
    /// </summary>
    public const uint MaxPolyOrder = 12;

    private readonly double[] _a;
    private readonly double[] _b;
    private readonly double[] _ap;
    private readonly double[] _bp;

    /// <summary>
    /// <c>PolynomialDistortion::new</c>: a model from the forward coefficients (copied), each exactly
    /// <see cref="NumCoeffs"/>(<paramref name="order"/>) long; the legacy inverse coefficients are
    /// zero. The scale and coefficient values are not checked (call <see cref="Distortion.Validate"/>).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="order"/> exceeds <see cref="MaxPolyOrder"/> (Rust panics).</exception>
    /// <exception cref="ArgumentException">A coefficient count is not <c>NumCoeffs(order)</c> (Rust panics).</exception>
    public PolynomialDistortion(uint order, double scale, ReadOnlySpan<double> aCoeffs, ReadOnlySpan<double> bCoeffs)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(order, MaxPolyOrder);
        int n = (int)NumCoeffs(order);
        if (aCoeffs.Length != n) throw new ArgumentException("a_coeffs length mismatch", nameof(aCoeffs));
        if (bCoeffs.Length != n) throw new ArgumentException("b_coeffs length mismatch", nameof(bCoeffs));
        Order = order;
        Scale = scale;
        _a = aCoeffs.ToArray();
        _b = bCoeffs.ToArray();
        _ap = new double[n];
        _bp = new double[n];
    }

    /// <summary>Every field as given, unchecked (the decoder and tests; arrays are not copied).</summary>
    internal PolynomialDistortion(uint order, double scale, double[] a, double[] b, double[] ap, double[] bp)
    {
        Order = order;
        Scale = scale;
        _a = a;
        _b = b;
        _ap = ap;
        _bp = bp;
    }

    /// <summary><c>zero</c>: the identity model of the given order.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="order"/> exceeds <see cref="MaxPolyOrder"/> (Rust panics).</exception>
    public static PolynomialDistortion Zero(uint order, double scale)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(order, MaxPolyOrder);
        int n = (int)NumCoeffs(order);
        return new PolynomialDistortion(order, scale, new double[n], new double[n], new double[n], new double[n]);
    }

    /// <summary>Polynomial order (2–6 in practice).</summary>
    public uint Order { get; }

    /// <summary>Normalisation scale: coordinates are divided by it before evaluation. Typically width / 2.</summary>
    public double Scale { get; }

    /// <summary>Forward A coefficients (x correction, ideal → distorted), normalised coordinates.</summary>
    public ReadOnlySpan<double> ACoeffs => _a;

    /// <summary>Forward B coefficients (y correction, ideal → distorted), normalised coordinates.</summary>
    public ReadOnlySpan<double> BCoeffs => _b;

    /// <summary>Legacy inverse AP coefficients (zero in models tetra3 builds).</summary>
    public ReadOnlySpan<double> ApCoeffs => _ap;

    /// <summary>Legacy inverse BP coefficients (zero in models tetra3 builds).</summary>
    public ReadOnlySpan<double> BpCoeffs => _bp;

    /// <summary>Coefficients per axis (the Python binding's <c>num_coeffs</c> property): the length of <see cref="ACoeffs"/>.</summary>
    public int CoeffsPerAxis => _a.Length;

    /// <summary>
    /// <c>num_coeffs</c>: <c>(order + 1)(order + 2) / 2</c> terms for <c>0 ≤ p+q ≤ order</c>. Computed
    /// wide, so a huge order cannot wrap to a small count.
    /// </summary>
    public static ulong NumCoeffs(uint order)
    {
        UInt128 o = order;
        UInt128 n = (o + 1) * (o + 2) / 2;
        return n > ulong.MaxValue ? ulong.MaxValue : (ulong)n;
    }

    /// <inheritdoc/>
    public override (double X, double Y) Distort(double x, double y)
    {
        double u = x / Scale;
        double v = y / Scale;
        double dx = EvalPoly(_a, Order, u, v);
        double dy = EvalPoly(_b, Order, u, v);
        return (x + (dx * Scale), y + (dy * Scale));
    }

    /// <summary>
    /// <c>undistort</c>: up to 8 Newton steps on the forward polynomial from <c>(x_d, y_d)</c>, stopping
    /// at a residual below 1e-9 px or a singular (or non-finite) Jacobian. Exact up to the forward
    /// polynomial's expressiveness.
    /// </summary>
    public override (double X, double Y) Undistort(double x, double y)
    {
        const int MaxIter = 8;
        const double TolPx = 1e-9;
        double xd = x;
        double yd = y;
        for (int iter = 0; iter < MaxIter; iter++)
        {
            double u = x / Scale;
            double v = y / Scale;
            (double aVal, double daDu, double daDv) = EvalPolyWithGrad(_a, Order, u, v);
            (double bVal, double dbDu, double dbDv) = EvalPolyWithGrad(_b, Order, u, v);

            double fx = x + (aVal * Scale);
            double fy = y + (bVal * Scale);
            double rx = fx - xd;
            double ry = fy - yd;
            if ((rx * rx) + (ry * ry) < TolPx * TolPx) break;

            double j11 = 1.0 + daDu;
            double j12 = daDv;
            double j21 = dbDu;
            double j22 = 1.0 + dbDv;
            double det = (j11 * j22) - (j12 * j21);
            if (!double.IsFinite(det) || Math.Abs(det) < 1e-15) break;
            double invDet = 1.0 / det;
            x -= invDet * ((j22 * rx) - (j12 * ry));
            y -= invDet * ((-j21 * rx) + (j11 * ry));
        }
        return (x, y);
    }

    internal override bool TryValidate([NotNullWhen(false)] out string? error)
    {
        if (Order > MaxPolyOrder)
        {
            error = $"PolynomialDistortion: order must be <= {MaxPolyOrder}, got {Order}";
            return false;
        }
        ulong n = NumCoeffs(Order);
        if (!CheckCoeffs("a_coeffs", _a, n, Order, out error)) return false;
        if (!CheckCoeffs("b_coeffs", _b, n, Order, out error)) return false;
        if (!(double.IsFinite(Scale) && Scale > 0.0))
        {
            error = $"PolynomialDistortion: scale must be finite and > 0, got {Scale}";
            return false;
        }
        error = null;
        return true;
    }

    private static bool CheckCoeffs(string name, double[] coeffs, ulong n, uint order, [NotNullWhen(false)] out string? error)
    {
        if ((ulong)coeffs.Length != n)
        {
            error = $"PolynomialDistortion: {name} has {coeffs.Length} coefficients, order {order} requires {n}";
            return false;
        }
        foreach (double c in coeffs)
        {
            if (!double.IsFinite(c))
            {
                error = $"PolynomialDistortion: {name} contains a non-finite coefficient";
                return false;
            }
        }
        error = null;
        return true;
    }

    /// <inheritdoc/>
    public override bool Equals(Distortion? other) =>
        other is PolynomialDistortion o && Order == o.Order && Scale.Equals(o.Scale)
        && _a.AsSpan().SequenceEqual(o._a) && _b.AsSpan().SequenceEqual(o._b)
        && _ap.AsSpan().SequenceEqual(o._ap) && _bp.AsSpan().SequenceEqual(o._bp);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var h = new HashCode();
        h.Add(Order);
        h.Add(Scale);
        foreach (double c in _a) h.Add(c);
        foreach (double c in _b) h.Add(c);
        return h.ToHashCode();
    }

    /// <inheritdoc/>
    public override string ToString() => FormattableString.Invariant($"PolynomialDistortion(order={Order}, scale={Scale:F1}, num_coeffs={_a.Length})");

    // ── Polynomial term helpers ──

    /// <summary><c>coeff_index</c>: the flat index of the (p, q) term.</summary>
    internal static int CoeffIndex(uint p, uint q)
    {
        uint s = p + q;
        return (int)(s * (s + 1) / 2) + (int)(s - p);
    }

    /// <summary><c>term_pairs</c>: every (p, q) with <c>p + q ≤ order</c>, in coefficient order.</summary>
    internal static (uint P, uint Q)[] TermPairs(uint order)
    {
        var pairs = new (uint P, uint Q)[(int)NumCoeffs(order)];
        int k = 0;
        for (uint s = 0; s <= order; s++)
        {
            for (uint p = s + 1; p-- > 0;) pairs[k++] = (p, s - p);
        }
        return pairs;
    }

    /// <summary><c>eval_poly</c>: <c>Σ c_i·x^p_i·y^q_i</c>, with <c>powi</c> powers.</summary>
    internal static double EvalPoly(ReadOnlySpan<double> coeffs, uint order, double x, double y)
    {
        double result = 0.0;
        int idx = 0;
        for (uint s = 0; s <= order; s++)
        {
            for (uint p = s + 1; p-- > 0;)
            {
                uint q = s - p;
                result += coeffs[idx] * RustMath.Powi(x, (int)p) * RustMath.Powi(y, (int)q);
                idx++;
            }
        }
        return result;
    }

    /// <summary><c>eval_poly_with_grad</c>: the polynomial value and its partial derivatives in x and y.</summary>
    private static (double Value, double DfDx, double DfDy) EvalPolyWithGrad(ReadOnlySpan<double> coeffs, uint order, double x, double y)
    {
        double value = 0.0;
        double dfDx = 0.0;
        double dfDy = 0.0;
        int idx = 0;
        for (uint s = 0; s <= order; s++)
        {
            for (uint p = s + 1; p-- > 0;)
            {
                uint q = s - p;
                double c = coeffs[idx];
                double xp = RustMath.Powi(x, (int)p);
                double yq = RustMath.Powi(y, (int)q);
                value += c * xp * yq;
                if (p > 0) dfDx += c * p * RustMath.Powi(x, (int)p - 1) * yq;
                if (q > 0) dfDy += c * q * xp * RustMath.Powi(y, (int)q - 1);
                idx++;
            }
        }
        return (value, dfDx, dfDy);
    }
}
