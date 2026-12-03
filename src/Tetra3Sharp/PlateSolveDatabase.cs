using Tetra3Sharp.Format;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Scratch;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp;

/// <summary>
/// A tetra3 solver database (stars, spatial index and pattern table), opened from our memory-mapped
/// SLDB format or imported from a tetra3 T3DB v2 file. Thread-safe for concurrent solves; dispose to
/// unmap an SLDB file.
/// </summary>
public sealed class PlateSolveDatabase : IDisposable
{
    private readonly MappedStarDb? _mapped;

    private PlateSolveDatabase(SolverDatabase db, MappedStarDb? mapped)
    {
        Inner = db;
        _mapped = mapped;
    }

    internal SolverDatabase Inner { get; }

    /// <summary>Memory-map an SLDB file (zero-copy; validated at open).</summary>
    /// <exception cref="PlateSolveException">An I/O error or a file that fails validation.</exception>
    public static PlateSolveDatabase OpenSldb(string path)
    {
        MappedStarDb mapped = StarDbFile.Open(path);
        return new PlateSolveDatabase(mapped.Database, mapped);
    }

    /// <summary>Load a tetra3 T3DB v2 file (<c>SolverDatabase::load_from_file</c>) into managed memory.</summary>
    /// <exception cref="PlateSolveException">An I/O error or a file that fails validation.</exception>
    public static PlateSolveDatabase LoadT3db(string path) => new(SolverDatabase.LoadFromFile(path), null);

    internal static PlateSolveDatabase FromSolverDatabase(SolverDatabase db) => new(db, null);

    /// <summary>Number of catalog stars.</summary>
    public int NumStars => Inner.StarCatalog.Count;

    /// <summary>Number of distinct patterns stored.</summary>
    public uint NumPatterns => Inner.Props.NumPatterns;

    /// <summary>Largest FOV the database was built for, degrees.</summary>
    public float MaxFovDeg => RustMath.ToDegrees(Inner.Props.MaxFovRad);

    /// <summary>Smallest FOV the database was built for, degrees.</summary>
    public float MinFovDeg => RustMath.ToDegrees(Inner.Props.MinFovRad);

    /// <summary>Faintest magnitude included.</summary>
    public float StarMaxMagnitude => Inner.Props.StarMaxMagnitude;

    /// <summary>Catalog stars per FOV used for verification.</summary>
    public uint VerificationStarsPerFov => Inner.Props.VerificationStarsPerFov;

    /// <summary>
    /// Catalog star <paramref name="index"/>, in storage order (the order of the solver's internal
    /// catalogue indices): its id, position (ICRS at the database's proper-motion epoch, radians, RA
    /// not wrapped) and magnitude. Allocation-free.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is not in [0, <see cref="NumStars"/>).</exception>
    public void GetStar(int index, out long id, out float raRad, out float decRad, out float magnitude)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, NumStars);
        Star s = Inner.StarCatalog.GetStar(index);
        id = s.Id;
        raRad = s.RaRad;
        decRad = s.DecRad;
        magnitude = s.Mag;
    }

    /// <summary>A solver over this database. Each solving thread needs its own.</summary>
    public PlateSolver CreateSolver() => new(this);

    public void Dispose() => _mapped?.Dispose();
}
