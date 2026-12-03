// Ported to C# from tetra3 0.14.0 (tests/common/mod.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Numerics;

namespace Tetra3Sharp.Tests.Fixtures;

/// <summary>
/// The geometry helpers of tetra3's shared test module. <c>project_field</c> and
/// <c>profiler_db_config</c> follow once <c>Centroid</c> and the solver config exist.
/// </summary>
internal static class SyntheticSky
{
    /// <summary>
    /// Rotation matrix (ICRS → camera) for a boresight at <paramref name="ra"/>/<paramref name="dec"/>
    /// (radians) and a roll about it. Camera +Z is the boresight; without roll, camera +X points
    /// toward decreasing RA (celestial north × boresight).
    /// </summary>
    public static Mat3f RotationFromRaDecRoll(float ra, float dec, float roll)
    {
        var boresight = new Vec3f(MathF.Cos(dec) * MathF.Cos(ra), MathF.Cos(dec) * MathF.Sin(ra), MathF.Sin(dec));
        Vec3f camZ = boresight.Normalize();
        var north = new Vec3f(0f, 0f, 1f);
        Vec3f rawX = north.Cross(camZ);
        Vec3f camXNoRoll = rawX.Norm() > 1e-6f
            ? rawX.Normalize()
            : new Vec3f(1f, 0f, 0f).Cross(camZ).Normalize();
        Vec3f camYNoRoll = camZ.Cross(camXNoRoll);
        Vec3f camX = (camXNoRoll * MathF.Cos(roll)) + (camYNoRoll * MathF.Sin(roll));
        Vec3f camY = (-camXNoRoll * MathF.Sin(roll)) + (camYNoRoll * MathF.Cos(roll));
        return Mat3f.FromRows(camX, camY, camZ);
    }

    /// <summary>Pinhole pixel scale (rad/px) for a horizontal FOV and image width.</summary>
    public static float PixelScale(float fovRad, uint imageWidth) =>
        1f / (((float)imageWidth / 2f) / MathF.Tan(fovRad / 2f));

    /// <summary>
    /// <c>uniform_sky</c>: <paramref name="n"/> stars uniform on the sphere (z then RA drawn per star),
    /// ids 0..n−1, magnitude 5.
    /// </summary>
    public static CatalogStar[] UniformSky(int n, ulong seed)
    {
        var rng = new Rng(seed);
        var stars = new CatalogStar[n];
        for (int i = 0; i < n; i++)
        {
            float z = (2f * rng.Unit()) - 1f;
            float ra = rng.Unit() * MathF.Tau;
            stars[i] = new CatalogStar(i, ra, MathF.Asin(z), 5f);
        }
        return stars;
    }
}
