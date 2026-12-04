using Microsoft.Extensions.Logging;
using Tetra3Sharp.Format;

namespace Tetra3Sharp;

/// <summary>
/// Loading and validation with a degree of parallelism (tetra3's <c>parallel</c> feature, which the
/// tetra3rs binding runs on its own thread pool for every database load).
/// </summary>
/// <remarks>
/// In tetra3 0.14.0 the one rayon step of loading is the scan for the largest pattern star index in
/// <c>validate</c> (<c>PatternCatalog::max_star_index</c>); here the T3M loader's equivalent scan of
/// the star-index section is parallel too. Pattern generation has no rayon path in the crate.
/// <c>maxDegreeOfParallelism</c> is 1 (sequential, the default of the other overloads), −1 for every
/// processor, or a thread count (capped at <see cref="Environment.ProcessorCount"/>; each worker scans
/// one contiguous range). The database and every error are the same for every value.
/// </remarks>
public sealed partial class SolverDatabase
{
    /// <summary><see cref="Validate()"/>, scanning the pattern table on up to <paramref name="maxDegreeOfParallelism"/> threads.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxDegreeOfParallelism"/> is 0 or below −1.</exception>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public void Validate(int maxDegreeOfParallelism) => Validate(scanPatternIndices: true, ParallelParts.Workers(maxDegreeOfParallelism));

    /// <summary><see cref="FromBytes(ReadOnlySpan{byte})"/> with a parallel validation.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxDegreeOfParallelism"/> is 0 or below −1.</exception>
    public static SolverDatabase FromBytes(ReadOnlySpan<byte> bytes, int maxDegreeOfParallelism) =>
        Decode(bytes, null, ParallelParts.Workers(maxDegreeOfParallelism));

    /// <summary><see cref="FromArray(byte[])"/> with a parallel validation.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxDegreeOfParallelism"/> is 0 or below −1.</exception>
    public static SolverDatabase FromArray(byte[] bytes, int maxDegreeOfParallelism)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        return Decode(bytes, bytes, ParallelParts.Workers(maxDegreeOfParallelism));
    }

    /// <summary><see cref="LoadFromFile(string)"/> with a parallel validation.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxDegreeOfParallelism"/> is 0 or below −1.</exception>
    public static SolverDatabase LoadFromFile(string path, int maxDegreeOfParallelism)
    {
        int workers = ParallelParts.Workers(maxDegreeOfParallelism);
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception e) when (Tetra3Exception.IsFileError(e))
        {
            throw Tetra3Exception.FromFileError(e);
        }
        SolverDatabase db = Decode(bytes, bytes, workers);
        if (Log.For(LogLevel.Information) is { } log) Log.LoadedDatabase(log, db.StarCatalog.Count, db.Props.NumPatterns);
        return db;
    }

    /// <summary><see cref="OpenMapped(string)"/>, checking the star-index section on up to <paramref name="maxDegreeOfParallelism"/> threads.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxDegreeOfParallelism"/> is 0 or below −1.</exception>
    public static SolverDatabase OpenMapped(string path, int maxDegreeOfParallelism)
    {
        int workers = ParallelParts.Workers(maxDegreeOfParallelism);
        ArgumentException.ThrowIfNullOrEmpty(path);
        return StarDbFile.Open(path, workers).Database;
    }

    /// <summary><see cref="LoadMapped(ReadOnlySpan{byte})"/>, checking the star-index section on up to <paramref name="maxDegreeOfParallelism"/> threads.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxDegreeOfParallelism"/> is 0 or below −1.</exception>
    public static SolverDatabase LoadMapped(ReadOnlySpan<byte> bytes, int maxDegreeOfParallelism) =>
        StarDbFile.Load(bytes, ParallelParts.Workers(maxDegreeOfParallelism)).Database;
}
