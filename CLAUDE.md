# Tetra3Sharp

**What it is:** an unofficial .NET port of tetra3rs 0.14.0 (github.com/ssmichael1/tetra3rs,
`tetra3rs` on PyPI), published to NuGet as `Tetra3Sharp`. Licence `MIT AND Apache-2.0`, like upstream.
The public API follows tetra3rs's Python and Rust APIs in .NET naming; the README maps one to the other.

## Rules

- **Licence notice.** Source files carry no per-file headers. `NOTICE` holds the one modification
  statement for everything under `src/Tetra3Sharp` (Apache-2.0 §4(b)) and the upstream licence texts;
  keep it current when code from another project is translated in.
- **Semantics.** Keep results bit-identical to tetra3rs where the oracle tests check bits (against
  tetra3rs 0.14.1): float vs double widths, operation order and rounding matter there.
- **Docs and comments** describe what the .NET code does, in .NET terms. Name tetra3rs only for
  compatibility (database, camera-model and JSON formats, matching results) and in the oracle tests
  and `tools/oracle` scripts; don't explain code by reference to the upstream source.
- **One top-level type per `.cs` file**, named after the type. Nested types may stay inside their owner;
  partial files (`SolverDatabase.Api.cs`) extend a type.
- **Public surface.** Public types live in the root `Tetra3Sharp` namespace; everything else is `internal`
  (tests and benchmarks use `InternalsVisibleTo`). `tests/Tetra3Sharp.Tests/PublicApi.txt` snapshots the
  surface; regenerate it with `TETRA3_UPDATE_PUBLIC_API=1` and review the diff.
- **Performance.** Solves and extractions through a reused `PlateSolver` / `CentroidExtractor` allocate
  nothing after warm-up; the zero-allocation tests guard this. No LINQ or per-call allocation on those paths.
- **Targets** `net8.0;net10.0`, trimming- and Native AOT-compatible, `TreatWarningsAsErrors`, nullable.
  No net9+ APIs (no `allows ref struct`, no `Convert.ToHexStringLower`). JSON goes through the
  source-generated context only.
- **No star data** in the package or the repo, apart from the small credited test fixtures.

## Layout

```text
src/Tetra3Sharp/            the library (Solver/, CentroidExtraction/, Numerics/, Format/, Catalogs/, Scratch/ are internal)
tests/Tetra3Sharp.Tests/    xunit v3 tests; Oracle/*.json goldens from tetra3rs 0.14.1
bench/Tetra3Sharp.Benchmarks/  BenchmarkDotNet suites (centroid, solve, tracking, database load) and the pipeline timer
samples/QuickStart/         build a database from gaia-catalog, extract, solve (also the AOT check)
tools/oracle/               Python scripts that regenerate the goldens from tetra3rs on PyPI (README there)
tools/starfield/            synthetic star-field renderer used by the oracle scripts
.reference/                 gitignored: the upstream sources for reference (tetra3 0.14.0, numeris 0.6.0, the Python bindings)
```

## Build and test

```sh
dotnet build Tetra3Sharp.slnx -c Release
dotnet test --project tests/Tetra3Sharp.Tests -c Release            # net8.0 and net10.0
```

Tests that need data that is not in the repo read it from environment variables and skip without it:

- `TETRA3_GAIA_CATALOG`: `gaia_merged.bin` of `gaia-catalog==0.1.3`
  (`uv run --no-project --with "gaia-catalog==0.1.3" python -c "import gaia_catalog; print(gaia_catalog.catalog_path())"`,
  sha256 `bd65c23c14798175851682f2192b4698bc147162feea937a21a371184c1b8a90`).
- `TETRA3_ORACLE_DB_DIR`: databases built by `tools/oracle/build_db.py` (the database gates).
- `TETRA3_FRAMES_DIR`: frame sets rendered by `tools/starfield/render.py` (the extraction goldens;
  PNG bytes are pinned to the machine that made them, so CI skips these).

The solve, calibration and some binding goldens were made with tetra3rs on Windows x86-64 and skip
elsewhere (`Fixtures/OraclePlatform.cs`): the platform maths library changes the last bits, and with
them the generated database. The database gates compare against tetra3rs on the same platform and
run everywhere.

## Git

- Work lands on `main`. Stage files by explicit path.
- CI (`.github/workflows/ci.yml`) runs on `ubuntu-latest` only. `publish.yml` publishes on a `v*` tag
  with NuGet Trusted Publishing; the tag must match `<Version>` in `src/Tetra3Sharp/Tetra3Sharp.csproj`.
