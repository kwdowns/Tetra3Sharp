using System.Numerics;

namespace Tetra3Sharp.LinearAlgebra;

/// <summary>
/// Conversions between a unit quaternion (Hamilton convention, held in <see cref="Quaternion"/>) and
/// the 3×3 rotation matrix it represents, acting on column vectors.
/// </summary>
/// <remarks>
/// <see cref="Quaternion.CreateFromRotationMatrix"/> takes the row-vector (transposed) matrix and
/// rounds differently in its non-trace branches; <see cref="Matrix4x4.CreateFromQuaternion"/> also
/// uses the transposed layout. These scalar conversions keep the rounding fixed on every runtime.
/// </remarks>
internal static class QuaternionMath
{
    /// <summary>
    /// The quaternion of rotation matrix <paramref name="m"/>: a branch on the trace, then on the
    /// largest diagonal element (Shepperd's method).
    /// </summary>
    public static Quaternion FromRotationMatrix(in Float3x3 m)
    {
        float trace = m.M00 + m.M11 + m.M22;
        const float one = 1f;
        float quarter = one / (one + one + one + one);
        float half = one / (one + one);

        if (trace > 0f)
        {
            float s = MathF.Sqrt(trace + one);
            float w = s * half;
            float k = half / s;
            return Create(
                w,
                (m.M21 - m.M12) * k,
                (m.M02 - m.M20) * k,
                (m.M10 - m.M01) * k);
        }
        else if (m.M00 >= m.M11 && m.M00 >= m.M22)
        {
            float s = MathF.Sqrt((one + m.M00 - m.M11 - m.M22) * quarter);
            float k = quarter / s;
            return Create(
                (m.M21 - m.M12) * k,
                s,
                (m.M01 + m.M10) * k,
                (m.M02 + m.M20) * k);
        }
        else if (m.M11 >= m.M22)
        {
            float s = MathF.Sqrt((one - m.M00 + m.M11 - m.M22) * quarter);
            float k = quarter / s;
            return Create(
                (m.M02 - m.M20) * k,
                (m.M01 + m.M10) * k,
                s,
                (m.M12 + m.M21) * k);
        }
        else
        {
            float s = MathF.Sqrt((one - m.M00 - m.M11 + m.M22) * quarter);
            float k = quarter / s;
            return Create(
                (m.M10 - m.M01) * k,
                (m.M02 + m.M20) * k,
                (m.M12 + m.M21) * k,
                s);
        }
    }

    /// <summary>The rotation matrix of <paramref name="q"/> (assumed unit), acting on column vectors.</summary>
    public static Float3x3 ToRotationMatrix(in Quaternion q)
    {
        const float two = 1f + 1f;
        float w = q.W, x = q.X, y = q.Y, z = q.Z;

        float xx = x * x;
        float yy = y * y;
        float zz = z * z;
        float xy = x * y;
        float xz = x * z;
        float yz = y * z;
        float wx = w * x;
        float wy = w * y;
        float wz = w * z;

        return new Float3x3(
            1f - (two * (yy + zz)), two * (xy - wz), two * (xz + wy),
            two * (xy + wz), 1f - (two * (xx + zz)), two * (yz - wx),
            two * (xz - wy), two * (yz + wx), 1f - (two * (xx + yy)));
    }

    /// <summary>A quaternion from scalar-first components (<see cref="Quaternion"/>'s constructor takes <c>(x, y, z, w)</c>).</summary>
    public static Quaternion Create(float w, float x, float y, float z) => new(x, y, z, w);
}
