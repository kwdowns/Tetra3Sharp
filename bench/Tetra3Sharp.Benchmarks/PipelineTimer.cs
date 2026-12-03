using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using Tetra3Sharp;
using Tetra3Sharp.CentroidExtraction;
using Tetra3Sharp.Format;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp.Benchmarks;

/// <summary>
/// End-to-end per-frame pipeline timing (perf-bench): not a BenchmarkDotNet suite.
/// For every frame of a rendered frame set (<c>manifest.json</c> + PNG luma, e.g.
/// <c>data/frames/owner</c>) it times, per iteration and after warm-up, the stages of one frame
/// through the real components: SIMD CCL centroid extraction (<see cref="ImageCentroidExtractor"/>
/// with the golden's CCL kwargs, all centroids), the lost-in-space solve on the memory-mapped
/// database, and, for frames that solve, the tracking re-solve (strict hint 0.1° off the solution,
/// camera model refined by the lost-in-space solve, as <see cref="TrackSolveBench"/>). Frames that do
/// not solve give the give-up time. PNG decoding is outside the timing. The solve kwargs and the
/// extraction kwargs come from <c>owner_frames.json</c> (the same gate kwargs every golden uses).
/// Usage: <c>--pipeline --frames DIR --golden owner_frames.json --db band-g8.0.t3db --out FILE.json
/// [--label NAME] [--iters 11] [--warmup 2] [--only PREFIX] [--ncent N] [--stars N]</c>.
/// <c>manifest_solvable</c> is the frame set's <c>solvable</c> flag, or the golden's <c>manifest_solves</c>
/// (the previous engine's result) for the owner frames.
/// </summary>
internal static class PipelineTimer
{
    private const int MaxCentroids = 4096;

    private sealed class FrameRun
    {
        public string Name = "";
        public int Width, Height, Centroids;
        public bool ManifestSolvable;
        public string Status = "";
        public ulong PatternsChecked;
        public double[] Extract = [];
        public double[] Lis = [];
        public double[] Track = [];
        public string? TrackStatus;
    }

    public static int Run(string[] args)
    {
        var opt = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i + 1 < args.Length; i += 2) opt[args[i]] = args[i + 1];
        string Need(string k) => opt.TryGetValue(k, out string? v) ? v : throw new ArgumentException($"missing {k}");
        string framesDir = Need("--frames");
        string goldenPath = Need("--golden");
        string t3db = Need("--db");
        string outPath = Need("--out");
        string label = opt.GetValueOrDefault("--label", Path.GetFileName(framesDir.TrimEnd('/', '\\')));
        int iters = int.Parse(opt.GetValueOrDefault("--iters", "11"), CultureInfo.InvariantCulture);
        int warmup = int.Parse(opt.GetValueOrDefault("--warmup", "2"), CultureInfo.InvariantCulture);
        string? only = opt.GetValueOrDefault("--only");
        // Experiment overrides (default: the golden's gate kwargs).
        int ncent = int.Parse(opt.GetValueOrDefault("--ncent", "0"), CultureInfo.InvariantCulture);
        string? stars = opt.GetValueOrDefault("--stars");

        using JsonDocument golden = JsonDocument.Parse(File.ReadAllBytes(goldenPath));
        JsonElement kw = golden.RootElement.GetProperty("solve_kwargs");
        var manifestSolves = new Dictionary<string, bool>(StringComparer.Ordinal);
        if (golden.RootElement.TryGetProperty("frames", out JsonElement gframes))
        {
            foreach (JsonElement gf in gframes.EnumerateArray())
            {
                if (gf.TryGetProperty("manifest_solves", out JsonElement gms)) manifestSolves[gf.GetProperty("name").GetString()!] = gms.GetBoolean();
            }
        }
        CentroidExtractionConfig cfg = ParseCcl(golden.RootElement.GetProperty("extract_arm").GetProperty("kwargs"));

        string sldb = Path.Combine(Path.GetTempPath(), $"tetra3sharp-pipeline-{Environment.ProcessId}.sldb");
        StarDbFile.Write(SolverDatabase.LoadFromFile(t3db), sldb, new StarDbBuildInfo());
        var runs = new List<FrameRun>();
        try
        {
            using PlateSolveDatabase db = PlateSolveDatabase.OpenSldb(sldb);
            PlateSolver solver = db.CreateSolver();
            var extractor = new ImageCentroidExtractor(1280, 800, MaxCentroids, simd: true);
            var cent = new ImageCentroid[MaxCentroids];

            using JsonDocument man = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(framesDir, "manifest.json")));
            foreach (JsonElement e in man.RootElement.GetProperty("frames").EnumerateArray())
            {
                string name = e.GetProperty("name").GetString()!;
                if (only is not null && !name.StartsWith(only, StringComparison.Ordinal)) continue;
                (int w, int h, byte[] px) = DecodeGrey8(File.ReadAllBytes(Path.Combine(framesDir, e.GetProperty("png").GetString()!)));
                var run = new FrameRun
                {
                    Name = name,
                    Width = w,
                    Height = h,
                    ManifestSolvable = e.TryGetProperty("solvable", out JsonElement sv) ? sv.GetBoolean() : manifestSolves.GetValueOrDefault(name),
                };
                SolveConfig lis = LisConfig(kw, (uint)w, (uint)h);
                if (stars is not null) lis.PatternCheckingStars = uint.Parse(stars, CultureInfo.InvariantCulture);
                SolveConfig? track = null;
                var ext = new List<double>();
                var lisT = new List<double>();
                var trkT = new List<double>();
                for (int it = -warmup; it < iters; it++)
                {
                    long t0 = Stopwatch.GetTimestamp();
                    CentroidExtractionStatus st = extractor.Extract(px, w, h, w, cfg, cent, out CentroidExtractionStats stats);
                    long t1 = Stopwatch.GetTimestamp();
                    if (st != CentroidExtractionStatus.Ok) throw new InvalidOperationException($"{name}: extraction {st}: {extractor.LastError}");
                    int n = Math.Min(stats.Count, cent.Length);
                    if (ncent > 0) n = Math.Min(n, ncent);
                    SolveResult r = solver.SolveFromCentroids(cent.AsSpan(0, n), lis);
                    long t2 = Stopwatch.GetTimestamp();
                    double tt = 0;
                    if (r.IsSuccess)
                    {
                        track ??= TrackConfig(r);
                        long a = Stopwatch.GetTimestamp();
                        SolveResult tr = solver.SolveFromCentroids(cent.AsSpan(0, n), track);
                        tt = Stopwatch.GetElapsedTime(a).TotalMilliseconds;
                        run.TrackStatus = tr.IsSuccess ? "match_found" : tr.Status.ToString();
                    }
                    run.Centroids = n;
                    run.Status = r.IsSuccess ? "match_found" : r.Status.ToString();
                    run.PatternsChecked = solver.LastPatternsChecked;
                    if (it < 0) continue;
                    ext.Add(Stopwatch.GetElapsedTime(t0, t1).TotalMilliseconds);
                    lisT.Add(Stopwatch.GetElapsedTime(t1, t2).TotalMilliseconds);
                    if (r.IsSuccess) trkT.Add(tt);
                }
                run.Extract = [.. ext];
                run.Lis = [.. lisT];
                run.Track = [.. trkT];
                runs.Add(run);
                Console.Error.WriteLine($"{label} {name} {w}x{h} n={run.Centroids} {run.Status} extract {Median(run.Extract):F2} ms lis {Median(run.Lis):F2} ms track {(run.Track.Length > 0 ? Median(run.Track).ToString("F2", CultureInfo.InvariantCulture) : "-")} ms");
            }
        }
        finally
        {
            File.Delete(sldb);
        }

        Write(outPath, label, iters, warmup, runs);
        return 0;
    }

    private static SolveConfig LisConfig(JsonElement kw, uint w, uint h)
    {
        SolveConfig c = SolveConfig.Create(RustMath.ToRadians((float)kw.GetProperty("fov_estimate_deg").GetDouble()), w, h);
        c.FovMaxErrorRad = RustMath.ToRadians((float)kw.GetProperty("fov_max_error_deg").GetDouble());
        c.MatchRadius = (float)kw.GetProperty("match_radius").GetDouble();
        c.MatchThreshold = kw.GetProperty("match_threshold").GetDouble();
        c.SolveTimeoutMs = kw.GetProperty("solve_timeout_ms").ValueKind == JsonValueKind.Null ? null : kw.GetProperty("solve_timeout_ms").GetUInt64();
        c.MaxPatternsChecked = kw.GetProperty("max_patterns_checked").GetUInt64();
        c.PatternCheckingStars = kw.GetProperty("pattern_checking_stars").GetUInt32();
        return c;
    }

    /// <summary>The 10 Hz tracking config of <see cref="TrackSolveBench"/>: refined camera model, strict hint 0.1° off.</summary>
    private static SolveConfig TrackConfig(SolveResult r)
    {
        QuaternionF q = r.Solution!.Quaternion;
        float half = 0.5f * (0.1f * MathF.PI / 180.0f);
        float s = MathF.Sin(half) / MathF.Sqrt(3.0f);
        float c = MathF.Cos(half);
        var hint = new QuaternionF(
            (c * q.W) - (s * q.X) - (s * q.Y) - (s * q.Z),
            (c * q.X) + (s * q.W) + (s * q.Z) - (s * q.Y),
            (c * q.Y) + (s * q.W) + (s * q.X) - (s * q.Z),
            (c * q.Z) + (s * q.W) + (s * q.Y) - (s * q.X));
        SolveConfig t = SolveConfig.WithCameraModel(r.Solution.CameraModel);
        t.AttitudeHint = hint;
        t.HintUncertaintyRad = RustMath.ToRadians(1.0f);
        t.StrictHint = true;
        t.SolveTimeoutMs = null;
        return t;
    }

    private static CentroidExtractionConfig ParseCcl(JsonElement kw)
    {
        static bool Has(JsonElement k, string n) => k.TryGetProperty(n, out JsonElement v) && v.ValueKind != JsonValueKind.Null;
        static float? F(JsonElement k, string n) => Has(k, n) ? (float)k.GetProperty(n).GetDouble() : null;
        static int? I(JsonElement k, string n) => Has(k, n) ? k.GetProperty(n).GetInt32() : null;
        return new CentroidExtractionConfig
        {
            SigmaThreshold = F(kw, "sigma_threshold") ?? 5.0f,
            MinPixels = I(kw, "min_pixels") ?? 3,
            MaxPixels = I(kw, "max_pixels") ?? 10000,
            MaxCentroids = I(kw, "max_centroids"),
            LocalBgBlockSize = Has(kw, "local_bg_block_size") ? (uint?)I(kw, "local_bg_block_size") : 64u,
            MaxElongation = F(kw, "max_elongation"),
            MatchedFilterSigma = F(kw, "matched_filter_sigma"),
            MaxSharpness = F(kw, "max_sharpness"),
            SaturationLevel = F(kw, "saturation_level"),
            Deblend = DeblendMode.Off,
            BorderMargin = (uint)(I(kw, "border_margin") ?? 0),
        };
    }

    private static double Pct(double[] sorted, double p) => sorted.Length == 0 ? double.NaN : sorted[Math.Clamp((int)Math.Ceiling(p * sorted.Length) - 1, 0, sorted.Length - 1)];

    private static double Median(double[] v)
    {
        if (v.Length == 0) return double.NaN;
        double[] s = [.. v];
        Array.Sort(s);
        return (s.Length & 1) == 1 ? s[s.Length / 2] : 0.5 * (s[(s.Length / 2) - 1] + s[s.Length / 2]);
    }

    private static void Stat(Utf8JsonWriter j, string name, IEnumerable<double> samples)
    {
        double[] s = [.. samples];
        Array.Sort(s);
        j.WriteStartObject(name);
        j.WriteNumber("n", s.Length);
        if (s.Length > 0)
        {
            j.WriteNumber("median_ms", Math.Round(Median(s), 3));
            j.WriteNumber("p95_ms", Math.Round(Pct(s, 0.95), 3));
            j.WriteNumber("p99_ms", Math.Round(Pct(s, 0.99), 3));
            j.WriteNumber("max_ms", Math.Round(s[^1], 3));
            j.WriteNumber("min_ms", Math.Round(s[0], 3));
        }
        j.WriteEndObject();
    }

    private static void Write(string path, string label, int iters, int warmup, List<FrameRun> runs)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var fs = File.Create(path);
        using var j = new Utf8JsonWriter(fs, new JsonWriterOptions { Indented = true });
        j.WriteStartObject();
        j.WriteString("label", label);
        j.WriteNumber("iterations", iters);
        j.WriteNumber("warmup", warmup);
        j.WriteString("runtime", System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription);
        j.WriteBoolean("vector128_accelerated", System.Runtime.Intrinsics.Vector128.IsHardwareAccelerated);
        j.WriteString("note", "JIT Release (not AOT); per-stage ms per frame; groups pool every iteration of every frame in the group");

        // Groups: size x observed (solved / unsolved).
        j.WriteStartArray("groups");
        foreach (var g in runs.GroupBy(r => (r.Width, r.Height, Solved: r.Status == "match_found")).OrderBy(g => g.Key.Width).ThenBy(g => g.Key.Height).ThenByDescending(g => g.Key.Solved))
        {
            j.WriteStartObject();
            j.WriteString("size", $"{g.Key.Width}x{g.Key.Height}");
            j.WriteString("outcome", g.Key.Solved ? "solved" : "unsolved");
            j.WriteNumber("frames", g.Count());
            j.WriteNumber("centroids_median", Median([.. g.Select(r => (double)r.Centroids)]));
            Stat(j, "extract", g.SelectMany(r => r.Extract));
            Stat(j, "lis_solve", g.SelectMany(r => r.Lis));
            Stat(j, "track_solve", g.SelectMany(r => r.Track));
            Stat(j, "lis_pipeline_extract_plus_solve", g.SelectMany(r => r.Extract.Zip(r.Lis, (a, b) => a + b)));
            Stat(j, "track_pipeline_extract_plus_track", g.Where(r => r.Track.Length > 0).SelectMany(r => r.Extract.Zip(r.Track, (a, b) => a + b)));
            j.WriteEndObject();
        }
        j.WriteEndArray();

        j.WriteStartArray("frames");
        foreach (FrameRun r in runs)
        {
            j.WriteStartObject();
            j.WriteString("name", r.Name);
            j.WriteNumber("width", r.Width);
            j.WriteNumber("height", r.Height);
            j.WriteBoolean("manifest_solvable", r.ManifestSolvable);
            j.WriteNumber("centroids", r.Centroids);
            j.WriteString("status", r.Status);
            if (r.TrackStatus is not null) j.WriteString("track_status", r.TrackStatus);
            j.WriteNumber("patterns_checked", r.PatternsChecked);
            Stat(j, "extract", r.Extract);
            Stat(j, "lis_solve", r.Lis);
            Stat(j, "track_solve", r.Track);
            j.WriteEndObject();
        }
        j.WriteEndArray();
        j.WriteEndObject();
    }

    /// <summary>8-bit greyscale non-interlaced PNG (what the frame renderer and owner_frames.py write).</summary>
    internal static (int W, int H, byte[] Px) DecodeGrey8(byte[] file)
    {
        int pos = 8, width = 0, height = 0;
        using var idat = new MemoryStream();
        while (pos + 8 <= file.Length)
        {
            int len = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(pos));
            string type = System.Text.Encoding.ASCII.GetString(file, pos + 4, 4);
            ReadOnlySpan<byte> data = file.AsSpan(pos + 8, len);
            if (type == "IHDR")
            {
                width = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(data);
                height = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(data[4..]);
                if (data[8] != 8 || data[9] != 0 || data[12] != 0) throw new InvalidDataException("unsupported PNG (need 8-bit grey, not interlaced)");
            }
            else if (type == "IDAT") idat.Write(data);
            else if (type == "IEND") break;
            pos += 12 + len;
        }
        idat.Position = 0;
        byte[] raw = new byte[(long)(width + 1) * height];
        using (var z = new ZLibStream(idat, CompressionMode.Decompress)) z.ReadExactly(raw);
        byte[] px = new byte[width * height];
        for (int r = 0; r < height; r++)
        {
            int filter = raw[r * (width + 1)];
            ReadOnlySpan<byte> src = raw.AsSpan((r * (width + 1)) + 1, width);
            Span<byte> cur = px.AsSpan(r * width, width);
            ReadOnlySpan<byte> prev = r > 0 ? px.AsSpan((r - 1) * width, width) : new byte[width];
            for (int c = 0; c < width; c++)
            {
                int a = c > 0 ? cur[c - 1] : 0, b = prev[c], cc = c > 0 ? prev[c - 1] : 0;
                int pred = filter switch
                {
                    0 => 0,
                    1 => a,
                    2 => b,
                    3 => (a + b) >> 1,
                    4 => Paeth(a, b, cc),
                    _ => throw new InvalidDataException($"PNG filter {filter}"),
                };
                cur[c] = (byte)(src[c] + pred);
            }
        }
        return (width, height, px);
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }
}
