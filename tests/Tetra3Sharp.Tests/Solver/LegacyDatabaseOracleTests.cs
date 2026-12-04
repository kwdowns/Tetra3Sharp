using System.Security.Cryptography;
using System.Text.Json;
using Tetra3Sharp.LinearAlgebra;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.Solver;

/// <summary>
/// Format-1 files written by old tetra3rs wheels (<c>legacy_db_0.12.0.t3db</c>: headerless;
/// <c>legacy_db_0.13.0.t3db</c>: <c>T3DB</c> + version 1), against <c>legacy_db.json</c>
/// (<c>tools/oracle/legacy_db.py</c>): tetra3rs 0.14.1 loaded each and re-saved it as format 2, and
/// the port must produce those bytes exactly.
/// </summary>
public class LegacyDatabaseOracleTests
{
    public static TheoryData<string> Versions => new() { "0.12.0", "0.13.0" };

    private static JsonElement Fixture(string version) =>
        OracleData.Load("legacy_db.json").RootElement.GetProperty("fixtures").GetProperty(version);

    private static string FixturePath(JsonElement row) =>
        Path.Combine(AppContext.BaseDirectory, "Oracle", row.GetProperty("file").GetString()!);

    [Theory]
    [MemberData(nameof(Versions))]
    public void LoadAndResaveMatchesTetra3rsByteForByte(string version)
    {
        JsonElement row = Fixture(version);
        string path = FixturePath(row);
        byte[] raw = File.ReadAllBytes(path);

        string? header = row.GetProperty("header").GetString();
        if (header is null)
        {
            Assert.False(raw.AsSpan().StartsWith("T3DB"u8)); // the bare pre-0.13 payload
        }
        else
        {
            Assert.Equal(header, Convert.ToHexString(raw.AsSpan(0, 6)).ToLowerInvariant());
        }

        SolverDatabase db = SolverDatabase.LoadFromFile(path);
        Assert.Equal(row.GetProperty("num_stars").GetInt32(), db.StarCatalog.Count);
        Assert.Equal(row.GetProperty("num_patterns").GetUInt32(), db.Props.NumPatterns);

        byte[] resaved = db.ToBytes();
        Assert.Equal(row.GetProperty("resaved_bytes").GetInt32(), resaved.Length);
        Assert.Equal(row.GetProperty("resaved_sha256").GetString(), Convert.ToHexString(SHA256.HashData(resaved)).ToLowerInvariant());

        // The copy path (FromBytes) decodes the same database.
        Assert.Equal(resaved, SolverDatabase.FromBytes(raw).ToBytes());
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public void LegacyDatabaseSolvesLikeItsFormat2Copy(string version)
    {
        SolverDatabase legacy = SolverDatabase.LoadFromFile(FixturePath(Fixture(version)));
        SolverDatabase v2 = SolverDatabase.FromBytes(legacy.ToBytes());

        // Orion, 30° square field (the databases were built for a 40° maximum FOV, stars to V 5).
        float ra = FloatMath.ToRadians(83.0f);
        float dec = FloatMath.ToRadians(-1.0f);
        Float3x3 rot = SyntheticSky.RotationFromRaDecRoll(ra, dec, 0.3f);
        var boresight = new Float3(MathF.Cos(dec) * MathF.Cos(ra), MathF.Cos(dec) * MathF.Sin(ra), MathF.Sin(dec));
        float fovRad = FloatMath.ToRadians(30.0f);
        float pixelScale = SyntheticSky.PixelScale(fovRad, 1024);
        List<Centroid> centroids = IntegrationTests.GenerateCentroids(legacy, rot, boresight, fovRad / 2.0f, pixelScale);
        Assert.True(centroids.Count >= 4, $"only {centroids.Count} centroids");

        SolveConfig config = SolveConfig.Create(fovRad, 1024, 1024);
        config.FovMaxErrorRad = FloatMath.ToRadians(5.0f);
        SolveResult a = legacy.SolveFromCentroids(centroids.ToArray(), config);
        SolveResult b = v2.SolveFromCentroids(centroids.ToArray(), config);
        Assert.True(a.IsSuccess, a.ToString());
        Assert.True(b.IsSuccess, b.ToString());
        Solution sa = a.Solution!;
        Solution sb = b.Solution!;
        Assert.Equal(sa.Quaternion, sb.Quaternion);
        Assert.Equal(sa.FovRad, sb.FovRad);
        Assert.Equal(sa.RmseRad, sb.RmseRad);
        Assert.Equal(sa.Prob, sb.Prob);
        Assert.Equal(sa.MatchedCatalogIds.ToArray(), sb.MatchedCatalogIds.ToArray());
        Assert.Equal(sa.MatchedCentroidIndices.ToArray(), sb.MatchedCentroidIndices.ToArray());
        float err = IntegrationTests.AngularSeparation(
            IntegrationTests.Boresight(a.Solution!.Quaternion), boresight);
        Assert.True(err < FloatMath.ToRadians(0.5f), $"boresight error {FloatMath.ToDegrees(err)}°");
    }
}
