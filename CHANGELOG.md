# Changelog

All notable changes to Tetra3Sharp. The version follows [Semantic Versioning](https://semver.org/):
a breaking change to the public API needs a new major version.

## 1.0.0 (2026-12-04)

First release: a complete .NET port of tetra3rs 0.14.0, bit-identical to tetra3rs 0.14.1 (PyPI) on
the oracle suite.

- Lost-in-space and tracking (attitude-hint) solves from centroids, with WCS refinement,
  stellar-aberration correction and the false-positive probability test.
- Centroid extraction: the connected-component path and the fast single-pass path, on `byte`, `ushort`,
  `short`, `float` and `double` greyscale and RGB/RGBA images, with optional parallelism.
- Database generation from the Gaia catalogue file of the `gaia-catalog` package, from Hipparcos, or
  from any star list; tetra3rs database files (T3DB v2, and legacy v1 for reading) load and save
  byte-compatibly with tetra3rs.
- T3M, a memory-mapped database format that opens without parsing or copying, for small devices.
- Lens distortion (radial and polynomial), distortion fitting and camera calibration from one or many
  solved images; camera-model files interchangeable with tetra3rs.
- Metrics through `System.Diagnostics.Metrics` (meter "Tetra3Sharp") and optional `ILogger` logging; JSON serialisation of results through a
  source-generated context (AOT-safe).
- Targets .NET 8 and .NET 10; trimming- and Native AOT-compatible.
