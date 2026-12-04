using System.Reflection;
using Microsoft.Extensions.Logging;
using Tetra3Sharp.Tests.Fixtures;
using Tetra3Sharp.Tests.Solver;
using Xunit;

namespace Tetra3Sharp.Tests;

/// <summary>
/// The library's log messages through <see cref="Tetra3Logging.Logger"/>: event IDs, levels and
/// structured values (not the wording), and that logging off or at a disabled level costs a warm
/// solve no allocation.
/// </summary>
[Collection(GlobalStateTests.Name)]
public sealed class LoggingTests
{
    private static readonly LoggerMessageAttribute[] Messages =
    [
        .. typeof(Tetra3Logging).Assembly.GetType("Tetra3Sharp.Log")!
            .GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
            .Select(m => m.GetCustomAttribute<LoggerMessageAttribute>())
            .OfType<LoggerMessageAttribute>(),
    ];

    [Fact]
    public void EventIds_AreUniqueAndGroupedByArea()
    {
        Assert.True(Messages.Length >= 40, $"{Messages.Length} messages");
        Assert.Equal(Messages.Length, Messages.Select(m => m.EventId).Distinct().Count());
        foreach (LoggerMessageAttribute m in Messages)
        {
            Assert.InRange(m.EventId, 100, 499);
            Assert.DoesNotContain("{:", m.Message, StringComparison.Ordinal);
            // The per-solve trace stays at Debug, except an invalid configuration.
            if (m.EventId >= 300 && m.EventId < 400 && m.EventId != 300) Assert.Equal(LogLevel.Debug, m.Level);
        }
        Assert.Equal(LogLevel.Warning, Messages.Single(m => m.EventId == 300).Level);
    }

    [Fact]
    public void InvalidConfig_Warns_AndNonFiniteCentroidsAreReported()
    {
        var capture = new CapturingLogger(LogLevel.Debug);
        Tetra3Logging.Logger = capture;
        try
        {
            PlateSolver solver = DatabaseTests.TinyDb().CreateSolver();
            Assert.Equal(SolveStatus.InvalidConfig, solver.SolveFromCentroids([new Centroid(1, 2)], new SolveConfig()).Status);
            LogEntry invalid = Assert.Single(capture.Take());
            Assert.Equal(300, invalid.EventId.Id);
            Assert.Equal(nameof(Log.InvalidSolveConfig), invalid.EventId.Name);
            Assert.Equal(LogLevel.Warning, invalid.Level);
            Assert.False(string.IsNullOrEmpty(invalid.Values["Reason"] as string));

            SolveConfig ok = SolveConfig.CreateDeg(8.9, 1280, 720);
            solver.SolveFromCentroids([new Centroid(float.NaN, 0), new Centroid(1, 1), new Centroid(0, float.PositiveInfinity)], ok);
            LogEntry dropped = CapturingLogger.Single(capture.Take(), 301);
            Assert.Equal(LogLevel.Debug, dropped.Level);
            Assert.Equal(2, dropped.Values["DroppedCount"]);
        }
        finally
        {
            Tetra3Logging.Logger = null;
        }
    }

    [Fact]
    public void DatabaseGenerationSaveAndLoad_LogAtInformation()
    {
        var stars = new CatalogStar[40];
        for (int i = 0; i < stars.Length; i++) stars[i] = new CatalogStar(1000 + i, 0.15f * i, (0.07f * (i % 20)) - 0.7f, i / 2);
        var config = new GenerateDatabaseConfig { MaxFovDeg = 115.0f, VerificationStarsPerFov = 1, PatternsPerLatticeField = 5, LatticeFieldOversampling = 2, EpochProperMotionYear = null };
        string path = Path.Combine(Path.GetTempPath(), $"tetra3sharp-log-{Guid.NewGuid():N}.t3db");
        var capture = new CapturingLogger(LogLevel.Information);
        Tetra3Logging.Logger = capture;
        try
        {
            SolverDatabase db = SolverDatabase.GenerateFromStarList(stars, config, 1991.25);
            List<LogEntry> gen = capture.Take();
            Assert.All(gen, e => Assert.Equal(LogLevel.Information, e.Level));
            Assert.Equal(1991.25, CapturingLogger.Single(gen, 111).Values["EpochYear"]);
            LogEntry kept = CapturingLogger.Single(gen, 112);
            Assert.Equal(4, kept.Values["KeptCount"]);
            Assert.Equal(40, kept.Values["StarCount"]);
            LogEntry fovs = CapturingLogger.Single(gen, 114);
            Assert.Equal(1, fovs.Values["FovCount"]);
            Assert.Equal(115.0f, (float)fovs.Values["MaxFovDeg"]!, 3);
            Assert.Equal((int)db.Props.NumPatterns, CapturingLogger.Single(gen, 119).Values["PatternCount"]);
            CapturingLogger.Single(gen, 121);
            // Detail (sizes, the star index) is Debug only.
            Assert.DoesNotContain(gen, e => e.EventId.Id is 113 or 120 or 122 or 123);

            db.SaveToFile(path);
            LogEntry saved = Assert.Single(capture.Take());
            Assert.Equal(130, saved.EventId.Id);
            Assert.Equal(path, saved.Values["Path"]);

            SolverDatabase.LoadFromFile(path);
            LogEntry loaded = Assert.Single(capture.Take());
            Assert.Equal(131, loaded.EventId.Id);
            Assert.Equal(db.StarCatalog.Count, loaded.Values["StarCount"]);
            Assert.Equal(db.Props.NumPatterns, loaded.Values["PatternCount"]);

            using SolverDatabase mapped = SolverDatabase.LoadMapped(db.ToMappedBytes());
            LogEntry opened = Assert.Single(capture.Take());
            Assert.Equal(133, opened.EventId.Id);
            Assert.Equal(db.StarCatalog.Count, opened.Values["StarCount"]);
        }
        finally
        {
            Tetra3Logging.Logger = null;
            File.Delete(path);
        }
    }

    [Fact]
    public void NoLogger_WarmSolveAllocatesNothing()
    {
        Assert.Null(Tetra3Logging.Logger);
        (PlateSolver solver, Centroid[] c, SolveConfig lis, SolveConfig track) = WarmSolve.Setup();
        Assert.Equal(0, WarmSolve.Allocations(solver, c, lis, track));
    }

    [Fact]
    public void LoggerWithDebugDisabled_WarmSolveAllocatesNothing()
    {
        (PlateSolver solver, Centroid[] c, SolveConfig lis, SolveConfig track) = WarmSolve.Setup();
        var logger = new CapturingLogger(LogLevel.Information);
        Tetra3Logging.Logger = logger;
        try
        {
            Assert.Equal(0, WarmSolve.Allocations(solver, c, lis, track));
            Assert.Empty(logger.Take());
        }
        finally
        {
            Tetra3Logging.Logger = null;
        }
    }

    [Fact]
    public void DebugLogging_TracesASolve()
    {
        (PlateSolver solver, Centroid[] c, SolveConfig lis, SolveConfig track) = WarmSolve.Setup();
        var logger = new CapturingLogger(LogLevel.Debug);
        Tetra3Logging.Logger = logger;
        try
        {
            SolveResult tracked = solver.SolveFromCentroids(c, track);
            List<LogEntry> t = logger.Take();
            Assert.All(t, e => Assert.Equal(LogLevel.Debug, e.Level));
            Assert.True((int)CapturingLogger.Single(t, 330).Values["StarCount"]! > 0);
            Assert.True((int)CapturingLogger.Single(t, 333).Values["MatchCount"]! >= tracked.NumMatches);
            Assert.Equal(tracked.NumMatches, CapturingLogger.Single(t, 302).Values["MatchCount"]);
            Assert.Contains(t, e => e.EventId.Id == 347);

            // A threshold nothing meets, so the one-pattern budget runs out.
            lis.MaxPatternsChecked = 1;
            lis.MatchMaxError = 1e-6f;
            lis.MatchThreshold = 1e-300;
            Assert.Equal(SolveStatus.Timeout, solver.SolveFromCentroids(c, lis).Status);
            List<LogEntry> l = logger.Take();
            LogEntry tolerance = CapturingLogger.Single(l, 313);
            Assert.Equal(1e-6f, tolerance.Values["MatchMaxError"]);
            Assert.Equal(1e-3f, tolerance.Values["PatternMaxError"]);
            Assert.Equal(1UL, CapturingLogger.Single(l, 317).Values["PatternsChecked"]);
            Assert.Contains(l, e => e.EventId.Id == 310);
        }
        finally
        {
            Tetra3Logging.Logger = null;
        }
    }
}
