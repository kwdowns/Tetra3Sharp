using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Tetra3Sharp.CentroidExtraction;
using Tetra3Sharp.Solver;
using Tetra3Sharp.Tests.CentroidExtraction;
using Tetra3Sharp.Tests.Fixtures;
using Tetra3Sharp.Tests.Solver;
using Xunit;

namespace Tetra3Sharp.Tests;

/// <summary>
/// Owner-frame arm on <c>Oracle/owner_frames.json</c> (<c>tools/oracle/owner_frames.py</c>):
/// the owner's 51 real sky frames, decoded to luma by the oracle script into
/// <c>data/frames/owner/</c>, run through the full pipeline (our SIMD <see cref="CentroidExtractor"/>
/// with the golden's CCL kwargs, then our solver on the imported <c>band-g8.0.t3db</c> with the
/// golden's solve kwargs). Gated: pixel sha256, centroid count and <c>num_blobs_raw</c> exactly, x/y of
/// the 30 stored brightest centroids within 0.05 px, background σ within 1e-6 relative, and the
/// solve per <see cref="SolveGolden.Compare"/> (status, matched ids, pairs, parity exactly; RA/Dec 1″,
/// roll 0.01°, FOV 1e-6 rel, probability ×2); solve rate ≥ the oracle's. Informational: solve rates
/// on band-g8.5 / band-g9.0 against the oracle's, the manifest's baseline observation, and the PC wall
/// time per frame (median of 5 warm runs).
/// </summary>
[Trait("Category", "Slow")]
public sealed class SampleFrameOracleTests
{
    private const double XyTolPx = 0.05;
    private const double SigmaRelTol = 1e-6;
    private static readonly string[] OtherDbs = ["band-g8.5.t3db", "band-g9.0.t3db"];

    private readonly ITestOutputHelper _out;

    public SampleFrameOracleTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void Gate_OwnerFrames_FullPipeline()
    {
        string? dir = FrameSet.Find("owner");
        if (dir is null) Assert.Skip($"frame set owner not found: set {FrameSet.Variable} (tools/oracle/owner_frames.py decodes the owner frames)");
        using JsonDocument doc = OracleData.Load("owner_frames.json");
        JsonElement root = doc.RootElement;
        SolverDatabase db = OracleDatabases.T3db;
        Assert.Equal((int)db.Props.NumPatterns, root.GetProperty("db_num_patterns").GetInt32());
        PlateSolver solver = PlateSolveDatabase.FromSolverDatabase(db).CreateSolver();
        // The other magnitude limits are informational: a missing one is logged, the gate still runs.
        var others = new List<(string Name, PlateSolver Solver)>();
        var missingOthers = new List<string>();
        foreach (string n in OtherDbs)
        {
            if (PinnedData.FindOracleDb(n) is string otherPath) others.Add((n, PlateSolveDatabase.FromSolverDatabase(SolverDatabase.LoadFromFile(otherPath)).CreateSolver()));
            else missingOthers.Add(n);
        }

        Dictionary<string, string> pngByName = LoadManifest(dir!);
        JsonElement kwargs = root.GetProperty("solve_kwargs");
        CentroidExtractionConfig cfg = CentroidOracleTests.CclConfig(root.GetProperty("extract_arm").GetProperty("kwargs"));
        var extractor = new CentroidExtractor(1280, 800, simd: true);
        Assert.Equal(System.Runtime.Intrinsics.Vector128.IsHardwareAccelerated, extractor.UseSimd);
        var sum = new SolveGolden.Summary();
        var failures = new List<string>();
        var table = new StringBuilder();
        int frames = 0, xyCompared = 0, xyBitEqual = 0, manifestSolves = 0, oracleSolved = 0, solved = 0;
        double maxDxy = 0;
        var otherSolved = new int[others.Count];
        var otherOracle = new int[others.Count];
        var otherStatusDiff = new int[others.Count];
        var extractMs = new List<double>();
        var solveMs = new List<double>();

        foreach (JsonElement f in root.GetProperty("frames").EnumerateArray())
        {
            frames++;
            string name = f.GetProperty("name").GetString()!;
            Assert.True(pngByName.TryGetValue(name, out string? png), $"{name} not in {dir}/manifest.json");
            LumaFrame frame = FrameSet.DecodeGrey8(name, File.ReadAllBytes(Path.Combine(dir!, png!)));
            string pixelSha = Convert.ToHexString(SHA256.HashData(frame.Pixels)).ToLowerInvariant();
            Assert.True(pixelSha == f.GetProperty("pixel_sha256").GetString(), $"{name}: decoded pixel sha256 {pixelSha} differs from the golden");
            int w = frame.Width, h = frame.Height;
            Assert.Equal(f.GetProperty("width").GetInt32(), w);
            Assert.Equal(f.GetProperty("height").GetInt32(), h);
            if (f.GetProperty("manifest_solves").GetBoolean()) manifestSolves++;

            // Extraction gate.
            CentroidExtractionResult ex = extractor.Extract(frame.Pixels, w, h, w, cfg);
            JsonElement ge = f.GetProperty("extract");
            int n = ge.GetProperty("n").GetInt32();
            if (ex.Centroids.Length != n) failures.Add($"{name}: {ex.Centroids.Length} centroids, oracle {n}");
            int blobs = ge.GetProperty("num_blobs_raw").GetInt32();
            if (ex.NumBlobsRaw != blobs) failures.Add($"{name}: num_blobs_raw {ex.NumBlobsRaw}, oracle {blobs}");
            float sigma = OracleData.F32(ge.GetProperty("background_sigma").GetProperty("f32").GetString()!);
            double sigmaRel = ex.BackgroundSigma == sigma ? 0 : Math.Abs((double)ex.BackgroundSigma - sigma) / sigma;
            if (!(sigmaRel <= SigmaRelTol)) failures.Add($"{name}: background sigma {ex.BackgroundSigma:R}, oracle {sigma:R}");
            JsonElement rows = ge.GetProperty("centroids");
            int m = Math.Min(rows.GetArrayLength(), ex.Centroids.Length);
            for (int i = 0; i < m; i++)
            {
                float ox = OracleData.F32(rows[i][0].GetString()!);
                float oy = OracleData.F32(rows[i][1].GetString()!);
                Centroid c = ex.Centroids[i];
                double d = Math.Max(Math.Abs((double)c.X - ox), Math.Abs((double)c.Y - oy));
                maxDxy = Math.Max(maxDxy, d);
                xyCompared++;
                if (BitConverter.SingleToInt32Bits(c.X) == BitConverter.SingleToInt32Bits(ox) && BitConverter.SingleToInt32Bits(c.Y) == BitConverter.SingleToInt32Bits(oy)) xyBitEqual++;
                if (!(d <= XyTolPx)) failures.Add($"{name}: centroid {i} ({c.X:R}, {c.Y:R}), oracle ({ox:R}, {oy:R})");
            }

            // Solve gate on our own centroids.
            SolveConfig config = SolveGolden.OracleConfig(kwargs, (uint)w, (uint)h);
            SolveResult r = solver.SolveFromCentroids(ex.Centroids, config);
            JsonElement gs = f.GetProperty("solve");
            if (gs.GetProperty("status").GetString() == "match_found") oracleSolved++;
            if (r.IsSuccess) solved++;
            SolveGolden.Compare(name, r, gs, sum, solver.LastPatternsChecked);

            // Informational: the other magnitude limits.
            JsonElement go = f.GetProperty("solve_other_db_info");
            for (int k = 0; k < others.Count; k++)
            {
                SolveResult ro = others[k].Solver.SolveFromCentroids(ex.Centroids, config);
                string want = go.GetProperty(others[k].Name).GetProperty("status").GetString()!;
                if (ro.IsSuccess) otherSolved[k]++;
                if (want == "match_found") otherOracle[k]++;
                if (SolveGolden.StatusName(ro) != want) otherStatusDiff[k]++;
            }

            // Informational: PC wall time, median of 5 warm runs.
            double te = MedianMs(5, () => extractor.Extract(frame.Pixels, w, h, w, cfg));
            double ts = MedianMs(5, () => solver.SolveFromCentroids(ex.Centroids, config));
            extractMs.Add(te);
            solveMs.Add(ts);
            table.Append(CultureInfo.InvariantCulture, $"{name} {w}x{h} n={ex.Centroids.Length} {SolveGolden.StatusName(r)} extract={te:F2} ms solve={ts:F2} ms\n");
        }

        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"owner frames: {frames}, extractor {(extractor.UseSimd ? "SIMD" : "scalar")}; xy bit-equal {xyBitEqual}/{xyCompared}, max|dxy| {maxDxy:E2}\n");
        sb.Append(CultureInfo.InvariantCulture, $"solve rate band-g8.0: ours {solved}/{frames}, oracle {oracleSolved}/{frames} (baseline manifest: {manifestSolves}/{frames})\n");
        for (int k = 0; k < others.Count; k++)
        {
            sb.Append(CultureInfo.InvariantCulture, $"solve rate {others[k].Name} (info): ours {otherSolved[k]}/{frames}, oracle {otherOracle[k]}/{frames}, status differs {otherStatusDiff[k]}\n");
        }
        foreach (string n in missingOthers) sb.Append(CultureInfo.InvariantCulture, $"solve rate {n} (info): not run, data/db/{n} (+ .json) not found\n");
        sb.Append(CultureInfo.InvariantCulture, $"PC wall per frame (median of frame medians / max): extract {Median(extractMs):F2} / {extractMs.Max():F2} ms, solve {Median(solveMs):F2} / {solveMs.Max():F2} ms\n");
        sb.Append(sum.Render());
        sb.Append(table);
        string report = sb.ToString();
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "gate-owner_frames.txt"), report);
        _out.WriteLine(report);

        Assert.Equal(root.GetProperty("frames").GetArrayLength(), frames);
        Assert.True(failures.Count == 0 && sum.Failures.Count == 0,
            string.Join("\n", failures.Concat(sum.Failures).Take(60)) + "\n" + report);
        Assert.True(solved >= oracleSolved, $"solve rate {solved} below the oracle's {oracleSolved}");
    }

    private static Dictionary<string, string> LoadManifest(string dir)
    {
        using JsonDocument man = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(dir, "manifest.json")));
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (JsonElement e in man.RootElement.GetProperty("frames").EnumerateArray())
        {
            map[e.GetProperty("name").GetString()!] = e.GetProperty("png").GetString()!;
        }
        return map;
    }

    private static double MedianMs(int runs, Action body)
    {
        body();
        var t = new double[runs];
        for (int i = 0; i < runs; i++)
        {
            long t0 = Stopwatch.GetTimestamp();
            body();
            t[i] = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        }
        Array.Sort(t);
        return t[runs / 2];
    }

    private static double Median(List<double> v)
    {
        double[] a = [.. v];
        Array.Sort(a);
        return a.Length == 0 ? 0 : a[a.Length / 2];
    }
}
