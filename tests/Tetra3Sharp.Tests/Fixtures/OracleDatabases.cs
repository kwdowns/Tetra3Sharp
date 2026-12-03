using Tetra3Sharp.Format;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp.Tests.Fixtures;

/// <summary>
/// The oracle database <c>band-g8.0.t3db</c>, loaded once per test run both ways a database can be
/// opened: T3DB import, and T3DB → temporary SLDB → memory map. It is the Python-built file from
/// <c>TETRA3_ORACLE_DB_DIR</c> when present; otherwise it is generated here from
/// <c>TETRA3_GAIA_CATALOG</c> with the same four parameters (the database gate B proves the two are
/// byte-identical), then round-tripped through the T3DB bytes as a file load would be.
/// </summary>
internal static class OracleDatabases
{
    public const string BandG80 = "band-g8.0.t3db";

    private static readonly Lazy<SolverDatabase> T3dbLazy = new(LoadOrGenerate);
    private static readonly Lazy<MappedStarDb> SldbLazy = new(OpenSldb);

    /// <summary>The imported T3DB (skips the caller when the file is absent).</summary>
    public static SolverDatabase T3db
    {
        get
        {
            Require();
            return T3dbLazy.Value;
        }
    }

    /// <summary>The same database converted to SLDB and memory-mapped (skips the caller when absent).</summary>
    public static SolverDatabase Sldb
    {
        get
        {
            Require();
            return SldbLazy.Value.Database;
        }
    }

    /// <summary>Path of the temporary SLDB file behind <see cref="Sldb"/>.</summary>
    public static string SldbPath
    {
        get
        {
            _ = Sldb;
            return _sldbPath!;
        }
    }

    private static string? _sldbPath;

    /// <summary><see cref="T3db"/> or <see cref="Sldb"/> by name ("t3db" / "sldb").</summary>
    public static SolverDatabase Get(string kind) => kind == "sldb" ? Sldb : T3db;

    /// <summary>Skips the caller unless the oracle file or the Gaia catalogue is available.</summary>
    public static void Require()
    {
        if (PinnedData.FindOracleDb(BandG80) is null) PinnedData.RequireGaia();
    }

    private static SolverDatabase LoadOrGenerate()
    {
        if (PinnedData.FindOracleDb(BandG80) is string path) return SolverDatabase.LoadFromFile(path);
        _ = PinnedData.Gaia; // sha256 check of the pinned input
        var config = new GenerateDatabaseConfig
        {
            MaxFovDeg = 9.5f,
            MinFovDeg = 7.8f,
            StarMaxMagnitude = 8.0f,
            EpochProperMotionYear = 2026.0,
        };
        return SolverDatabase.FromArray(SolverDatabase.GenerateFromGaia(PinnedData.GaiaPath!, config).ToBytes());
    }

    private static MappedStarDb OpenSldb()
    {
        string path = Path.Combine(Path.GetTempPath(), $"tetra3sharp-solve-{Environment.ProcessId}-{Guid.NewGuid():N}.sldb");
        StarDbFile.Write(T3dbLazy.Value, path, new StarDbBuildInfo { SourceSha256 = Convert.FromHexString(PinnedData.GaiaSha256), Tetra3Version = "0.14.1" });
        MappedStarDb mapped = StarDbFile.Open(path);
        _sldbPath = path;
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            mapped.Dispose();
            try
            {
                File.Delete(path);
            }
            catch (IOException)
            {
            }
        };
        return mapped;
    }
}
