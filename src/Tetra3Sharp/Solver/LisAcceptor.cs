// Ported to C# from tetra3 0.14.0 (src/solver/solve.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Scratch;

namespace Tetra3Sharp.Solver;

/// <summary>
/// The lost-in-space acceptance stage (<c>accept_lis_candidate</c> with its <c>LisContext</c>):
/// verify at the search radius, pre-gate, refine, re-verify the refined attitude at a tightened
/// radius and apply the sequential multiple-comparison correction. State is reset per solve.
/// </summary>
internal sealed class LisAcceptor : IHypothesisAcceptor
{
    /// <summary>Loose pre-gate ceiling: keeps hopeless candidates away from refinement.</summary>
    private const double PregateCeiling = 1e-2;

    private SolverDatabase _db = null!;
    private SolveConfig _config = null!;
    private SolveScratch _s = null!;
    private StarVectors _starVectors;
    private int _nCentroids;
    private int _matchCentroidCount;
    private SolveClock _t0;

    /// <summary>Candidate attitudes verified so far: the divisor of the sequential correction.</summary>
    internal ulong CandidatesTested { get; private set; }

    internal void Reset(SolverDatabase db, SolveConfig config, SolveScratch s, in StarVectors starVectors, int nCentroids, int matchCentroidCount, SolveClock t0)
    {
        _db = db;
        _config = config;
        _s = s;
        _starVectors = starVectors;
        _nCentroids = nCentroids;
        _matchCentroidCount = matchCentroidCount;
        _t0 = t0;
        CandidatesTested = 0;
    }

    public bool TryAccept(in Hypothesis h)
    {
        SolveScratch s = _s;
        SolveConfig config = _config;
        ReadOnlySpan<Centroid> centroids = s.Working.AsSpan(0, _nCentroids);
        ReadOnlySpan<int> sortedIndices = s.Sorted.AsSpan(0, _nCentroids);
        ReadOnlySpan<float> sigmaPx = s.SigmaPx.AsSpan(0, _nCentroids);
        float fov = h.Fov;

        double probMismatch = Verify.VerifyAttitude(
            _db, h.Rotation, h.Vectors, _matchCentroidCount, fov, config, _starVectors,
            h.Pattern, sigmaPx, VerifyStage.Coarse, s.Verify, s.CoarseMatches);

        // ── Pre-gate ── every verified candidate consumes one unit of the correction budget.
        CandidatesTested++;
        if (probMismatch >= RustMath.Max(config.MatchThreshold, PregateCeiling)) return false;

        if (Log.For(LogLevel.Debug) is { } log)
        {
            Log.CandidateRefining(log, CandidatesTested, s.CoarseMatches.Count, probMismatch, RustMath.ToDegrees(fov));
        }

        // ── WCS refinement, scale locked to the pattern-match FOV ──
        double psFov = FovMath.PixelScaleFromFov(config.ImageWidth, fov);
        if (!Solve.RefineAndFinalize(
                _db, h.Rotation, s.CoarseMatches.Span, centroids, sortedIndices, _starVectors, config,
                h.Vectors.ParityFlip, fov, psFov, _matchCentroidCount, 4, probMismatch, _t0, s))
        {
            return false;
        }
        Solution result = s.Solution;

        // ── Post-refinement verification (the acceptance test) ──
        Mat3f refinedRotation = WcsRefine.RotationFromThetaCrval(result.ThetaRad, result.CrvalRaRad, result.CrvalDecRad);
        // Re-verify at the refined scale: rebuild exactly when the hypothesis vectors sit at another.
        CentroidVectors reverify;
        if (h.Vectors.PixelScale == (float)psFov)
        {
            reverify = h.Vectors;
        }
        else
        {
            float sign = h.Vectors.ParityFlip ? -1.0f : 1.0f;
            Span<Vec3f> buf = ScratchArray.Ensure(ref s.Reverify, _nCentroids).AsSpan(0, _nCentroids);
            Preprocess.CentroidUnitVectors(centroids, sortedIndices, (float)psFov, sign, buf);
            reverify = new CentroidVectors((float)psFov, h.Vectors.ParityFlip, buf);
        }
        float psRefined = (float)(1.0 / result.CameraModel.FocalLengthPx);
        float sigmaRefined = RustMath.Max(result.RmseRad, Solve.RefinedSigmaFloorPx * psRefined);
        double pRefined = Verify.VerifyAttitude(
            _db, refinedRotation, reverify, _matchCentroidCount, result.FovRad, config, _starVectors,
            h.Pattern, sigmaPx, VerifyStage.Refined(sigmaRefined), s.Verify, s.RefinedMatches);
        double correctedProb = pRefined * (double)CandidatesTested;
        if (correctedProb >= config.MatchThreshold)
        {
            if (Log.For(LogLevel.Debug) is { } rejectLog)
            {
                Log.CandidateRejected(rejectLog, CandidatesTested, s.CoarseMatches.Count, s.RefinedMatches.Count, correctedProb);
            }
            return false;
        }

        if (Log.For(LogLevel.Debug) is { } matchLog)
        {
            Log.Match(matchLog, s.RefinedMatches.Count, CandidatesTested, correctedProb, RustMath.ToDegrees(result.FovRad));
        }
        result.Prob = correctedProb;
        return true;
    }
}
