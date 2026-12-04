using System.Text.Json;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.CentroidExtraction;

/// <summary>
/// Every image input type against <c>extract_dtypes.json</c> (tetra3rs 0.14.1, x86-64), bit for bit:
/// centroid count, <c>num_blobs_raw</c>, background mean/σ, threshold and every centroid's x, y,
/// mass and covariance. The grey dtypes go through the binding's own conversion to float; the
/// colour inputs use tetra3rs's colour-to-grey rules reproduced in numpy (the binding
/// takes 2-D arrays only), so for those the oracle covers the extraction and the sha256 of the grey
/// covers the conversion. Each input also runs at a padded stride through one reused extractor and
/// through the static one-shot entry, in SIMD and scalar mode.
/// </summary>
public sealed class ImageTypeOracleTests
{
    private static readonly string[] Kinds = ["u8", "u16", "i16", "f32", "f64", "rgb8", "rgba8", "rgb16", "rgba16", "rgb32f", "rgba32f"];

    [Fact]
    public void ColourConstants_MatchRecordedLiterals()
    {
        using JsonDocument doc = OracleData.Load("extract_dtypes.json");
        JsonElement c = doc.RootElement.GetProperty("colour_constants");
        Assert.Equal(OracleData.F32Bits(c.GetProperty("0.2126").GetString()!), BitConverter.SingleToUInt32Bits(0.2126f));
        Assert.Equal(OracleData.F32Bits(c.GetProperty("0.7152").GetString()!), BitConverter.SingleToUInt32Bits(0.7152f));
        Assert.Equal(OracleData.F32Bits(c.GetProperty("0.0722").GetString()!), BitConverter.SingleToUInt32Bits(0.0722f));
        JsonElement k = doc.RootElement.GetProperty("luma8_coefficients");
        Assert.Equal(OracleData.F32Bits(k[0].GetString()!), BitConverter.SingleToUInt32Bits(Tetra3Sharp.CentroidExtraction.RgbToGrey.Kr));
        Assert.Equal(OracleData.F32Bits(k[1].GetString()!), BitConverter.SingleToUInt32Bits(Tetra3Sharp.CentroidExtraction.RgbToGrey.Kg));
        Assert.Equal(OracleData.F32Bits(k[2].GetString()!), BitConverter.SingleToUInt32Bits(Tetra3Sharp.CentroidExtraction.RgbToGrey.Kb));
        Assert.Equal("0.25.10", doc.RootElement.GetProperty("image_crate").GetString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryImageType_MatchesOracleBitForBit(bool simd)
    {
        using JsonDocument doc = OracleData.Load("extract_dtypes.json");
        JsonElement root = doc.RootElement;
        int maxW = 0, maxH = 0;
        foreach (JsonElement f in root.GetProperty("frames").EnumerateArray())
        {
            maxW = Math.Max(maxW, f.GetProperty("width").GetInt32());
            maxH = Math.Max(maxH, f.GetProperty("height").GetInt32());
        }
        var reused = new CentroidExtractor(maxW, maxH, simd);
        var failures = new List<string>();
        int compared = 0;
        foreach (JsonElement f in root.GetProperty("frames").EnumerateArray())
        {
            string name = f.GetProperty("name").GetString()!;
            var frame = new DtypeFrame(f.GetProperty("width").GetInt32(), f.GetProperty("height").GetInt32(),
                f.GetProperty("seed").GetUInt32(), f.GetProperty("stars").GetInt32());
            Assert.Equal(f.GetProperty("field_sha256").GetString(), DtypeFrame.Sha256(frame.V));
            JsonElement inputs = f.GetProperty("inputs");
            foreach (string kind in Kinds)
            {
                // The golden's byte colour grey uses the x86-64 (unfused) multiply-accumulate.
                if (Tetra3Sharp.CentroidExtraction.RgbToGrey.Fused && kind is "rgb8" or "rgba8") continue;
                JsonElement inp = inputs.GetProperty(kind);
                Assert.True(inp.GetProperty("sha256").GetString() == InputSha(frame, kind), $"{name}/{kind}: rebuilt pixels differ from the script's");
                Assert.True(inp.GetProperty("grey_sha256").GetString() == DtypeFrame.Sha256(Grey(frame, kind)), $"{name}/{kind}: grey conversion differs from the script's");
            }

            foreach (JsonProperty arm in f.GetProperty("arms").EnumerateObject())
            {
                JsonElement def = root.GetProperty("arms").GetProperty(arm.Name);
                bool fast = def.GetProperty("function").GetString() == "extract_centroids_fast";
                JsonElement kw = def.GetProperty("kwargs");
                foreach (string kind in Kinds)
                {
                    if (Tetra3Sharp.CentroidExtraction.RgbToGrey.Fused && kind is "rgb8" or "rgba8") continue;
                    JsonElement golden = arm.Value.GetProperty(kind);
                    var ex = new CentroidExtractor(frame.Width, frame.Height, simd);
                    ExtractionResult a = Run(ex, frame, kind, fast, kw, pad: 0, viaStatic: false);
                    ExtractionResult b = Run(reused, frame, kind, fast, kw, pad: 5, viaStatic: false);
                    ExtractionResult c = Run(ex, frame, kind, fast, kw, pad: 0, viaStatic: true);
                    compared++;
                    string where = $"{name}/{arm.Name}/{kind}";
                    if (Mismatch(golden, a) is string m) failures.Add($"{where}: {m}");
                    if (!CentroidOracleTests.BitIdentical(a, b)) failures.Add($"{where}: padded stride on a reused extractor differs");
                    if (!CentroidOracleTests.BitIdentical(a, c)) failures.Add($"{where}: static entry differs");
                }
            }
        }
        Assert.True(compared > 0);
        Assert.True(failures.Count == 0, string.Join("\n", failures.Take(40)));
    }

    private static string InputSha(DtypeFrame f, string kind) => kind switch
    {
        "u8" => DtypeFrame.Sha256(f.U8),
        "u16" => DtypeFrame.Sha256(f.U16),
        "i16" => DtypeFrame.Sha256(f.I16),
        "f32" => DtypeFrame.Sha256(f.F32),
        "f64" => DtypeFrame.Sha256(f.F64),
        "rgb8" => DtypeFrame.Sha256(f.Rgb8),
        "rgba8" => DtypeFrame.Sha256(f.Rgba8),
        "rgb16" => DtypeFrame.Sha256(f.Rgb16),
        "rgba16" => DtypeFrame.Sha256(f.Rgba16),
        "rgb32f" => DtypeFrame.Sha256(f.Rgb32F),
        "rgba32f" => DtypeFrame.Sha256(f.Rgba32F),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>The grey the extractor sees: each value converted to float for the grey dtypes, the library's colour conversion otherwise.</summary>
    private static float[] Grey(DtypeFrame f, string kind)
    {
        int n = f.Width * f.Height;
        var g = new float[n];
        switch (kind)
        {
            case "u8": for (int i = 0; i < n; i++) g[i] = f.U8[i]; break;
            case "u16": for (int i = 0; i < n; i++) g[i] = f.U16[i]; break;
            case "i16": for (int i = 0; i < n; i++) g[i] = f.I16[i]; break;
            case "f32": f.F32.CopyTo(g, 0); break;
            case "f64": for (int i = 0; i < n; i++) g[i] = (float)f.F64[i]; break;
            case "rgb8": CentroidExtractor.ToGrey(f.Rgb8, ColorLayout.Rgb, g); break;
            case "rgba8": CentroidExtractor.ToGrey(f.Rgba8, ColorLayout.Rgba, g); break;
            case "rgb16": CentroidExtractor.ToGrey(f.Rgb16, ColorLayout.Rgb, g); break;
            case "rgba16": CentroidExtractor.ToGrey(f.Rgba16, ColorLayout.Rgba, g); break;
            case "rgb32f": CentroidExtractor.ToGrey(f.Rgb32F, ColorLayout.Rgb, g); break;
            case "rgba32f": CentroidExtractor.ToGrey(f.Rgba32F, ColorLayout.Rgba, g); break;
            default: throw new ArgumentOutOfRangeException(nameof(kind));
        }
        return g;
    }

    /// <summary>Copy <paramref name="src"/> into rows of <c>rowLen + pad</c> values (pad filled with junk).</summary>
    private static T[] Padded<T>(T[] src, int rowLen, int rows, int pad, T junk)
    {
        if (pad == 0) return src;
        int stride = rowLen + pad;
        var dst = new T[stride * rows];
        Array.Fill(dst, junk);
        for (int r = 0; r < rows; r++) Array.Copy(src, r * rowLen, dst, r * stride, rowLen);
        return dst;
    }

    private static ExtractionResult Run(CentroidExtractor ex, DtypeFrame f, string kind, bool fast, JsonElement kw, int pad, bool viaStatic)
    {
        int w = f.Width, h = f.Height;
        CentroidExtractionConfig ccl = CentroidOracleTests.CclConfig(kw);
        FastCentroidConfig fc = CentroidOracleTests.FastConfig(kw);
        switch (kind)
        {
            case "u8":
                {
                    byte[] p = Padded(f.U8, w, h, pad, (byte)255);
                    if (viaStatic) return fast ? CentroidExtractor.ExtractCentroidsFast(p, w, h, fc) : CentroidExtractor.ExtractCentroids(p, w, h, ccl);
                    return fast ? ex.ExtractFast(p, w, h, w + pad, fc) : ex.Extract(p, w, h, w + pad, ccl);
                }
            case "u16":
                {
                    ushort[] p = Padded(f.U16, w, h, pad, ushort.MaxValue);
                    if (viaStatic) return fast ? CentroidExtractor.ExtractCentroidsFast(p, w, h, fc) : CentroidExtractor.ExtractCentroids(p, w, h, ccl);
                    return fast ? ex.ExtractFast(p, w, h, w + pad, fc) : ex.Extract(p, w, h, w + pad, ccl);
                }
            case "i16":
                {
                    short[] p = Padded(f.I16, w, h, pad, short.MinValue);
                    if (viaStatic) return fast ? CentroidExtractor.ExtractCentroidsFast(p, w, h, fc) : CentroidExtractor.ExtractCentroids(p, w, h, ccl);
                    return fast ? ex.ExtractFast(p, w, h, w + pad, fc) : ex.Extract(p, w, h, w + pad, ccl);
                }
            case "f32":
                {
                    float[] p = Padded(f.F32, w, h, pad, float.NaN);
                    if (viaStatic) return fast ? CentroidExtractor.ExtractCentroidsFast(p, w, h, fc) : CentroidExtractor.ExtractCentroids(p, w, h, ccl);
                    return fast ? ex.ExtractFast(p, w, h, w + pad, fc) : ex.Extract(p, w, h, w + pad, ccl);
                }
            case "f64":
                {
                    double[] p = Padded(f.F64, w, h, pad, double.NaN);
                    if (viaStatic) return fast ? CentroidExtractor.ExtractCentroidsFast(p, w, h, fc) : CentroidExtractor.ExtractCentroids(p, w, h, ccl);
                    return fast ? ex.ExtractFast(p, w, h, w + pad, fc) : ex.Extract(p, w, h, w + pad, ccl);
                }
            case "rgb8":
            case "rgba8":
                {
                    ColorLayout l = kind == "rgb8" ? ColorLayout.Rgb : ColorLayout.Rgba;
                    int row = w * (int)l;
                    byte[] p = Padded(kind == "rgb8" ? f.Rgb8 : f.Rgba8, row, h, pad, (byte)255);
                    if (viaStatic) return fast ? CentroidExtractor.ExtractCentroidsFast(p, w, h, l, fc) : CentroidExtractor.ExtractCentroids(p, w, h, l, ccl);
                    return fast ? ex.ExtractFast(p, w, h, row + pad, l, fc) : ex.Extract(p, w, h, row + pad, l, ccl);
                }
            case "rgb16":
            case "rgba16":
                {
                    ColorLayout l = kind == "rgb16" ? ColorLayout.Rgb : ColorLayout.Rgba;
                    int row = w * (int)l;
                    ushort[] p = Padded(kind == "rgb16" ? f.Rgb16 : f.Rgba16, row, h, pad, ushort.MaxValue);
                    if (viaStatic) return fast ? CentroidExtractor.ExtractCentroidsFast(p, w, h, l, fc) : CentroidExtractor.ExtractCentroids(p, w, h, l, ccl);
                    return fast ? ex.ExtractFast(p, w, h, row + pad, l, fc) : ex.Extract(p, w, h, row + pad, l, ccl);
                }
            case "rgb32f":
            case "rgba32f":
                {
                    ColorLayout l = kind == "rgb32f" ? ColorLayout.Rgb : ColorLayout.Rgba;
                    int row = w * (int)l;
                    float[] p = Padded(kind == "rgb32f" ? f.Rgb32F : f.Rgba32F, row, h, pad, float.NaN);
                    if (viaStatic) return fast ? CentroidExtractor.ExtractCentroidsFast(p, w, h, l, fc) : CentroidExtractor.ExtractCentroids(p, w, h, l, ccl);
                    return fast ? ex.ExtractFast(p, w, h, row + pad, l, fc) : ex.Extract(p, w, h, row + pad, l, ccl);
                }
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    /// <summary>The first bit-level difference from the golden, or null.</summary>
    private static string? Mismatch(JsonElement g, ExtractionResult r)
    {
        int n = g.GetProperty("n").GetInt32();
        if (r.Centroids.Length != n) return $"{r.Centroids.Length} centroids, oracle {n}";
        if (r.NumBlobsRaw != g.GetProperty("num_blobs_raw").GetInt32()) return $"num_blobs_raw {r.NumBlobsRaw}";
        if (!Eq(r.BackgroundMean, g.GetProperty("background_mean"))) return $"background mean {r.BackgroundMean:R}";
        if (!Eq(r.BackgroundSigma, g.GetProperty("background_sigma"))) return $"background sigma {r.BackgroundSigma:R}";
        if (!Eq(r.Threshold, g.GetProperty("threshold"))) return $"threshold {r.Threshold:R}";
        JsonElement rows = g.GetProperty("centroids");
        for (int i = 0; i < n; i++)
        {
            JsonElement row = rows[i];
            Centroid c = r.Centroids[i];
            if (!Bits(c.X, row[0]) || !Bits(c.Y, row[1])) return $"centroid {i} ({c.X:R}, {c.Y:R})";
            if (!(row[2].ValueKind == JsonValueKind.Null ? c.Mass is null : c.Mass is float m && Bits(m, row[2]))) return $"centroid {i} mass {c.Mass:R}";
            bool covOk = row[3].ValueKind == JsonValueKind.Null
                ? c.Cov is null
                : c.Cov is Matrix2F cov && Bits(cov.M00, row[3]) && Bits(cov.M01, row[4]) && Bits(cov.M11, row[5]);
            if (!covOk) return $"centroid {i} cov";
        }
        return null;
    }

    private static bool Eq(float v, JsonElement scalar) => Bits(v, scalar.GetProperty("f32"));

    private static bool Bits(float v, JsonElement hex) => BitConverter.SingleToUInt32Bits(v) == OracleData.F32Bits(hex.GetString()!);
}
