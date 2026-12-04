using System.Diagnostics.CodeAnalysis;
using Tetra3Sharp.Numerics;

namespace Tetra3Sharp;

/// <summary>A quaternion <c>[w, x, y, z]</c> (Hamilton, scalar first), f32 like tetra3's.</summary>
public readonly record struct QuaternionF(float W, float X, float Y, float Z)
{
    internal Quatf ToQuatf() => new(W, X, Y, Z);

    internal static QuaternionF From(in Quatf q) => new(q.W, q.X, q.Y, q.Z);

    /// <summary><c>to_rotation_matrix</c> (numeris): the ICRS→camera matrix this quaternion represents.</summary>
    public Matrix3F ToRotationMatrix() => Matrix3F.From(ToQuatf().ToRotationMatrix());
}
