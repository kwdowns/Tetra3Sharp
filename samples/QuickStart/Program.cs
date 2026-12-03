// Tetra3Sharp quick start: build a star database from the Gaia catalogue of the `gaia-catalog`
// Python package, then plate-solve either a PNG frame or a synthetic frame rendered here.
//
//   dotnet run --project samples/QuickStart -- <gaia_merged.bin> [frame.png <fov_deg>]
//
// Get the catalogue with: uv run --with gaia-catalog python -c "import gaia_catalog; print(gaia_catalog.catalog_path())"

using System.Diagnostics;
using System.Text.Json;
using QuickStart;
using Tetra3Sharp;

if (args.Length is not (1 or 3))
{
    Console.Error.WriteLine("usage: QuickStart <gaia_merged.bin> [frame.png <fov_deg>]");
    return 2;
}

// 1. A database for fields of view between 8 and 12 degrees, cached next to the catalogue.
string dbPath = Path.Combine(Path.GetTempPath(), "tetra3sharp-quickstart.t3db");
SolverDatabase db;
if (File.Exists(dbPath))
{
    db = SolverDatabase.LoadFromFile(dbPath);
}
else
{
    var sw = Stopwatch.StartNew();
    db = SolverDatabase.GenerateFromGaia(args[0], new GenerateDatabaseConfig
    {
        MaxFovDeg = 12.0f,
        MinFovDeg = 8.0f,
        StarMaxMagnitude = 8.0f,
        EpochProperMotionYear = 2026.0,
    });
    db.SaveToFile(dbPath);
    Console.WriteLine($"built {db.NumStars} stars, {db.NumPatterns} patterns in {sw.Elapsed.TotalSeconds:F1} s -> {dbPath}");
}

// 2. A frame: the PNG given, or a synthetic one.
byte[] pixels;
int width, height;
double fovDeg;
(double Ra, double Dec)? truth = null;
if (args.Length == 3)
{
    (pixels, width, height) = GreyPng.Decode(File.ReadAllBytes(args[1]));
    fovDeg = double.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture);
}
else
{
    (width, height, fovDeg) = (1280, 720, 10.0);
    truth = (83.8, -5.4); // Orion's belt and sword
    pixels = SyntheticFrame.Render(db, truth.Value.Ra, truth.Value.Dec, fovDeg, width, height);
}

// 3. Centroids (brightest first, pixels from the image centre).
ExtractionResult extraction = CentroidExtractor.ExtractCentroids(pixels, width, height, new CentroidExtractionConfig());
Console.WriteLine($"{extraction.Centroids.Length} centroids (background {extraction.BackgroundMean:F1} ± {extraction.BackgroundSigma:F1})");

// 4. Solve. A real-time loop would keep one solver from db.CreateSolver() instead.
SolveConfig config = SolveConfig.Create((float)(fovDeg * Math.PI / 180.0), (uint)width, (uint)height);
config.FovMaxErrorRad = (float)(1.0 * Math.PI / 180.0);
SolveResult result = db.SolveFromCentroids(extraction.Centroids, config);
if (!result.IsSuccess)
{
    Console.WriteLine($"no solution: {result.Status} after {result.SolveTimeMs:F1} ms");
    return 1;
}
Console.WriteLine($"RA {result.RaDeg:F4}°  Dec {result.DecDeg:F4}°  roll {result.RollDeg:F2}°  FOV {result.FovDeg:F3}°");
Console.WriteLine($"{result.NumMatches} matches, RMSE {result.RmseArcsec:F1}\", p(false) {result.Probability:E1}, {result.SolveTimeMs:F1} ms");
// The result as JSON (serde_json's shape for tetra3's SolveResult), through the source-generated context.
string json = JsonSerializer.Serialize(result, Tetra3JsonContext.Default.SolveResult);
Console.WriteLine($"JSON: {json.Length} chars, starts {json[..Math.Min(60, json.Length)]}…");
if (truth is { } t)
{
    double err = AngularDistanceDeg(result.RaDeg, result.DecDeg, t.Ra, t.Dec) * 3600.0;
    Console.WriteLine($"offset from the rendered pointing: {err:F1}\"");
    return err < 60.0 ? 0 : 1;
}
return 0;

static double AngularDistanceDeg(double ra1, double dec1, double ra2, double dec2)
{
    double r = Math.PI / 180.0;
    double c = (Math.Sin(dec1 * r) * Math.Sin(dec2 * r)) + (Math.Cos(dec1 * r) * Math.Cos(dec2 * r) * Math.Cos((ra1 - ra2) * r));
    return Math.Acos(Math.Clamp(c, -1.0, 1.0)) / r;
}
