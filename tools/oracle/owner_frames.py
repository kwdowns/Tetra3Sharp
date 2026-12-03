"""Oracle gate over the owner's real sky frames (JPEGs from a USB astronomy camera).

usage: owner_frames.py [--src data/sample-frames/owner-sky] [--frames data/frames/owner]
                       [--db data/db/band-g8.0.t3db] [--out owner_frames.json] [--force]

For each JPEG in <src>/manifest.json (sha256 checked against the manifest):
  - decode with Pillow, convert('L') to 8-bit luma, write a lossless PNG to
    <frames>/<stem>.png and a <frames>/manifest.json (name, png, png_sha256,
    pixel_sha256) for the C# side; the pixel sha256 is also in the golden;
  - extract with extract.py's `local64` arm (the default CCL configuration);
  - solve arm A (the extractor's Centroid objects, all of them) with solve.py's
    SOLVE_KW and the frame's own width/height on <db>; the same solve is also
    run on band-g8.5 and band-g9.0 and only the status / match count is kept
    (informational).
The golden stores the 30 brightest centroids per frame as f32 bits (row layout
of extract_synth.json) plus the full counts, and the solve result. As info it
records how many pixels of convert('L') differ from the JPEG's Y channel
(Pillow draft('YCbCr')), the decode a luma-only JPEG path uses.
Wall-clock times are printed, never recorded.
"""
import argparse, hashlib, json, os, sys, time

import numpy as np
from PIL import Image, features
import PIL

sys.path.insert(0, os.path.dirname(__file__))
import _common as C  # noqa: E402
import extract as X  # noqa: E402
import solve as S  # noqa: E402
import tetra3rs  # noqa: E402

ARM = "local64"
CENTROID_CAP = 30
EXTRA_DBS = ("band-g8.5.t3db", "band-g9.0.t3db")


def decode_luma(path):
    with Image.open(path) as im:
        im.load()
        luma = np.ascontiguousarray(np.asarray(im.convert("L"), dtype=np.uint8))
    with Image.open(path) as im:
        im.draft("YCbCr", im.size)
        y = np.asarray(im.convert("YCbCr") if im.mode != "YCbCr" else im, dtype=np.uint8)[:, :, 0]
        y_mode = im.mode
    return luma, int(np.count_nonzero(luma != y)), y_mode


def dump_solve(res):
    if not res:
        return dict(status=res.status)
    return dict(
        status=res.status,
        quaternion_wxyz=[float(v) for v in res.quaternion],
        ra_deg=float(res.ra_deg), dec_deg=float(res.dec_deg), roll_deg=float(res.roll_deg),
        fov_deg=float(res.fov_deg), num_matches=int(res.num_matches),
        probability=float(res.probability), rmse_arcsec=float(res.rmse_arcsec),
        p90e_arcsec=float(res.p90e_arcsec), max_err_arcsec=float(res.max_err_arcsec),
        parity_flip=bool(res.parity_flip),
        matched_centroids=[int(v) for v in res.matched_centroids],
        matched_catalog_ids=[int(v) for v in res.matched_catalog_ids])


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--src", default=os.path.join(C.REPO, "data", "sample-frames", "owner-sky"))
    ap.add_argument("--frames", default=os.path.join(C.REPO, "data", "frames", "owner"))
    ap.add_argument("--db", default=os.path.join(C.REPO, "data", "db", "band-g8.0.t3db"))
    ap.add_argument("--out", default="owner_frames.json")
    ap.add_argument("--force", action="store_true")
    a = ap.parse_args()
    C.check_machine()
    man = json.load(open(os.path.join(a.src, "manifest.json"), encoding="utf-8"))
    os.makedirs(a.frames, exist_ok=True)
    db = tetra3rs.SolverDatabase.load_from_file(a.db)
    dbdir = os.path.dirname(a.db)
    extra = {n: tetra3rs.SolverDatabase.load_from_file(os.path.join(dbdir, n)) for n in EXTRA_DBS}
    inputs = {"db": a.db, "src_manifest": os.path.join(a.src, "manifest.json")}
    for n in EXTRA_DBS:
        inputs["db_info:" + n] = os.path.join(dbdir, n)
    fn, ext_kw = X.ARMS[ARM]
    frames, png_man = [], []
    rate = {"band-g8.0.t3db": 0, **{n: 0 for n in EXTRA_DBS}}
    for e in man["frames"]:
        jpg = os.path.join(a.src, e["file"])
        sha = C.sha256_file(jpg)
        if sha != e["sha256"]:
            sys.exit(f"{jpg}: sha256 {sha} differs from the manifest")
        inputs["jpeg:" + e["file"]] = jpg
        name = os.path.splitext(e["file"])[0]
        luma, y_diff, y_mode = decode_luma(jpg)
        H, W = luma.shape
        if (W, H) != (e["width"], e["height"]):
            sys.exit(f"{jpg}: decoded {W}x{H}, manifest {e['width']}x{e['height']}")
        png = os.path.join(a.frames, name + ".png")
        Image.fromarray(luma, mode="L").save(png, optimize=False)
        back = np.asarray(Image.open(png), dtype=np.uint8)
        if not np.array_equal(back, luma):
            sys.exit(f"{png}: PNG round trip differs")
        pixel_sha = hashlib.sha256(luma.tobytes()).hexdigest()
        png_man.append(dict(name=name, png=name + ".png", png_sha256=C.sha256_file(png),
                            pixel_sha256=pixel_sha, width=W, height=H, jpeg_sha256=sha))

        t0 = time.perf_counter()
        r = getattr(tetra3rs, fn)(luma, **ext_kw)
        t1 = time.perf_counter()
        kw = dict(S.SOLVE_KW, image_width=W, image_height=H)
        res = db.solve_from_centroids(r.centroids, **kw)
        t2 = time.perf_counter()
        d = X.dump_result(r)
        d["centroids"] = d["centroids"][:CENTROID_CAP]
        fr = dict(name=name, jpeg=e["file"], jpeg_sha256=sha, pixel_sha256=pixel_sha,
                  width=W, height=H, manifest_solves=e["solves"],
                  luma_vs_y_diff_pixels_info=y_diff, extract=d, solve=dump_solve(res),
                  solve_other_db_info={})
        if res:
            rate["band-g8.0.t3db"] += 1
        for n, xdb in extra.items():
            rx = xdb.solve_from_centroids(r.centroids, **kw)
            fr["solve_other_db_info"][n] = dict(status=rx.status,
                                                num_matches=int(rx.num_matches) if rx else None)
            if rx:
                rate[n] += 1
        frames.append(fr)
        s = fr["solve"]
        print(f"{name} {W}x{H} n={len(r.centroids):4d} raw={r.num_blobs_raw:5d} "
              f"sigma={r.background_sigma:.3f} ydiff={y_diff} {s['status']:12s} m={s.get('num_matches')} "
              f"ra={s.get('ra_deg')} dec={s.get('dec_deg')} other="
              f"{[v['status'] for v in fr['solve_other_db_info'].values()]} "
              f"extract={1000 * (t1 - t0):.1f} ms solve={1000 * (t2 - t1):.1f} ms (y mode {y_mode})")
    with open(os.path.join(a.frames, "manifest.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump(dict(set="owner", source="data/sample-frames/owner-sky", frames=png_man), f,
                  sort_keys=True, indent=1)
        f.write("\n")
    prov = C.provenance(inputs)
    prov["pillow"] = PIL.__version__
    prov["libjpeg"] = features.version("jpg")
    golden = dict(
        schema="owner_frames/1",
        provenance=prov,
        source_set=dict(set=man["set"], origin=man["origin"], count=man["count"],
                        solving=man["solving"]),
        decode="Pillow Image.open(jpeg).convert('L'), uint8 (H, W); PNGs in data/frames/owner",
        extract_arm=dict(name=ARM, function=fn, kwargs=ext_kw),
        centroids_cap=CENTROID_CAP,
        centroid_row=["x", "y", "brightness", "cov_xx", "cov_xy", "cov_yy"],
        coords="centre origin ((W-1)/2,(H-1)/2), +X right, +Y down; brightest first",
        bits="f32 big-endian hex (struct.pack('>f'))",
        solve_input="all extracted Centroid objects (arm A of solve.py)",
        solve_kwargs=S.SOLVE_KW,
        db_params=db.parameters, db_num_stars=db.num_stars, db_num_patterns=db.num_patterns,
        solve_rate=rate,
        frames=frames)
    print("solve rate:", rate, "of", len(frames))
    C.write_golden(a.out, golden, a.force)


if __name__ == "__main__":
    main()
