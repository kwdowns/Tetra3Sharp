"""Golden for the Python binding's own conveniences (dev only).

usage: binding_misc.py [--db data/db/band-g8.0.t3db] [--out binding_misc.json] [--force]

Records, against tetra3rs 0.14.1 on the oracle database:
  star_by_id    : db.get_star_by_id for ids of chosen catalog indices and for
                  ids not in the database (None). ra_deg/dec_deg are f64 bits
                  (the binding's f32 to_degrees widened), magnitude f32 bits.
  fov_check     : solve_from_centroids(empty Nx2, fov_estimate_deg=v, 1280x720)
                  for v around 0 and 180 deg and non-finite values: the
                  ValueError text, or the failure status when accepted. Also
                  a zero image dimension.
  hint_quat     : attitude_hint=[w, x, y, z] lists: accepted (status) or the
                  ValueError text.
  hint_matrix   : attitude_hint=3x3 (or wrong-shape) arrays: accepted or the
                  ValueError text. The resulting quaternion is not observable
                  from Python (it only seeds the solve).
  ebv           : earth_barycentric_velocity(datetime) at several datetimes,
                  f64 bits of the three components.
  frame         : solve of solve_synth.json's s01 frame from its Nx3 float32
                  array (arm B input, solve_synth kwargs); the solution's WCS
                  bits; pixel_to_world / world_to_pixel array forms on fixed
                  inputs (f64 bits; NaN appears in world_to_pixel only).
  tracking      : strict hinted solves of the same frame (hint = the frame
                  solve's quaternion) at several fov_estimate_deg /
                  hint_uncertainty_deg values. Tracking locks the pixel scale
                  to the model's f32 1/f, so the result's focal_length_px is a
                  function of the degree conversion alone (f64 bits).
  logs          : tetra3's log records (logger, level, text) forwarded to
                  Python logging at DEBUG for: generate_from_gaia with
                  build_db.py's band parameters (catalogue path replaced by
                  <gaia>), save_to_file (path replaced by <path>), load_from_file,
                  and the frame solve.
"""
import argparse, datetime, logging, math, os, sys, tempfile

import numpy as np

sys.path.insert(0, os.path.dirname(__file__))
import _common as C  # noqa: E402
import tetra3rs  # noqa: E402

FRAME = "s01_clean_ra10_dec20"


def bits(v):
    return C.f64_bits(float(v))


def err_or(fn):
    try:
        r = fn()
        return dict(ok=True, status=r.status if not r else "match_found")
    except ValueError as e:
        return dict(ok=False, error=str(e))


class Capture(logging.Handler):
    def __init__(self):
        super().__init__(logging.DEBUG)
        self.records = []

    def emit(self, record):
        self.records.append([record.name, record.levelname, record.getMessage()])


def centroids_nx3(frame):
    rows = frame["arms"]["local64"]["centroids"]
    f = lambda h: np.frombuffer(bytes.fromhex(h)[::-1], dtype="<f4")[0]
    return np.array([[f(r[0]), f(r[1]), f(r[2])] for r in rows], dtype=np.float32).reshape(-1, 3)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--db", default=os.path.join(C.REPO, "data", "db", "band-g8.0.t3db"))
    ap.add_argument("--out", default="binding_misc.json")
    ap.add_argument("--force", action="store_true")
    a = ap.parse_args()
    C.check_machine()
    C.check_gaia()

    cap = Capture()
    lg = logging.getLogger("tetra3")
    lg.setLevel(logging.DEBUG)
    lg.addHandler(cap)
    tetra3rs.reset_log_cache()

    logs = {}
    params = dict(max_fov_deg=9.5, min_fov_deg=7.8, star_max_magnitude=8.0,
                  epoch_proper_motion_year=2026.0)
    cap.records = []
    gen = tetra3rs.SolverDatabase.generate_from_gaia(catalog_path=C.GAIA_PATH, **params)
    logs["generate"] = [[n, l, m.replace(C.GAIA_PATH, "<gaia>")] for n, l, m in cap.records]
    with tempfile.TemporaryDirectory() as td:
        p = os.path.join(td, "db.t3db")
        cap.records = []
        gen.save_to_file(p)
        logs["save"] = [[n, l, m.replace(p, "<path>")] for n, l, m in cap.records]
    del gen
    cap.records = []
    db = tetra3rs.SolverDatabase.load_from_file(a.db)
    logs["load"] = list(cap.records)

    # ── get_star_by_id ──
    n = db.num_stars
    star_by_id = []
    for i in (0, 1, 2, 17, 100, 1000, 12345, n // 2, n - 2, n - 1):
        sid = int(db.get_star(i).id)
        s = db.get_star_by_id(sid)
        star_by_id.append(dict(id=sid, index=i, ra_deg=bits(s.ra_deg), dec_deg=bits(s.dec_deg),
                               magnitude=C.f32_bits(float(s.magnitude))))
    for sid in (0, 1, -1, 123456789, 2**63 - 1, -(2**63)):
        star_by_id.append(dict(id=sid, index=None, found=db.get_star_by_id(sid) is not None))

    empty = np.zeros((0, 2), dtype=np.float64)

    # ── FOV range check ──
    fov_vals = [8.9, 1e-30, 1e-45, 0.0, -0.0, -1.0, 179.0, 179.99998, 179.99999, 179.999995,
                180.0, 180.00002, 360.0, float("nan"), float("inf"), float("-inf")]
    fov_check = []
    for v in fov_vals:
        r = err_or(lambda: db.solve_from_centroids(empty, fov_estimate_deg=v, image_width=1280,
                                                   image_height=720))
        r["fov_estimate_deg"] = bits(v)
        fov_check.append(r)
    for w, h in ((0, 720), (1280, 0)):
        r = err_or(lambda: db.solve_from_centroids(empty, fov_estimate_deg=8.9, image_width=w,
                                                   image_height=h))
        r["dims"] = [w, h]
        fov_check.append(r)

    kw = dict(fov_estimate_deg=8.9, image_width=1280, image_height=720)

    # ── attitude hint: quaternion lists ──
    hint_quat = []
    for q in ([1.0, 0.0, 0.0, 0.0], [2.0, 0.0, 0.0, 0.0], [0.0, 0.0, 0.0, 0.0],
              [1e-10, 0.0, 0.0, 0.0], [1e-9, 0.0, 0.0, 0.0], [2e-9, 0.0, 0.0, 0.0],
              [float("nan"), 0.0, 0.0, 0.0], [float("inf"), 0.0, 0.0, 0.0],
              [1e200, 1e200, 0.0, 0.0], [1.0, 0.0, 0.0]):
        r = err_or(lambda: db.solve_from_centroids(empty, attitude_hint=list(q), **kw))
        r["wxyz"] = [bits(x) for x in q]
        hint_quat.append(r)

    # ── attitude hint: matrices ──
    c, s = math.cos(0.3), math.sin(0.3)
    rot = np.array([[c, -s, 0.0], [s, c, 0.0], [0.0, 0.0, 1.0]])
    mats = [
        ("identity", np.eye(3)),
        ("rot_z_0.3", rot),
        ("scaled_1.0004", np.eye(3) * 1.0004),
        ("scaled_1.0005", np.eye(3) * 1.0005),
        ("skew_9e-4", np.array([[1.0, 9e-4, 0.0], [0.0, 1.0, 0.0], [0.0, 0.0, 1.0]])),
        ("skew_1.1e-3", np.array([[1.0, 1.1e-3, 0.0], [0.0, 1.0, 0.0], [0.0, 0.0, 1.0]])),
        ("reflection", np.diag([-1.0, 1.0, 1.0])),
        ("nan", np.full((3, 3), float("nan"))),
        ("zeros", np.zeros((3, 3))),
        ("float32_rot", rot.astype(np.float32)),
        ("shape_3x2", np.ones((3, 2))),
        ("shape_2x3", np.ones((2, 3))),
    ]
    hint_matrix = []
    for name, m in mats:
        r = err_or(lambda: db.solve_from_centroids(empty, attitude_hint=m, **kw))
        r["name"] = name
        r["shape"] = list(m.shape)
        r["m"] = [bits(x) for x in np.asarray(m, dtype=np.float64).ravel()]
        hint_matrix.append(r)

    # ── earth_barycentric_velocity(datetime) ──
    dts = [datetime.datetime(2000, 1, 1, 12, 0, 0), datetime.datetime(2025, 7, 10),
           datetime.datetime(2026, 12, 3, 23, 59, 59, 999999), datetime.datetime(2024, 2, 29, 6, 30, 15, 250000),
           datetime.datetime(2026, 1, 31, 0, 0, 1, 1), datetime.datetime(2026, 3, 1, 18, 45),
           datetime.datetime(1, 1, 1), datetime.datetime(9999, 12, 31, 23, 59, 59, 999999),
           datetime.datetime(1999, 12, 31, 23, 59, 59, 500000), datetime.datetime(2100, 2, 28, 12)]
    ebv = []
    for d in dts:
        v = tetra3rs.earth_barycentric_velocity(d)
        ebv.append(dict(datetime=[d.year, d.month, d.day, d.hour, d.minute, d.second, d.microsecond],
                        v=[bits(x) for x in v]))

    # ── frame solve + array forms ──
    import json
    synth = json.load(open(os.path.join(C.ORACLE_DIR, "solve_synth.json")))
    ext = json.load(open(os.path.join(C.ORACLE_DIR, "extract_synth.json")))
    efr = next(f for f in ext["frames"] if f["name"] == FRAME)
    W, H = int(efr["width"]), int(efr["height"])
    arr = centroids_nx3(efr)
    skw = dict(synth["solve_kwargs"], image_width=W, image_height=H)
    cap.records = []
    res = db.solve_from_centroids(arr, **skw)
    logs["solve"] = list(cap.records)
    if not res:
        sys.exit(f"{FRAME}: solve failed ({res.status})")
    xs = np.array([0.0, 100.5, -320.25, 639.0, -639.0, 0.0, 1e4, -1e5, 3.0e6, 359.75], dtype=np.float64)
    ys = np.array([0.0, -50.25, 200.0, 359.0, -359.0, 1e4, 0.0, 2.5e5, -1.0e6, -0.5], dtype=np.float64)
    ra_out, dec_out = res.pixel_to_world(xs, ys)
    cra, cdec = float(res.crval_ra_deg), float(res.crval_dec_deg)
    ras = np.array([cra, cra + 1.0, cra - 2.5, cra + 180.0, (cra + 90.0) % 360.0, cra, 0.0, 359.9, cra + 4.0, cra],
                   dtype=np.float64)
    decs = np.array([cdec, cdec + 0.5, cdec - 3.0, -cdec, cdec, 90.0, -90.0, cdec, cdec + 4.0, cdec - 89.0],
                    dtype=np.float64)
    x_out, y_out = res.world_to_pixel(ras, decs)
    frame = dict(name=FRAME, width=W, height=H, solve_kwargs=synth["solve_kwargs"],
                 quaternion_wxyz=[bits(v) for v in res.quaternion],
                 theta_deg=bits(res.theta_deg), crval_ra_deg=bits(cra), crval_dec_deg=bits(cdec),
                 focal_length_px=bits(res.camera_model.focal_length_px),
                 num_matches=int(res.num_matches),
                 pixel_to_world=dict(x=[bits(v) for v in xs], y=[bits(v) for v in ys],
                                     ra_deg=[bits(v) for v in ra_out], dec_deg=[bits(v) for v in dec_out]),
                 world_to_pixel=dict(ra_deg=[bits(v) for v in ras], dec_deg=[bits(v) for v in decs],
                                     x=[bits(v) for v in x_out], y=[bits(v) for v in y_out]))

    # ── tracking: the degree conversions through the locked focal length ──
    hint = [float(v) for v in res.quaternion]
    tracking = []
    for fov in (8.9, 8.85, 8.95, 8.900001, 8.9000001):
        for hu in (0.25, 1.0, 2.0):
            r = db.solve_from_centroids(arr, fov_estimate_deg=fov, image_width=W, image_height=H,
                                        attitude_hint=hint, hint_uncertainty_deg=hu, strict_hint=True,
                                        solve_timeout_ms=None)
            t = dict(fov_estimate_deg=bits(fov), hint_uncertainty_deg=bits(hu),
                     status=r.status if not r else "match_found")
            if r:
                t["focal_length_px"] = bits(r.camera_model.focal_length_px)
                t["num_matches"] = int(r.num_matches)
            tracking.append(t)

    lg.removeHandler(cap)
    db_path = a.db
    prov = C.provenance({"db": db_path, "gaia": C.GAIA_PATH,
                         "solve_golden": os.path.join(C.ORACLE_DIR, "solve_synth.json"),
                         "extract_golden": os.path.join(C.ORACLE_DIR, "extract_synth.json")})
    # Record input names only (the Gaia file may live outside the repository).
    for v in prov["inputs"].values():
        v["path"] = os.path.basename(v["path"])
    golden = dict(schema="binding_misc/1", provenance=prov, generate_params=params,
                  star_by_id=star_by_id, fov_check=fov_check, hint_quat=hint_quat,
                  hint_matrix=hint_matrix, ebv=ebv, frame=frame, tracking=tracking, logs=logs)
    C.write_golden(a.out, golden, a.force)
    print(f"logs: " + ", ".join(f"{k}={len(v)}" for k, v in logs.items()))
    print("tracking:", [(t["status"], t.get("num_matches")) for t in tracking])


if __name__ == "__main__":
    main()
