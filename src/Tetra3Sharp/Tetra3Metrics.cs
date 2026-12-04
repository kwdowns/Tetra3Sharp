using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Reflection;

namespace Tetra3Sharp;

/// <summary>
/// The library's <see cref="System.Diagnostics.Metrics"/> instruments, on one meter named
/// <see cref="MeterName"/>. Recording costs a branch when nothing listens: every site checks
/// <see cref="Instrument.Enabled"/> before it computes anything, takes a timestamp only for an enabled
/// duration histogram, and passes preallocated tags, so the solve and extraction paths stay
/// allocation-free with or without a listener.
/// </summary>
internal static class Tetra3Metrics
{
    /// <summary>The meter name to subscribe to (OpenTelemetry <c>AddMeter</c>, <c>dotnet-counters --counters</c>).</summary>
    internal const string MeterName = "Tetra3Sharp";

    internal const string StatusTagName = "tetra3sharp.solve.status";
    internal const string ModeTagName = "tetra3sharp.solve.mode";
    internal const string MethodTagName = "tetra3sharp.extraction.method";
    internal const string FormatTagName = "tetra3sharp.database.format";

    internal static readonly Meter Meter = new(MeterName, PackageVersion());

    internal static readonly Histogram<double> SolveDuration = NewHistogram<double>(
        "tetra3sharp.solve.duration", "s", "Duration of plate solves.",
        [0.0005, 0.001, 0.0025, 0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10]);

    internal static readonly Counter<long> Solves = Meter.CreateCounter<long>(
        "tetra3sharp.solves", "{solve}", "Plate solves, by outcome and mode.");

    internal static readonly Histogram<long> PatternsChecked = NewHistogram<long>(
        "tetra3sharp.solve.patterns_checked", "{pattern}", "Image patterns checked by a lost-in-space search.",
        [0, 1, 10, 100, 1_000, 10_000, 100_000, 1_000_000]);

    internal static readonly Histogram<long> CandidatesTested = NewHistogram<long>(
        "tetra3sharp.solve.candidates_tested", "{candidate}", "Catalogue matches verified against the image by a lost-in-space search.",
        [0, 1, 2, 5, 10, 20, 50, 100, 1_000, 10_000]);

    internal static readonly Histogram<long> Verifications = NewHistogram<long>(
        "tetra3sharp.solve.verifications", "{verification}", "Attitudes verified against the catalogue (one cone query each) by a solve.",
        [0, 1, 2, 5, 10, 20, 50, 100, 1_000, 10_000]);

    internal static readonly Histogram<double> ExtractionDuration = NewHistogram<double>(
        "tetra3sharp.extraction.duration", "s", "Duration of centroid extractions.",
        [0.0005, 0.001, 0.0025, 0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1]);

    internal static readonly Histogram<long> CentroidsFound = NewHistogram<long>(
        "tetra3sharp.extraction.centroids", "{centroid}", "Centroids found by an extraction.",
        [0, 5, 10, 20, 50, 100, 200, 500, 1_000, 2_000, 5_000]);

    internal static readonly Histogram<double> GenerationDuration = NewHistogram<double>(
        "tetra3sharp.database.generation.duration", "s", "Duration of database generation from a star list.",
        [0.1, 0.5, 1, 5, 10, 30, 60, 120, 300, 600, 1800, 3600]);

    internal static readonly Histogram<double> LoadDuration = NewHistogram<double>(
        "tetra3sharp.database.load.duration", "s", "Duration of decoding (t3db) or opening (t3m) a database.",
        [0.001, 0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10]);

    // Tags are built once: a string value is not boxed, so passing these allocates nothing.
    private static readonly KeyValuePair<string, object?> StatusMatchFound = new(StatusTagName, "match_found");
    private static readonly KeyValuePair<string, object?> StatusNoMatch = new(StatusTagName, "no_match");
    private static readonly KeyValuePair<string, object?> StatusTimeout = new(StatusTagName, "timeout");
    private static readonly KeyValuePair<string, object?> StatusTooFew = new(StatusTagName, "too_few");
    private static readonly KeyValuePair<string, object?> StatusInvalidConfig = new(StatusTagName, "invalid_config");
    private static readonly KeyValuePair<string, object?> ModeLostInSpace = new(ModeTagName, "lost_in_space");
    private static readonly KeyValuePair<string, object?> ModeTracking = new(ModeTagName, "tracking");
    internal static readonly KeyValuePair<string, object?> MethodCcl = new(MethodTagName, "ccl");
    internal static readonly KeyValuePair<string, object?> MethodFast = new(MethodTagName, "fast");
    internal static readonly KeyValuePair<string, object?> FormatT3db = new(FormatTagName, "t3db");
    internal static readonly KeyValuePair<string, object?> FormatT3m = new(FormatTagName, "t3m");

    /// <summary>
    /// Records a finished solve: its duration (the result's own solve time), outcome and
    /// verifications, and for a lost-in-space search that ran, the patterns checked and candidates tested.
    /// </summary>
    internal static void RecordSolve(in SolveResult result, bool tracking, ulong patternsChecked, ulong candidatesTested, ulong verifications)
    {
        if (!(SolveDuration.Enabled || Solves.Enabled || PatternsChecked.Enabled || CandidatesTested.Enabled || Verifications.Enabled)) return;
        SolveStatus status = result.IsSuccess ? SolveStatus.MatchFound : result.Status;
        KeyValuePair<string, object?> statusTag = status switch
        {
            SolveStatus.MatchFound => StatusMatchFound,
            SolveStatus.Timeout => StatusTimeout,
            SolveStatus.TooFew => StatusTooFew,
            SolveStatus.InvalidConfig => StatusInvalidConfig,
            _ => StatusNoMatch,
        };
        KeyValuePair<string, object?> modeTag = tracking ? ModeTracking : ModeLostInSpace;
        SolveDuration.Record(result.SolveTimeMs / 1000.0, statusTag, modeTag);
        Solves.Add(1, statusTag, modeTag);
        if (status != SolveStatus.InvalidConfig) Verifications.Record((long)Math.Min(verifications, long.MaxValue), statusTag, modeTag);
        if (!tracking && status is SolveStatus.MatchFound or SolveStatus.NoMatch or SolveStatus.Timeout)
        {
            PatternsChecked.Record((long)Math.Min(patternsChecked, long.MaxValue), statusTag);
            CandidatesTested.Record((long)Math.Min(candidatesTested, long.MaxValue), statusTag);
        }
    }

    /// <summary>A start timestamp for <paramref name="histogram"/>, or 0 when nothing listens to it.</summary>
    internal static long Start(Histogram<double> histogram) => histogram.Enabled ? Stopwatch.GetTimestamp() : 0;

    /// <summary>Records the seconds since <paramref name="start"/> (from <see cref="Start"/>; 0 records nothing).</summary>
    internal static void RecordElapsed(Histogram<double> histogram, long start)
    {
        if (start != 0) histogram.Record(Stopwatch.GetElapsedTime(start).TotalSeconds);
    }

    /// <summary>Records the seconds since <paramref name="start"/> with one tag (0 records nothing).</summary>
    internal static void RecordElapsed(Histogram<double> histogram, long start, KeyValuePair<string, object?> tag)
    {
        if (start != 0) histogram.Record(Stopwatch.GetElapsedTime(start).TotalSeconds, tag);
    }

    private static Histogram<T> NewHistogram<T>(string name, string unit, string description, T[] buckets)
        where T : struct
    {
#if NET9_0_OR_GREATER
        // Bucket advice, so exporters that honour it (the OpenTelemetry SDK) need no view.
        return Meter.CreateHistogram(name, unit, description, tags: null, new InstrumentAdvice<T> { HistogramBucketBoundaries = buckets });
#else
        _ = buckets;
        return Meter.CreateHistogram<T>(name, unit, description);
#endif
    }

    /// <summary>The informational version without its source-revision suffix (<c>0.1.0+abc123</c> → <c>0.1.0</c>).</summary>
    private static string? PackageVersion()
    {
        string? version = typeof(Tetra3Metrics).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        int plus = version?.IndexOf('+', StringComparison.Ordinal) ?? -1;
        return plus >= 0 ? version![..plus] : version;
    }
}
