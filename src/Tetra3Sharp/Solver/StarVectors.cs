// Ported to C# from tetra3 0.14.0 (src/solver/solve.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Scratch;

namespace Tetra3Sharp.Solver;

/// <summary>
/// Catalog unit vectors as seen by one solve: the database's stored ICRS vectors, optionally
/// aberration-corrected for the observer's velocity on access (bit-identical to correcting a copy).
/// </summary>
internal readonly struct StarVectors
{
    /// <summary>Speed of light in km/s.</summary>
    internal const double CKmS = 299_792.458;

    private readonly Vec3f[] _base;
    private readonly bool _hasBeta;
    private readonly Vec3d _beta;

    private StarVectors(Vec3f[] baseVectors, bool hasBeta, Vec3d beta)
    {
        _base = baseVectors;
        _hasBeta = hasBeta;
        _beta = beta;
    }

    /// <summary><c>with_observer_velocity</c>: <c>β = v / c</c> component-wise; null leaves the vectors uncorrected.</summary>
    public static StarVectors WithObserverVelocity(Vec3f[] baseVectors, Vector3D? velocityKmS) =>
        velocityKmS is Vector3D v
            ? new StarVectors(baseVectors, true, new Vec3d(v.X / CKmS, v.Y / CKmS, v.Z / CKmS))
            : new StarVectors(baseVectors, false, default);

    /// <summary>The uncorrected (catalog-frame) unit vectors, for cone queries.</summary>
    public ReadOnlySpan<Vec3f> Base => _base;

    /// <summary>Apparent unit vector of catalog star <paramref name="idx"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Vec3f Get(int idx) => _hasBeta ? AberrationCorrect(_base[idx], _beta) : _base[idx];

    /// <summary>
    /// <c>aberration_correct</c>: classical stellar aberration <c>s' = (s + β) / |s + β|</c>, in f64,
    /// written as tetra3 writes it.
    /// </summary>
    internal static Vec3f AberrationCorrect(in Vec3f sv, in Vec3d beta)
    {
        double ax = (double)sv.X + beta.X;
        double ay = (double)sv.Y + beta.Y;
        double az = (double)sv.Z + beta.Z;
        double norm = Math.Sqrt((ax * ax) + (ay * ay) + (az * az));
        return new Vec3f((float)(ax / norm), (float)(ay / norm), (float)(az / norm));
    }
}
