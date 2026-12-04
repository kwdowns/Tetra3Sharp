namespace Tetra3Sharp;

public sealed partial class CentroidExtractor
{
    /// <summary>
    /// The connected-component pipeline on a float frame, recording the extraction duration (when a
    /// listener is attached) and the centroid count of a successful extraction.
    /// </summary>
    private CentroidExtractionStatus RunCcl(ReadOnlySpan<float> grayInput, int width, int height, CentroidExtractionConfig config, out CentroidExtractionStats stats)
    {
        long start = Tetra3Metrics.Start(Tetra3Metrics.ExtractionDuration);
        CentroidExtractionStatus status = RunCclCore(grayInput, width, height, config, out stats);
        if (status == CentroidExtractionStatus.Ok) RecordExtraction(start, Tetra3Metrics.MethodCcl, stats.Count);
        return status;
    }

    /// <summary>The single-pass pipeline on a float frame, recording the same metrics as <see cref="RunCcl"/>.</summary>
    private CentroidExtractionStatus RunFast(ReadOnlySpan<float> pixels, int width, int height, FastCentroidConfig config, out CentroidExtractionStats stats)
    {
        long start = Tetra3Metrics.Start(Tetra3Metrics.ExtractionDuration);
        CentroidExtractionStatus status = RunFastCore(pixels, width, height, config, out stats);
        if (status == CentroidExtractionStatus.Ok) RecordExtraction(start, Tetra3Metrics.MethodFast, stats.Count);
        return status;
    }

    private static void RecordExtraction(long start, KeyValuePair<string, object?> method, int count)
    {
        Tetra3Metrics.RecordElapsed(Tetra3Metrics.ExtractionDuration, start, method);
        Tetra3Metrics.CentroidsFound.Record(count, method);
    }
}
