using System.Numerics;
using System.Globalization;
using Tetra3Sharp.LinearAlgebra;

namespace Tetra3Sharp;

// The tetra3rs Python binding's solve_from_centroids arguments (python/src/solver_database.rs and
// helpers.rs): angles in degrees, the pinhole-model checks, and the attitude hint given as a
// quaternion to normalise or as a rotation matrix. Each degree value is converted as the binding
// converts it: rounded to f32, then f32::to_radians.
public sealed partial class SolveConfig
{
    /// <summary>
    /// The binding's pinhole configuration (<c>fov_estimate_deg</c> with <c>image_width</c> /
    /// <c>image_height</c>, no camera model): <see cref="Create"/> with
    /// <c>(fov_estimate_deg as f32).to_radians()</c>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The f32 FOV in radians is not finite or not in (0, π) (checked in f64, as the binding does), or
    /// an image dimension is zero.
    /// </exception>
    public static SolveConfig CreateDeg(double fovEstimateDeg, uint imageWidth, uint imageHeight)
    {
        float fovRad = FloatMath.ToRadians((float)fovEstimateDeg);
        if (!(float.IsFinite(fovRad) && fovRad > 0.0f && (double)fovRad < Math.PI))
        {
            throw new ArgumentOutOfRangeException(
                nameof(fovEstimateDeg), fovEstimateDeg, $"fov_estimate must be in (0, 180) degrees, got {FormatPlainDecimal(fovRad)} rad");
        }
        if (imageWidth == 0 || imageHeight == 0)
        {
            throw new ArgumentOutOfRangeException(
                imageWidth == 0 ? nameof(imageWidth) : nameof(imageHeight),
                $"image dimensions must be non-zero, got {imageWidth}x{imageHeight}");
        }
        return Create(fovRad, imageWidth, imageHeight);
    }

    /// <summary>The camera model's FOV estimate in degrees (<see cref="FovEstimateRad"/>, <c>f32::to_degrees</c>).</summary>
    public double FovEstimateDeg => FloatMath.ToDegrees(FovEstimateRad);

    /// <summary>
    /// <see cref="FovMaxErrorRad"/> in degrees (<c>fov_max_error_deg</c>). Setting rounds to f32 and
    /// converts with <c>f32::to_radians</c>; null means no FOV filtering.
    /// </summary>
    public double? FovMaxErrorDeg
    {
        get => FovMaxErrorRad is float r ? FloatMath.ToDegrees(r) : null;
        set => FovMaxErrorRad = value is double d ? FloatMath.ToRadians((float)d) : null;
    }

    /// <summary>
    /// <see cref="HintUncertaintyRad"/> in degrees (<c>hint_uncertainty_deg</c>). Setting rounds to f32
    /// and converts with <c>f32::to_radians</c>.
    /// </summary>
    public double HintUncertaintyDeg
    {
        get => FloatMath.ToDegrees(HintUncertaintyRad);
        set => HintUncertaintyRad = FloatMath.ToRadians((float)value);
    }

    /// <summary>
    /// Set <see cref="AttitudeHint"/> from a <c>[w, x, y, z]</c> quaternion (Hamilton, scalar first,
    /// ICRS→camera) as the binding does: each component divided by the f64 norm, then rounded to f32.
    /// </summary>
    /// <exception cref="ArgumentException">The norm is not finite or not above 1e-9.</exception>
    public void SetAttitudeHint(double w, double x, double y, double z)
    {
        double n = Math.Sqrt((w * w) + (x * x) + (y * y) + (z * z));
        if (!(double.IsFinite(n) && n > 1e-9))
        {
            throw new ArgumentException("attitude_hint quaternion has a near-zero or non-finite norm");
        }
        AttitudeHint = new Quaternion((float)(x / n), (float)(y / n), (float)(z / n), (float)(w / n));
    }

    /// <summary>
    /// Set <see cref="AttitudeHint"/> from a 3×3 ICRS→camera rotation matrix (like
    /// <see cref="Solution.RotationMatrixIcrsToCamera"/>), as the binding does: the columns must be
    /// orthonormal to 1e-3 (every <c>Mᵀ·M</c> element within 1e-3 of the identity, checked in f64);
    /// the matrix is then rounded to f32 and converted to a quaternion (Shepperd's method).
    /// The determinant is not checked.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="rotation"/> is null.</exception>
    /// <exception cref="ArgumentException">The matrix is not 3×3, or not orthonormal.</exception>
    public void SetAttitudeHint(double[,] rotation)
    {
        ArgumentNullException.ThrowIfNull(rotation);
        if (rotation.GetLength(0) != 3 || rotation.GetLength(1) != 3)
        {
            throw new ArgumentException(
                $"attitude_hint 2D array must have shape (3, 3), got [{rotation.GetLength(0)}, {rotation.GetLength(1)}]", nameof(rotation));
        }
        AttitudeHint = HintFromMatrix(
            rotation[0, 0], rotation[0, 1], rotation[0, 2],
            rotation[1, 0], rotation[1, 1], rotation[1, 2],
            rotation[2, 0], rotation[2, 1], rotation[2, 2]);
    }

    /// <summary><see cref="SetAttitudeHint(double[,])"/> from an f32 matrix (widened to f64 for the check).</summary>
    /// <exception cref="ArgumentException">The matrix is not orthonormal.</exception>
    public void SetAttitudeHint(in Matrix3F rotation) =>
        AttitudeHint = HintFromMatrix(
            rotation.M00, rotation.M01, rotation.M02,
            rotation.M10, rotation.M11, rotation.M12,
            rotation.M20, rotation.M21, rotation.M22);

    /// <summary>Rust's <c>Display</c> of an f32: shortest round-trip digits, never in exponent form.</summary>
    internal static string FormatPlainDecimal(float v)
    {
        if (float.IsNaN(v)) return "NaN";
        if (float.IsInfinity(v)) return v > 0 ? "inf" : "-inf";
        string r = v.ToString("R", CultureInfo.InvariantCulture);
        int e = r.IndexOf('E', StringComparison.Ordinal);
        if (e < 0) return r;
        bool negative = r[0] == '-';
        string mantissa = r[(negative ? 1 : 0)..e];
        int exp = int.Parse(r.AsSpan(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        int dot = mantissa.IndexOf('.', StringComparison.Ordinal);
        string digits = dot < 0 ? mantissa : mantissa.Remove(dot, 1);
        int point = (dot < 0 ? mantissa.Length : dot) + exp; // digits before the decimal point
        string body = point <= 0
            ? "0." + new string('0', -point) + digits
            : point >= digits.Length ? digits + new string('0', point - digits.Length) : digits[..point] + "." + digits[point..];
        return negative ? "-" + body : body;
    }

    private static Quaternion HintFromMatrix(
        double m00, double m01, double m02,
        double m10, double m11, double m12,
        double m20, double m21, double m22)
    {
        ReadOnlySpan<double> m = [m00, m01, m02, m10, m11, m12, m20, m21, m22];
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 3; j++)
            {
                // Iterator::sum over k (f64), left to right.
                double dot = -0.0;
                for (int k = 0; k < 3; k++) dot += m[(k * 3) + i] * m[(k * 3) + j];
                double expected = i == j ? 1.0 : 0.0;
                if (!double.IsFinite(dot) || Math.Abs(dot - expected) > 1e-3)
                {
                    throw new ArgumentException(
                        "attitude_hint 3x3 matrix is not orthonormal (columns must be orthonormal; expected a rotation matrix)");
                }
            }
        }
        var mf = new Float3x3((float)m00, (float)m01, (float)m02, (float)m10, (float)m11, (float)m12, (float)m20, (float)m21, (float)m22);
        return QuaternionMath.FromRotationMatrix(mf);
    }
}
