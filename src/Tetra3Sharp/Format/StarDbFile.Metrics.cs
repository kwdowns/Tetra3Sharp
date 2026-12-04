using Microsoft.Extensions.Logging;

namespace Tetra3Sharp.Format;

internal static partial class StarDbFile
{
    /// <summary>
    /// Map a T3M file read-only and validate it (zero-copy); see <see cref="OpenCore"/>. Records the
    /// load duration with format <c>t3m</c> and logs the opened database.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="workers">Threads for the pattern-index scan (1 = sequential).</param>
    /// <exception cref="Tetra3Exception">An I/O error, or a file that fails any check (kind InvalidInput).</exception>
    public static MappedStarDb Open(string path, int workers = 1)
    {
        long start = Tetra3Metrics.Start(Tetra3Metrics.LoadDuration);
        MappedStarDb db = OpenCore(path, workers);
        Opened(db, start);
        return db;
    }

    /// <summary>
    /// Load a T3M image from memory, copied once into a pinned, 64-byte-aligned buffer; see
    /// <see cref="LoadCore"/>. Records and logs as <see cref="Open"/> does.
    /// </summary>
    public static MappedStarDb Load(ReadOnlySpan<byte> bytes, int workers = 1)
    {
        long start = Tetra3Metrics.Start(Tetra3Metrics.LoadDuration);
        MappedStarDb db = LoadCore(bytes, workers);
        Opened(db, start);
        return db;
    }

    private static void Opened(MappedStarDb db, long start)
    {
        Tetra3Metrics.RecordElapsed(Tetra3Metrics.LoadDuration, start, Tetra3Metrics.FormatT3m);
        if (Log.For(LogLevel.Information) is { } log) Log.OpenedMappedDatabase(log, db.Database.StarCatalog.Count, db.Database.Props.NumPatterns);
    }
}
