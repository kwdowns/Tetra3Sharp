using Tetra3Sharp.Format;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp;

// The public surface shaped after the tetra3rs Python binding (python/src/solver_database.rs):
// counts, FOV range, star lookup, solving and the memory-mapped T3M format.
public sealed partial class SolverDatabase
{
    private MappedStarDb? _mapping;

    /// <summary>Number of catalog stars (<c>num_stars</c>).</summary>
    public int NumStars => StarCatalog.Count;

    /// <summary>Number of distinct patterns stored (<c>num_patterns</c>).</summary>
    public uint NumPatterns => Props.NumPatterns;

    /// <summary>Largest FOV the database was built for, degrees (<c>max_fov_deg</c>).</summary>
    public float MaxFovDeg => RustMath.ToDegrees(Props.MaxFovRad);

    /// <summary>Smallest FOV the database was built for, degrees (<c>min_fov_deg</c>).</summary>
    public float MinFovDeg => RustMath.ToDegrees(Props.MinFovRad);

    /// <summary>Faintest magnitude included.</summary>
    public float StarMaxMagnitude => Props.StarMaxMagnitude;

    /// <summary>Catalog stars per FOV used for verification.</summary>
    public uint VerificationStarsPerFov => Props.VerificationStarsPerFov;

    /// <summary>The generation parameters stored in the database (<c>parameters</c>).</summary>
    public DatabaseProperties Properties => Props;

    /// <summary>Number of slots in the pattern hash table.</summary>
    public int NumPatternSlots => PatternCatalog.Length;

    /// <summary>Number of occupied pattern slots (equals <see cref="NumPatterns"/> for a valid database).</summary>
    public int NumStoredPatterns => PatternCatalog.NumOccupied;

    /// <summary>The T3M header when this database was opened with <see cref="OpenMapped(string)"/> or <see cref="LoadMapped(ReadOnlySpan{byte})"/>; otherwise null.</summary>
    public MappedDatabaseHeader? MappedHeader => _mapping?.Header;

    /// <summary>
    /// Catalog star <paramref name="index"/> (<c>get_star</c>), in storage order, which is brightness
    /// order: its id, position (ICRS at the database's proper-motion epoch, radians, RA not wrapped)
    /// and magnitude.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is not in [0, <see cref="NumStars"/>).</exception>
    public CatalogStar GetStar(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, NumStars);
        return StarCatalog.GetStar(index);
    }

    /// <summary>
    /// A solver over this database that owns its working memory, so a warm solve allocates nothing.
    /// Each solving thread needs its own; the database itself is safe to share.
    /// </summary>
    public PlateSolver CreateSolver() => new(this);

    /// <summary>
    /// <c>solve_from_centroids</c>: solve one frame with a fresh <see cref="PlateSolver"/>. Convenient,
    /// but it allocates the solver's working memory on every call; real-time callers keep a solver
    /// from <see cref="CreateSolver"/> instead. Thread-safe.
    /// </summary>
    public SolveResult SolveFromCentroids(ReadOnlySpan<Centroid> centroids, SolveConfig config) =>
        CreateSolver().SolveFromCentroids(centroids, config);

    // ── T3M: the memory-mapped format ──

    /// <summary>
    /// Write this database as a T3M file: a little-endian image of 64-byte-aligned sections that
    /// <see cref="OpenMapped(string)"/> maps and reads in place, with no parsing and no copy. The database is
    /// validated first. <paramref name="info"/> records the source catalogue's sha256 and the tetra3
    /// version in the header.
    /// </summary>
    /// <exception cref="Tetra3Exception">The database is invalid, or an I/O error.</exception>
    public void SaveMapped(string path, MappedBuildInfo? info = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        StarDbFile.Write(this, path, info ?? new MappedBuildInfo());
    }

    /// <summary>The T3M image of this database (see <see cref="SaveMapped"/>).</summary>
    /// <exception cref="Tetra3Exception">The database is invalid.</exception>
    public byte[] ToMappedBytes(MappedBuildInfo? info = null) => StarDbFile.ToBytes(this, info ?? new MappedBuildInfo());

    /// <summary>
    /// Memory-map a T3M file read-only and validate it (zero-copy). The star catalog and pattern
    /// table are views over the mapping: <see cref="Dispose"/> unmaps it, after which the database
    /// throws <see cref="ObjectDisposedException"/>.
    /// </summary>
    /// <exception cref="Tetra3Exception">An I/O error or a file that fails validation.</exception>
    public static SolverDatabase OpenMapped(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return StarDbFile.Open(path).Database;
    }

    /// <summary>Load a T3M image from memory: copied once into a pinned, aligned buffer and validated.</summary>
    /// <exception cref="Tetra3Exception">The image fails validation.</exception>
    public static SolverDatabase LoadMapped(ReadOnlySpan<byte> bytes) => StarDbFile.Load(bytes).Database;

    /// <summary>Decode and check a T3M file's header without opening the database.</summary>
    /// <exception cref="Tetra3Exception">An I/O error or an invalid header.</exception>
    public static MappedDatabaseHeader ReadMappedHeader(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        try
        {
            using FileStream f = File.OpenRead(path);
            byte[] head = new byte[Math.Min(f.Length, StarDbFile.FirstSectionOffset)];
            f.ReadExactly(head);
            return StarDbFile.ReadHeader(head, f.Length);
        }
        catch (IOException e)
        {
            throw Tetra3Exception.Io(e);
        }
    }

    internal void AttachMapping(MappedStarDb mapping) => _mapping = mapping;

    /// <summary>Unmaps a database opened with <see cref="OpenMapped(string)"/> or <see cref="LoadMapped(ReadOnlySpan{byte})"/>; does nothing otherwise.</summary>
    public void Dispose() => _mapping?.Dispose();
}
