// Ported to C# from tetra3 0.14.0 (src/solver/track.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Numerics;
using Tetra3Sharp.Scratch;

namespace Tetra3Sharp.Solver;

/// <summary>Pooled working buffers of <see cref="Track.SolveWithHint"/> (part of <see cref="SolveScratch"/>).</summary>
internal sealed class TrackScratch
{
    internal TrackScratch()
        : this(new StarIndexBuffer(1024))
    {
    }

    /// <summary>Tracking scratch whose cone query goes to <paramref name="nearby"/> (read only before verification queries again).</summary>
    internal TrackScratch(StarIndexBuffer nearby) => Nearby = nearby;

    internal readonly StarIndexBuffer Nearby;
    internal readonly ScratchList<Predicted<float>> Projected = new(512);
    internal readonly ScratchList<MatchPair> InitialMatches = new(64);
    internal Vec3f[] CentroidVectors = new Vec3f[256];
}
