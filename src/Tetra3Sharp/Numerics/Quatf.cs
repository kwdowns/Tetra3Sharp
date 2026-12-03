// Ported to C# from numeris 0.6.0 (src/quaternion.rs), MIT; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;

namespace Tetra3Sharp.Numerics;

/// <summary>
/// numeris <c>Quaternion&lt;f32&gt;</c>: Hamilton convention, scalar first. tetra3 uses it for the
/// ICRS → camera attitude (<c>Solution::qicrs2cam</c>). Arithmetic is numeris's, term for term.
/// </summary>
internal readonly struct Quatf
{
    public readonly float W;
    public readonly float X;
    public readonly float Y;
    public readonly float Z;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Quatf(float w, float x, float y, float z)
    {
        W = w;
        X = x;
        Y = y;
        Z = z;
    }

    /// <summary><c>Quaternion::identity</c>.</summary>
    public static Quatf Identity => new(1f, 0f, 0f, 0f);

    /// <summary><c>from_axis_angle</c>. The axis is normalised (Kahan norm, reciprocal multiply) when its norm exceeds ε.</summary>
    public static Quatf FromAxisAngle(in Vec3f axis, float angle)
    {
        float half = angle / (1f + 1f);
        float s = MathF.Sin(half);
        float c = MathF.Cos(half);
        float n = axis.Norm();
        float ax0, ax1, ax2;
        if (n > RustMath.F32Epsilon)
        {
            float inv = 1f / n;
            ax0 = axis.X * inv;
            ax1 = axis.Y * inv;
            ax2 = axis.Z * inv;
        }
        else
        {
            ax0 = axis.X;
            ax1 = axis.Y;
            ax2 = axis.Z;
        }
        return new Quatf(c, ax0 * s, ax1 * s, ax2 * s);
    }

    /// <summary><c>from_rotation_matrix</c> (Shepperd-style branch on the trace, then the largest diagonal).</summary>
    public static Quatf FromRotationMatrix(in Mat3f m)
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
            return new Quatf(
                w,
                (m.M21 - m.M12) * k,
                (m.M02 - m.M20) * k,
                (m.M10 - m.M01) * k);
        }
        else if (m.M00 >= m.M11 && m.M00 >= m.M22)
        {
            float s = MathF.Sqrt((one + m.M00 - m.M11 - m.M22) * quarter);
            float k = quarter / s;
            return new Quatf(
                (m.M21 - m.M12) * k,
                s,
                (m.M01 + m.M10) * k,
                (m.M02 + m.M20) * k);
        }
        else if (m.M11 >= m.M22)
        {
            float s = MathF.Sqrt((one - m.M00 + m.M11 - m.M22) * quarter);
            float k = quarter / s;
            return new Quatf(
                (m.M02 - m.M20) * k,
                (m.M01 + m.M10) * k,
                s,
                (m.M12 + m.M21) * k);
        }
        else
        {
            float s = MathF.Sqrt((one - m.M00 - m.M11 + m.M22) * quarter);
            float k = quarter / s;
            return new Quatf(
                (m.M10 - m.M01) * k,
                (m.M02 + m.M20) * k,
                (m.M12 + m.M21) * k,
                s);
        }
    }

    /// <summary><c>to_rotation_matrix</c>.</summary>
    public Mat3f ToRotationMatrix()
    {
        const float two = 1f + 1f;
        float w = W, x = X, y = Y, z = Z;

        float xx = x * x;
        float yy = y * y;
        float zz = z * z;
        float xy = x * y;
        float xz = x * z;
        float yz = y * z;
        float wx = w * x;
        float wy = w * y;
        float wz = w * z;

        return new Mat3f(
            1f - (two * (yy + zz)), two * (xy - wz), two * (xz + wy),
            two * (xy + wz), 1f - (two * (xx + zz)), two * (yz - wx),
            two * (xz - wy), two * (yz + wx), 1f - (two * (xx + yy)));
    }

    /// <summary><c>conjugate</c>: vector part is <c>0 − v</c>.</summary>
    public Quatf Conjugate() => new(W, 0f - X, 0f - Y, 0f - Z);

    /// <summary><c>norm_squared</c>: plain sum <c>w² + x² + y² + z²</c> (not compensated).</summary>
    public float NormSquared() => (W * W) + (X * X) + (Y * Y) + (Z * Z);

    /// <summary><c>norm</c>.</summary>
    public float Norm() => MathF.Sqrt(NormSquared());

    /// <summary><c>normalize</c>: multiplies by the reciprocal of <see cref="Norm"/>.</summary>
    public Quatf Normalize()
    {
        float n = Norm();
        float inv = 1f / n;
        return new Quatf(W * inv, X * inv, Y * inv, Z * inv);
    }

    /// <summary><c>inverse</c>: conjugate scaled by 1/|q|².</summary>
    public Quatf Inverse()
    {
        float invN2 = 1f / NormSquared();
        return new Quatf(W * invN2, (0f - X) * invN2, (0f - Y) * invN2, (0f - Z) * invN2);
    }

    /// <summary>Four-component <c>dot</c>.</summary>
    public float Dot(in Quatf r) => (W * r.W) + (X * r.X) + (Y * r.Y) + (Z * r.Z);

    /// <summary>Hamilton product <c>a ⊗ b</c>.</summary>
    public static Quatf operator *(in Quatf a, in Quatf b) => new(
        (a.W * b.W) - (a.X * b.X) - (a.Y * b.Y) - (a.Z * b.Z),
        (a.W * b.X) + (a.X * b.W) + (a.Y * b.Z) - (a.Z * b.Y),
        (a.W * b.Y) - (a.X * b.Z) + (a.Y * b.W) + (a.Z * b.X),
        (a.W * b.Z) + (a.X * b.Y) - (a.Y * b.X) + (a.Z * b.W));

    /// <summary>Rotates <paramref name="v"/> (q v q⁻¹) by numeris's formula <c>v + 2w(u × v) + 2(u × (u × v))</c>.</summary>
    public static Vec3f operator *(in Quatf q, in Vec3f v)
    {
        var u = new Vec3f(q.X, q.Y, q.Z);
        const float two = 1f + 1f;
        Vec3f uv = u.Cross(v);
        Vec3f uuv = u.Cross(uv);
        return v + (uv * (two * q.W)) + (uuv * two);
    }

    /// <summary>numeris negation is <c>0 − x</c> on every component.</summary>
    public static Quatf operator -(in Quatf q) => new(0f - q.W, 0f - q.X, 0f - q.Y, 0f - q.Z);

    public override string ToString() => $"({W} + {X}i + {Y}j + {Z}k)";
}
