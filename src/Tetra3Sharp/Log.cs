using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Logging;

// Every log call site is behind Log.For(level), which returns a logger only when that level is
// enabled, so the arguments are never evaluated for a disabled level; the analyzer cannot see that.
[assembly: SuppressMessage("Performance", "CA1873:Avoid potentially expensive logging", Justification = "Call sites are guarded by Log.For(level).")]

namespace Tetra3Sharp;

/// <summary>
/// The library's log messages, source-generated with <see cref="LoggerMessageAttribute"/> and written
/// to <see cref="Tetra3Logging.Logger"/>. Event IDs are grouped by area: 1xx catalogues and databases,
/// 2xx centroid extraction, 3xx solving (300–309 the solve itself, 310–319 the pattern search,
/// 320–329 candidates, 330–339 tracking, 340–349 the WCS refinement), 4xx calibration. Levels:
/// Information for database generation, loading and saving; Warning for skipped input and invalid
/// solve configurations; Debug for the per-solve trace and for sizes and other detail.
/// </summary>
/// <remarks>
/// Call sites fetch the logger with <see cref="For"/> and compute the arguments only when it returns
/// one, so a disabled level costs a static read and an <see cref="ILogger.IsEnabled"/> call. The 2xx
/// and 4xx ranges are reserved; extraction and calibration log nothing yet.
/// </remarks>
internal static partial class Log
{
    /// <summary>The logger when one is set and <paramref name="level"/> is enabled, else null.</summary>
    internal static ILogger? For(LogLevel level) =>
        Tetra3Logging.Logger is { } logger && logger.IsEnabled(level) ? logger : null;

    // ── 100–109: catalogues ──

    [LoggerMessage(EventId = 100, Level = LogLevel.Information, Message = "Reading the Gaia catalogue {CatalogPath}")]
    internal static partial void LoadingGaia(ILogger logger, string catalogPath);

    [LoggerMessage(EventId = 101, Level = LogLevel.Information, Message = "Read {StarCount} stars from the Gaia catalogue")]
    internal static partial void LoadedGaia(ILogger logger, int starCount);

    [LoggerMessage(EventId = 102, Level = LogLevel.Debug, Message = "Ignored {TrailingBytes} bytes after the {StarCount} star records of the Gaia catalogue")]
    internal static partial void GaiaTrailingBytes(ILogger logger, ulong trailingBytes, ulong starCount);

    [LoggerMessage(EventId = 103, Level = LogLevel.Warning, Message = "Skipped {SkippedCount} Gaia records with a non-finite position or magnitude")]
    internal static partial void GaiaNonFinite(ILogger logger, long skippedCount);

    [LoggerMessage(EventId = 104, Level = LogLevel.Information, Message = "Reading the Hipparcos catalogue {CatalogPath}")]
    internal static partial void LoadingHipparcos(ILogger logger, string catalogPath);

    [LoggerMessage(EventId = 105, Level = LogLevel.Information, Message = "Read {StarCount} stars from the Hipparcos catalogue")]
    internal static partial void LoadedHipparcos(ILogger logger, int starCount);

    [LoggerMessage(EventId = 106, Level = LogLevel.Warning, Message = "Skipped {SkippedCount} Hipparcos lines that could not be parsed")]
    internal static partial void HipparcosSkipped(ILogger logger, int skippedCount);

    // ── 110–129: database generation ──

    [LoggerMessage(EventId = 110, Level = LogLevel.Information, Message = "Generating a database with {PatternBins} pattern bins (maximum pattern error {PatternMaxError})")]
    internal static partial void PatternBins(ILogger logger, uint patternBins, float patternMaxError);

    [LoggerMessage(EventId = 111, Level = LogLevel.Information, Message = "Star positions are at epoch {EpochYear}")]
    internal static partial void ProperMotionEpoch(ILogger logger, double epochYear);

    [LoggerMessage(EventId = 112, Level = LogLevel.Information, Message = "Kept {KeptCount} of {StarCount} stars at magnitude {MaxMagnitude} or brighter")]
    internal static partial void KeptStars(ILogger logger, int keptCount, int starCount, float maxMagnitude);

    [LoggerMessage(EventId = 113, Level = LogLevel.Debug, Message = "Built the star index with HEALPix nside {Nside}")]
    internal static partial void BuiltStarCatalog(ILogger logger, uint nside);

    [LoggerMessage(EventId = 114, Level = LogLevel.Information, Message = "Generating patterns at {FovCount} field-of-view scales from {MinFovDeg:F2}° to {MaxFovDeg:F2}°")]
    internal static partial void GeneratingPatterns(ILogger logger, int fovCount, float minFovDeg, float maxFovDeg);

    [LoggerMessage(EventId = 115, Level = LogLevel.Debug, Message = "Field of view {FovDeg:F2}°: pattern stars at least {SeparationDeg:F3}° apart")]
    internal static partial void ClusterBusterSeparation(ILogger logger, float fovDeg, float separationDeg);

    [LoggerMessage(EventId = 116, Level = LogLevel.Debug, Message = "{PatternStarCount} pattern stars at this field of view")]
    internal static partial void PatternStarsAtFov(ILogger logger, int patternStarCount);

    [LoggerMessage(EventId = 117, Level = LogLevel.Information, Message = "{PatternCount} patterns generated")]
    internal static partial void GeneratedSoFar(ILogger logger, int patternCount);

    [LoggerMessage(EventId = 118, Level = LogLevel.Information, Message = "Added {AddedCount} patterns at this field of view, {PatternCount} in total")]
    internal static partial void AddedPatterns(ILogger logger, long addedCount, int patternCount);

    [LoggerMessage(EventId = 119, Level = LogLevel.Information, Message = "{PatternCount} unique patterns")]
    internal static partial void TotalPatterns(ILogger logger, int patternCount);

    [LoggerMessage(EventId = 120, Level = LogLevel.Debug, Message = "Pattern table: {SlotCount} slots, load factor {LoadFactor:F2}")]
    internal static partial void HashTableSize(ILogger logger, ulong slotCount, double loadFactor);

    [LoggerMessage(EventId = 121, Level = LogLevel.Information, Message = "Database generated")]
    internal static partial void GenerationComplete(ILogger logger);

    [LoggerMessage(EventId = 122, Level = LogLevel.Debug, Message = "Star table: {StarCount} stars, {Bytes} bytes")]
    internal static partial void StarTable(ILogger logger, int starCount, long bytes);

    [LoggerMessage(EventId = 123, Level = LogLevel.Debug, Message = "Pattern table: {SlotCount} slots, {Bytes} bytes")]
    internal static partial void PatternCatalogSize(ILogger logger, int slotCount, long bytes);

    // ── 130–139: database files ──

    [LoggerMessage(EventId = 130, Level = LogLevel.Information, Message = "Saved the database to {Path} ({Bytes} bytes)")]
    internal static partial void SavedDatabase(ILogger logger, string path, int bytes);

    [LoggerMessage(EventId = 131, Level = LogLevel.Information, Message = "Loaded a database of {StarCount} stars and {PatternCount} patterns")]
    internal static partial void LoadedDatabase(ILogger logger, int starCount, uint patternCount);

    [LoggerMessage(EventId = 132, Level = LogLevel.Warning, Message = "Loaded a database in the deprecated format 1, which a later release will stop reading; save it again with SaveToFile to upgrade it (format 2 also loads about four times faster)")]
    internal static partial void FormatOneLoaded(ILogger logger);

    [LoggerMessage(EventId = 133, Level = LogLevel.Information, Message = "Opened a mapped database of {StarCount} stars and {PatternCount} patterns")]
    internal static partial void OpenedMappedDatabase(ILogger logger, int starCount, uint patternCount);

    // ── 300–309: the solve ──

    [LoggerMessage(EventId = 300, Level = LogLevel.Warning, Message = "Solve rejected: invalid configuration: {Reason}")]
    internal static partial void InvalidSolveConfig(ILogger logger, string reason);

    // Debug rather than Warning: it can fire on every frame of a live feed.
    [LoggerMessage(EventId = 301, Level = LogLevel.Debug, Message = "Dropped {DroppedCount} centroids with non-finite coordinates")]
    internal static partial void DroppedNonFinite(ILogger logger, int droppedCount);

    [LoggerMessage(EventId = 302, Level = LogLevel.Debug, Message = "Tracking solve succeeded in {SolveTimeMs:F1} ms with {MatchCount} matched stars")]
    internal static partial void HintedSolveSucceeded(ILogger logger, float solveTimeMs, uint matchCount);

    [LoggerMessage(EventId = 303, Level = LogLevel.Debug, Message = "Tracking solve failed; the hint is strict, so no lost-in-space search")]
    internal static partial void HintedSolveFailedStrict(ILogger logger);

    [LoggerMessage(EventId = 304, Level = LogLevel.Debug, Message = "Tracking solve failed; falling back to a lost-in-space search")]
    internal static partial void HintedSolveFallback(ILogger logger);

    // ── 310–319: pattern search ──

    [LoggerMessage(EventId = 310, Level = LogLevel.Debug, Message = "Searching {FovCount} field-of-view values from {MinFovDeg:F2}° to {MaxFovDeg:F2}°")]
    internal static partial void FovSweep(ILogger logger, int fovCount, float minFovDeg, float maxFovDeg);

    [LoggerMessage(EventId = 311, Level = LogLevel.Debug, Message = "Trying a field of view of {FovDeg:F3}°")]
    internal static partial void TryingFov(ILogger logger, float fovDeg);

    [LoggerMessage(EventId = 312, Level = LogLevel.Debug, Message = "{CentroidCount} centroids, {ThinnedCount} after thinning clusters, {PatternCentroidCount} used for patterns")]
    internal static partial void PatternCentroids(ILogger logger, int centroidCount, int thinnedCount, int patternCentroidCount);

    [LoggerMessage(EventId = 313, Level = LogLevel.Debug, Message = "Match tolerance {MatchMaxError} is below the database's pattern error {PatternMaxError}; using the database's")]
    internal static partial void MatchMaxErrorBelowDatabase(ILogger logger, float matchMaxError, float patternMaxError);

    [LoggerMessage(EventId = 314, Level = LogLevel.Debug, Message = "Match tolerance {MatchMaxError} exceeds the limit {Ceiling} of a {PatternBins}-bin database; clamped")]
    internal static partial void MatchMaxErrorClamped(ILogger logger, float matchMaxError, float ceiling, uint patternBins);

    [LoggerMessage(EventId = 315, Level = LogLevel.Debug, Message = "Up to {PatternCount} image patterns of {PatternSize} stars from {CentroidCount} centroids to check")]
    internal static partial void CheckingPatterns(ILogger logger, int centroidCount, int patternSize, ulong patternCount);

    [LoggerMessage(EventId = 316, Level = LogLevel.Debug, Message = "Search timed out after {ElapsedMs:F1} ms and {PatternsChecked} patterns")]
    internal static partial void SearchTimeout(ILogger logger, float elapsedMs, ulong patternsChecked);

    [LoggerMessage(EventId = 317, Level = LogLevel.Debug, Message = "Pattern budget used up: {PatternsChecked} patterns in {ElapsedMs:F1} ms")]
    internal static partial void PatternBudgetExhausted(ILogger logger, ulong patternsChecked, float elapsedMs);

    // ── 320–329: candidates ──

    [LoggerMessage(EventId = 320, Level = LogLevel.Debug, Message = "Candidate {Candidate}: {MatchCount} matched stars, false-match probability {Probability:G3}, field of view {FovDeg:F3}°; refining")]
    internal static partial void CandidateRefining(ILogger logger, ulong candidate, int matchCount, double probability, float fovDeg);

    [LoggerMessage(EventId = 321, Level = LogLevel.Debug, Message = "Candidate {Candidate} rejected after refinement: {MatchCountBefore} matched stars before, {MatchCountAfter} after, corrected probability {Probability:G3}")]
    internal static partial void CandidateRejected(ILogger logger, ulong candidate, int matchCountBefore, int matchCountAfter, double probability);

    [LoggerMessage(EventId = 322, Level = LogLevel.Debug, Message = "Candidate {Candidate} accepted: {MatchCount} matched stars, corrected probability {Probability:G3}, field of view {FovDeg:F3}°")]
    internal static partial void Match(ILogger logger, int matchCount, ulong candidate, double probability, float fovDeg);

    // ── 330–339: tracking ──

    [LoggerMessage(EventId = 330, Level = LogLevel.Debug, Message = "Tracking: {StarCount} catalogue stars within {ConeDeg:F3}° of the hint")]
    internal static partial void TrackingHintCone(ILogger logger, float coneDeg, int starCount);

    [LoggerMessage(EventId = 331, Level = LogLevel.Debug, Message = "Tracking: {PairCount} nearest-neighbour pairs within {RadiusArcsec:F1} arcsec")]
    internal static partial void TrackingInitialMatch(ILogger logger, int pairCount, float radiusArcsec);

    [LoggerMessage(EventId = 332, Level = LogLevel.Debug, Message = "Tracking: verification failed with {MatchCount} matched stars, false-match probability {Probability:G3}")]
    internal static partial void TrackingRejected(ILogger logger, int matchCount, double probability);

    [LoggerMessage(EventId = 333, Level = LogLevel.Debug, Message = "Tracking: verified with {MatchCount} matched stars, false-match probability {Probability:G3}")]
    internal static partial void TrackingVerified(ILogger logger, int matchCount, double probability);

    // ── 340–349: WCS refinement ──

    [LoggerMessage(EventId = 340, Level = LogLevel.Debug, Message = "Refining from RA {RaDeg:F4}°, Dec {DecDeg:F4}°, roll {ThetaDeg:F4}°, pixel scale {PixelScale:G6} rad/px, {MatchCount} matches of {CentroidCount} centroids")]
    internal static partial void WcsInitial(ILogger logger, double raDeg, double decDeg, double thetaDeg, double pixelScale, int matchCount, int centroidCount);

    [LoggerMessage(EventId = 341, Level = LogLevel.Debug, Message = "Refinement stopped: the least-squares fit had too few points or was singular")]
    internal static partial void WcsLsFitFailed(ILogger logger);

    [LoggerMessage(EventId = 342, Level = LogLevel.Debug, Message = "Refinement step {Iteration}: roll change {DThetaDeg:G4}°, offset ({DXi:G4}, {DEta:G4}) rad")]
    internal static partial void WcsInner(ILogger logger, int iteration, double dThetaDeg, double dXi, double dEta);

    [LoggerMessage(EventId = 343, Level = LogLevel.Debug, Message = "Refinement pass {Iteration}: outlier clip kept {MatchCountAfter} of {MatchCountBefore} matches (sigma {Sigma:G3} rad, threshold {Threshold:G3} rad)")]
    internal static partial void WcsMadClip(ILogger logger, uint iteration, int matchCountBefore, int matchCountAfter, double sigma, double threshold);

    [LoggerMessage(EventId = 344, Level = LogLevel.Debug, Message = "Refinement pass {Iteration}: re-matching within {RadiusPx:F1} px took {MatchCountBefore} matches to {MatchCountAfter}")]
    internal static partial void WcsReassociate(ILogger logger, uint iteration, int matchCountBefore, int matchCountAfter, double radiusPx);

    [LoggerMessage(EventId = 345, Level = LogLevel.Debug, Message = "Refinement converged after pass {Iteration}")]
    internal static partial void WcsConverged(ILogger logger, uint iteration);

    [LoggerMessage(EventId = 346, Level = LogLevel.Debug, Message = "Final outlier clip {Pass}: kept {MatchCountAfter} of {MatchCountBefore} matches")]
    internal static partial void WcsFinalClip(ILogger logger, int pass, int matchCountBefore, int matchCountAfter);

    [LoggerMessage(EventId = 347, Level = LogLevel.Debug, Message = "Refinement done: {MatchCount} matches, roll {ThetaDeg:F4}°, residual RMS {RmseArcsec:F2} arcsec, 90th percentile {P90Arcsec:F2} arcsec, max {MaxArcsec:F2} arcsec")]
    internal static partial void WcsDone(ILogger logger, int matchCount, double thetaDeg, double rmseArcsec, double p90Arcsec, double maxArcsec);
}
