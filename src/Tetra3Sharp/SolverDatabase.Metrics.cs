namespace Tetra3Sharp;

public sealed partial class SolverDatabase
{
    /// <summary>
    /// Database generation from a pre-converted list of generic stars (taken over and reordered);
    /// see <see cref="GenerateFromStarListCore"/>. Records the generation duration.
    /// </summary>
    internal static SolverDatabase GenerateFromStarList(CatalogStar[] stars, GenerateDatabaseConfig config, double defaultPmYear)
    {
        long start = Tetra3Metrics.Start(Tetra3Metrics.GenerationDuration);
        SolverDatabase db = GenerateFromStarListCore(stars, config, defaultPmYear);
        Tetra3Metrics.RecordElapsed(Tetra3Metrics.GenerationDuration, start);
        return db;
    }

    /// <summary>
    /// Decodes and validates a T3DB image (see <see cref="DecodeCore"/>), recording the load duration
    /// with format <c>t3db</c>. A file load is timed from its bytes, after the read.
    /// </summary>
    private static SolverDatabase Decode(ReadOnlySpan<byte> bytes, byte[]? owner, int workers = 1)
    {
        long start = Tetra3Metrics.Start(Tetra3Metrics.LoadDuration);
        SolverDatabase db = DecodeCore(bytes, owner, workers);
        Tetra3Metrics.RecordElapsed(Tetra3Metrics.LoadDuration, start, Tetra3Metrics.FormatT3db);
        return db;
    }
}
