using BenchmarkDotNet.Attributes;
using Tetra3Sharp.Format;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp.Benchmarks;

/// <summary>
/// T3M star database (category PlateSolve): open + validate a mapped file (target ≤ 50 ms
/// on a Raspberry Pi 4 at 1200 MHz, from 420 ms for a parsed load), and pattern-table lookups (0 B allocated per
/// <c>Get</c>). The file is converted in setup from the oracle database <c>data/db/band-g8.0.t3db</c>
/// (or <c>TETRA3_BENCH_T3DB</c>), found by walking up from the benchmark's folder.
/// </summary>
[MemoryDiagnoser]
[BenchmarkCategory("PlateSolve")]
public class DbLoadBench
{
    private const int Probes = 4096;

    private string _path = null!;
    private MappedStarDb _db = null!;
    private PatternCatalog _patterns = null!;
    private int[] _slots = null!;

    [GlobalSetup]
    public void Setup()
    {
        string t3db = Environment.GetEnvironmentVariable("TETRA3_BENCH_T3DB") ?? FindOracleDb("band-g8.0.t3db");
        _path = Path.Combine(Path.GetTempPath(), $"tetra3sharp-bench-{Environment.ProcessId}.t3m");
        StarDbFile.Write(SolverDatabase.LoadFromFile(t3db), _path, new MappedBuildInfo());
        _db = StarDbFile.Open(_path);
        _patterns = _db.Database.PatternCatalog;

        // Fixed pseudo-random slots (half of them empty, as in a probe).
        _slots = new int[Probes];
        ulong s = 0x9E3779B97F4A7C15;
        for (int i = 0; i < Probes; i++)
        {
            s ^= s << 13;
            s ^= s >> 7;
            s ^= s << 17;
            _slots[i] = (int)(s % (ulong)_patterns.Length);
        }
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _db.Dispose();
        File.Delete(_path);
    }

    /// <summary>Map, validate (header, sections, rank directory, grid, properties, spot checks) and unmap.</summary>
    [Benchmark]
    public int OpenAndValidate()
    {
        using MappedStarDb db = StarDbFile.Open(_path);
        return db.Database.StarCatalog.Count;
    }

    /// <summary>The same through the public API (<see cref="SolverDatabase.OpenMapped(string)"/>, dispose to unmap).</summary>
    [Benchmark]
    public int OpenMapped()
    {
        using SolverDatabase db = SolverDatabase.OpenMapped(_path);
        return db.NumStars;
    }

    /// <summary><see cref="Probes"/> pattern lookups by slot (TryGet: bit test, rank, entry read).</summary>
    [Benchmark(OperationsPerInvoke = Probes)]
    public long Get()
    {
        PatternCatalog patterns = _patterns;
        long sum = 0;
        foreach (int slot in _slots)
        {
            if (patterns.TryGet(slot, out PatternEntry e)) sum += e.StarIndex(0) + e.KeyHash;
        }
        return sum;
    }

    private static string FindOracleDb(string name)
    {
        for (DirectoryInfo? d = new(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            string p = Path.Combine(d.FullName, "data", "db", name);
            if (File.Exists(p)) return p;
        }
        throw new FileNotFoundException($"data/db/{name} not found above {AppContext.BaseDirectory}; set TETRA3_BENCH_T3DB");
    }
}
