"""Oracle centroid extraction over the sizes10 frame set (1280x720, 1024x640,
999x601 and 1280x800 frames; tools/starfield/render.py --set sizes10).

usage: extract_sizes.py <frames_dir> [--out extract_sizes.json] [--force]

Same golden layout as extract.py (schema extract_synth/1), with extract.py's
three arms (local64, global, fast) unchanged plus four arms that exercise the
non-default options:
  local48_unf  : local_bg_block_size=48 (stride 3, the residual lattice differs
                 from the grid lattice), no matched filter, no elongation gate
  deblend_sat  : local64 with deblend="reject", saturation_level=250,
                 border_margin=4, max_sharpness=None, max_centroids=120
  global_s2    : global background, matched_filter_sigma=2.0, deblend="reject",
                 sigma_threshold=6, max_elongation=2.5
  fast_opts    : extract_centroids_fast with bg_grid=40 (stride 5), every
                 optional gate on, max_centroids=100
"""
import argparse, json, os, sys

sys.path.insert(0, os.path.dirname(__file__))
import _common as C  # noqa: E402
import extract as E  # noqa: E402
import tetra3rs  # noqa: E402

ARMS = dict(E.ARMS)
ARMS.update({
    "local48_unf": ("extract_centroids", dict(
        sigma_threshold=4.0, min_pixels=4, max_pixels=10000, max_centroids=None,
        local_bg_block_size=48, max_elongation=None, matched_filter_sigma=None,
        max_sharpness=0.9, saturation_level=None, deblend="off", border_margin=0,
        threads=1)),
    "deblend_sat": ("extract_centroids", dict(
        sigma_threshold=5.0, min_pixels=3, max_pixels=10000, max_centroids=120,
        local_bg_block_size=64, max_elongation=3.0, matched_filter_sigma=1.5,
        max_sharpness=None, saturation_level=250.0, deblend="reject", border_margin=4,
        threads=1)),
    "global_s2": ("extract_centroids", dict(
        sigma_threshold=6.0, min_pixels=3, max_pixels=10000, max_centroids=None,
        local_bg_block_size=None, max_elongation=2.5, matched_filter_sigma=2.0,
        max_sharpness=0.9, saturation_level=None, deblend="reject", border_margin=0,
        threads=1)),
    "fast_opts": ("extract_centroids_fast", dict(
        sigma_threshold=4.0, bg_grid=40, min_pixels=3, max_centroids=100,
        max_sharpness=0.8, saturation_level=250.0, max_pixels=5000,
        max_elongation=4.0, border_margin=3, threads=1)),
})


def run_arm(img, arm):
    fn, kw = ARMS[arm]
    return getattr(tetra3rs, fn)(img, **kw)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("frames_dir")
    ap.add_argument("--out", default="extract_sizes.json")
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
        img = E.load_image(png)
        truth = json.load(open(os.path.join(a.frames_dir, e["truth"])))
        H, W = img.shape
        fr = dict(name=e["name"], png_sha256=e["png_sha256"], width=W, height=H, arms={})
        for arm in ARMS:
            r = run_arm(img, arm)
            fr["arms"][arm] = E.dump_result(r)
            res = E.truth_residual(r, truth, W, H)
            fr["arms"][arm]["truth_residual_info"] = res
            print(f"{e['name']:24s} {arm:12s} n={len(r.centroids):4d} raw={r.num_blobs_raw:5d}"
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
