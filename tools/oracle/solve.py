"""Oracle solves over a rendered frame set.

usage: solve.py <frames_dir> [--db data/db/band-g8.0.t3db]
                [--extract extract_synth.json] [--out solve_synth.json] [--force]

For each frame the `local64` extraction is re-run and checked bit for bit
against the extract golden (so the C# solve gate can start from the
oracle-exported centroids in that golden), then solved in three arms:
  A        : the extractor's Centroid objects (keeps cov)
  B        : Nx3 float32 array [x, y, brightness] built from the same
             centroids (no cov -> different verification sigma and prob)
  T        : tracking, attitude_hint = arm A quaternion, hint_uncertainty_deg
             1.0, strict_hint=True (only when A solved)
All arms use fov_estimate_deg=8.9 with the frame's image size, whatever the
true (rendered) FOV is. No wall-clock values are recorded.
"""
import argparse, json, math, os, sys

import numpy as np

sys.path.insert(0, os.path.dirname(__file__))
import _common as C  # noqa: E402
import extract as X  # noqa: E402
import tetra3rs  # noqa: E402

FOV_HINT_DEG = 8.9
SOLVE_KW = dict(fov_estimate_deg=FOV_HINT_DEG, fov_max_error_deg=0.5,
                match_radius=0.01, match_threshold=1e-5, solve_timeout_ms=None,
                max_patterns_checked=200_000, pattern_checking_stars=24)
TRACK_KW = dict(hint_uncertainty_deg=1.0, strict_hint=True)


def mat_err_arcsec(Ra, Rb):
    """Rotation angle of Ra*Rb^T via atan2(|skew|, trace-1): well conditioned
    for small angles (acos of the trace is swamped by f32 rounding)."""
    M = np.asarray(Ra, dtype=np.float64) @ np.asarray(Rb, dtype=np.float64).T
    v = (M[2, 1] - M[1, 2], M[0, 2] - M[2, 0], M[1, 0] - M[0, 1])
    s = math.sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2])
    return math.degrees(math.atan2(s, np.trace(M) - 1.0)) * 3600.0


def dump_solve(res, truth):
    if not res:
        return dict(status=res.status)
    d = dict(
        status=res.status,
        quaternion_wxyz=[float(v) for v in res.quaternion],
        rotation_matrix_icrs_to_camera=np.asarray(res.rotation_matrix_icrs_to_camera,
                                                  dtype=np.float64).tolist(),
        ra_deg=float(res.ra_deg), dec_deg=float(res.dec_deg), roll_deg=float(res.roll_deg),
        fov_deg=float(res.fov_deg), num_matches=int(res.num_matches),
        probability=float(res.probability), rmse_arcsec=float(res.rmse_arcsec),
        p90e_arcsec=float(res.p90e_arcsec), max_err_arcsec=float(res.max_err_arcsec),
        parity_flip=bool(res.parity_flip), theta_deg=float(res.theta_deg),
        crval_ra_deg=float(res.crval_ra_deg), crval_dec_deg=float(res.crval_dec_deg),
        cd_matrix=np.asarray(res.cd_matrix, dtype=np.float64).tolist(),
        crpix=[float(v) for v in res.crpix],
        matched_centroids=[int(v) for v in res.matched_centroids],
        matched_catalog_ids=[int(v) for v in res.matched_catalog_ids])
    # f32 bit strings for the values the crate holds as f32
    d["f32"] = {k: C.f32_bits(d[k]) for k in ("fov_deg",) if _is_f32(d[k])}
    info = dict(truth_attitude_err_arcsec=mat_err_arcsec(
        d["rotation_matrix_icrs_to_camera"], truth["rotation_icrs_to_camera"]),
        truth_fov_deg=truth["params"]["fov_deg"], truth_parity_flip=truth["parity_flip"])
    ids = {s["id"] for s in truth["stars"]}
    info["matched_ids_not_in_truth"] = sorted(i for i in d["matched_catalog_ids"] if i not in ids)
    d["truth_info"] = info
    return d


def _is_f32(v):
    return float(np.float32(v)) == v


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("frames_dir")
    ap.add_argument("--db", default=os.path.join(C.REPO, "data", "db", "band-g8.0.t3db"))
    ap.add_argument("--extract", default="extract_synth.json")
    ap.add_argument("--out", default="solve_synth.json")
    ap.add_argument("--force", action="store_true")
    a = ap.parse_args()
    C.check_machine()
    ext = json.load(open(os.path.join(C.ORACLE_DIR, a.extract)))
    ext_frames = {f["name"]: f for f in ext["frames"]}
    man = json.load(open(os.path.join(a.frames_dir, "manifest.json")))
    db = tetra3rs.SolverDatabase.load_from_file(a.db)
    inputs = {"db": a.db, "extract_golden": os.path.join(C.ORACLE_DIR, a.extract)}
    out = []
    for e in man["frames"]:
        png = os.path.join(a.frames_dir, e["png"])
        if C.sha256_file(png) != e["png_sha256"]:
            sys.exit(f"{png}: sha256 differs from manifest")
        inputs["frame:" + e["name"]] = png
        truth = json.load(open(os.path.join(a.frames_dir, e["truth"])))
        img = X.load_image(png)
        H, W = img.shape
        r = X.run_arm(img, "local64")
        if X.dump_result(r)["centroids"] != ext_frames[e["name"]]["arms"]["local64"]["centroids"]:
            sys.exit(f"{e['name']}: re-extraction differs from {a.extract}")
        kw = dict(SOLVE_KW, image_width=W, image_height=H)
        fr = dict(name=e["name"], png_sha256=e["png_sha256"], n_centroids=len(r.centroids),
                  solvable_by_construction=truth["solvable"], arms={})
        resA = db.solve_from_centroids(r.centroids, **kw)
        fr["arms"]["A"] = dump_solve(resA, truth)
        arr = np.array([[c.x, c.y, c.brightness] for c in r.centroids],
                       dtype=np.float32).reshape(-1, 3)
        fr["arms"]["B"] = dump_solve(db.solve_from_centroids(arr, **kw), truth)
        if resA:
            hint = [float(v) for v in resA.quaternion]
            fr["arms"]["T"] = dict(hint_wxyz=hint, result=dump_solve(
                db.solve_from_centroids(r.centroids, attitude_hint=hint, **TRACK_KW, **kw),
                truth))
        for arm in ("A", "B"):
            s = fr["arms"][arm]
            ti = s.get("truth_info", {})
            print(f"{e['name']:24s} {arm} {s['status']:12s} m={s.get('num_matches')} "
                  f"err={ti.get('truth_attitude_err_arcsec', float('nan')):.2f}\" "
                  f"fov={s.get('fov_deg')} pf={s.get('parity_flip')} "
                  f"p={s.get('probability')} bad_ids={len(ti.get('matched_ids_not_in_truth', []))}")
        if "T" in fr["arms"]:
            t = fr["arms"]["T"]["result"]
            print(f"{'':24s} T {t['status']:12s} m={t.get('num_matches')} "
                  f"err={t.get('truth_info', {}).get('truth_attitude_err_arcsec', float('nan')):.2f}\"")
        out.append(fr)
    golden = dict(schema="solve_synth/1", provenance=C.provenance(inputs),
                  db_params=db.parameters, db_num_stars=db.num_stars,
                  db_num_patterns=db.num_patterns,
                  solve_kwargs=SOLVE_KW, tracking_kwargs=TRACK_KW,
                  centroids_from=f"{a.extract} arms.local64 (re-extracted and verified)",
                  arm_B_input="np.float32 Nx3 [x, y, brightness] from the same centroids",
                  frames=out)
    C.write_golden(a.out, golden, a.force)


if __name__ == "__main__":
    main()
