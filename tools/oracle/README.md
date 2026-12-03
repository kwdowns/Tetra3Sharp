# Oracle scripts

Dev-only Python scripts that run the published `tetra3rs` wheel (pinned
0.14.1, git `318188f`) and write goldens to
`tests/Tetra3Sharp.Tests/Oracle/`. Goldens are byte-reproducible
(sorted keys, no timestamps), carry a `provenance` block (tetra3rs version and
git hash, machine, OS, Python/numpy, input sha256s), stay under 2 MB and are
never overwritten without `--force`. Bit-level goldens must be made on x86-64.

Inputs and outputs that are not committed live under `data/` (gitignored):
`data/raw/gaia_merged.bin` (or `$TETRA3_GAIA_CATALOG`), `data/db/` (oracle databases; point
`TETRA3_ORACLE_DB_DIR` at it for the C# gates) and `data/frames/` (rendered frame sets; point
`TETRA3_FRAMES_DIR` at it). Run any script with:

```sh
uv run --no-project --with tetra3rs==0.14.1 \
  --with numpy --with pillow python tools/oracle/<script>.py [args]
```

| Script | Golden | What it records |
|---|---|---|
| `build_db.py` | `data/db/*.t3db` + `.json` | Oracle databases from `data/raw/gaia_merged.bin` |
| `gaia_stars.py` | `gaia_stars.json` | `star_from_gaia` / `load_gaia_binary` casts, bit for bit |
| `extract.py` | `extract_synth.json` | Centroid extraction over a rendered frame set (three arms) |
| `solve.py` | `solve_synth.json` | Solves over the same frames (centroids, Nx3, tracking) |
| `solve_fresh.py` | `solve_fresh30.json` | Renders the `fresh30` set to `data/frames/fresh30`, extracts (`local64`, brightest 250 kept, rows embedded) and solves arms A, B and A at pattern budgets 1/50/1000/20000 |
| `solve_track.py` | `solve_track10hz.json` | Renders seven 10 Hz slew sequences (68 frames) to `data/frames/track10hz`, extracts (`local64`, brightest 120 kept, rows embedded) and solves lost-in-space plus three strict-hint arms |
| `cone.py` | `cone.json` | `db.cone_search` over 500 cones on `band-g8.0.t3db` |
| `extract_sizes.py` | `extract_sizes.json` | Centroid extraction over the `sizes10` set (seven arms) |
| `owner_frames.py` | `owner_frames.json` | The owner's real sky frames: JPEG to `convert('L')` PNGs in `data/frames/owner`, `local64` extraction (30 brightest kept + counts) and arm-A solves on band-g8.0 (g8.5/g9.0 status as info) |
| `distortion.py` | `distortion.json` | Radial and polynomial `distort` / `undistort`, `CameraModel` pixel ↔ tangent plane with each model, `Centroid.distort` / `undistort`, and `CameraModel` postcard bytes (Python-written, plus damaged copies and the binding's errors); no input data |
| `calibrate.py` | `calibrate.json` | `calibrate_camera` on synthetic distorted frames (radial and polynomial cameras, a mirrored frame, failed solves) on band-g8.0: the frames' f32 centroids and solves, then 11 single- and multi-image calibrations (fitted model bytes, RMSEs, counts, or the error) |

## extract_sizes.py

`extract_sizes.py data/frames/sizes10 [--out extract_sizes.json] [--force]`

- Frames: `tools/starfield/render.py data/frames/sizes10 --set sizes10` (ten
  frames: four 1280x720, four 1024x640 crops, one 1280x800 undersampled PSF,
  one 999x601 odd-size crop; noise, gradients, vignetting, hot pixels, a trail,
  saturated stars, random dots). Generated 2026-11-26 on Windows x86-64.
- Arms: `extract.py`'s three (`local64`, `global`, `fast`) unchanged, plus
  `local48_unf` (block 48, stride 3, no matched filter), `deblend_sat`
  (deblend reject, saturation 250, border margin 4, max_centroids 120),
  `global_s2` (global background, filter sigma 2.0, deblend reject) and
  `fast_opts` (bg_grid 40, every optional gate). The kwargs are stored in the
  golden; same row layout as `extract_synth.json`.

## cone.py

`cone.py [--db data/db/band-g8.0.t3db] [--n 500] [--seed 20261126] [--out cone.json] [--force]`

- 32 fixed cones (both poles and near-pole centres, RA 0/360 wrap at several
  declinations, the equator, radius 0.5 and 6.0), then seeded random cones
  (numpy `default_rng(20261126)`, uniform on the sphere, radius U[0.5, 6]).
- Centre and radius are rounded to f32 first; the golden stores the decimal
  and the f32 bits.
- Each cone row is `[ra_deg, dec_deg, radius_deg, ra_f32, dec_f32, radius_f32,
  indices, ids, edge]`. `indices` index the database star list (`get_star(i)`,
  brightness order) in ascending order, which is the order the binding
  returns. `ids` are the catalog ids in the same order.
- `edge` holds the star indices whose f64 dot product with the centre is
  within 8 f32 ulps of `cos(radius)`. The crate compares in f32, so a C#
  mismatch on an edge star points at the rounding path, not at the cell walk.
- The binding's degree-to-radian conversion is not in the vendored crate,
  because the Python bindings are not vendored. `StarCatalog::query_indices`
  takes f32 radians.

## solve_fresh.py

`solve_fresh.py [--frames data/frames/fresh30] [--db data/db/band-g8.0.t3db] [--out solve_fresh30.json] [--max-centroids 250] [--force]`

- Renders 30 frames with `tools/starfield/render.py` (`render.render`): 18 sky frames at
  attitudes from numpy `default_rng(20261127)` (uniform on the sphere, random roll) with FOV
  8.75/8.9/9.05, parity flips, read noise, low flux, PSF 2.2, vignette/gradient, hot pixels,
  1280×720 and a G 8.5 render limit; then 12 unsolvable frames (pure noise, bright noise, hot
  pixels only, 8/20/60/150 random dots, dots plus hot pixels, 3/4/5 stars, overexposed).
- The golden embeds each frame's centroid rows (f32 bits, as in `extract_synth.json`), so the C#
  gate is independent of the C# extractor. Solve kwargs are `solve.py`'s (no wall clock).
- The oracle's give-up times are printed (not recorded) for comparison.

## solve_track.py

`solve_track.py [--frames data/frames/track10hz] [--db data/db/band-g8.0.t3db] [--out solve_track10hz.json] [--max-centroids 120] [--force]`

- Seven sequences rendered with `tools/starfield/render.py` at t = k * 0.1 s on constant-rate
  slews (ra/dec/roll += rate * t): drift, 0.5 deg/s push, 2 deg/s slew with a one-star dropout
  frame, 10 deg/s roll, parity flip, 1280x720 with a 3 deg jump, and a noisy sky. Per-frame
  render seeds are the sequence seed + k (5100..5706).
- Arms: `L` (lost-in-space, `solve.py` kwargs); hinted, all `strict_hint=True`: `T1` (latest
  earlier `L` quaternion, 1 deg), `T01` (same hint, 0.1 deg) and `TC` (a tracking-only chain, 0.5 deg;
  it re-seeds from `L` after a failure). Each hinted arm records `hint_wxyz` and
  `hint_uncertainty_deg`, and the C# gate feeds exactly those.
- Parity sequences pass `camera_model=CameraModel(cam_focal_px, W, H, parity_flip=True)` to the
  hinted arms (tracking trusts the model's parity); `cam_focal_px` is recorded per frame.
- Status mix at generation: L 62 match / 5 no_match / 1 too_few; T1 and TC 61 / 6 / 1; T01 56 / 11 / 1.
  The rotation and CD matrices are dropped from the dumps to stay under 2 MB (1.09 MB).

## owner_frames.py

`owner_frames.py [--src data/sample-frames/owner-sky] [--frames data/frames/owner] [--db data/db/band-g8.0.t3db] [--out owner_frames.json] [--force]`

- Checks every JPEG against the import manifest sha256, decodes with Pillow `convert('L')`, writes
  lossless PNGs plus `data/frames/owner/manifest.json` (pixel sha256 also in the golden). As info it
  records the pixels where `convert('L')` differs from the JPEG Y channel (0 on every frame at generation).
- Extraction is `extract.py`'s `local64` arm; the solve is `solve.py` arm A (all centroids, `SOLVE_KW`,
  the frame's own size). band-g8.5 / band-g9.0 statuses are informational.
- At generation (2026-11-27, Windows x86-64): 11/51 solve on each of the three databases, against 49/51
  in the import manifest's baseline observation; wall times are printed, not recorded.

## distortion.py

`distortion.py [--out distortion.json] [--force]`

- Ten models (five radial: pure k1, k1-k3, tangential, off-centre at (-1100, -1080), pincushion;
  polynomial orders 2-6 with numpy `default_rng(11..15)` normal coefficients scaled `2e-3 / (1 + s^2)`
  by term order s, scale 640) over a 13x9 grid on [-900, 900] x [-560, 560] plus five extra points.
- Each model (and none) inside `CameraModel(4200, 1280, 720)` with three CRPIX / parity variants:
  `pixel_to_tanplane` over the grid, `tanplane_to_pixel` back from those tangent-plane points.
- Camera-model bytes are the pickle bytes (`__reduce__()[1][0]`), checked equal to `save_to_file`'s.
  Damaged copies (short, bool 2, variant 3, zero focal length, a vector length past the end, a
  trailing byte) record the binding's `_from_pickle_bytes` error text.
- `powi` (polynomial terms) compiles to the C runtime's `pow` on Windows and to `__powidf2`
  elsewhere, so the polynomial bits depend on the OS the golden is made on (made on Windows x86-64);
  the C# gate falls back to a 1e-12 relative tolerance for them on the other kind of OS.

## calibrate.py

`calibrate.py [--db data/db/band-g8.0.t3db] [--out calibrate.json] [--force]`

- Database: band-g8.0 (`build_db.py`'s parameters), loaded from `--db` if present, else generated
  from the pinned Gaia file; its T3DB sha256 is recorded.
- Frames (numpy `default_rng(20261203)`): catalogue stars through a known camera's
  `tanplane_to_pixel` (so the distortion is applied), 0.05 px noise, the 80 brightest in 1280x720
  kept, mass `10 - G`. Camera R: 9.0 deg, `RadialDistortion(k1=-4e-9, k2=1e-15, p1=1e-7, p2=-5e-8,
  center=(15, -10))`, frames R1-R4 and the mirrored R5; camera P: 8.8 deg, order-3 polynomial,
  CRPIX (4, -3), frames P1-P3; F: four random dots. Each frame is solved with `solve.py`'s kwargs
  (R3 does not solve, F is too_few; recorded and checked by the C# gate before calibrating).
- Calibrations pass all kwargs explicitly (`model`, `order`, `max_iterations`, `sigma_clip`,
  `convergence_threshold_px`); lists mix failures and the minority-parity R5.
- At generation (Windows x86-64) the C# port reproduces 10 of 11 bit for bit (net8.0 and net10.0),
  and the gate requires that; `multi_radial_R` differs in the last bits through `f64::hypot` (the C
  runtime's `_hypot` vs `double.Hypot`; with `_hypot` it is 11 of 11) and is checked to 1e-3 px over
  the image and 1e-6 px RMSE. On Linux / macOS, `powi` is `__powidf2`: simulated on Windows, the
  polynomial cases then agree to under 1e-9 px (5 of 11 stay bit-exact). An earlier draft that pooled
  two different cameras into one order-6 fit was ill-conditioned enough to move by hundreds of
  pixels under that last-bit change, so every case pools frames of one camera.
