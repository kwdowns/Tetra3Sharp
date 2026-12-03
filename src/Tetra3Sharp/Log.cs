// Ported to C# from tetra3 0.14.0 (src/catalogs/gaia.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.
// Ported to C# from tetra3 0.14.0 (src/catalogs/hipparcos.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.
// Ported to C# from tetra3 0.14.0 (src/solver/database.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.
// Ported to C# from tetra3 0.14.0 (src/solver/preprocess.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.
// Ported to C# from tetra3 0.14.0 (src/solver/solve.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.
// Ported to C# from tetra3 0.14.0 (src/solver/pattern_search.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.
// Ported to C# from tetra3 0.14.0 (src/solver/track.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.
// Ported to C# from tetra3 0.14.0 (src/solver/wcs_refine.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;

// Every log call site is behind Log.For(level), which returns a logger only when that level is
// enabled, so the arguments are never evaluated for a disabled level; the analyzer cannot see that.
[assembly: SuppressMessage("Performance", "CA1873:Avoid potentially expensive logging", Justification = "Call sites are guarded by Log.For(level).")]

namespace Tetra3Sharp;

/// <summary>
/// tetra3's <c>info!</c> / <c>warn!</c> / <c>debug!</c> sites as source-generated log messages,
/// written to <see cref="Tetra3Logging.Logger"/>. Each message keeps tetra3's text; Rust's
/// <c>{:.N}</c> becomes <c>FN</c>, <c>{:.Ne}</c> the custom <c>0.0…e0</c> format (the same digits and
/// exponent form), and <c>{:?}</c> values are preformatted with <see cref="RustDebug(double?)"/>.
/// Call sites fetch the logger with <see cref="For"/> and compute arguments only when it returns one.
/// </summary>
internal static partial class Log
{
    /// <summary>The logger when one is set and <paramref name="level"/> is enabled, else null.</summary>
    internal static ILogger? For(LogLevel level) =>
        Tetra3Logging.Logger is { } logger && logger.IsEnabled(level) ? logger : null;

    /// <summary>Rust's <c>{:?}</c> of an <c>Option&lt;f64&gt;</c>: <c>Some(2026.0)</c> or <c>None</c>.</summary>
    internal static string RustDebug(double? v) => v is double d ? $"Some({RustDebugFloat(d.ToString("R", CultureInfo.InvariantCulture))})" : "None";

    /// <summary>Rust's <c>{:?}</c> of a <c>Vec&lt;f32&gt;</c>: <c>[7.8, 9.5]</c>.</summary>
    internal static string RustDebug(ReadOnlySpan<float> values)
    {
        var sb = new StringBuilder("[");
        for (int i = 0; i < values.Length; i++)
        {
            if (i > 0) sb.Append(", ");
            sb.Append(RustDebugFloat(values[i].ToString("R", CultureInfo.InvariantCulture)));
        }
        return sb.Append(']').ToString();
    }

    /// <summary>Rust's float <c>Debug</c> always shows a fraction: <c>2026</c> → <c>2026.0</c>.</summary>
    private static string RustDebugFloat(string shortest) =>
        shortest.AsSpan().IndexOfAny(".EIN") >= 0 ? shortest : shortest + ".0";

    // ── catalogs/gaia.rs ──

    [LoggerMessage(EventId = 1, Level = LogLevel.Debug, Message = "Gaia binary: {TrailingBytes} trailing byte(s) after the {NumStars}-star block; ignoring")]
    internal static partial void GaiaTrailingBytes(ILogger logger, ulong trailingBytes, ulong numStars);

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "Gaia binary: skipped {NonFinite} record(s) with non-finite ra/dec/mag")]
    internal static partial void GaiaNonFinite(ILogger logger, long nonFinite);

    // ── solver/database.rs ──

    [LoggerMessage(EventId = 3, Level = LogLevel.Information, Message = "Loading Gaia catalog from {CatalogPath}")]
    internal static partial void LoadingGaia(ILogger logger, string catalogPath);

    [LoggerMessage(EventId = 4, Level = LogLevel.Information, Message = "Loaded {Count} Gaia entries")]
    internal static partial void LoadedGaia(ILogger logger, int count);

    [LoggerMessage(EventId = 5, Level = LogLevel.Information, Message = "Pattern bins: {PatternBins}, max_error: {MaxError}")]
    internal static partial void PatternBins(ILogger logger, uint patternBins, float maxError);

    [LoggerMessage(EventId = 6, Level = LogLevel.Information, Message = "Proper motion epoch: {Epoch}")]
    internal static partial void ProperMotionEpoch(ILogger logger, string epoch);

    [LoggerMessage(EventId = 7, Level = LogLevel.Information, Message = "Kept {Kept} of {Total} stars brighter than magnitude {MaxMagnitude:F1}")]
    internal static partial void KeptStars(ILogger logger, int kept, int total, float maxMagnitude);

    [LoggerMessage(EventId = 8, Level = LogLevel.Information, Message = "Built star catalog with nside={Nside}")]
    internal static partial void BuiltStarCatalog(ILogger logger, uint nside);

    [LoggerMessage(EventId = 9, Level = LogLevel.Information, Message = "Generating patterns at {Count} FOV scales: {FovsDeg} deg")]
    internal static partial void GeneratingPatterns(ILogger logger, int count, string fovsDeg);

    [LoggerMessage(EventId = 10, Level = LogLevel.Information, Message = "FOV {FovDeg:F2}°: cluster-buster separation {SeparationDeg:F3}°")]
    internal static partial void ClusterBusterSeparation(ILogger logger, float fovDeg, float separationDeg);

    [LoggerMessage(EventId = 11, Level = LogLevel.Information, Message = "Pattern stars at this FOV: {Count}")]
    internal static partial void PatternStarsAtFov(ILogger logger, int count);

    [LoggerMessage(EventId = 12, Level = LogLevel.Information, Message = "Generated {Count} patterns so far...")]
    internal static partial void GeneratedSoFar(ILogger logger, int count);

    [LoggerMessage(EventId = 13, Level = LogLevel.Information, Message = "Added {Added} new patterns at this FOV ({Total} total)")]
    internal static partial void AddedPatterns(ILogger logger, long added, int total);

    [LoggerMessage(EventId = 14, Level = LogLevel.Information, Message = "Total unique patterns: {Count}")]
    internal static partial void TotalPatterns(ILogger logger, int count);

    [LoggerMessage(EventId = 15, Level = LogLevel.Information, Message = "Hash table size: {Slots} (load factor {LoadFactor:F2})")]
    internal static partial void HashTableSize(ILogger logger, ulong slots, double loadFactor);

    [LoggerMessage(EventId = 16, Level = LogLevel.Information, Message = "Database generation complete.")]
    internal static partial void GenerationComplete(ILogger logger);

    [LoggerMessage(EventId = 17, Level = LogLevel.Information, Message = "Star table: {NumStars} stars ({Bytes} bytes)")]
    internal static partial void StarTable(ILogger logger, int numStars, long bytes);

    [LoggerMessage(EventId = 18, Level = LogLevel.Information, Message = "Pattern catalog: {Slots} slots ({Bytes} bytes)")]
    internal static partial void PatternCatalogSize(ILogger logger, int slots, long bytes);

    [LoggerMessage(EventId = 19, Level = LogLevel.Information, Message = "Saved database to {Path} ({Bytes} bytes)")]
    internal static partial void SavedDatabase(ILogger logger, string path, int bytes);

    [LoggerMessage(EventId = 20, Level = LogLevel.Information, Message = "Loaded database: {NumStars} stars, {NumPatterns} patterns")]
    internal static partial void LoadedDatabase(ILogger logger, int numStars, uint numPatterns);

    // ── solver/solve.rs, solver/preprocess.rs ──

    [LoggerMessage(EventId = 21, Level = LogLevel.Warning, Message = "solve_from_centroids: invalid input: {Error}")]
    internal static partial void InvalidSolveConfig(ILogger logger, string error);

    [LoggerMessage(EventId = 22, Level = LogLevel.Debug, Message = "Dropped {Count} non-finite centroid(s) before solve")]
    internal static partial void DroppedNonFinite(ILogger logger, int count);

    [LoggerMessage(EventId = 23, Level = LogLevel.Debug, Message = "Hinted solve succeeded in {SolveTimeMs:F1} ms ({NumMatches} matches)")]
    internal static partial void HintedSolveSucceeded(ILogger logger, float solveTimeMs, uint numMatches);

    [LoggerMessage(EventId = 24, Level = LogLevel.Debug, Message = "Hinted solve failed and strict_hint is set — returning failure")]
    internal static partial void HintedSolveFailedStrict(ILogger logger);

    [LoggerMessage(EventId = 25, Level = LogLevel.Debug, Message = "Hinted solve failed; falling back to lost-in-space")]
    internal static partial void HintedSolveFallback(ILogger logger);

    [LoggerMessage(EventId = 26, Level = LogLevel.Debug, Message = "Candidate {Candidate}: {Matches} matches, p={Prob:0.00e0}, fov={FovDeg:F3}° — refining")]
    internal static partial void CandidateRefining(ILogger logger, ulong candidate, int matches, double prob, float fovDeg);

    [LoggerMessage(EventId = 27, Level = LogLevel.Debug, Message = "Candidate {Candidate} rejected after refinement: {Before} → {After} matches, corrected p={Prob:0.00e0}")]
    internal static partial void CandidateRejected(ILogger logger, ulong candidate, int before, int after, double prob);

    [LoggerMessage(EventId = 28, Level = LogLevel.Debug, Message = "MATCH: {Matches} verified matches (candidate {Candidate}), corrected p={Prob:0.00e0}, fov={FovDeg:F3}°")]
    internal static partial void Match(ILogger logger, int matches, ulong candidate, double prob, float fovDeg);

    // ── solver/pattern_search.rs ──

    [LoggerMessage(EventId = 29, Level = LogLevel.Debug, Message = "FOV sweep: {Count} values from {MinDeg:F2}° to {MaxDeg:F2}°")]
    internal static partial void FovSweep(ILogger logger, int count, float minDeg, float maxDeg);

    [LoggerMessage(EventId = 30, Level = LogLevel.Debug, Message = "Trying FOV = {FovDeg:F3}°")]
    internal static partial void TryingFov(ILogger logger, float fovDeg);

    [LoggerMessage(EventId = 31, Level = LogLevel.Debug, Message = "Centroids: {Total} total, {AfterThinning} for patterns after cluster busting, {PatternCentroids} after the brightness cap")]
    internal static partial void PatternCentroids(ILogger logger, int total, int afterThinning, int patternCentroids);

    [LoggerMessage(EventId = 32, Level = LogLevel.Debug, Message = "match_max_error {UserError:0.00e0} below database pattern_max_error {DbError:0.00e0}; using the latter")]
    internal static partial void MatchMaxErrorBelowDatabase(ILogger logger, float userError, float dbError);

    [LoggerMessage(EventId = 33, Level = LogLevel.Debug, Message = "match_max_error {Error:0.00e0} exceeds enumeration ceiling {Ceiling:0.00e0} ({Bins} bins); clamping")]
    internal static partial void MatchMaxErrorClamped(ILogger logger, float error, float ceiling, uint bins);

    [LoggerMessage(EventId = 34, Level = LogLevel.Debug, Message = "Checking up to C({N},{K}) = {Count} image patterns")]
    internal static partial void CheckingPatterns(ILogger logger, int n, int k, ulong count);

    [LoggerMessage(EventId = 35, Level = LogLevel.Debug, Message = "Timeout after {ElapsedMs:F1}ms ({PatternsChecked} patterns checked)")]
    internal static partial void SearchTimeout(ILogger logger, float elapsedMs, ulong patternsChecked);

    [LoggerMessage(EventId = 36, Level = LogLevel.Debug, Message = "Pattern budget exhausted: {PatternsChecked} patterns checked in {ElapsedMs:F1}ms")]
    internal static partial void PatternBudgetExhausted(ILogger logger, ulong patternsChecked, float elapsedMs);

    // ── solver/track.rs ──

    [LoggerMessage(EventId = 37, Level = LogLevel.Debug, Message = "Tracking: hint cone {ConeDeg:F3}° → {Stars} catalog stars")]
    internal static partial void TrackingHintCone(ILogger logger, float coneDeg, int stars);

    [LoggerMessage(EventId = 38, Level = LogLevel.Debug, Message = "Tracking: initial NN match → {Pairs} pairs (radius {RadiusArcsec:F1}″)")]
    internal static partial void TrackingInitialMatch(ILogger logger, int pairs, float radiusArcsec);

    [LoggerMessage(EventId = 39, Level = LogLevel.Debug, Message = "Tracking: verification rejected (matches={Matches}, prob={Prob:0.00e0})")]
    internal static partial void TrackingRejected(ILogger logger, int matches, double prob);

    [LoggerMessage(EventId = 40, Level = LogLevel.Debug, Message = "Tracking: VERIFIED — {Matches} matches, prob={Prob:0.00e0}")]
    internal static partial void TrackingVerified(ILogger logger, int matches, double prob);

    // ── solver/wcs_refine.rs ──

    [LoggerMessage(EventId = 41, Level = LogLevel.Debug, Message = "WCS refine: initial CRVAL = ({RaDeg:F4}°, {DecDeg:F4}°), θ = {ThetaDeg:F4}°, ps = {PixelScale:0.000000e0} rad/px, {Matches} matches, {Centroids} centroids")]
    internal static partial void WcsInitial(ILogger logger, double raDeg, double decDeg, double thetaDeg, double pixelScale, int matches, int centroids);

    [LoggerMessage(EventId = 42, Level = LogLevel.Debug, Message = "WCS refine: LS fit failed (too few valid or singular), aborting")]
    internal static partial void WcsLsFitFailed(ILogger logger);

    [LoggerMessage(EventId = 43, Level = LogLevel.Debug, Message = "  inner {Iteration}: δθ={DThetaDeg:0.000e0}°, offset=({DXi:0.000e0}, {DEta:0.000e0}) rad")]
    internal static partial void WcsInner(ILogger logger, int iteration, double dThetaDeg, double dXi, double dEta);

    [LoggerMessage(EventId = 44, Level = LogLevel.Debug, Message = "  outer {Iteration}: MAD clip: {Before} → {After} matches (σ={Sigma:0.00e0} rad, threshold={Threshold:0.00e0} rad)")]
    internal static partial void WcsMadClip(ILogger logger, uint iteration, int before, int after, double sigma, double threshold);

    [LoggerMessage(EventId = 45, Level = LogLevel.Debug, Message = "  outer {Iteration}: re-associate: {Before} → {After} matches (radius={RadiusPx:F1} px)")]
    internal static partial void WcsReassociate(ILogger logger, uint iteration, int before, int after, double radiusPx);

    [LoggerMessage(EventId = 46, Level = LogLevel.Debug, Message = "  outer {Iteration}: converged")]
    internal static partial void WcsConverged(ILogger logger, uint iteration);

    [LoggerMessage(EventId = 47, Level = LogLevel.Debug, Message = "  final clip {Pass}: {Before} → {After} matches")]
    internal static partial void WcsFinalClip(ILogger logger, int pass, int before, int after);

    [LoggerMessage(EventId = 48, Level = LogLevel.Debug, Message = "WCS refine done: {Matches} matches, θ={ThetaDeg:F4}°, RMSE={RmseArcsec:F2}\" p90={P90Arcsec:F2}\" max={MaxArcsec:F2}\"")]
    internal static partial void WcsDone(ILogger logger, int matches, double thetaDeg, double rmseArcsec, double p90Arcsec, double maxArcsec);

    [LoggerMessage(EventId = 49, Level = LogLevel.Warning, Message = "Loaded a format-1 solver database (written by tetra3 0.13 or earlier). Format 1 is deprecated and stops loading at the next format change; re-save it with save_to_file to upgrade (format 2 also loads ~4x faster).")]
    internal static partial void FormatOneLoaded(ILogger logger);

    [LoggerMessage(EventId = 50, Level = LogLevel.Warning, Message = "Hipparcos catalog: skipped {Dropped} unparseable line(s)")]
    internal static partial void HipparcosSkipped(ILogger logger, int dropped);

    [LoggerMessage(EventId = 51, Level = LogLevel.Information, Message = "Loading Hipparcos catalog from {CatalogPath}")]
    internal static partial void LoadingHipparcos(ILogger logger, string catalogPath);

    [LoggerMessage(EventId = 52, Level = LogLevel.Information, Message = "Loaded {Count} raw Hipparcos entries")]
    internal static partial void LoadedHipparcos(ILogger logger, int count);
}
