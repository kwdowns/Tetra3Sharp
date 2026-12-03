"""Oracle hinted (tracking) solves over rendered 10 Hz sequences.

usage: solve_track.py [--frames data/frames/track10hz] [--db data/db/band-g8.0.t3db]
                      [--out solve_track10hz.json] [--max-centroids 120] [--force]

Renders the SEQUENCES below with tools/starfield/render.py (frame k of a sequence at
t = k * 0.1 s on a constant-rate slew: ra/dec/roll += rate * t), extracts centroids with
the `local64` arm of extract.py, keeps the brightest --max-centroids, and solves each
frame in these arms (solve.py kwargs; hinted arms add strict_hint=True):
  L    : lost-in-space (no hint)
  T1   : hint = the latest earlier oracle L quaternion (frame 0: its own), hint_uncertainty_deg=1.0
  T01  : the same hint, hint_uncertainty_deg=0.1 (fails once the per-frame step outgrows it)
  TC   : hint = previous frame's TC quaternion (a tracking-only chain seeded by frame 0's L),
         hint_uncertainty_deg=0.5; after a failure the chain re-seeds from that frame's L
         (or keeps its last quaternion when L fails too)
Every hinted arm records the hint it was given (hint_wxyz), so the C# gate feeds the
oracle's hints and a mismatch on one frame cannot cascade. A sequence with parity_flip
passes camera_model=CameraModel(focal_length_px=f, W, H, parity_flip=True) to its hinted
arms (f = (W/2)/tan(fov/2) for the 8.9 deg estimate, recorded as cam_focal_px), since
tracking trusts the model's parity. Events inside a sequence: a frame with too few stars
(too_few) and an attitude jump (the hints are then stale).
"""
import argparse, json, math, os, sys

import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(__file__))
sys.path.insert(0, os.path.join(os.path.dirname(__file__), "..", "starfield"))
import _common as C  # noqa: E402
import extract as X  # noqa: E402
import render as R  # noqa: E402
import solve as S  # noqa: E402
import tetra3rs  # noqa: E402

DT = 0.1  # 10 Hz
HINT_ARMS = {"T1": 1.0, "T01": 0.1, "TC": 0.5}

# name, start (ra, dec, roll) deg, rates (deg/s), frames, render overrides, events {k: overrides}
SEQUENCES = [
    dict(name="a_drift", start=(37.0, 12.0, 20.0), rate=(0.05, 0.02, 0.0), n=8, seed=5100),
    dict(name="b_push0p5", start=(201.0, -33.0, 140.0), rate=(0.5, 0.2, 0.0), n=12, seed=5200),
    dict(name="c_slew2", start=(150.0, 25.0, 75.0), rate=(2.0, -1.0, 0.0), n=12, seed=5300,
         events={6: dict(kind="few", few_n=1)}),
    dict(name="d_roll", start=(120.0, 5.0, 0.0), rate=(0.1, 0.0, 10.0), n=10, seed=5400),
    dict(name="e_parity", start=(80.0, -60.0, 250.0), rate=(1.0, 0.5, 0.0), n=8, seed=5500,
         render=dict(parity_flip=True)),
    dict(name="f_720p_jump", start=(260.0, 70.0, 310.0), rate=(0.8, 0.0, 2.0), n=10, seed=5600,
         render=dict(width=1280, height=720), events={5: dict(jump_dec=3.0)}),
    dict(name="g_noisy", start=(15.0, -10.0, 190.0), rate=(0.3, 0.3, 1.0), n=8, seed=5700,
         render=dict(read_noise=6.0, bg=60.0)),
]


def frame_specs(seq):
    specs = []
    jump = 0.0
    for k in range(seq["n"]):
        ev = dict(seq.get("events", {}).get(k, {}))
        jump += ev.pop("jump_dec", 0.0)
        t = k * DT
        ra = (seq["start"][0] + seq["rate"][0] * t) % 360.0
        dec = seq["start"][1] + seq["rate"][1] * t + jump
        roll = (seq["start"][2] + seq["rate"][2] * t) % 360.0
        s = dict(name=f"{seq['name']}_{k:02d}", ra_deg=ra, dec_deg=dec, roll_deg=roll,
                 seed=seq["seed"] + k)
        s.update(seq.get("render", {}))
        s.update(ev)
        specs.append(s)
    return specs


def render_set(out_dir, gaia):
    os.makedirs(out_dir, exist_ok=True)
    entries = []
    for seq in SEQUENCES:
        for s in frame_specs(seq):
            png = os.path.join(out_dir, s["name"] + ".png")
            tj = os.path.join(out_dir, s["name"] + ".truth.json")
            img, truth = R.render(s, gaia)
            Image.fromarray(img).save(png, optimize=False, compress_level=6)
            png_sha = C.sha256_file(png)
            truth["png_sha256"] = png_sha
            with open(tj, "w", encoding="utf-8", newline="\n") as fh:
                json.dump(truth, fh, sort_keys=True, indent=1)
            entries.append(dict(name=s["name"], sequence=seq["name"], png=s["name"] + ".png",
                                png_sha256=png_sha, truth=s["name"] + ".truth.json",
                                solvable=truth["solvable"], n_truth_stars=len(truth["stars"])))
    man = dict(set="track10hz", frames=entries, numpy=np.__version__,
               gaia_sha256=C.sha256_file(gaia))
    with open(os.path.join(out_dir, "manifest.json"), "w", encoding="utf-8", newline="\n") as fh:
        json.dump(man, fh, sort_keys=True, indent=1)
    return man


def slim(d):
    """dump_solve without the bulky fields the gate does not read."""
    d = dict(d)
    for k in ("rotation_matrix_icrs_to_camera", "cd_matrix", "crpix"):
        d.pop(k, None)
    return d


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--frames", default=os.path.join(C.REPO, "data", "frames", "track10hz"))
    ap.add_argument("--db", default=os.path.join(C.REPO, "data", "db", "band-g8.0.t3db"))
    ap.add_argument("--out", default="solve_track10hz.json")
    ap.add_argument("--max-centroids", type=int, default=120)
    ap.add_argument("--force", action="store_true")
    a = ap.parse_args()
    C.check_machine()
    C.check_gaia()
    if os.path.exists(os.path.join(C.ORACLE_DIR, a.out)) and not a.force:
        sys.exit(f"{a.out} exists; pass --force to regenerate it deliberately")
    man = render_set(a.frames, C.GAIA_PATH)
    db = tetra3rs.SolverDatabase.load_from_file(a.db)
    inputs = {"db": a.db, "gaia": C.GAIA_PATH}
    seq_by_name = {s["name"]: s for s in SEQUENCES}
    out = []
    prev = {}  # sequence -> dict(L=quat|None, TC=quat|None)
    counts = {}
    for e in man["frames"]:
        seq = seq_by_name[e["sequence"]]
        png = os.path.join(a.frames, e["png"])
        inputs["frame:" + e["name"]] = png
        truth = json.load(open(os.path.join(a.frames, e["truth"])))
        img = X.load_image(png)
        H, W = img.shape
        r = X.run_arm(img, "local64")
        cents = list(r.centroids)[: a.max_centroids]
        kw = dict(S.SOLVE_KW, image_width=W, image_height=H)
        parity = bool(seq.get("render", {}).get("parity_flip", False))
        fr = dict(name=e["name"], sequence=e["sequence"], png_sha256=e["png_sha256"], width=W,
                  height=H, n_centroids_extracted=len(r.centroids), n_centroids_used=len(cents),
                  centroids=[X.centroid_bits(c) for c in cents],
                  solvable_by_construction=truth["solvable"], arms={})
        hkw = dict(kw)
        if parity:
            f = (W / 2.0) / math.tan(math.radians(S.FOV_HINT_DEG) / 2.0)
            fr["cam_focal_px"] = f
            hkw = {k: v for k, v in kw.items() if k not in ("fov_estimate_deg", "image_width", "image_height")}
            hkw["camera_model"] = tetra3rs.CameraModel(focal_length_px=f, image_width=W, image_height=H,
                                                       parity_flip=True)
        resL = db.solve_from_centroids(cents, **kw)
        fr["arms"]["L"] = slim(S.dump_solve(resL, truth))
        qL = [float(v) for v in resL.quaternion] if resL else None
        st = prev.get(seq["name"])
        first = st is None
        if first:
            st = dict(L=qL, TC=qL)
        hints = {"T1": st["L"], "T01": st["L"], "TC": st["TC"]}
        newTC = None
        for arm, unc in HINT_ARMS.items():
            h = hints[arm]
            if h is None:
                continue
            res = db.solve_from_centroids(cents, attitude_hint=h, hint_uncertainty_deg=unc,
                                          strict_hint=True, **hkw)
            fr["arms"][arm] = dict(hint_wxyz=h, hint_uncertainty_deg=unc, result=slim(S.dump_solve(res, truth)))
            if arm == "TC":
                newTC = [float(v) for v in res.quaternion] if res else None
        # A frame whose L fails keeps the previous hint (stale by one more frame).
        prev[seq["name"]] = dict(L=qL if qL is not None else st["L"],
                                 TC=newTC if newTC is not None else (qL if qL is not None else st["TC"]))
        for arm in fr["arms"]:
            res = fr["arms"][arm] if arm == "L" else fr["arms"][arm]["result"]
            counts.setdefault(arm, {}).setdefault(res["status"], 0)
            counts[arm][res["status"]] += 1
        line = " ".join(f"{arm}={(fr['arms'][arm] if arm == 'L' else fr['arms'][arm]['result'])['status']}"
                        for arm in fr["arms"])
        print(f"{e['name']:18s} n={len(cents):3d}/{len(r.centroids):4d} {line}")
        out.append(fr)
    print(json.dumps(counts, sort_keys=True))
    golden = dict(schema="solve_track/1", provenance=C.provenance(inputs),
                  frames_manifest=dict(set=man["set"], gaia_sha256=man["gaia_sha256"]),
                  db_params=db.parameters, db_num_stars=db.num_stars,
                  db_num_patterns=db.num_patterns, solve_kwargs=S.SOLVE_KW,
                  hint_arms=HINT_ARMS, dt_s=DT, sequences=SEQUENCES, max_centroids=a.max_centroids,
                  extract_arm=dict(function=X.ARMS["local64"][0], kwargs=X.ARMS["local64"][1]),
                  centroid_row=["x", "y", "brightness", "cov_xx", "cov_xy", "cov_yy"],
                  coords="centre origin ((W-1)/2,(H-1)/2), +X right, +Y down; brightest first",
                  bits="f32 big-endian hex (struct.pack('>f'))",
                  hinted_arms="strict_hint=True; hint_wxyz as passed; parity sequences use "
                              "camera_model=CameraModel(cam_focal_px, W, H, parity_flip=True)",
                  status_counts=counts, frames=out)
    C.write_golden(a.out, golden, a.force)


if __name__ == "__main__":
    main()
