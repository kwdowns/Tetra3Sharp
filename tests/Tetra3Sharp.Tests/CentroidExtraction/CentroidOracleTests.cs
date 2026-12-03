using System.Globalization;
using System.Text;
using System.Text.Json;
using Tetra3Sharp.CentroidExtraction;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.CentroidExtraction;

/// <summary>
/// Centroid gates against the tetra3rs 0.14.1 oracle (x86-64, uint8 frames):
/// exact centroid count and <c>num_blobs_raw</c>, x/y within 0.05 px, background σ within 1e-6
/// relative. Mean, threshold, brightness and cov are reported but not gated. Each frame also runs
/// through one extractor reused across every frame (and frame size, at a padded stride), which must
/// be bit-identical to a fresh extractor.
/// </summary>
public sealed class CentroidOracleTests
{
    private const double XyTolPx = 0.05;
    private const double SigmaRelTol = 1e-6;

    private readonly ITestOutputHelper _out;

    public CentroidOracleTests(ITestOutputHelper output) => _out = output;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExtractSynth_MatchesOracle(bool simd) => RunGate("extract_synth.json", simd);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExtractSizes_MatchesOracle(bool simd) => RunGate("extract_sizes.json", simd);

    /// <summary>
    /// The gate in one mode. In SIMD mode every arm also runs through a fresh scalar extractor and
    /// must be bit-identical to it.
    /// </summary>
    private void RunGate(string goldenName, bool simd)
    {
        using JsonDocument doc = OracleData.Load(goldenName);
        JsonElement root = doc.RootElement;
        JsonElement frames = root.GetProperty("frames");
        JsonElement inputs = root.GetProperty("provenance").GetProperty("inputs");

        // Frame set directory from the first frame's provenance path (data/frames/<set>/<png>).
        string firstName = frames[0].GetProperty("name").GetString()!;
        string relPng = inputs.GetProperty("frame:" + firstName).GetProperty("path").GetString()!;
        string set = relPng.Split('/')[2];
        string dir = FrameSet.Require(set);

        int maxW = 0, maxH = 0;
        foreach (JsonElement f in frames.EnumerateArray())
        {
            maxW = Math.Max(maxW, f.GetProperty("width").GetInt32());
            maxH = Math.Max(maxH, f.GetProperty("height").GetInt32());
        }
        var reused = new CentroidExtractor(maxW, maxH, simd);
        Assert.Equal(simd && System.Runtime.Intrinsics.Vector128.IsHardwareAccelerated, reused.UseSimd);
        int scalarCompared = 0;

        var arms = new Dictionary<string, ArmStats>(StringComparer.Ordinal);
        var failures = new List<string>();
        foreach (JsonElement f in frames.EnumerateArray())
        {
            string name = f.GetProperty("name").GetString()!;
            LumaFrame frame = FrameSet.Load(dir, name, f.GetProperty("png_sha256").GetString()!);
            int w = frame.Width, h = frame.Height;
            Assert.Equal(f.GetProperty("width").GetInt32(), w);
            Assert.Equal(f.GetProperty("height").GetInt32(), h);

            // A padded copy for the reused extractor (stride > width).
            int stride = w + 3;
            byte[] padded = new byte[stride * h];
            for (int r = 0; r < h; r++) frame.Pixels.AsSpan(r * w, w).CopyTo(padded.AsSpan(r * stride));

            foreach (JsonProperty arm in f.GetProperty("arms").EnumerateObject())
            {
                JsonElement def = root.GetProperty("arms").GetProperty(arm.Name);
                string fn = def.GetProperty("function").GetString()!;
                JsonElement kw = def.GetProperty("kwargs");
                CentroidExtractionResult fresh, again;
                CentroidExtractionResult? scalar = null;
                var ex = new CentroidExtractor(w, h, simd);
                if (fn == "extract_centroids_fast")
                {
                    FastCentroidConfig cfg = FastConfig(kw);
                    fresh = ex.ExtractFast(frame.Pixels, w, h, w, cfg);
                    again = reused.ExtractFast(padded, w, h, stride, cfg);
                    if (simd) scalar = CentroidExtractor.Scalar(w, h).ExtractFast(frame.Pixels, w, h, w, cfg);
                }
                else
                {
                    Assert.Equal("extract_centroids", fn);
                    CentroidExtractionConfig cfg = CclConfig(kw);
                    fresh = ex.Extract(frame.Pixels, w, h, w, cfg);
                    again = reused.Extract(padded, w, h, stride, cfg);
                    if (simd) scalar = CentroidExtractor.Scalar(w, h).Extract(frame.Pixels, w, h, w, cfg);
                }
                if (!BitIdentical(fresh, again)) failures.Add($"{name}/{arm.Name}: reused extractor differs from a fresh one");
                if (scalar is not null)
                {
                    scalarCompared++;
                    if (!BitIdentical(fresh, scalar)) failures.Add($"{name}/{arm.Name}: SIMD differs from the scalar port");
                }

                if (!arms.TryGetValue(arm.Name, out ArmStats? st)) arms[arm.Name] = st = new ArmStats();
                Compare(name, arm.Name, arm.Value, fresh, st, failures);
            }
        }

        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"{goldenName} ({(reused.UseSimd ? "SIMD" : "scalar")}): {frames.GetArrayLength()} frames");
        if (simd) sb.Append(CultureInfo.InvariantCulture, $", {scalarCompared} arm runs bit-compared with the scalar port");
        sb.Append('\n');
        foreach ((string arm, ArmStats s) in arms)
        {
            sb.Append(CultureInfo.InvariantCulture,
                $"  {arm,-10} centroids {s.Centroids,6}  count ok {s.CountOk}/{s.Frames}  blobs ok {s.BlobsOk}/{s.Frames}  " +
                $"xy bit-equal {s.XyBitEqual}/{s.XyCompared}  max|dxy| {s.MaxDxy:E2}  " +
                $"sigma bit-equal {s.SigmaBitEqual}/{s.Frames} max rel {s.MaxSigmaRel:E2}  " +
                $"mean bit-equal {s.MeanBitEqual}/{s.Frames}  thr bit-equal {s.ThrBitEqual}/{s.Frames}  " +
                $"mass bit-equal {s.MassBitEqual}/{s.XyCompared} max rel {s.MaxMassRel:E2}  cov bit-equal {s.CovBitEqual}/{s.XyCompared}\n");
        }
        _out.WriteLine(sb.ToString());
        // Set TETRA3_ORACLE_REPORT to a file path to keep the summary of a passing run.
        if (Environment.GetEnvironmentVariable("TETRA3_ORACLE_REPORT") is { Length: > 0 } report)
        {
            File.AppendAllText(report, sb.ToString());
        }
        Assert.True(failures.Count == 0, sb + string.Join("\n", failures.Take(40)));
    }

    private static void Compare(string frame, string arm, JsonElement golden, CentroidExtractionResult got, ArmStats st, List<string> failures)
    {
        st.Frames++;
        int n = golden.GetProperty("n").GetInt32();
        int blobs = golden.GetProperty("num_blobs_raw").GetInt32();
        st.Centroids += n;
        if (got.Centroids.Length == n) st.CountOk++;
        else failures.Add($"{frame}/{arm}: {got.Centroids.Length} centroids, oracle {n}");
        if (got.NumBlobsRaw == blobs) st.BlobsOk++;
        else failures.Add($"{frame}/{arm}: num_blobs_raw {got.NumBlobsRaw}, oracle {blobs}");

        float sigma = OracleData.F32(golden.GetProperty("background_sigma").GetProperty("f32").GetString()!);
        double rel = RelErr(got.BackgroundSigma, sigma);
        st.MaxSigmaRel = Math.Max(st.MaxSigmaRel, rel);
        if (BitEq(got.BackgroundSigma, sigma)) st.SigmaBitEqual++;
        if (!(rel <= SigmaRelTol)) failures.Add($"{frame}/{arm}: background sigma {got.BackgroundSigma:R}, oracle {sigma:R} (rel {rel:E2})");
        if (BitEq(got.BackgroundMean, OracleData.F32(golden.GetProperty("background_mean").GetProperty("f32").GetString()!))) st.MeanBitEqual++;
        if (BitEq(got.Threshold, OracleData.F32(golden.GetProperty("threshold").GetProperty("f32").GetString()!))) st.ThrBitEqual++;

        JsonElement rows = golden.GetProperty("centroids");
        int m = Math.Min(n, got.Centroids.Length);
        for (int i = 0; i < m; i++)
        {
            JsonElement row = rows[i];
            float ox = OracleData.F32(row[0].GetString()!);
            float oy = OracleData.F32(row[1].GetString()!);
            Centroid c = got.Centroids[i];
            double dxy = Math.Max(Math.Abs((double)c.X - ox), Math.Abs((double)c.Y - oy));
            st.XyCompared++;
            st.MaxDxy = Math.Max(st.MaxDxy, dxy);
            if (BitEq(c.X, ox) && BitEq(c.Y, oy)) st.XyBitEqual++;
            if (!(dxy <= XyTolPx)) failures.Add($"{frame}/{arm}: centroid {i} ({c.X:R}, {c.Y:R}), oracle ({ox:R}, {oy:R})");
            if (row[2].ValueKind == JsonValueKind.String && c.Mass is float mass)
            {
                float om = OracleData.F32(row[2].GetString()!);
                st.MaxMassRel = Math.Max(st.MaxMassRel, RelErr(mass, om));
                if (BitEq(mass, om)) st.MassBitEqual++;
            }
            if (row[3].ValueKind == JsonValueKind.String && c.Cov is Tetra3Sharp.Numerics.Mat2f cov
                && BitEq(cov.M00, OracleData.F32(row[3].GetString()!))
                && BitEq(cov.M01, OracleData.F32(row[4].GetString()!))
                && BitEq(cov.M11, OracleData.F32(row[5].GetString()!)))
            {
                st.CovBitEqual++;
            }
        }
    }

    internal static bool BitIdentical(CentroidExtractionResult a, CentroidExtractionResult b)
    {
        if (a.Centroids.Length != b.Centroids.Length || a.NumBlobsRaw != b.NumBlobsRaw) return false;
        if (!BitEq(a.BackgroundMean, b.BackgroundMean) || !BitEq(a.BackgroundSigma, b.BackgroundSigma) || !BitEq(a.Threshold, b.Threshold)) return false;
        for (int i = 0; i < a.Centroids.Length; i++)
        {
            Centroid x = a.Centroids[i], y = b.Centroids[i];
            if (!BitEq(x.X, y.X) || !BitEq(x.Y, y.Y) || !BitEq(x.Mass ?? float.NaN, y.Mass ?? float.NaN) || !CovBitEq(x.Cov, y.Cov)) return false;
        }
        return true;
    }

    private static bool CovBitEq(Tetra3Sharp.Numerics.Mat2f? a, Tetra3Sharp.Numerics.Mat2f? b)
    {
        if (a is not { } p || b is not { } q) return a.HasValue == b.HasValue;
        return BitEq(p.M00, q.M00) && BitEq(p.M01, q.M01) && BitEq(p.M10, q.M10) && BitEq(p.M11, q.M11);
    }

    private static bool BitEq(float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);

    private static double RelErr(float got, float want) =>
        got == want ? 0.0 : Math.Abs((double)got - want) / Math.Max(Math.Abs((double)want), 1e-30);

    internal static CentroidExtractionConfig CclConfig(JsonElement kw) => new()
    {
        SigmaThreshold = F(kw, "sigma_threshold") ?? 5.0f,
        MinPixels = I(kw, "min_pixels") ?? 3,
        MaxPixels = I(kw, "max_pixels") ?? 10000,
        MaxCentroids = Has(kw, "max_centroids") ? I(kw, "max_centroids") : null,
        LocalBgBlockSize = Has(kw, "local_bg_block_size") ? (uint?)I(kw, "local_bg_block_size") : 64u,
        MaxElongation = Has(kw, "max_elongation") ? F(kw, "max_elongation") : 3.0f,
        MatchedFilterSigma = Has(kw, "matched_filter_sigma") ? F(kw, "matched_filter_sigma") : 1.5f,
        MaxSharpness = Has(kw, "max_sharpness") ? F(kw, "max_sharpness") : 0.9f,
        SaturationLevel = Has(kw, "saturation_level") ? F(kw, "saturation_level") : null,
        Deblend = (Has(kw, "deblend") ? kw.GetProperty("deblend").GetString() : "off") switch
        {
            "off" => DeblendMode.Off,
            "reject" => DeblendMode.Reject,
            string s => throw new InvalidDataException("deblend " + s),
            null => DeblendMode.Off,
        },
        BorderMargin = (uint)(I(kw, "border_margin") ?? 0),
    };

    internal static FastCentroidConfig FastConfig(JsonElement kw) => new()
    {
        SigmaThreshold = F(kw, "sigma_threshold") ?? 5.0f,
        BgGrid = (uint)(I(kw, "bg_grid") ?? 64),
        MinPixels = I(kw, "min_pixels") ?? 2,
        MaxCentroids = Has(kw, "max_centroids") ? I(kw, "max_centroids") : null,
        MaxSharpness = Has(kw, "max_sharpness") ? F(kw, "max_sharpness") : 0.9f,
        SaturationLevel = Has(kw, "saturation_level") ? F(kw, "saturation_level") : null,
        MaxPixels = I(kw, "max_pixels") ?? 10000,
        MaxElongation = Has(kw, "max_elongation") ? F(kw, "max_elongation") : null,
        BorderMargin = (uint)(I(kw, "border_margin") ?? 0),
    };

    private static bool Has(JsonElement kw, string key) => kw.TryGetProperty(key, out _);

    /// <summary>A float kwarg rounded to f32 as the binding does; null when absent or JSON null.</summary>
    private static float? F(JsonElement kw, string key) =>
        kw.TryGetProperty(key, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? (float)v.GetDouble() : null;

    private static int? I(JsonElement kw, string key) =>
        kw.TryGetProperty(key, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;

    private sealed class ArmStats
    {
        public int Frames;
        public int Centroids;
        public int CountOk;
        public int BlobsOk;
        public int XyCompared;
        public int XyBitEqual;
        public double MaxDxy;
        public int SigmaBitEqual;
        public double MaxSigmaRel;
        public int MeanBitEqual;
        public int ThrBitEqual;
        public int MassBitEqual;
        public double MaxMassRel;
        public int CovBitEqual;
    }
}
