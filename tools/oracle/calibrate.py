"""Oracle for SolverDatabase.calibrate_camera on synthetic distorted frames.

usage: calibrate.py [--db data/db/band-g8.0.t3db] [--out calibrate.json] [--force]

The database is band-g8.0 (max_fov 9.5, min_fov 7.8, G <= 8.0, epoch 2026, as build_db.py):
loaded from --db when that file exists, else generated here from the pinned Gaia file. Its
T3DB sha256 is recorded.

Frames: catalogue stars projected through a known camera (attitude from numpy
default_rng(20261203), then CameraModel.tanplane_to_pixel, which applies the distortion),
Gaussian noise 0.05 px, the 80 brightest inside the image kept, mass 10 - G. Camera R is radial
(1280x720, 9.0 deg, k1/k2/p1/p2 and an off-centre axis); R5 is the same camera mirrored
(parity flip). Camera P is a polynomial (order 3) with CRPIX (4, -3) at 8.8 deg. F is four
random dots (a failed solve). Centroids are stored as f32 bits, so the C# gate starts from the
same input; every frame is solved with SOLVE_KW and the solve is recorded for the C# gate to
check first.

Calibrations pass every calibrate_camera kwarg explicitly (the binding's max_iterations
default is 10, Rust's CalibrateConfig default 20). Each records the fitted camera model's
postcard bytes, the RMSEs (f64 bits), inlier / outlier counts and iterations, or the error.
"""
import argparse, hashlib, math, os, sys, tempfile

import numpy as np

sys.path.insert(0, os.path.dirname(__file__))
import _common as C  # noqa: E402
import tetra3rs  # noqa: E402

DB_PARAMS = dict(max_fov_deg=9.5, min_fov_deg=7.8, star_max_magnitude=8.0,
                 epoch_proper_motion_year=2026.0)
SOLVE_KW = dict(fov_estimate_deg=8.9, fov_max_error_deg=0.5, match_radius=0.01,
                match_threshold=1e-5, solve_timeout_ms=None, max_patterns_checked=200_000,
                pattern_checking_stars=24)
W, H = 1280, 720
KEEP = 80
NOISE_PX = 0.05


def rotation(ra, dec, roll):
    """SyntheticSky.RotationFromRaDecRoll in f64 (rows: camera x, y, z in ICRS)."""
    z = np.array([math.cos(dec) * math.cos(ra), math.cos(dec) * math.sin(ra), math.sin(dec)])
    x0 = np.cross([0.0, 0.0, 1.0], z)
    x0 /= np.linalg.norm(x0)
    y0 = np.cross(z, x0)
    x = x0 * math.cos(roll) + y0 * math.sin(roll)
    y = -x0 * math.sin(roll) + y0 * math.cos(roll)
    return np.array([x, y, z])


def star_table(db):
    n = db.num_stars
    ra = np.empty(n)
    dec = np.empty(n)
    mag = np.empty(n)
    for i in range(n):
        s = db.get_star(i)
        ra[i], dec[i], mag[i] = s.ra_deg, s.dec_deg, s.magnitude
    ra, dec = np.radians(ra), np.radians(dec)
    v = np.stack([np.cos(dec) * np.cos(ra), np.cos(dec) * np.sin(ra), np.sin(dec)], axis=1)
    return v, mag


def render(vecs, mag, cam, rot, rng):
    c = vecs @ rot.T
    front = c[:, 2] > 0.1
    idx = np.nonzero(front)[0]
    xi = c[idx, 0] / c[idx, 2]
    eta = c[idx, 1] / c[idx, 2]
    rows = []
    for k, i in enumerate(idx):
        px, py = cam.tanplane_to_pixel(float(xi[k]), float(eta[k]))
        if abs(px) < W / 2 - 2 and abs(py) < H / 2 - 2:
            rows.append((float(mag[i]), px, py))
    rows.sort(key=lambda r: r[0])
    rows = rows[:KEEP]
    out = []
    for m, px, py in rows:
        out.append((float(np.float32(px + rng.normal(0, NOISE_PX))),
                    float(np.float32(py + rng.normal(0, NOISE_PX))),
                    float(np.float32(10.0 - m))))
    return out


def dump_solve(res):
    if not res:
        return dict(status=res.status)
    return dict(status=res.status,
                quaternion_wxyz=[C.f32_bits(float(np.float32(v))) for v in res.quaternion],
                fov_deg=float(res.fov_deg), parity_flip=bool(res.parity_flip),
                num_matches=int(res.num_matches),
                matched_centroids=[int(v) for v in res.matched_centroids],
                matched_catalog_ids=[int(v) for v in res.matched_catalog_ids])


def dump_cal(r):
    cam = r.camera_model
    return dict(camera_model_hex=cam.__reduce__()[1][0].hex(),
                focal_length_px=C.f64_bits(cam.focal_length_px),
                rmse_before_px=C.f64_bits(r.rmse_before_px), rmse_after_px=C.f64_bits(r.rmse_after_px),
                n_inliers=int(r.n_inliers), n_outliers=int(r.n_outliers), iterations=int(r.iterations),
                info=dict(rmse_before_px=r.rmse_before_px, rmse_after_px=r.rmse_after_px,
                          focal_length_px=cam.focal_length_px, crpix=list(cam.crpix)))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--db", default=os.path.join(C.REPO, "data", "db", "band-g8.0.t3db"))
    ap.add_argument("--out", default="calibrate.json")
    ap.add_argument("--force", action="store_true")
    a = ap.parse_args()
    C.check_machine()
    if os.path.exists(a.db):
        db = tetra3rs.SolverDatabase.load_from_file(a.db)
        db_from = dict(loaded=os.path.basename(a.db), sha256=C.sha256_file(a.db))
    else:
        db = tetra3rs.SolverDatabase.generate_from_gaia(catalog_path=C.GAIA_PATH, **DB_PARAMS)
        db_from = dict(generated_from="gaia_merged.bin", sha256=C.check_gaia())
    with tempfile.TemporaryDirectory() as d:
        p = os.path.join(d, "db.t3db")
        db.save_to_file(p)
        db_sha = C.sha256_file(p)

    vecs, mag = star_table(db)
    rng = np.random.default_rng(20261203)
    cam_r = tetra3rs.CameraModel.from_fov(9.0, W, H)
    dist_r = tetra3rs.RadialDistortion(k1=-4e-9, k2=1e-15, p1=1e-7, p2=-5e-8, center=(15.0, -10.0))
    cam_r = tetra3rs.CameraModel(cam_r.focal_length_px, W, H, distortion=dist_r)
    cam_r_flip = tetra3rs.CameraModel(cam_r.focal_length_px, W, H, parity_flip=True, distortion=dist_r)
    n3 = 10
    pa = rng.normal(0, 1, n3) * np.array([0, 2e-4, 1e-4, 1e-3, -6e-4, 4e-4, 6e-4, 3e-4, -3e-4, 2e-4])
    pb = rng.normal(0, 1, n3) * np.array([0, 1e-4, 2e-4, -4e-4, 6e-4, 1e-3, 2e-4, 3e-4, 3e-4, -6e-4])
    dist_p = tetra3rs.PolynomialDistortion(3, W / 2.0, pa.tolist(), pb.tolist())
    cam_p0 = tetra3rs.CameraModel.from_fov(8.8, W, H)
    cam_p = tetra3rs.CameraModel(cam_p0.focal_length_px, W, H, crpix=[4.0, -3.0], distortion=dist_p)

    frames = {}
    order = []

    def add(name, cam, camname):
        ra = rng.uniform(0, 2 * math.pi)
        dec = math.asin(rng.uniform(-0.9, 0.9))
        roll = rng.uniform(0, 2 * math.pi)
        cents = render(vecs, mag, cam, rotation(ra, dec, roll), rng)
        frames[name] = dict(camera=camname, attitude_rad=[ra, dec, roll], centroids=cents)
        order.append(name)

    for i in range(1, 5):
        add(f"R{i}", cam_r, "R")
    add("R5", cam_r_flip, "R_parity")
    for i in range(1, 4):
        add(f"P{i}", cam_p, "P")
    frames["F"] = dict(camera=None, attitude_rad=None,
                       centroids=[(float(np.float32(x)), float(np.float32(y)), 1.0)
                                  for x, y in rng.uniform(-300, 300, (4, 2))])
    order.append("F")

    solved = {}
    for name in order:
        cs = [tetra3rs.Centroid(x, y, m) for x, y, m in frames[name]["centroids"]]
        res = db.solve_from_centroids(cs, image_width=W, image_height=H, **SOLVE_KW)
        frames[name]["solve"] = dump_solve(res)
        frames[name]["objects"] = (res, cs)
        solved[name] = res
        print(f"{name}: {res.status} n={len(cs)} m={getattr(res, 'num_matches', None)} "
              f"pf={getattr(res, 'parity_flip', None)}")

    def kw(model, order_=4, max_iterations=20, sigma_clip=3.0, convergence_threshold_px=0.01):
        return dict(model=model, order=order_, max_iterations=max_iterations, sigma_clip=sigma_clip,
                    convergence_threshold_px=convergence_threshold_px)

    cases = [
        ("single_poly4_R1", ["R1"], kw("polynomial", 4)),
        ("single_radial_R1", ["R1"], kw("radial")),
        ("single_poly3_P1", ["P1"], kw("polynomial", 3, max_iterations=10)),
        ("single_radial_P1", ["P1"], kw("radial", sigma_clip=2.5)),
        ("single_with_failure", ["F", "P2"], kw("polynomial", 2)),
        ("multi_radial_R", ["R1", "F", "R2", "R3", "R4", "R5"], kw("radial")),
        ("multi_poly4_R", ["R1", "F", "R2", "R3", "R4", "R5"], kw("polynomial", 4)),
        ("multi_poly3_P", ["P1", "P2", "P3"], kw("polynomial", 3, max_iterations=10, sigma_clip=2.5,
                                                 convergence_threshold_px=0.005)),
        ("multi_radial_P", ["P1", "P2", "P3"], kw("radial", max_iterations=10)),
        ("multi_poly6_mixed", ["R2", "P2", "R3"], kw("polynomial", 6)),
        ("only_failure", ["F"], kw("polynomial", 4)),
    ]
    case_rows = []
    for name, frame_names, kwargs in cases:
        srs = [frames[f]["objects"][0] for f in frame_names]
        cs = [frames[f]["objects"][1] for f in frame_names]
        row = dict(name=name, frames=frame_names, kwargs=kwargs)
        try:
            r = db.calibrate_camera(srs, cs, image_width=W, image_height=H, **kwargs)
            row["result"] = dump_cal(r)
            print(f"{name}: {r}")
        except Exception as e:  # noqa: BLE001
            row["error"] = f"{type(e).__name__}: {e}"
            print(f"{name}: {row['error']}")
        case_rows.append(row)

    frame_rows = []
    for name in order:
        f = frames[name]
        frame_rows.append(dict(name=name, camera=f["camera"], attitude_rad=f["attitude_rad"],
                               centroids=[[C.f32_bits(x), C.f32_bits(y), C.f32_bits(m)]
                                          for x, y, m in f["centroids"]],
                               solve=f["solve"]))
    golden = dict(schema="calibrate/1", provenance=C.provenance({}),
                  db_params=DB_PARAMS, db_from=db_from, db_t3db_sha256=db_sha,
                  db_num_stars=db.num_stars, db_num_patterns=db.num_patterns,
                  image=[W, H], solve_kwargs=SOLVE_KW,
                  true_cameras=dict(R=cam_r.__reduce__()[1][0].hex(),
                                    R_parity=cam_r_flip.__reduce__()[1][0].hex(),
                                    P=cam_p.__reduce__()[1][0].hex()),
                  frames=frame_rows, calibrations=case_rows)
    C.write_golden(a.out, golden, a.force)


if __name__ == "__main__":
    main()
