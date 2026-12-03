// Ported to C# from tetra3 0.14.0 (src/solver/mod.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Numerics;
using Tetra3Sharp.Scratch;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp;

/// <summary>
/// Outcome of a plate-solve attempt (tetra3 <c>SolveResult = Result&lt;Solution, SolveFailure&gt;</c>):
/// a <see cref="Solution"/> on success, otherwise the failure <see cref="Status"/>, with the elapsed time
/// either way.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(Serialization.SolveResultJsonConverter))]
public readonly partial struct SolveResult : IEquatable<SolveResult>
{
    internal SolveResult(Solution? solution, SolveStatus status, float solveTimeMs)
    {
        Solution = solution;
        Status = solution is null ? status : SolveStatus.MatchFound;
        SolveTimeMs = solveTimeMs;
    }

    /// <summary>The solution (owned by the solver, valid until its next solve), or null on failure.</summary>
    public Solution? Solution { get; }

    /// <summary><see cref="SolveStatus.MatchFound"/> on success, otherwise why the solve failed.</summary>
    public SolveStatus Status { get; }

    /// <summary>Wall-clock time spent, milliseconds.</summary>
    public float SolveTimeMs { get; }

    /// <summary>True when a solution was found.</summary>
    public bool IsSuccess => Solution is not null;

    // ── The solution's members (the Python SolveResult); each throws InvalidOperationException on a failed solve. ──

    /// <summary>Boresight right ascension, degrees in [0, 360).</summary>
    public double RaDeg => Required.RaDeg;

    /// <summary>Boresight declination, degrees.</summary>
    public double DecDeg => Required.DecDeg;

    /// <summary>Roll: the position angle of camera +Y, East of North, degrees.</summary>
    public double RollDeg => Required.RollDeg;

    /// <summary>Refined horizontal field of view, degrees.</summary>
    public double FovDeg => Required.FovDeg;

    /// <summary>Number of matched stars.</summary>
    public uint NumMatches => Required.NumMatches;

    /// <summary>RMS residual of the matched stars, arcseconds.</summary>
    public double RmseArcsec => Required.RmseArcsec;

    /// <summary>90th-percentile residual, arcseconds.</summary>
    public double P90eArcsec => Required.P90eArcsec;

    /// <summary>Largest residual, arcseconds.</summary>
    public double MaxErrArcsec => Required.MaxErrArcsec;

    /// <summary>False-positive probability of the accepted match.</summary>
    public double Probability => Required.Prob;

    /// <summary>Index into the input centroids for each match (valid until the solver's next solve).</summary>
    public ReadOnlySpan<int> MatchedCentroids => Required.MatchedCentroidIndices;

    /// <summary>Catalog id of each matched star (valid until the solver's next solve).</summary>
    public ReadOnlySpan<long> MatchedCatalogIds => Required.MatchedCatalogIds;

    /// <summary>Quaternion rotating ICRS vectors into the camera frame.</summary>
    public QuaternionF Quaternion => Required.Quaternion;

    /// <summary>The ICRS→camera rotation matrix.</summary>
    public Matrix3F RotationMatrixIcrsToCamera => Required.RotationMatrixIcrsToCamera;

    /// <summary>Whether the image x-axis was flipped.</summary>
    public bool ParityFlip => Required.ParityFlip;

    /// <summary>The camera model the solve refined.</summary>
    public CameraModel CameraModel => Required.CameraModel;

    /// <summary>The WCS CD matrix.</summary>
    public Matrix2D CdMatrix => Required.CdMatrix;

    /// <summary>Centred pixel coordinates → (RA, Dec) in degrees.</summary>
    public (double RaDeg, double DecDeg) PixelToWorld(double x, double y) => Required.PixelToWorld(x, y);

    /// <summary>(RA, Dec) in degrees → centred pixel coordinates; false when the point is behind the camera.</summary>
    public bool WorldToPixel(double raDeg, double decDeg, out double x, out double y) => Required.WorldToPixel(raDeg, decDeg, out x, out y);

    private Solution Required => Solution ?? throw new InvalidOperationException($"the solve failed ({Status}); there is no solution");

    public bool Equals(SolveResult other) =>
        ReferenceEquals(Solution, other.Solution) && Status == other.Status && SolveTimeMs.Equals(other.SolveTimeMs);

    public override bool Equals(object? obj) => obj is SolveResult r && Equals(r);

    public override int GetHashCode() => HashCode.Combine(Solution, Status, SolveTimeMs);

    public static bool operator ==(SolveResult left, SolveResult right) => left.Equals(right);

    public static bool operator !=(SolveResult left, SolveResult right) => !left.Equals(right);

    public override string ToString() => IsSuccess
        ? $"Solved in {SolveTimeMs} ms ({Solution!.NumMatches} matches)"
        : $"{Status} after {SolveTimeMs} ms";
}
