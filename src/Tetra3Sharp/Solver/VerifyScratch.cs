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

    /// <summary>Verifications (catalogue cone queries) run since the solve started; reset by each solve.</summary>
    internal ulong Verifications;
}
