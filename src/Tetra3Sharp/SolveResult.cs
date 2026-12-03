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
public readonly struct SolveResult : IEquatable<SolveResult>
{
    internal SolveResult(Solution? solution, SolveStatus status, float solveTimeMs)
    {
        Solution = solution;
        Status = status;
        SolveTimeMs = solveTimeMs;
    }

    /// <summary>The solution (owned by the solver, valid until its next solve), or null on failure.</summary>
    public Solution? Solution { get; }

    /// <summary>Why the solve failed; meaningful only when <see cref="IsSuccess"/> is false.</summary>
    public SolveStatus Status { get; }

    /// <summary>Wall-clock time spent, milliseconds.</summary>
    public float SolveTimeMs { get; }

    /// <summary>True when a solution was found.</summary>
    public bool IsSuccess => Solution is not null;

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
