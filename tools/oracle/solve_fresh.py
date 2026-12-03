"""Oracle solves over a fresh rendered set with pattern budgets.

usage: solve_fresh.py [--frames data/frames/fresh30] [--db data/db/band-g8.0.t3db]
                      [--out solve_fresh30.json] [--max-centroids 250] [--force]

Renders the FRESH30 set below with tools/starfield/render.py (into --frames, with a
manifest.json), extracts centroids with the `local64` arm of extract.py, keeps the
brightest --max-centroids of them, and solves them in these arms (all with the
solve.py kwargs: fov_estimate_deg=8.9, fov_max_error_deg=0.5, solve_timeout_ms=None):
  A                : extractor Centroid objects (keeps cov), max_patterns_checked=200000
  B                : Nx3 float32 [x, y, brightness] (no cov), same budget
  A_budget_<k>     : arm A with max_patterns_checked=k for k in BUDGETS
  A_wide_<k>       : arm A with fov_max_error_deg=5.0 (multi-pass FOV sweep), budget k
The golden embeds the centroid rows (f32 bits, as in extract_synth.json) so the C#
gate does not depend on the C# extractor. No wall-clock values are recorded; the
oracle's give-up times are printed only.
"""
import argparse, json, os, sys

import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(__file__))
sys.path.insert(0, os.path.join(os.path.dirname(__file__), "..", "starfield"))
import _common as C  # noqa: E402
import extract as X  # noqa: E402
import render as R  # noqa: E402
import solve as S  # noqa: E402
import tetra3rs  # noqa: E402

BUDGETS = (1, 50, 1000, 20000)
# Arm A with a wide FOV error (a multi-pass sweep: est, est+-step, est+-2*step at the band DB's ~2.2 deg step).
WIDE_ARMS = {"A_wide_20000": dict(fov_max_error_deg=5.0, max_patterns_checked=20000),
             "A_wide_200000": dict(fov_max_error_deg=5.0, max_patterns_checked=200000)}


def fresh30():
    """18 solvable sky frames at seeded random attitudes with varied conditions, then 12
    unsolvable ones (noise, random dots, hot pixels, fewer than 5 stars, overexposure)."""
    rng = np.random.default_rng(20261127)
    variants = [
        {}, {}, {}, {}, {},
        dict(fov_deg=8.75), dict(fov_deg=9.05), dict(parity_flip=True), dict(parity_flip=True, fov_deg=8.8),
        dict(read_noise=7.0, bg=70.0), dict(F0=600.0, read_noise=4.0), dict(psf_sigma=2.2),
        dict(vignette=0.3, grad_x=0.02), dict(hot_pixels=25), dict(width=1280, height=720),
        dict(width=1280, height=720, parity_flip=True), dict(mag_limit=8.5), dict(bg=110.0, read_noise=5.0),
    ]
    specs = []
    for i, v in enumerate(variants):
        z = rng.uniform(-1.0, 1.0)
        s = dict(name=f"f{i + 1:02d}_sky", ra_deg=float(rng.uniform(0.0, 360.0)),
                 dec_deg=float(np.degrees(np.arcsin(z))), roll_deg=float(rng.uniform(0.0, 360.0)),
                 seed=3001 + i)
        s.update(v)
        specs.append(s)
    specs += [
        dict(name="g01_noise", kind="noise", seed=4001),
        dict(name="g02_noise_bright", kind="noise", seed=4002, bg=120.0, read_noise=6.0),
        dict(name="g03_hot_pixels", kind="noise", seed=4003, hot_pixels=60),
        dict(name="g04_dots8", kind="dots", n_dots=8, seed=4004),
        dict(name="g05_dots20", kind="dots", n_dots=20, seed=4005),
        dict(name="g06_dots60", kind="dots", n_dots=60, seed=4006),
        dict(name="g07_dots150", kind="dots", n_dots=150, seed=4007),
        dict(name="g08_dots40_hot", kind="dots", n_dots=40, seed=4008, hot_pixels=30),
        dict(name="g09_three_stars", kind="few", few_n=3, ra_deg=140.0, dec_deg=-20.0, seed=4009),
        dict(name="g10_four_stars", kind="few", few_n=4, ra_deg=250.0, dec_deg=35.0, seed=4010),
        dict(name="g11_five_stars", kind="few", few_n=5, ra_deg=20.0, dec_deg=60.0, seed=4011),
        dict(name="g12_overexposed", kind="overexposed", ra_deg=320.0, dec_deg=-50.0, seed=4012, bg=240.0),
    ]
    return specs


def render_set(out_dir, gaia):
    os.makedirs(out_dir, exist_ok=True)
    entries = []
    for s in fresh30():
        png = os.path.join(out_dir, s["name"] + ".png")
        tj = os.path.join(out_dir, s["name"] + ".truth.json")
        img, truth = R.render(s, gaia)
        Image.fromarray(img).save(png, optimize=False, compress_level=6)
        png_sha = C.sha256_file(png)
        truth["png_sha256"] = png_sha
        with open(tj, "w", encoding="utf-8", newline="\n") as fh:
            json.dump(truth, fh, sort_keys=True, indent=1)
        entries.append(dict(name=s["name"], png=s["name"] + ".png", png_sha256=png_sha,
                            truth=s["name"] + ".truth.json", solvable=truth["solvable"],
                            n_truth_stars=len(truth["stars"])))
    man = dict(set="fresh30", frames=entries, numpy=np.__version__,
               gaia_sha256=C.sha256_file(gaia))
    with open(os.path.join(out_dir, "manifest.json"), "w", encoding="utf-8", newline="\n") as fh:
        json.dump(man, fh, sort_keys=True, indent=1)
    return man


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--frames", default=os.path.join(C.REPO, "data", "frames", "fresh30"))
    ap.add_argument("--db", default=os.path.join(C.REPO, "data", "db", "band-g8.0.t3db"))
    ap.add_argument("--out", default="solve_fresh30.json")
    ap.add_argument("--max-centroids", type=int, default=250)
    ap.add_argument("--force", action="store_true")
    a = ap.parse_args()
    C.check_machine()
    C.check_gaia()
    if os.path.exists(os.path.join(C.ORACLE_DIR, a.out)) and not a.force:
        sys.exit(f"{a.out} exists; pass --force to regenerate it deliberately")
    man = render_set(a.frames, C.GAIA_PATH)
    db = tetra3rs.SolverDatabase.load_from_file(a.db)
    inputs = {"db": a.db, "gaia": C.GAIA_PATH}
    out = []
    for e in man["frames"]:
        png = os.path.join(a.frames, e["png"])
        inputs["frame:" + e["name"]] = png
        truth = json.load(open(os.path.join(a.frames, e["truth"])))
        img = X.load_image(png)
        H, W = img.shape
        r = X.run_arm(img, "local64")
        cents = list(r.centroids)[: a.max_centroids]
        kw = dict(S.SOLVE_KW, image_width=W, image_height=H)
        fr = dict(name=e["name"], png_sha256=e["png_sha256"], width=W, height=H,
                  n_centroids_extracted=len(r.centroids), n_centroids_used=len(cents),
                  num_blobs_raw=int(r.num_blobs_raw),
                  centroids=[X.centroid_bits(c) for c in cents],
                  solvable_by_construction=truth["solvable"], arms={})
        times = {}
        res = db.solve_from_centroids(cents, **kw)
        fr["arms"]["A"] = S.dump_solve(res, truth)
        times["A"] = res.solve_time_ms
        arr = np.array([[c.x, c.y, c.brightness] for c in cents], dtype=np.float32).reshape(-1, 3)
        res = db.solve_from_centroids(arr, **kw)
        fr["arms"]["B"] = S.dump_solve(res, truth)
        times["B"] = res.solve_time_ms
        for k in BUDGETS:
            kwb = dict(kw, max_patterns_checked=k)
            res = db.solve_from_centroids(cents, **kwb)
            fr["arms"][f"A_budget_{k}"] = S.dump_solve(res, truth)
            times[f"A_budget_{k}"] = res.solve_time_ms
        for arm, over in WIDE_ARMS.items():
            res = db.solve_from_centroids(cents, **dict(kw, **over))
            fr["arms"][arm] = S.dump_solve(res, truth)
            times[arm] = res.solve_time_ms
        line = " ".join(f"{arm}={fr['arms'][arm]['status']}({times[arm]:.1f}ms)" for arm in fr["arms"])
        print(f"{e['name']:18s} n={len(cents):3d}/{len(r.centroids):4d} {line}")
        out.append(fr)
    golden = dict(schema="solve_fresh/1", provenance=C.provenance(inputs),
                  frames_manifest=dict(set=man["set"], gaia_sha256=man["gaia_sha256"]),
                  db_params=db.parameters, db_num_stars=db.num_stars,
                  db_num_patterns=db.num_patterns, solve_kwargs=S.SOLVE_KW,
                  budgets=list(BUDGETS), wide_arms=WIDE_ARMS, max_centroids=a.max_centroids,
                  extract_arm=dict(function=X.ARMS["local64"][0], kwargs=X.ARMS["local64"][1]),
                  centroid_row=["x", "y", "brightness", "cov_xx", "cov_xy", "cov_yy"],
                  coords="centre origin ((W-1)/2,(H-1)/2), +X right, +Y down; brightest first",
                  bits="f32 big-endian hex (struct.pack('>f'))",
                  arm_B_input="np.float32 Nx3 [x, y, brightness] from the same centroids",
                  frames=out)
    C.write_golden(a.out, golden, a.force)


if __name__ == "__main__":
    main()
