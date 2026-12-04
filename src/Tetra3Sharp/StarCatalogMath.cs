using System.Diagnostics;
using System.Runtime.CompilerServices;
using Tetra3Sharp.Format;
using Tetra3Sharp.LinearAlgebra;

namespace Tetra3Sharp;

/// <summary>Free functions of <c>starcatalog.rs</c>.</summary>
internal static class StarCatalogMath
{
    /// <summary>
    /// <c>radec_to_uvec</c>: unit vector <c>[cos δ cos α, cos δ sin α, sin δ]</c> (f32), +X toward
    /// RA 0 / Dec 0, +Z toward the north celestial pole.
    /// </summary>
    internal static Float3 RadecToUvec(float raRad, float decRad)
    {
        float sinRa = MathF.Sin(raRad);
        float cosRa = MathF.Cos(raRad);
        float sinDec = MathF.Sin(decRad);
        float cosDec = MathF.Cos(decRad);
        return new Float3(cosDec * cosRa, cosDec * sinRa, sinDec);
    }
}
