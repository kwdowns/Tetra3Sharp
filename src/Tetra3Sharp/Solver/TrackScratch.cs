using Tetra3Sharp.LinearAlgebra;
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
    internal Float3[] CentroidVectors = new Float3[256];
}
