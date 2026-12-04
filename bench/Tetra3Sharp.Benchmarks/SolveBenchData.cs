using System.Globalization;
using System.Text.Json;
using BenchmarkDotNet.Attributes;
using Tetra3Sharp;
using Tetra3Sharp.Format;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp.Benchmarks;

/// <summary>Shared setup of the solve benchmarks: the mapped oracle database and golden centroids.</summary>
internal static class SolveBenchData
{
    /// <summary>Converts the oracle T3DB (or <c>TETRA3_BENCH_T3DB</c>) to a temporary T3M and maps it.</summary>
    public static (SolverDatabase Db, string Path) OpenDatabase(string tag)
    {
        string t3db = Environment.GetEnvironmentVariable("TETRA3_BENCH_T3DB") ?? FindUp(Path.Combine("data", "db", "band-g8.0.t3db"));
        string path = Path.Combine(Path.GetTempPath(), $"tetra3sharp-{tag}-{Environment.ProcessId}.t3m");
        StarDbFile.Write(SolverDatabase.LoadFromFile(t3db), path, new MappedBuildInfo());
        return (SolverDatabase.OpenMapped(path), path);
    }

    /// <summary>A frame's centroid rows from <c>solve_fresh30.json</c> (or <c>TETRA3_BENCH_SOLVE_GOLDEN</c>).</summary>
    public static (Centroid[] Centroids, uint Width, uint Height) LoadFrame(string name)
    {
        using JsonDocument golden = JsonDocument.Parse(File.ReadAllBytes(Environment.GetEnvironmentVariable("TETRA3_BENCH_SOLVE_GOLDEN") ?? FindUp(Path.Combine("tests", "Tetra3Sharp.Tests", "Oracle", "solve_fresh30.json"))));
        JsonElement frame = golden.RootElement.GetProperty("frames").EnumerateArray().First(f => f.GetProperty("name").GetString() == name);
        JsonElement rows = frame.GetProperty("centroids");
        var centroids = new Centroid[rows.GetArrayLength()];
        int i = 0;
        foreach (JsonElement r in rows.EnumerateArray())
        {
            centroids[i++] = r[3].ValueKind == JsonValueKind.Null
                ? new Centroid(SingleFromHex(r[0]), SingleFromHex(r[1]), SingleFromHex(r[2]))
                : new Centroid(SingleFromHex(r[0]), SingleFromHex(r[1]), SingleFromHex(r[2]), SingleFromHex(r[3]), SingleFromHex(r[4]), SingleFromHex(r[5]));
        }
        return (centroids, frame.GetProperty("width").GetUInt32(), frame.GetProperty("height").GetUInt32());
    }

    private static float SingleFromHex(JsonElement hex) =>
        BitConverter.UInt32BitsToSingle(uint.Parse(hex.GetString()!, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture));

    internal static string FindUp(string relative)
    {
        for (DirectoryInfo? d = new(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            string p = Path.Combine(d.FullName, relative);
            if (File.Exists(p)) return p;
        }
        throw new FileNotFoundException($"{relative} not found above {AppContext.BaseDirectory}");
    }
}
