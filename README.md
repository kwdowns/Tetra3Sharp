# Tetra3Sharp

A .NET port of [tetra3rs](https://github.com/ssmichael1/tetra3rs) 0.14.0, the Rust implementation of
the tetra3 star-pattern plate solver, written entirely in C# (no native code). Give it the star centroids of an image and it tells you where the
camera points: right ascension, declination, roll and field of view, with no prior knowledge of the
attitude ("lost in space"), or fast re-solves from an attitude hint when tracking.

**This is an unofficial port.** It is not affiliated with or endorsed by the authors of tetra3rs,
ESA's tetra3 or cedar-solve. It follows tetra3rs closely: the solver, the database generator and the
centroid extractors give bit-identical results to tetra3rs 0.14.1 on the oracle test suite, and
database and camera-model files move freely between the two.

- Lost-in-space and tracking solves, WCS refinement, stellar-aberration correction.
- Centroid extraction from `byte`, `ushort`, `short`, `float`, `double` and RGB/RGBA images (connected-component and fast paths).
- Database generation from the Gaia catalogue of the `gaia-catalog` package, Hipparcos, or any star list.
- Lens distortion (radial, polynomial), distortion fitting and camera calibration.
- `T3M`, a memory-mapped database format that opens in milliseconds without copying, for small devices.
- Allocation-free solve and extraction loops for real-time use; .NET 8 and .NET 10, trimming- and
  Native AOT-compatible.

## Install

```sh
dotnet add package Tetra3Sharp
```

## No star data included

The package contains no star catalogue. Build a database once from the Gaia DR3 catalogue that the
[`gaia-catalog`](https://pypi.org/project/gaia-catalog/) Python package ships (the same file tetra3rs
uses), from a Hipparcos catalogue, or from any list of stars you have:

```sh
uv run --with gaia-catalog python -c "import gaia_catalog; print(gaia_catalog.catalog_path())"
```

Gaia DR3 data is published by ESA under its own licence terms; check them before you redistribute a
database built from it.

## Quick start

```csharp
using Tetra3Sharp;

// 1. Build a database for your field of view (once), and save it.
SolverDatabase db = SolverDatabase.GenerateFromGaia(gaiaPath, new GenerateDatabaseConfig
{
    MaxFovDeg = 12.0f,
    MinFovDeg = 8.0f,
    StarMaxMagnitude = 8.0f,
    EpochProperMotionYear = 2026.0,
});
db.SaveToFile("stars.t3db");                 // loads in tetra3rs too: SolverDatabase.load_from_file

// 2. Find the stars in a frame (pixels from the image centre, brightest first).
ExtractionResult found = CentroidExtractor.ExtractCentroids(pixels, width, height, new CentroidExtractionConfig());

// 3. Solve.
SolveConfig config = SolveConfig.CreateDeg(10.0, (uint)width, (uint)height);
SolveResult result = db.SolveFromCentroids(found.Centroids, config);
if (result.IsSuccess)
{
    Console.WriteLine($"RA {result.RaDeg:F4}  Dec {result.DecDeg:F4}  roll {result.RollDeg:F2}  ({result.NumMatches} stars)");
}
```

`samples/QuickStart` is a runnable version that renders a synthetic frame (or reads a greyscale PNG)
and solves it.

### Real-time use

`db.SolveFromCentroids` and `CentroidExtractor.ExtractCentroids` are one-shot conveniences that allocate.
In a frame loop, keep one solver and one extractor per thread; after warm-up they allocate nothing:

```csharp
using SolverDatabase db = SolverDatabase.OpenMapped("stars.t3m");   // memory-mapped, zero-copy
PlateSolver solver = db.CreateSolver();
var extractor = new CentroidExtractor(maxWidth: 1280, maxHeight: 800);
var centroids = new Centroid[256];

// per frame:
extractor.Extract(luma, width, height, stride, extractConfig, centroids, out CentroidExtractionStats stats);
SolveResult r = solver.SolveFromCentroids(centroids.AsSpan(0, Math.Min(stats.Count, centroids.Length)), solveConfig);
// r's solution is reused by the solver's next solve: copy what you keep.
```

Set `solveConfig.AttitudeHint` to the last solution's quaternion to track instead of searching the
whole sky. Convert a database to the mapped format with `db.SaveMapped("stars.t3m")`.

## Metrics and logging

Tetra3Sharp publishes metrics through `System.Diagnostics.Metrics` on a meter named `Tetra3Sharp`
(no OpenTelemetry dependency; trimming- and AOT-safe). With no listener attached each recording site
costs a branch; with one attached the library's own recording still allocates nothing per solve or
extraction (what the listener does with a measurement is up to the listener).

Collect them with OpenTelemetry:

```csharp
builder.Services.AddOpenTelemetry().WithMetrics(m => m
    .AddMeter("Tetra3Sharp")
    .AddOtlpExporter());
```

The durations are in seconds. Exporters whose default histogram buckets are sized for milliseconds
(the OpenTelemetry SDK's are) put every solve in the first bucket, so give the duration histograms
explicit boundaries with a view, the same way for each `*.duration` instrument:

```csharp
    .AddView("tetra3sharp.solve.duration", new ExplicitBucketHistogramConfiguration
    {
        Boundaries = [0.0005, 0.001, 0.0025, 0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10],
    })
```

In apps targeting .NET 10 or later the histograms also carry these boundaries as instrument advice
(`InstrumentAdvice<T>.HistogramBucketBoundaries`), for collectors that read it.

Or watch them live with `dotnet-counters monitor --counters Tetra3Sharp -p <pid>`.

| Instrument | Type | Unit | Tags | Meaning |
|---|---|---|---|---|
| `tetra3sharp.solve.duration` | histogram | `s` | `tetra3sharp.solve.status`, `tetra3sharp.solve.mode` | Time of each solve (the result's `SolveTimeMs`) |
| `tetra3sharp.solves` | counter | `{solve}` | `tetra3sharp.solve.status`, `tetra3sharp.solve.mode` | Solves by outcome |
| `tetra3sharp.solve.patterns_checked` | histogram | `{pattern}` | `tetra3sharp.solve.status` | Image patterns a lost-in-space search checked |
| `tetra3sharp.solve.candidates_tested` | histogram | `{candidate}` | `tetra3sharp.solve.status` | Catalogue matches a lost-in-space search verified |
| `tetra3sharp.solve.verifications` | histogram | `{verification}` | `tetra3sharp.solve.status`, `tetra3sharp.solve.mode` | Attitudes verified against the catalogue (one cone query each) per solve, tracking included |
| `tetra3sharp.extraction.duration` | histogram | `s` | `tetra3sharp.extraction.method` | Time of each successful centroid extraction (after any image conversion) |
| `tetra3sharp.extraction.centroids` | histogram | `{centroid}` | `tetra3sharp.extraction.method` | Centroids found per extraction |
| `tetra3sharp.database.generation.duration` | histogram | `s` | | Time to generate a database from its star list (after reading the catalogue) |
| `tetra3sharp.database.load.duration` | histogram | `s` | `tetra3sharp.database.format` | Time to decode a T3DB database (after reading the file) or open a T3M one |

Tag values: status `match_found`, `no_match`, `timeout`, `too_few`, `invalid_config`; mode
`lost_in_space` or `tracking` (the path that produced the result, so a hinted solve that fell back
counts as lost-in-space); method `ccl` or `fast`; format `t3db` or `t3m`. The pattern and candidate
histograms are recorded only when a lost-in-space search ran (status `match_found`, `no_match` or
`timeout`); verifications for every solve but `invalid_config`.

Log messages go to `Tetra3Logging.Logger`, any `ILogger` (null, the default, turns logging off). They
are source-generated with structured values and event IDs grouped by area: 100–139 catalogues and
database generation, loading and saving (Information; Warning for skipped catalogue records and a
deprecated database format), 300–349 solving (Debug, several messages per solve; Warning for an
invalid configuration).

## API compared with tetra3rs

| tetra3rs (Python) | Tetra3Sharp |
|---|---|
| `SolverDatabase.generate_from_gaia(path, max_fov_deg=…, …)` | `SolverDatabase.GenerateFromGaia(path, GenerateDatabaseConfig)` |
| (Rust) `generate_from_star_list` | `SolverDatabase.GenerateFromStarList(IReadOnlyList<CatalogStar>, config)` |
| (Rust) `generate_from_hipparcos` | `SolverDatabase.GenerateFromHipparcos(path, config)` |
| `save_to_file` / `load_from_file` | `SaveToFile` / `LoadFromFile` (same bytes as tetra3rs) |
| (none) | `SaveMapped` / `OpenMapped`: the memory-mapped T3M format |
| `db.solve_from_centroids(centroids, fov_estimate_deg=…, …)` | `db.SolveFromCentroids(ReadOnlySpan<Centroid>, SolveConfig)` with `SolveConfig.CreateDeg(fovDeg, w, h)`, or `db.CreateSolver()` for reuse |
| `attitude_hint=` (quaternion or 3×3 matrix), `hint_uncertainty_deg=` | `SolveConfig.SetAttitudeHint(...)`, `HintUncertaintyDeg` |
| `SolveResult` / `SolveFailure` | `SolveResult` (`IsSuccess`, `Status`, `RaDeg`, `DecDeg`, `RollDeg`, `FovDeg`, `NumMatches`, `RmseArcsec`, `Probability`, `MatchedCentroids`, `MatchedCatalogIds`, `Quaternion`, `CameraModel`, `PixelToWorld`, `WorldToPixel`, …) |
| `extract_centroids(image, sigma_threshold=…, …)` | `CentroidExtractor.ExtractCentroids(image, width, height, CentroidExtractionConfig)` for `byte`, `ushort`, `short`, `float` and `double` images, plus a `ColorLayout` overload for RGB/RGBA |
| `extract_centroids_fast(...)` | `CentroidExtractor.ExtractCentroidsFast(...)` |
| `num_stars`, `num_patterns`, `max_fov_deg`, `min_fov_deg`, `parameters` | `NumStars`, `NumPatterns`, `MaxFovDeg`, `MinFovDeg`, `Properties` |
| `get_star`, `get_star_by_id`, `cone_search` | `GetStar`, `GetStarById`, `ConeSearch` |
| `CameraModel.from_fov`, `pixel_to_tanplane`, `save_to_file`, … | `CameraModel.FromFovDeg` (or `FromFov` in radians), `PixelToTanplane`, `SaveToFile`, `LoadFromFile` (same bytes as tetra3rs) |
| `RadialDistortion`, `PolynomialDistortion`, `calibrate_camera` | `RadialDistortion`, `PolynomialDistortion`, `SolverDatabase.CalibrateCamera` |
| `earth_barycentric_velocity(datetime)` | `Astrometry.EarthBarycentricVelocity(DateTime)` |
| `pixel_to_world` / `world_to_pixel` (scalars or arrays) | `result.PixelToWorld` / `WorldToPixel` (scalars or spans) |
| (Rust) `solver::profiling` | The `Tetra3Sharp` meter (see [Metrics and logging](#metrics-and-logging)) |
| (Rust) `log` output | `Tetra3Logging.Logger` (any `ILogger`; none by default; the library's own messages) |
| pickling | `System.Text.Json` with `Tetra3JsonContext` (the JSON shapes tetra3rs uses) |

Angles are radians unless a name says `Deg`; pixel coordinates have their origin at the image centre,
+X right and +Y down, as in tetra3rs. `CentroidExtractor.MaxDegreeOfParallelism` and the
`maxDegreeOfParallelism` overloads of the database loaders set the parallelism; the default is
sequential, and the results are identical either way.

### Where results can differ from tetra3rs

The oracle suite compares against the x86-64 Windows build of tetra3rs 0.14.1. Both tetra3rs and
.NET use the operating system's maths library (`sin`, `atan2`, `pow`, …), whose last bits differ
between Windows and Linux, so even tetra3rs itself builds a slightly different database on Linux
(the test band has 759,067 patterns there instead of 759,062). Tetra3Sharp matches tetra3rs on the
same platform: the database gates run on Linux in CI against databases tetra3rs builds there, while
the solve and calibration goldens, made on Windows, run on Windows x86-64 only. A few operations
follow the platform as tetra3rs does: integer powers in polynomial distortion and the
colour-to-grey step for 8-bit RGB images (fused multiply-add on Arm64), so a Linux or Arm64 run can
differ from it in the last bits there. `hypot` uses .NET's implementation, which can differ from the
C runtime's in the last bit; it only shows up in multi-image radial calibration, far below a
micro-pixel.

## Building and testing

```sh
dotnet build Tetra3Sharp.slnx -c Release
dotnet test --project tests/Tetra3Sharp.Tests -c Release
```

Most tests run without data. The oracle tests that need the Gaia catalogue read its path from
`TETRA3_GAIA_CATALOG` and skip when it is not set; `tools/oracle/README.md` describes the goldens and
how to regenerate them from tetra3rs on PyPI.

## Licence and credits

Licensed `MIT AND Apache-2.0`, the same as tetra3rs: see [LICENSE-MIT](LICENSE-MIT),
[LICENSE-APACHE](LICENSE-APACHE) and [NOTICE](NOTICE). The code under `src/Tetra3Sharp` is a C#
translation and modification, by Kyle Downs (2026), of tetra3 0.14.0 (Steven Michael, MIT AND
Apache-2.0) and numeris 0.6.0 (Steven Michael, MIT); `NOTICE` has the full statement.

- [tetra3rs](https://github.com/ssmichael1/tetra3rs) by Steven Michael, which this ports.
- [tetra3](https://github.com/esa/tetra3) by Gustav Pettersson at the European Space Agency, the
  original algorithm: G. Pettersson, "Tetra3: a fast and robust star identification algorithm",
  ESA GNC Conference, 2023.
- [cedar-solve](https://github.com/smroid/cedar-solve) by Steven Rosenthal, and Tetra by brownj4.
- numeris (Steven Michael, MIT), postcard (James Munns, MIT OR Apache-2.0), and the colour-to-grey step of image-rs and moxcms (Apache-2.0 option), parts of which are ported.

The test suite's small Gaia excerpts: "This work has made use of data from the European Space Agency
(ESA) mission Gaia, processed by the Gaia Data Processing and Analysis Consortium (DPAC)."
