"""Oracle centroid extraction over a rendered frame set.

usage: extract.py <frames_dir> [--out extract_synth.json] [--force]

Reads <frames_dir>/manifest.json, runs tetra3rs on each PNG (uint8 (H, W),
threads=1) in three arms and writes the golden to
tests/Tetra3Sharp.Tests/Oracle/<out>:
  local64 : extract_centroids with local_bg_block_size=64
  global  : the same with local_bg_block_size=None (global background;
            the "bit-equal on uint8 with global background" case)
  fast    : extract_centroids_fast(sigma_threshold=5, bg_grid=64, min_pixels=2)
Per centroid (brightest first, centre origin) the golden stores f32 bit
strings [x, y, brightness, cxx, cxy, cyy] (cov entries null when absent).
Scalars are stored as decimals plus f32 bits.
"""
import argparse, json, os, sys

import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(__file__))
import _common as C  # noqa: E402
import tetra3rs  # noqa: E402

ARMS = {
    "local64": ("extract_centroids", dict(
        sigma_threshold=5.0, min_pixels=3, max_pixels=10000, max_centroids=None,
        local_bg_block_size=64, max_elongation=3.0, matched_filter_sigma=1.5,
        max_sharpness=0.9, saturation_level=None, deblend="off", border_margin=0,
        threads=1)),
    "global": ("extract_centroids", dict(
        sigma_threshold=5.0, min_pixels=3, max_pixels=10000, max_centroids=None,
        local_bg_block_size=None, max_elongation=3.0, matched_filter_sigma=1.5,
        max_sharpness=0.9, saturation_level=None, deblend="off", border_margin=0,
        threads=1)),
    "fast": ("extract_centroids_fast", dict(
        sigma_threshold=5.0, bg_grid=64, min_pixels=2, threads=1)),
}


def load_image(path):
    img = np.asarray(Image.open(path).convert("L"), dtype=np.uint8)
    assert img.ndim == 2 and img.dtype == np.uint8
    return np.ascontiguousarray(img)


def run_arm(img, arm):
    fn, kw = ARMS[arm]
    return getattr(tetra3rs, fn)(img, **kw)


def centroid_bits(c):
    b = c.brightness
    row = [C.f32_bits(c.x), C.f32_bits(c.y), None if b is None else C.f32_bits(b)]
    cov = c.cov
    if cov is None:
        row += [None, None, None]
    else:
        cov = np.asarray(cov, dtype=np.float64)
        row += [C.f32_bits(float(cov[0, 0])), C.f32_bits(float(cov[0, 1])),
                C.f32_bits(float(cov[1, 1]))]
    return row


def scalar(v):
    return dict(v=float(v), f32=C.f32_bits(float(v)))


def dump_result(r):
    return dict(background_mean=scalar(r.background_mean),
                background_sigma=scalar(r.background_sigma),
                threshold=scalar(r.threshold), num_blobs_raw=int(r.num_blobs_raw),
                image_width=int(r.image_width), image_height=int(r.image_height),
                n=len(r.centroids), centroids=[centroid_bits(c) for c in r.centroids])


def truth_residual(r, truth, W, H, radius=1.0):
    """Mean/RMS of (centroid - truth) for nearest truth star within radius px."""
    ts = [(s["x"], s["y"]) for s in truth["stars"]]
    if not ts or not r.centroids:
        return None
    t = np.array(ts)
    d = []
    for c in r.centroids:
        dd = (t[:, 0] - c.x) ** 2 + (t[:, 1] - c.y) ** 2
        j = int(np.argmin(dd))
        if dd[j] <= radius * radius:
            d.append((c.x - t[j, 0], c.y - t[j, 1]))
    if not d:
        return None
    d = np.array(d)
    return dict(n=len(d), mean_dx=float(d[:, 0].mean()), mean_dy=float(d[:, 1].mean()),
                rms=float(np.sqrt((d ** 2).sum(axis=1).mean())))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("frames_dir")
    ap.add_argument("--out", default="extract_synth.json")
    ap.add_argument("--force", action="store_true")
    a = ap.parse_args()
    C.check_machine()
    man = json.load(open(os.path.join(a.frames_dir, "manifest.json")))
    inputs, frames = {}, []
    for e in man["frames"]:
        png = os.path.join(a.frames_dir, e["png"])
        if C.sha256_file(png) != e["png_sha256"]:
            sys.exit(f"{png}: sha256 differs from manifest")
        inputs["frame:" + e["name"]] = png
        img = load_image(png)
        truth = json.load(open(os.path.join(a.frames_dir, e["truth"])))
        H, W = img.shape
        fr = dict(name=e["name"], png_sha256=e["png_sha256"], width=W, height=H, arms={})
        for arm in ARMS:
            r = run_arm(img, arm)
            fr["arms"][arm] = dump_result(r)
            res = truth_residual(r, truth, W, H)
            fr["arms"][arm]["truth_residual_info"] = res
            print(f"{e['name']:24s} {arm:8s} n={len(r.centroids):4d} raw={r.num_blobs_raw:5d}"
                  f" sigma={r.background_sigma:.3f} res={res}")
        frames.append(fr)
    golden = dict(
        schema="extract_synth/1",
        provenance=C.provenance(inputs),
        frames_manifest=dict(set=man["set"], gaia_sha256=man["gaia_sha256"]),
        arms={k: dict(function=v[0], kwargs=v[1]) for k, v in ARMS.items()},
        centroid_row=["x", "y", "brightness", "cov_xx", "cov_xy", "cov_yy"],
        coords="centre origin ((W-1)/2,(H-1)/2), +X right, +Y down; brightest first",
        bits="f32 big-endian hex (struct.pack('>f'))",
        frames=frames)
    C.write_golden(a.out, golden, a.force)


if __name__ == "__main__":
    main()
