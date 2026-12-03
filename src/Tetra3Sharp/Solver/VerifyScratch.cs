// Ported to C# from tetra3 0.14.0 (src/solver/verify.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Scratch;

namespace Tetra3Sharp.Solver;

/// <summary>Pooled working buffers of <see cref="Verify.VerifyAttitude"/>, reused across candidates.</summary>
internal sealed class VerifyScratch
{
    internal VerifyScratch()
        : this(new StarIndexBuffer(1024))
    {
    }

    /// <summary>Verification scratch whose cone queries go to <paramref name="nearby"/> (shared with the other stages of one solver).</summary>
    internal VerifyScratch(StarIndexBuffer nearby) => Nearby = nearby;

    internal readonly StarIndexBuffer Nearby;
    internal readonly ScratchList<Predicted<float>> Projected = new(512);
    internal (float X, float Y)[] CentroidXy = new (float X, float Y)[256];
    internal readonly MatchScratch<float> Match = new();
    internal float[] R2Of = new float[256];
}
