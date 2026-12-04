using Microsoft.Extensions.Logging;

namespace Tetra3Sharp;

/// <summary>
/// Where Tetra3Sharp writes its log messages: database generation, loading and saving, catalogue
/// loading, and a Debug-level trace of each solve.
/// </summary>
/// <remarks>
/// <para>
/// The logger is process-wide because databases, solvers and catalogue loaders are created in many
/// places, mostly through static factories, and the allocation-free solve path has nowhere to carry
/// one. Set it once at start-up, for example
/// <c>Tetra3Logging.Logger = loggerFactory.CreateLogger("Tetra3Sharp")</c>.
/// </para>
/// <para>
/// Null (the default) turns logging off: each log site then costs one static read. With a logger set,
/// a site whose level is disabled checks <see cref="ILogger.IsEnabled"/>, computes nothing and
/// allocates nothing. The messages are source-generated (<see cref="LoggerMessageAttribute"/>), so
/// logging is trimming- and AOT-safe, and every message carries its values as structured properties.
/// </para>
/// <para>
/// Event IDs: 100–109 catalogue loading, 110–129 database generation, 130–139 database files,
/// 300–309 the solve, 310–319 the lost-in-space pattern search, 320–329 its candidates, 330–339
/// tracking, 340–349 the WCS refinement. Levels: Information for generation, loading and saving;
/// Warning for skipped catalogue records, a deprecated database format and invalid solve
/// configurations; Debug for the solve trace (several messages per solve) and for sizes and other
/// detail of a database build.
/// </para>
/// </remarks>
public static class Tetra3Logging
{
    /// <summary>The logger every Tetra3Sharp log message goes to; null (the default) for none.</summary>
    public static ILogger? Logger { get; set; }
}
