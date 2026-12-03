using System.Security.Cryptography;
using Tetra3Sharp.Catalogs;
using Tetra3Sharp.Numerics;
using Xunit;

namespace Tetra3Sharp.Tests.Fixtures;

/// <summary>
/// The pinned input data that is not in the repository, found through environment variables, and
/// the star list the oracle database builder derives from it:
/// <list type="bullet">
/// <item><c>TETRA3_GAIA_CATALOG</c>: the <c>gaia_merged.bin</c> of the <c>gaia-catalog==0.1.3</c> PyPI package (sha256-checked).</item>
/// <item><c>TETRA3_ORACLE_DB_DIR</c>: a folder of oracle databases built by <c>tools/oracle/build_db.py</c> (each with its <c>.json</c>).</item>
/// </list>
/// Tests that need either skip when it is not set.
/// </summary>
internal static class PinnedData
{
    public const string GaiaSha256 = "bd65c23c14798175851682f2192b4698bc147162feea937a21a371184c1b8a90";

    /// <summary>Records in the pinned <c>gaia_merged.bin</c>.</summary>
    public const int GaiaRecords = 482_176;

    private static readonly Lazy<GaiaStar[]> GaiaLazy = new(LoadVerifiedGaia);
    private static readonly Lazy<CatalogStar[]> BandG80Lazy = new(() => BuildBandStarList(GaiaLazy.Value, 2026.0, 8.0f));

    /// <summary>The environment variable naming the Gaia catalogue file.</summary>
    public const string GaiaVariable = "TETRA3_GAIA_CATALOG";

    /// <summary>The environment variable naming the folder of Python-built oracle databases.</summary>
    public const string OracleDbVariable = "TETRA3_ORACLE_DB_DIR";

    public static string? GaiaPath => Environment.GetEnvironmentVariable(GaiaVariable) is { Length: > 0 } p ? p : null;

    /// <summary>Skips the calling test (with a reason) when the pinned Gaia file is not present.</summary>
    public static string RequireGaia()
    {
        string? p = GaiaPath;
        if (p is null || !File.Exists(p))
        {
            Assert.Skip($"the Gaia catalogue is not available: set {GaiaVariable} to gaia_merged.bin (gaia-catalog==0.1.3)");
        }
        return p!;
    }

    /// <summary>
    /// Path of an oracle database in <c>TETRA3_ORACLE_DB_DIR</c> (built by <c>tools/oracle/build_db.py</c>);
    /// skips the calling test when it is not present.
    /// </summary>
    public static string RequireOracleDb(string fileName)
    {
        string? p = FindOracleDb(fileName);
        if (p is null)
        {
            Assert.Skip($"oracle database {fileName} (+ .json) not found: set {OracleDbVariable} to the folder tools/oracle/build_db.py wrote it to");
        }
        return p!;
    }

    /// <summary>Path of an oracle database in <c>TETRA3_ORACLE_DB_DIR</c> (with its <c>.json</c>), or null when absent.</summary>
    public static string? FindOracleDb(string fileName)
    {
        string? p = Environment.GetEnvironmentVariable(OracleDbVariable) is { Length: > 0 } dir ? Path.Combine(dir, fileName) : null;
        return p is not null && File.Exists(p) && File.Exists(p + ".json") ? p : null;
    }

    /// <summary>The pinned Gaia file, loaded once, sha256-checked.</summary>
    public static GaiaStar[] Gaia
    {
        get
        {
            RequireGaia();
            return GaiaLazy.Value;
        }
    }

    /// <summary>
    /// The star list of the oracle database <c>band-g8.0.t3db</c>, rebuilt as tetra3's
    /// <c>generate_from_gaia</c> + <c>generate_from_star_list</c> do before the index is built:
    /// <c>star_from_gaia</c> at epoch 2026.0, stable sort by magnitude
    /// (<c>partial_cmp(..).unwrap_or(Equal)</c>), keep <c>mag &lt;= 8.0</c>.
    /// </summary>
    public static CatalogStar[] BandG80
    {
        get
        {
            RequireGaia();
            return BandG80Lazy.Value;
        }
    }

    public static CatalogStar[] BuildBandStarList(GaiaStar[] gaia, double epochYear, float starMaxMagnitude)
    {
        var stars = new CatalogStar[gaia.Length];
        for (int i = 0; i < gaia.Length; i++) stars[i] = StarConversions.FromGaia(gaia[i], epochYear);
        StableSort.Sort(stars.AsSpan(), new ByMag());
        int kept = 0;
        for (int i = 0; i < stars.Length; i++)
        {
            if (stars[i].Mag <= starMaxMagnitude) stars[kept++] = stars[i];
        }
        Array.Resize(ref stars, kept);
        return stars;
    }

    private readonly struct ByMag : IComparer<CatalogStar>
    {
        public int Compare(CatalogStar x, CatalogStar y) => new PartialOrderF32().Compare(x.Mag, y.Mag);
    }

    private static GaiaStar[] LoadVerifiedGaia()
    {
        string p = GaiaPath!;
        using (FileStream f = File.OpenRead(p))
        {
            string sha = Convert.ToHexString(SHA256.HashData(f)).ToLowerInvariant();
            if (sha != GaiaSha256)
            {
                throw new InvalidOperationException($"{p}: sha256 {sha}, expected the pinned {GaiaSha256}");
            }
        }
        return GaiaCatalog.LoadGaiaBinary(p);
    }
}
