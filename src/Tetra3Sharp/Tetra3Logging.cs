using Microsoft.Extensions.Logging;

namespace Tetra3Sharp;

/// <summary>
/// Where Tetra3Sharp writes its log messages: tetra3's <c>log</c> records (database generation,
/// loading and saving, catalogue loading, and the solver's debug trace), with the same text.
/// </summary>
/// <remarks>
/// <para>
/// tetra3 logs through the process-wide <c>log</c> facade, so this is a single static logger too:
/// the database, the solvers and the catalogue loaders are reached from many places, and threading
/// a logger through every one (and through the allocation-free solve path) would cost more than it
/// gives. Set it once at start-up, for example
/// <c>Tetra3Logging.Logger = loggerFactory.CreateLogger("Tetra3Sharp")</c>.
/// </para>
/// <para>
/// Null (the default) turns logging off: each log site then costs one static read. With a logger set,
/// a site whose level is disabled checks <see cref="ILogger.IsEnabled"/> and allocates nothing;
/// the messages are source-generated (<c>LoggerMessage</c>), so logging is trimming- and AOT-safe.
/// Levels follow tetra3: Information for generation, load and save; Warning for skipped catalogue
/// records and invalid solve configurations; Debug for the solver trace (several lines per solve).
/// </para>
/// </remarks>
public static class Tetra3Logging
{
    /// <summary>The logger every Tetra3Sharp log message goes to; null (the default) for none.</summary>
    public static ILogger? Logger { get; set; }
}
