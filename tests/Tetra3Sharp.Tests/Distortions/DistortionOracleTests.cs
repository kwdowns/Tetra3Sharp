using System.Text.Json;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.Distortions;

/// <summary>
/// Gates against <c>Oracle/distortion.json</c> (tools/oracle/distortion.py, tetra3rs 0.14.1):
/// distort / undistort, the camera-model pixel ↔ tangent-plane conversions and the Centroid helpers,
/// all bit for bit; and the camera-model postcard bytes, both ways.
/// </summary>
/// <remarks>
/// The polynomial model raises to integer powers, which tetra3rs computes with the C runtime's <c>pow</c> on
/// Windows and by repeated squaring (<c>__powidf2</c>) elsewhere (<see cref="FloatMath.PowInt"/>).
/// When this test runs on the other kind of OS than the golden was made on, polynomial results are
/// compared to 1e-12 relative (radial ones stay bit-exact).
/// </remarks>
public sealed class DistortionOracleTests
{
    private static readonly Lazy<JsonDocument> Golden = new(() => OracleData.Load("distortion.json"));

    private static JsonElement Root => Golden.Value.RootElement;

    private static (double X, double Y) Pair(JsonElement e) => (OracleData.F64(e[0].GetString()!), OracleData.F64(e[1].GetString()!));

    private static double[] F64s(JsonElement e) => e.EnumerateArray().Select(v => OracleData.F64(v.GetString()!)).ToArray();

    internal static Distortion? Model(JsonElement m)
    {
        if (m.ValueKind == JsonValueKind.Null) return null;
        if (m.GetProperty("kind").GetString() == "radial")
        {
            double[] k = F64s(m.GetProperty("k"));
            double[] c = F64s(m.GetProperty("center"));
            return new RadialDistortion(k[0], k[1], k[2], k[3], k[4], c[0], c[1]);
        }
        return new PolynomialDistortion(m.GetProperty("order").GetUInt32(), OracleData.F64(m.GetProperty("scale").GetString()!), F64s(m.GetProperty("a")), F64s(m.GetProperty("b")));
    }

    private static Dictionary<string, Distortion?> Models()
    {
        var d = new Dictionary<string, Distortion?> { ["none"] = null };
        foreach (JsonElement row in Root.GetProperty("models").EnumerateArray()) d[row.GetProperty("name").GetString()!] = Model(row.GetProperty("model"));
        return d;
    }

    private static List<(double X, double Y)> Points() => Root.GetProperty("points").EnumerateArray().Select(Pair).ToList();

    /// <summary>Whether the golden was made on the same kind of OS (Windows or not) as this run.</summary>
    private static bool SameRustTarget =>
        Root.GetProperty("provenance").GetProperty("os").GetString()!.StartsWith("Windows", StringComparison.Ordinal) == OperatingSystem.IsWindows();

    private static void AssertBits((double X, double Y) want, (double X, double Y) got, string what, bool exact = true)
    {
        if (!exact)
        {
            Assert.True(Math.Abs(want.X - got.X) <= 1e-12 * Math.Max(1.0, Math.Abs(want.X)) && Math.Abs(want.Y - got.Y) <= 1e-12 * Math.Max(1.0, Math.Abs(want.Y)),
                $"{what}: want ({want.X:R}, {want.Y:R}), got ({got.X:R}, {got.Y:R})");
            return;
        }
        if (BitConverter.DoubleToInt64Bits(want.X) != BitConverter.DoubleToInt64Bits(got.X) ||
            BitConverter.DoubleToInt64Bits(want.Y) != BitConverter.DoubleToInt64Bits(got.Y))
        {
            Assert.Fail($"{what}: want ({want.X:R}, {want.Y:R}), got ({got.X:R}, {got.Y:R})");
        }
    }

    [Fact]
    public void DistortAndUndistort_MatchBitForBit()
    {
        List<(double X, double Y)> pts = Points();
        int n = 0;
        foreach (JsonElement row in Root.GetProperty("models").EnumerateArray())
        {
            string name = row.GetProperty("name").GetString()!;
            Distortion d = Model(row.GetProperty("model"))!;
            bool exact = d is RadialDistortion || SameRustTarget;
            JsonElement dist = row.GetProperty("distort");
            JsonElement und = row.GetProperty("undistort");
            for (int i = 0; i < pts.Count; i++)
            {
                AssertBits(Pair(dist[i]), d.Distort(pts[i].X, pts[i].Y), $"{name} distort{pts[i]}", exact);
                AssertBits(Pair(und[i]), d.Undistort(pts[i].X, pts[i].Y), $"{name} undistort{pts[i]}", exact);
                n++;
            }
        }
        Assert.Equal(10 * 122, n);
    }

    [Fact]
    public void CameraModelConversions_MatchBitForBit()
    {
        List<(double X, double Y)> pts = Points();
        Dictionary<string, Distortion?> models = Models();
        double focal = OracleData.F64(Root.GetProperty("focal_length_px").GetString()!);
        uint w = Root.GetProperty("image")[0].GetUInt32();
        uint h = Root.GetProperty("image")[1].GetUInt32();
        int cams = 0;
        foreach (JsonElement row in Root.GetProperty("cameras").EnumerateArray())
        {
            string what = $"{row.GetProperty("model").GetString()}/{row.GetProperty("variant").GetString()}";
            var cam = new CameraModel(focal, w, h)
            {
                CrpixX = row.GetProperty("crpix")[0].GetDouble(),
                CrpixY = row.GetProperty("crpix")[1].GetDouble(),
                ParityFlip = row.GetProperty("parity_flip").GetBoolean(),
                Distortion = models[row.GetProperty("model").GetString()!],
            };
            bool exact = cam.Distortion is not PolynomialDistortion || SameRustTarget;
            JsonElement tan = row.GetProperty("pixel_to_tanplane");
            JsonElement back = row.GetProperty("tanplane_to_pixel");
            for (int i = 0; i < pts.Count; i++)
            {
                (double xi, double eta) = Pair(tan[i]);
                AssertBits((xi, eta), cam.PixelToTanplane(pts[i].X, pts[i].Y), $"{what} pixel_to_tanplane{pts[i]}", exact);
                AssertBits(Pair(back[i]), cam.TanplaneToPixel(xi, eta), $"{what} tanplane_to_pixel", exact);
            }
            cams++;
        }
        Assert.Equal(33, cams);
    }

    [Fact]
    public void CentroidHelpers_MatchBitForBit()
    {
        Dictionary<string, Distortion?> models = Models();
        foreach (JsonElement row in Root.GetProperty("centroids").EnumerateArray())
        {
            Distortion d = models[row.GetProperty("model").GetString()!]!;
            if (d is PolynomialDistortion && !SameRustTarget) continue;
            var c = new Centroid(OracleData.F32(row.GetProperty("x").GetString()!), OracleData.F32(row.GetProperty("y").GetString()!), 1.0f);
            Centroid dc = c.Distort(d);
            Centroid uc = c.Undistort(d);
            Assert.Equal(OracleData.F32Bits(row.GetProperty("distort")[0].GetString()!), BitConverter.SingleToUInt32Bits(dc.X));
            Assert.Equal(OracleData.F32Bits(row.GetProperty("distort")[1].GetString()!), BitConverter.SingleToUInt32Bits(dc.Y));
            Assert.Equal(OracleData.F32Bits(row.GetProperty("undistort")[0].GetString()!), BitConverter.SingleToUInt32Bits(uc.X));
            Assert.Equal(OracleData.F32Bits(row.GetProperty("undistort")[1].GetString()!), BitConverter.SingleToUInt32Bits(uc.Y));
        }
    }

    [Fact]
    public void CameraModelBytes_SwapWithTetra3rsBothWays()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"tetra3sharp-cam-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            foreach (JsonElement row in Root.GetProperty("camera_bytes").EnumerateArray())
            {
                string name = row.GetProperty("name").GetString()!;
                byte[] python = Convert.FromHexString(row.GetProperty("hex").GetString()!);

                // A model built here from the same parameters writes exactly the Python bytes.
                var cam = new CameraModel(OracleData.F64(row.GetProperty("focal_length_px").GetString()!), row.GetProperty("image_width").GetUInt32(), row.GetProperty("image_height").GetUInt32())
                {
                    CrpixX = OracleData.F64(row.GetProperty("crpix")[0].GetString()!),
                    CrpixY = OracleData.F64(row.GetProperty("crpix")[1].GetString()!),
                    ParityFlip = row.GetProperty("parity_flip").GetBoolean(),
                    Distortion = Model(row.GetProperty("model")),
                };
                Assert.Equal(Convert.ToHexString(python), Convert.ToHexString(cam.ToBytes()));

                // The Python file loads, equals the model, and saves back byte for byte.
                string path = Path.Combine(dir, name + ".bin");
                File.WriteAllBytes(path, python);
                CameraModel loaded = CameraModel.LoadFromFile(path);
                Assert.Equal(cam, loaded);
                string again = Path.Combine(dir, name + ".out.bin");
                loaded.SaveToFile(again);
                Assert.Equal(python, File.ReadAllBytes(again));
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void DamagedBytes_FailAsTetra3rsDoes()
    {
        foreach (JsonElement row in Root.GetProperty("decode_errors").EnumerateArray())
        {
            byte[] bytes = Convert.FromHexString(row.GetProperty("hex").GetString()!);
            string? want = row.GetProperty("error").GetString();
            if (want is null)
            {
                _ = CameraModel.FromBytes(bytes);
                continue;
            }
            var e = Assert.Throws<Tetra3Exception>(() => CameraModel.FromBytes(bytes));
            // The binding maps postcard errors to RuntimeError and validation errors to ValueError.
            string kind = e.Kind == Tetra3ErrorKind.Postcard ? "RuntimeError" : e.Kind == Tetra3ErrorKind.InvalidInput ? "ValueError" : e.Kind.ToString();
            Assert.Equal(want, $"{kind}: {e.Detail}");
        }
    }
}
