using System.Text.Json;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests;

/// <summary>
/// The source-generated JSON context: round trips, and the JSON shapes tetra3rs uses for the same
/// types (field names, <c>{"Ok": …}</c> / <c>{"Err": …}</c>, the tagged distortion, optional
/// fields, <c>null</c> for non-finite floats).
/// </summary>
public sealed class JsonSerializationTests
{
    private static Tetra3JsonContext Ctx => Tetra3JsonContext.Default;

    [Fact]
    public void Centroid_SerdeShapeAndRoundTrip()
    {
        var c = new Centroid(1.5f, -2.25f, 300f, 0.5f, 0.125f, 0.75f);
        string json = JsonSerializer.Serialize(c, Ctx.Centroid);
        Assert.Equal("""{"x":1.5,"y":-2.25,"mass":300,"cov":[[0.5,0.125],[0.125,0.75]]}""", json);
        Assert.Equal(c, JsonSerializer.Deserialize(json, Ctx.Centroid));

        Centroid bare = JsonSerializer.Deserialize("""{"x":3,"y":4,"mass":null,"cov":null}""", Ctx.Centroid);
        Assert.Equal(new Centroid(3f, 4f), bare);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize("""{"y":4}""", Ctx.Centroid));
    }

    [Fact]
    public void CameraModel_AllDistortions_RoundTrip()
    {
        CameraModel plain = CameraModel.FromFov(0.15, 1280, 720) with { CrpixX = 1.25, CrpixY = -3.5, ParityFlip = true };
        CameraModel radial = plain with { Distortion = new RadialDistortion(-1e-7, 2e-13, 0, 1e-6, -2e-6, 3, 4) };
        CameraModel poly = plain with { Distortion = new PolynomialDistortion(3, 640.0, [0, 0, 0, 1e-3, 2e-3, 3e-3, 0, 0, 0, 1e-4], [0, 0, 0, -1e-3, 0, 5e-4, 0, 0, 0, 0]) };
        foreach (CameraModel m in new[] { plain, radial, poly })
        {
            string json = JsonSerializer.Serialize(m, Ctx.CameraModel);
            Assert.Equal(m, JsonSerializer.Deserialize(json, Ctx.CameraModel));
        }
        Assert.Contains("\"distortion\":\"None\"", JsonSerializer.Serialize(plain, Ctx.CameraModel), StringComparison.Ordinal);
        Assert.Contains("\"distortion\":{\"Radial\":{\"k1\":", JsonSerializer.Serialize(radial, Ctx.CameraModel), StringComparison.Ordinal);
        Assert.Contains("\"distortion\":{\"Polynomial\":{\"order\":3,", JsonSerializer.Serialize(poly, Ctx.CameraModel), StringComparison.Ordinal);
    }

    [Fact]
    public void CameraModel_OptionalFieldsAndValidation()
    {
        // A radial distortion's p1, p2 and center are optional (zero when absent).
        CameraModel m = JsonSerializer.Deserialize(
            """{"focal_length_px":1000.0,"image_width":640,"image_height":480,"crpix":[0.0,0.0],"parity_flip":false,"distortion":{"Radial":{"k1":-1e-8,"k2":0.0,"k3":0.0}}}""",
            Ctx.CameraModel);
        Assert.Equal(new RadialDistortion(-1e-8, 0, 0), m.Distortion);

        // An invalid model is rejected on read, as the binding's loaders validate.
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(
            """{"focal_length_px":-1.0,"image_width":640,"image_height":480,"crpix":[0.0,0.0],"parity_flip":false,"distortion":"None"}""",
            Ctx.CameraModel));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(
            """{"focal_length_px":1.0,"image_width":640,"image_height":480,"crpix":[0.0,0.0],"parity_flip":false,"distortion":"Fisheye"}""",
            Ctx.CameraModel));
    }

    [Fact]
    public void FailedSolve_IsSerdeErr()
    {
        SolveResult r = new(null, SolveStatus.TooFew, 0.5f); // a failure without any database (internal constructor)
        string json = JsonSerializer.Serialize(r, Ctx.SolveResult);
        Assert.Equal("""{"Err":{"status":"TooFew","solve_time_ms":0.5}}""", json);
        SolveResult back = JsonSerializer.Deserialize(json, Ctx.SolveResult);
        Assert.False(back.IsSuccess);
        Assert.Equal(SolveStatus.TooFew, back.Status);
        Assert.Equal(0.5f, back.SolveTimeMs);
    }

    [Fact]
    public void SuccessfulSolve_RoundTripsEveryField()
    {
        SolverDatabase db = OracleDatabases.T3db;
        using JsonDocument doc = OracleData.Load("solve_fresh30.json");
        JsonElement frame = doc.RootElement.GetProperty("frames").EnumerateArray().First(f => f.GetProperty("name").GetString() == "f01_sky");
        var centroids = new List<Centroid>();
        foreach (JsonElement row in frame.GetProperty("centroids").EnumerateArray())
        {
            centroids.Add(new Centroid(OracleData.F32(row[0].GetString()!), OracleData.F32(row[1].GetString()!), OracleData.F32(row[2].GetString()!)));
        }
        SolveConfig config = SolveConfig.Create(8.9f * MathF.PI / 180f, frame.GetProperty("width").GetUInt32(), frame.GetProperty("height").GetUInt32());
        config.ObserverVelocityKmS = new Vector3D(10.0, -20.0, 5.0);
        SolveResult r = db.SolveFromCentroids(centroids.ToArray(), config);
        Assert.True(r.IsSuccess);

        string json = JsonSerializer.Serialize(r, Ctx.SolveResult);
        Assert.StartsWith("""{"Ok":{"qicrs2cam":{"w":""", json, StringComparison.Ordinal);
        SolveResult back = JsonSerializer.Deserialize(json, Ctx.SolveResult);
        Solution a = r.Solution!, b = back.Solution!;
        Assert.Equal(SolveStatus.MatchFound, back.Status);
        Assert.Equal(a.Quaternion, b.Quaternion);
        Assert.Equal(a.FovRad, b.FovRad);
        Assert.Equal(a.NumMatches, b.NumMatches);
        Assert.Equal(a.RmseRad, b.RmseRad);
        Assert.Equal(a.P90eRad, b.P90eRad);
        Assert.Equal(a.MaxErrRad, b.MaxErrRad);
        Assert.Equal(a.Prob, b.Prob);
        Assert.Equal(a.SolveTimeMs, b.SolveTimeMs);
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 3; j++) Assert.Equal(a.AttitudeCovariance(i, j), b.AttitudeCovariance(i, j));
        }
        Assert.Equal(a.ParityFlip, b.ParityFlip);
        Assert.Equal(a.ObserverVelocityKmS, b.ObserverVelocityKmS);
        Assert.Equal(a.MatchedCatalogIds.ToArray(), b.MatchedCatalogIds.ToArray());
        Assert.Equal(a.MatchedCentroidIndices.ToArray(), b.MatchedCentroidIndices.ToArray());
        Assert.Equal(a.CdMatrix, b.CdMatrix);
        Assert.Equal(a.CrvalRaRad, b.CrvalRaRad);
        Assert.Equal(a.CrvalDecRad, b.CrvalDecRad);
        Assert.Equal(a.CameraModel, b.CameraModel);
        Assert.Equal(a.ThetaRad, b.ThetaRad);
        Assert.Equal(r.RaDeg, back.RaDeg);
    }

    [Fact]
    public void ExtractionResult_RoundTrip()
    {
        const int w = 64, h = 48;
        var image = new float[w * h];
        for (int i = 0; i < image.Length; i++) image[i] = 10f + (i * 7 % 5);
        foreach ((int cx, int cy) in new[] { (20, 15), (40, 30) })
        {
            for (int dy = -2; dy <= 2; dy++)
            {
                for (int dx = -2; dx <= 2; dx++) image[((cy + dy) * w) + cx + dx] += 400f / (1 + (dx * dx) + (dy * dy));
            }
        }
        ExtractionResult e = CentroidExtractor.ExtractCentroids(image, w, h, new CentroidExtractionConfig());
        Assert.True(e.Centroids.Length >= 2);
        string json = JsonSerializer.Serialize(e, Ctx.ExtractionResult);
        ExtractionResult back = JsonSerializer.Deserialize(json, Ctx.ExtractionResult)!;
        Assert.Equal(e.Centroids.ToArray(), back.Centroids.ToArray());
        Assert.Equal((e.ImageWidth, e.ImageHeight, e.BackgroundMean, e.BackgroundSigma, e.Threshold, e.NumBlobsRaw),
            (back.ImageWidth, back.ImageHeight, back.BackgroundMean, back.BackgroundSigma, back.Threshold, back.NumBlobsRaw));
    }

    [Fact]
    public void CalibrateResult_RoundTripAndNonFiniteAsNull()
    {
        var c = new CalibrateResult(CameraModel.FromFov(0.15, 1280, 720), 1.5, double.NaN, 40, 3, 7);
        string json = JsonSerializer.Serialize(c, Ctx.CalibrateResult);
        Assert.Contains("\"rmse_after_px\":null", json, StringComparison.Ordinal);
        CalibrateResult back = JsonSerializer.Deserialize(json, Ctx.CalibrateResult)!;
        Assert.Equal(c.CameraModel, back.CameraModel);
        Assert.Equal(1.5, back.RmseBeforePx);
        Assert.True(double.IsNaN(back.RmseAfterPx));
        Assert.Equal((40, 3, 7u), (back.NInliers, back.NOutliers, back.Iterations));
    }
}
